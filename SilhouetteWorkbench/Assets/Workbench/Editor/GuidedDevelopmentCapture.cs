using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Workbench.Demo;
using Object = UnityEngine.Object;

namespace Workbench
{
    // Replays the unmodified Stage D development camera, including its exact 2.45 s bank landmark.
    // Run in a graphics-enabled Unity batch session, omitting -quit so Play Mode can initialize the rig.
    public static class GuidedDevelopmentCapture
    {
        const int Width = 1600;
        const int Height = 900;
        static readonly LodPolicy[] Policies = { LodPolicy.ScreenSize, LodPolicy.ViewAverage, LodPolicy.ThreeNearest };
        static SceneAsset previousScene;
        static bool previousOptionsEnabled;
        static EnterPlayModeOptions previousOptions;
        static Exception failure;
        static double readyDeadline;
        static bool learnedBlendCheck;

        [MenuItem("Workbench/Orbital Salvage/Capture Guided Development Poses")]
        public static void Run() => StartCapture(false);

        public static void VerifyLearnedBlend() => StartCapture(true);

        static void StartCapture(bool verifyBlend)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Start the capture from Edit Mode.");
            var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(FlightScene.Path);
            if (scene == null) throw new InvalidOperationException($"Missing capture scene {FlightScene.Path}.");
            failure = null;
            learnedBlendCheck = verifyBlend;
            previousScene = EditorSceneManager.playModeStartScene;
            previousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            previousOptions = EditorSettings.enterPlayModeOptions;
            EditorSceneManager.playModeStartScene = scene;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                readyDeadline = EditorApplication.timeSinceStartup + 60;
                EditorApplication.update += WaitForFlight;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.update -= WaitForFlight;
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorSceneManager.playModeStartScene = previousScene;
                EditorSettings.enterPlayModeOptionsEnabled = previousOptionsEnabled;
                EditorSettings.enterPlayModeOptions = previousOptions;
                if (Application.isBatchMode) EditorApplication.Exit(failure == null ? 0 : 1);
            }
        }

        static void WaitForFlight()
        {
            var flight = Object.FindAnyObjectByType<SalvageFlight>();
            if (flight == null || flight.FlightLods == null)
            {
                if (EditorApplication.timeSinceStartup <= readyDeadline)
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }
                failure = new TimeoutException("The Stage D flight rig did not initialize.");
                Debug.LogException(failure);
                EditorApplication.ExitPlaymode();
            }
            else
            {
                Capture(flight);
            }
            EditorApplication.update -= WaitForFlight;
        }

        static void Capture(SalvageFlight flight)
        {
            try
            {
                flight.SetPlaying(false);
                flight.enabled = false;
                flight.FlightLods.enabled = false;
                var folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Results/guided-development"));
                var parts = flight.FlightLods.PrepareEvaluation();
                using var geometry = new AllocationQualityReplay.Geometry(parts);
                using var ids = new PerspectiveIdCapture(Width, Height);
                if (learnedBlendCheck)
                {
                    flight.SetView(1);
                    flight.SetClock(2.45f);
                    var camera = flight.ChaseCamera;
                    camera.aspect = Width / (float)Height;
                    var verification = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Results/learned-blend-guide"));
                    CapturePose(verification, 2.45f, 32000, camera, flight.FlightLods, geometry, ids, true);
                    Debug.Log($"Learned Blend opening capture written to {verification}");
                    return;
                }
                foreach (var (name, view, time, cap) in new[]
                {
                    ("bank-chase-32000", 1, 2.45f, 32000),
                    ("bank-cockpit-32000", 0, 2.45f, 32000),
                    ("frame-48-chase-32000", 1, 48 / 24f, 32000),
                    ("frame-54-chase-32000", 1, 54 / 24f, 32000),
                    ("frame-60-chase-32000", 1, 60 / 24f, 32000),
                    ("frame-66-chase-32000", 1, 66 / 24f, 32000),
                    ("bank-cockpit-112000", 0, 2.45f, 112000),
                    ("bank-chase-112000", 1, 2.45f, 112000)
                })
                {
                    flight.SetView(view);
                    flight.SetClock(time);
                    var camera = view == 0 ? flight.CockpitCamera : flight.ChaseCamera;
                    camera.aspect = Width / (float)Height;
                    CapturePose(Path.Combine(folder, name), time, cap, camera, flight.FlightLods, geometry, ids);
                }
                Debug.Log($"Guided development captures written to {folder}");
            }
            catch (Exception error)
            {
                failure = error;
                Debug.LogException(error);
            }
            finally
            {
                EditorApplication.ExitPlaymode();
            }
        }

        static void CapturePose(string folder, float time, int cap, Camera camera, WorkbenchController controller,
            AllocationQualityReplay.Geometry geometry, PerspectiveIdCapture ids, bool includeLearnedBlend = false)
        {
            Directory.CreateDirectory(folder);
            var cameraPosition = camera.transform.position;
            var cameraRotation = camera.transform.rotation;
            File.WriteAllText(Path.Combine(folder, "pose.csv"),
                "time_s,cap,x,y,z,qx,qy,qz,qw,fov,near,far,width,height\n" + FormattableString.Invariant(
                    $"{time:R},{cap},{cameraPosition.x:R},{cameraPosition.y:R},{cameraPosition.z:R},{cameraRotation.x:R},{cameraRotation.y:R},{cameraRotation.z:R},{cameraRotation.w:R},{camera.fieldOfView:R},{camera.nearClipPlane:R},{camera.farClipPlane:R},{Width},{Height}\n"));
            var parts = geometry.Parts;
            var finest = parts.Select(part => part.FinestLevel).ToArray();
            var levels = new int[parts.Count];
            using var output = File.CreateText(Path.Combine(folder, "selection.csv"));
            output.WriteLine("policy,cap,spent,feasible,part,level,triangles,reference_pixels,candidate_pixels,intersection,union");

            var target = RenderTexture.GetTemporary(Width, Height, 24);
            var pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            var mask = new Texture2D(Width, Height, TextureFormat.RGB24, false, true);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                geometry.Snapshot(camera);
                camera.targetTexture = target;
                var reference = Save("FullDetail", finest);
                foreach (var policy in Policies)
                    WritePolicy(policy.ToString(), controller.SelectForPose(camera, policy, cap, levels));
                if (includeLearnedBlend)
                {
                    var weights = parts.Select(part => part.CalibrateNearbyWeights()).ToArray();
                    var costs = parts.Select(part =>
                        Enumerable.Range(0, part.FinestLevel + 1).Select(part.TrianglesAt).ToArray()).ToArray();
                    var scores = costs.Select(row => new float[row.Length]).ToArray();
                    var visible = new bool[parts.Count];
                    controller.ScoreBlendForPose(camera, scores, visible, weights);
                    WritePolicy("LearnedBlend", LodSelector.Select(costs, scores, visible, cap, levels));
                }

                void WritePolicy(string policy, LodSelector.Decision decision)
                {
                    var candidate = Save(policy, levels);
                    var counts = PartMaskMetrics.Measure(reference, candidate, parts.Count);
                    for (int part = 0; part < parts.Count; part++)
                    {
                        var m = counts[part];
                        var level = levels[part];
                        var triangles = level < 0 ? 0 : parts[part].TrianglesAt(level);
                        output.WriteLine($"{policy},{cap},{decision.Spent},{decision.Feasible},{parts[part].Id},{level},{triangles},{m.Reference},{m.Candidate},{m.Intersection},{m.Union}");
                    }
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(mask);
            }

            byte[] Save(string label, int[] selection)
            {
                // Keep off-frustum shadow casters at the reference level, as in the Stage D stills.
                controller.ApplySelection(finest);
                controller.ApplySelection(selection);
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                File.WriteAllBytes(Path.Combine(folder, label + ".png"), pixels.EncodeToPNG());
                var drawnLevels = selection.Select((level, part) => level < 0 ? finest[part] : level).ToArray();
                geometry.SetLevels(drawnLevels);
                var idPixels = ids.Capture(camera, geometry.Meshes, geometry.Transforms, geometry.Ids);
                var maskPixels = mask.GetRawTextureData<byte>();
                for (int index = 0; index < idPixels.Length; index++)
                {
                    var id = idPixels[index];
                    maskPixels[index * 3] = id;
                    maskPixels[index * 3 + 1] = 0;
                    maskPixels[index * 3 + 2] = 0;
                }
                File.WriteAllBytes(Path.Combine(folder, label + "-mask.png"), mask.EncodeToPNG());
                return idPixels;
            }
        }
    }
}
