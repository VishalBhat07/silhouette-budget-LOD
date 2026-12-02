using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Workbench
{
    public static class AllocationQualityReplay
    {
        const int RouteSamples = 24;
        const float WorkbenchYawOffset = 37f;

        [Serializable]
        sealed class WorkbenchConfig
        {
            public int[] caps;
            public string[] partIds;
        }

        [Serializable]
        sealed class NativeConfig
        {
            public float[] finestToCoarsestThresholds;
            public float[] multipliers;
        }

        [Serializable]
        sealed class RunInfo
        {
            public string scope, unityVersion, graphicsApi, graphicsDevice, graphicsDriver, contourSampling;
            public int width, height, minimumReferencePixels = 16, poseCount;
            public bool complete, smoke;
        }

        static string Root => Directory.GetParent(Application.dataPath).Parent.FullName;
        static string ReadExperiment(string file) => File.ReadAllText(Path.Combine(Root, "Experiments", file));

        // Omit the Unity -quit flag. Salvage scenes initialize through Play Mode.
        [MenuItem("Workbench/Run Frozen Allocation Quality Replay")]
        public static void Run()
        {
            var arguments = Environment.GetCommandLineArgs();
            var flag = Array.IndexOf(arguments, "-allocation-quality-scope");
            var scope = flag < 0 ? "all" : flag + 1 < arguments.Length ? arguments[flag + 1] : "";
            if (scope != "all" && scope != "workbench" && scope != "dock" && scope != "flight")
                throw new ArgumentException("Expected workbench, dock, flight or all for -allocation-quality-scope.");
            var smoke = arguments.Contains("-allocation-quality-smoke");
            if (Application.isPlaying)
                throw new InvalidOperationException("Start the quality replay in Edit Mode.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            try
            {
                if (scope == "all" || scope == "workbench") RunWorkbench(smoke);
                if (scope == "all")
                    RunSalvage("dock", smoke, error =>
                    {
                        if (error != null) Finish(error);
                        else RunSalvage("flight", smoke, Finish);
                    });
                else if (scope == "dock" || scope == "flight")
                    RunSalvage(scope, smoke, Finish);
                else Finish(null);
            }
            catch (Exception error)
            {
                Finish(error);
            }
        }

        static void Finish(Exception error)
        {
            if (error != null) Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
        }

        static void RunWorkbench(bool smoke)
        {
            var configText = ReadExperiment("expanded-replay-config.json");
            var config = JsonUtility.FromJson<WorkbenchConfig>(configText);
            var motion = JsonUtility.FromJson<ReplayMotion>(configText);
            motion.framesPerTrace = RouteSamples;
            foreach (var trace in motion.traces)
            {
                trace.firstYaw += WorkbenchYawOffset;
                trace.lastYaw += WorkbenchYawOffset;
            }

            var nativeText = ReadExperiment("pilot-native-lod-config.json");
            var native = JsonUtility.FromJson<NativeConfig>(nativeText);
            using var output = new QualityOutput("workbench", motion.width, motion.height, config.caps, smoke, native);
            File.WriteAllText(Path.Combine(output.Folder, "config.json"), configText);
            File.WriteAllText(Path.Combine(output.Folder, "native-config.json"), nativeText);
            foreach (var (name, layout) in new[] { ("InspectionExpanded", "separated"), ("InspectionClutter", "clutter") })
            {
                EditorSceneManager.OpenScene($"Assets/Workbench/Scenes/{name}.unity", OpenSceneMode.Single);
                var controller = UnityEngine.Object.FindAnyObjectByType<WorkbenchController>();
                if (!controller.PrepareEvaluation().Select(part => part.Id).SequenceEqual(config.partIds))
                    throw new InvalidOperationException($"Unexpected part list in {name}.");

                var cameraObject = new GameObject("Frozen allocation replay camera") { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    var camera = cameraObject.AddComponent<Camera>();
                    var sceneCamera = Camera.main;
                    if (sceneCamera != null) camera.CopyFrom(sceneCamera);
                    camera.enabled = false;
                    motion.Configure(camera);
                    foreach (var trace in motion.traces)
                    for (int frame = 0; frame < (smoke ? 2 : RouteSamples); frame++)
                    {
                        motion.SetPose(camera, trace, frame);
                        output.Capture($"workbench-{layout}-{trace.id}", frame, camera, controller);
                    }
                }
                finally
                {
                    output.ReleaseGeometry();
                    UnityEngine.Object.DestroyImmediate(cameraObject);
                }
            }
            output.Complete();
        }

        static void RunSalvage(string scope, bool smoke, Action<Exception> finished)
        {
            QualityOutput output = null;
            try
            {
                var dock = scope == "dock";
                output = new QualityOutput(scope, dock ? 640 : 1600, dock ? 360 : 900,
                    dock ? new[] { 16000, 24000, 40000, 64000 } : new[] { 32000, 64000, 112000 }, smoke);
                AllocationSalvageRoutes.Visit(scope, (route, frame, camera, controller) =>
                {
                    if (!smoke || frame < 2 || (route == "flight-cut" && (frame == 103 || frame == 104)))
                        output.Capture(route, frame, camera, controller);
                }, error =>
                {
                    try
                    {
                        if (error == null) output.Complete();
                    }
                    catch (Exception completionError)
                    {
                        error = completionError;
                    }
                    finally
                    {
                        output.Dispose();
                    }
                    finished(error);
                });
            }
            catch (Exception error)
            {
                output?.Dispose();
                finished(error);
            }
        }

        sealed class QualityOutput : IDisposable
        {
            const string ObservationHeader =
                "route,frame,allocator,cap,policy,spent,feasible,part_id,level,triangles,reference_pixels," +
                "candidate_pixels,intersection_pixels,union_pixels,nearest_bake_angle_deg,threshold_scale,requested_cap,family_id,contour_p95_px";
            readonly RunInfo run;
            readonly StreamWriter observations, poses, calibrations, transitions, partsByPose, shadedRows;
            readonly int[] caps;
            readonly NativeConfig nativeConfig;
            readonly PerspectiveIdCapture capture;
            readonly Dictionary<string, byte[]> masks = new Dictionary<string, byte[]>();
            readonly Dictionary<string, PartMaskMetrics.Counts[]> metrics = new Dictionary<string, PartMaskMetrics.Counts[]>();
            readonly Dictionary<string, float[]> contourMetrics = new Dictionary<string, float[]>();
            readonly Dictionary<string, double> shadedMetrics = new Dictionary<string, double>();
            readonly Stack<byte[]> spareMasks = new Stack<byte[]>();
            readonly Dictionary<(string policy, int cap), int[]> prior = new Dictionary<(string policy, int cap), int[]>();
            readonly HashSet<(string family, string bakeHash)> savedCalibrations = new HashSet<(string family, string bakeHash)>();
            static readonly LodPolicy[] Baselines =
                { LodPolicy.ScreenSize, LodPolicy.ViewAverage, LodPolicy.Silhouette, LodPolicy.ThreeNearest };

            Geometry geometry;
            AllocationShadedCapture shaded;
            NativeLodProbe native;
            WorkbenchController controller;
            float[][] weights, scores;
            int[][] costs;
            int[] levels, coarse, fine, referenceLevels, coarseTransition;
            bool[] visible;
            float[] bakeAngles;
            int[] exactPartIndices, targets;
            int[][] exactCosts;
            string route;
            int priorFrame = -1;

            public string Folder { get; }

            internal QualityOutput(string scope, int width, int height, int[] caps, bool smoke, NativeConfig nativeConfig = null)
            {
                this.caps = caps;
                this.nativeConfig = nativeConfig;
                run = new RunInfo
                {
                    scope = scope, width = width, height = height, smoke = smoke,
                    unityVersion = Application.unityVersion, graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                    graphicsDevice = SystemInfo.graphicsDeviceName, graphicsDriver = SystemInfo.graphicsDeviceVersion,
                    contourSampling = "First, middle and last pose of each route; also frames 103 and 104 of flight-cut."
                };
                Folder = Path.Combine(Root, "Results", smoke ? "allocation-quality-smoke" : "allocation-quality", scope);
                Directory.CreateDirectory(Folder);
                SaveRun();
                capture = new PerspectiveIdCapture(width, height);
                observations = Open("observations.csv", ObservationHeader);
                poses = Open("poses.csv", "route,frame,px,py,pz,qx,qy,qz,qw,vertical_fov_deg,near_clip,far_clip,time_s");
                calibrations = Open("calibration.csv", "family_id,level,nearby_weight,bake_sha256");
                transitions = Open("transitions.csv", "route,frame,cap,policy,switched_parts,active_parts,changed_id_pixels,weighted_error");
                partsByPose = Open("part-transforms.csv", "route,frame,part_id,px,py,pz,qx,qy,qz,qw,sx,sy,sz");
                shadedRows = Open("shaded.csv", "route,frame,allocator,cap,policy,spent,threshold_scale,requested_cap,rgb_mean_absolute_error");
            }

            StreamWriter Open(string filename, string header)
            {
                var output = File.CreateText(Path.Combine(Folder, filename));
                output.WriteLine(header);
                return output;
            }

            void SaveRun() => File.WriteAllText(Path.Combine(Folder, "run.json"), JsonUtility.ToJson(run, true) + "\n");

            void Prepare(WorkbenchController source)
            {
                ReleaseGeometry();
                controller = source;
                var parts = source.PrepareEvaluation();
                geometry = new Geometry(parts);
                shaded = new AllocationShadedCapture(run.width, run.height, parts);
                costs = parts.Select(part => Enumerable.Range(0, part.FinestLevel + 1).Select(part.TrianglesAt).ToArray()).ToArray();
                scores = costs.Select(row => new float[row.Length]).ToArray();
                visible = new bool[parts.Count];
                bakeAngles = new float[parts.Count];
                levels = new int[parts.Count];
                coarse = new int[parts.Count];
                fine = new int[parts.Count];
                coarseTransition = new int[parts.Count];
                referenceLevels = parts.Select(part => part.FinestLevel).ToArray();
                weights = parts.Select(part => part.CalibrateNearbyWeights()).ToArray();
                for (int part = 0; part < parts.Count; part++)
                {
                    var asset = (TextAsset)new SerializedObject(parts[part]).FindProperty("silhouetteTable").objectReferenceValue;
                    using var hashAlgorithm = SHA256.Create();
                    var hash = BitConverter.ToString(hashAlgorithm.ComputeHash(asset.bytes)).Replace("-", "").ToLowerInvariant();
                    var family = parts[part].FamilyId;
                    if (!savedCalibrations.Add((family, hash))) continue;
                    for (int level = 0; level < weights[part].Length; level++)
                        calibrations.WriteLine(FormattableString.Invariant($"{family},{level},{weights[part][level]:R},{hash}"));
                }

                if (nativeConfig == null) return;
                native = new NativeLodProbe(run.width, run.height);
                foreach (var part in parts)
                {
                    var placement = part.transform;
                    native.AddPart(Enumerable.Range(0, part.FinestLevel + 1).Select(part.MeshAt).ToArray(),
                        placement.position, placement.rotation, placement.lossyScale);
                }
            }

            internal void Capture(string route, int frame, Camera camera, WorkbenchController source)
            {
                if (controller != source || geometry == null) Prepare(source);
                if (this.route != route)
                {
                    Flush();
                    prior.Clear();
                    priorFrame = -1;
                    this.route = route;
                }

                // All policies share one camera projection, mesh snapshot, visible set and reference.
                camera.aspect = (float)run.width / run.height;
                geometry.Snapshot(camera);
                foreach (var mask in masks.Values) spareMasks.Push(mask);
                masks.Clear();
                metrics.Clear();
                contourMetrics.Clear();
                shadedMetrics.Clear();
                var parts = geometry.Parts;
                var position = camera.transform.position;
                var rotation = camera.transform.rotation;
                var time = run.scope == "flight" ? (frame / 24d).ToString("R", CultureInfo.InvariantCulture) : "";
                bool measureContour = AllocationContourMetrics.IsSentinelFrame(frame, run.scope == "flight" ? 181 : RouteSamples)
                    || (route == "flight-cut" && (frame == 103 || frame == 104));
                poses.WriteLine(FormattableString.Invariant(
                    $"{route},{frame},{position.x:R},{position.y:R},{position.z:R},{rotation.x:R},{rotation.y:R},{rotation.z:R},{rotation.w:R},{camera.fieldOfView:R},{camera.nearClipPlane:R},{camera.farClipPlane:R},{time}"));
                for (int part = 0; part < parts.Count; part++)
                {
                    var partTransform = parts[part].transform;
                    var p = partTransform.position;
                    var q = partTransform.rotation;
                    var s = partTransform.lossyScale;
                    partsByPose.WriteLine(FormattableString.Invariant(
                        $"{route},{frame},{parts[part].Id},{p.x:R},{p.y:R},{p.z:R},{q.x:R},{q.y:R},{q.z:R},{q.w:R},{s.x:R},{s.y:R},{s.z:R}"));
                    bakeAngles[part] = parts[part].NearestBakeAngle(position);
                }

                var reference = Mask(camera, referenceLevels, LevelKey(referenceLevels));
                if (measureContour)
                {
                    shaded.SetReference(camera, referenceLevels);
                    shadedMetrics.Add(LevelKey(referenceLevels), 0d);
                }
                foreach (var baseline in Baselines)
                {
                    source.ScorePose(camera, baseline, scores, visible);
                    if (baseline == Baselines[0])
                    {
                        for (int part = 0; part < parts.Count; part++)
                        {
                            coarse[part] = visible[part] ? 0 : -1;
                            fine[part] = visible[part] ? parts[part].FinestLevel : -1;
                        }
                        Record("anchor", 0, "AllCoarse", coarse, Spend(coarse), true);
                        Record("anchor", 0, "AllFine", fine, Spend(fine), true);
                        if (native != null) PrepareExact();
                    }
                    Compare(baseline.ToString());
                }
                source.ScoreBlendForPose(camera, scores, visible);
                Compare("FixedBlend");
                source.ScoreBlendForPose(camera, scores, visible, weights);
                Compare("LearnedBlend");

                if (native != null)
                {
                    foreach (var multiplier in nativeConfig.multipliers)
                    {
                        native.SetThresholds(nativeConfig.finestToCoarsestThresholds.Select(value => value * multiplier).ToArray());
                        var observed = native.ReadLevels(camera, recoverOccluded: true);
                        Record("native", 0, "NativeLODGroup", observed, Spend(observed), true,
                            multiplier.ToString("R", CultureInfo.InvariantCulture));
                    }
                }

                priorFrame = frame;
                run.poseCount++;
                if (frame % 24 == 0)
                {
                    Flush();
                    Debug.Log($"Frozen quality replay {route}/{frame}");
                }

                void Compare(string policy)
                {
                    foreach (var cap in caps)
                    {
                        var decision = LodSelector.Select(costs, scores, visible, cap, levels);
                        Record("greedy", cap, policy, levels, decision.Spent, decision.Feasible);
                    }
                    if (native == null) return;
                    var selected = new int[exactPartIndices.Length];
                    var exactScores = exactPartIndices.Select(part => scores[part]).ToArray();
                    for (int target = 0; target < targets.Length; target++)
                    {
                        if (!ExactCostLod.TrySelect(exactCosts, exactScores, targets[target], selected))
                            throw new InvalidOperationException($"Exact allocation unavailable at {route}/{frame}/{targets[target]}.");
                        Array.Fill(levels, -1);
                        for (int part = 0; part < selected.Length; part++) levels[exactPartIndices[part]] = selected[part];
                        var spent = Spend(levels);
                        if (spent != targets[target])
                            throw new InvalidOperationException($"Incorrect exact triangle count at {route}/{frame}.");
                        Record("exact", targets[target], policy, levels, spent, true,
                            requestedCap: caps[target].ToString(CultureInfo.InvariantCulture));
                    }
                }

                void Record(string allocator, int cap, string policy, int[] selection, int spent, bool feasible,
                    string threshold = "", string requestedCap = "")
                {
                    var key = LevelKey(selection);
                    var candidate = Mask(camera, selection, key);
                    if (!metrics.TryGetValue(key, out var counts))
                    {
                        counts = PartMaskMetrics.Measure(reference, candidate, parts.Count);
                        metrics.Add(key, counts);
                    }
                    float[] contours = null;
                    if (measureContour && !contourMetrics.TryGetValue(key, out contours))
                    {
                        contours = AllocationContourMetrics.Measure(reference, candidate, run.width, run.height, counts);
                        contourMetrics.Add(key, contours);
                    }
                    if (measureContour)
                    {
                        var shadedKey = string.Join(",", selection.Select((level, index) => level < 0 ? referenceLevels[index] : level));
                        if (!shadedMetrics.TryGetValue(shadedKey, out var shadedError))
                        {
                            shadedError = shaded.Measure(camera, selection);
                            shadedMetrics.Add(shadedKey, shadedError);
                        }
                        shadedRows.WriteLine(FormattableString.Invariant(
                            $"{route},{frame},{allocator},{cap},{policy},{spent},{threshold},{requestedCap},{shadedError:R}"));
                    }
                    for (int part = 0; part < parts.Count; part++)
                    {
                        var m = counts[part];
                        var level = selection[part];
                        var triangles = level < 0 ? 0 : costs[part][level];
                        var contour = contours == null || float.IsNaN(contours[part]) ? ""
                            : contours[part].ToString("R", CultureInfo.InvariantCulture);
                        observations.WriteLine(FormattableString.Invariant(
                            $"{route},{frame},{allocator},{cap},{policy},{spent},{(feasible ? "true" : "false")},{parts[part].Id},{level},{triangles},{m.Reference},{m.Candidate},{m.Intersection},{m.Union},{bakeAngles[part]:R},{threshold},{requestedCap},{parts[part].FamilyId},{contour}"));
                    }
                    if (allocator != "greedy") return;
                    var priorKey = (policy, cap);
                    int switched = 0, active = 0;
                    var transition = default(SwitchMeasurement.Result);
                    if (priorFrame == frame - 1 && prior.TryGetValue(priorKey, out var previous))
                    {
                        for (int part = 0; part < parts.Count; part++)
                        {
                            if (previous[part] < 0 || selection[part] < 0) continue;
                            active++;
                            if (previous[part] != selection[part]) switched++;
                        }
                        if (switched > 0)
                        {
                            // Newly visible or hidden parts use the new assignment in both images.
                            Array.Copy(selection, coarseTransition, parts.Count);
                            for (int part = 0; part < parts.Count; part++)
                                if (previous[part] >= 0 && selection[part] >= 0)
                                    coarseTransition[part] = previous[part];
                            var before = Mask(camera, coarseTransition, LevelKey(coarseTransition));
                            transition = SwitchMeasurement.Measure(before, candidate, parts.Count);
                        }
                    }
                    prior[priorKey] = (int[])selection.Clone();
                    transitions.WriteLine(FormattableString.Invariant(
                        $"{route},{frame},{cap},{policy},{switched},{active},{transition.ChangedIdPixels},{transition.WeightedError:R}"));
                }
            }

            void PrepareExact()
            {
                var indices = Enumerable.Range(0, visible.Length).Where(index => visible[index]).ToArray();
                if (exactPartIndices != null && exactPartIndices.SequenceEqual(indices)) return;
                exactPartIndices = indices;
                exactCosts = indices.Select(part => costs[part]).ToArray();
                targets = ExactCostLod.MatchTargets(exactCosts, caps);
            }

            static string LevelKey(int[] selection) => string.Join(",", selection);

            byte[] Mask(Camera camera, int[] selection, string key)
            {
                if (masks.TryGetValue(key, out var existing)) return existing;
                geometry.SetLevels(selection);
                var pixels = spareMasks.Count == 0 ? new byte[run.width * run.height] : spareMasks.Pop();
                capture.Capture(camera, geometry.Meshes, geometry.Transforms, geometry.Ids, pixels);
                masks.Add(key, pixels);
                return pixels;
            }

            int Spend(int[] selection)
            {
                int spent = 0;
                for (int part = 0; part < selection.Length; part++)
                    if (selection[part] >= 0) spent += costs[part][selection[part]];
                return spent;
            }

            internal void ReleaseGeometry()
            {
                native?.Dispose();
                native = null;
                geometry?.Dispose();
                geometry = null;
                shaded?.Dispose();
                shaded = null;
                exactPartIndices = null;
            }

            void Flush()
            {
                observations.Flush();
                poses.Flush();
                calibrations.Flush();
                transitions.Flush();
                partsByPose.Flush();
                shadedRows.Flush();
                SaveRun();
            }

            internal void Complete()
            {
                int expectedPoses = run.scope switch
                {
                    "workbench" => 6 * (run.smoke ? 2 : RouteSamples),
                    "dock" => 3 * (run.smoke ? 2 : RouteSamples),
                    "flight" => run.smoke ? 8 : 3 * 181,
                    _ => throw new InvalidOperationException($"Unexpected replay scope {run.scope}.")
                };
                if (run.poseCount != expectedPoses)
                    throw new InvalidOperationException($"Captured {run.poseCount} of {expectedPoses} expected {run.scope} poses.");
                run.complete = true;
                Flush();
                Debug.Log($"Frozen quality replay wrote {run.poseCount} poses to {Folder}");
            }

            public void Dispose()
            {
                ReleaseGeometry();
                capture.Dispose();
                observations.Dispose();
                poses.Dispose();
                calibrations.Dispose();
                transitions.Dispose();
                partsByPose.Dispose();
                shadedRows.Dispose();
            }
        }

        internal sealed class Geometry : IDisposable
        {
            readonly MeshFilter[] statics;
            readonly MeshRenderer[] renderers;
            readonly SkinnedMeshRenderer[] skinned;
            readonly Mesh[] baked;
            readonly MeshRenderer[] partRenderers;
            readonly bool[] partRendered;
            readonly Plane[] planes = new Plane[6];

            public IReadOnlyList<PartLods> Parts { get; }
            public Mesh[] Meshes { get; }
            public Matrix4x4[] Transforms { get; }
            public byte[] Ids { get; }

            internal Geometry(IReadOnlyList<PartLods> parts)
            {
                Parts = parts;
                var scene = SceneManager.GetActiveScene();
                var tracked = new HashSet<MeshFilter>(parts.Select(part => part.GetComponent<MeshFilter>()));
                statics = UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include)
                    .Where(filter => filter.gameObject.scene == scene && !tracked.Contains(filter) &&
                        filter.TryGetComponent<MeshRenderer>(out var renderer) && WritesOpaqueDepth(renderer)).ToArray();
                renderers = statics.Select(filter => filter.GetComponent<MeshRenderer>()).ToArray();
                skinned = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include)
                    .Where(renderer => renderer.gameObject.scene == scene && WritesOpaqueDepth(renderer)).ToArray();
                baked = skinned.Select(_ => new Mesh { hideFlags = HideFlags.HideAndDontSave }).ToArray();
                partRenderers = parts.Select(part => part.GetComponent<MeshRenderer>()).ToArray();
                partRendered = new bool[parts.Count];
                Meshes = new Mesh[parts.Count + statics.Length + skinned.Length];
                Transforms = new Matrix4x4[Meshes.Length];
                Ids = new byte[Meshes.Length];
                for (int part = 0; part < parts.Count; part++) Ids[part] = checked((byte)(part + 1));
            }

            static bool WritesOpaqueDepth(Renderer renderer)
                => renderer.shadowCastingMode != ShadowCastingMode.ShadowsOnly
                    && renderer.sharedMaterials.Any(material => material && material.renderQueue <= (int)RenderQueue.GeometryLast);

            static bool IsRendered(Renderer renderer, Camera camera)
                => renderer && renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy
                    && (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0;

            internal void Snapshot(Camera camera)
            {
                GeometryUtility.CalculateFrustumPlanes(camera, planes);
                for (int part = 0; part < Parts.Count; part++)
                {
                    Transforms[part] = Parts[part].transform.localToWorldMatrix;
                    partRendered[part] = IsRendered(partRenderers[part], camera);
                }
                for (int i = 0; i < statics.Length; i++)
                {
                    var index = Parts.Count + i;
                    var renderer = renderers[i];
                    bool draw = IsRendered(renderer, camera) && GeometryUtility.TestPlanesAABB(planes, renderer.bounds);
                    Meshes[index] = draw ? statics[i].sharedMesh : null;
                    if (draw) Transforms[index] = statics[i].transform.localToWorldMatrix;
                }
                for (int i = 0; i < skinned.Length; i++)
                {
                    var index = Parts.Count + statics.Length + i;
                    var renderer = skinned[i];
                    bool draw = IsRendered(renderer, camera) && renderer.sharedMesh &&
                        GeometryUtility.TestPlanesAABB(planes, renderer.bounds);
                    Meshes[index] = draw ? baked[i] : null;
                    if (!draw) continue;
                    renderer.BakeMesh(baked[i]);
                    Transforms[index] = renderer.transform.localToWorldMatrix;
                }
            }

            internal void SetLevels(int[] selection)
            {
                for (int part = 0; part < Parts.Count; part++)
                    Meshes[part] = partRendered[part] && selection[part] >= 0 ? Parts[part].MeshAt(selection[part]) : null;
            }

            public void Dispose()
            {
                foreach (var mesh in baked)
                    if (mesh) UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
