using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Workbench.Demo;

namespace Workbench
{
    /// <summary>
    /// Stage D evidence: LOD inventory/provenance, a fixed-pose policy comparison with actual
    /// triangle spend, and the Play Mode driver for the flight still and clip capture.
    /// </summary>
    [InitializeOnLoad]
    public static class StageD
    {
        const string ComparisonKey = "Workbench.StageD.Comparison";
        const string FlightKey = "Workbench.StageD.Flight";
        const string SalvageScene = "Assets/Workbench/Scenes/OrbitalSalvage.unity";
        const int ComparisonWidth = 1600;
        const int ComparisonHeight = 900;
        const int ComparisonBudget = 24000;

        static double deferredAt;
        static bool deferredQueued;

        static StageD()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static string ResultsRoot()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Results/orbital-study"));
            Directory.CreateDirectory(path);
            return path;
        }

        // ---- LOD inventory -------------------------------------------------

        [MenuItem("Workbench/Orbital Salvage/Stage D/Write LOD Inventory")]
        public static void WriteInventory()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != SalvageScene)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(SalvageScene);
            }

            var parts = UnityEngine.Object.FindObjectsByType<PartLods>(FindObjectsSortMode.None)
                .Where(part => part.gameObject.scene == scene)
                .OrderBy(part => SerializedId(part), StringComparer.Ordinal)
                .ToArray();
            if (parts.Length == 0) throw new InvalidOperationException("No PartLods found in OrbitalSalvage.");

            var directory = Path.Combine(ResultsRoot(), "flight-stage-d", "lod");
            Directory.CreateDirectory(directory);
            var csv = new StringBuilder(
                "instance_id,asset_family,level,triangles,mesh_asset,mesh_sha256,table_asset,table_sha256\n");
            var families = new SortedDictionary<string, (int[] costs, int instances)>(StringComparer.Ordinal);
            var mismatches = new List<string>();
            var manifest = ReadManifest();

            foreach (var part in parts)
            {
                var serialized = new SerializedObject(part);
                var id = SerializedId(part);
                var table = serialized.FindProperty("silhouetteTable").objectReferenceValue as TextAsset;
                if (table == null) throw new InvalidOperationException($"{id}: missing silhouette table.");
                var tablePath = AssetDatabase.GetAssetPath(table);
                var tableHash = Hash(tablePath);
                var family = Family(table.text, tablePath);
                var meshes = SerializedMeshes(serialized);
                var costs = meshes.Select(Triangles).ToArray();
                if (!families.ContainsKey(family))
                    families[family] = (costs, 0);
                families[family] = (families[family].costs, families[family].instances + 1);

                for (var level = 0; level < meshes.Length; level++)
                {
                    var meshPath = AssetDatabase.GetAssetPath(meshes[level]);
                    csv.AppendLine(string.Join(",", id, family, level, costs[level],
                        meshPath, Hash(meshPath), tablePath, tableHash));
                }

                if (manifest.TryGetValue(id, out var expected))
                {
                    for (var level = 0; level < meshes.Length; level++)
                        if (level < expected.Length && expected[level] != costs[level])
                            mismatches.Add($"{id} L{level}: scene {costs[level]} vs manifest {expected[level]}");
                }
                else
                {
                    mismatches.Add($"{id}: not present in Experiments/salvage-lod-assets.csv");
                }
            }

            File.WriteAllText(Path.Combine(directory, "lod-inventory.csv"), csv.ToString());
            var totalCoarse = 0;
            var totalFine = 0;
            var summary = new StringBuilder();
            summary.AppendLine("# Stage D LOD inventory");
            summary.AppendLine();
            summary.AppendLine($"Scene: `{SalvageScene}`  ");
            summary.AppendLine($"Instances: **{parts.Length}**  ");
            summary.AppendLine($"Generator: `Tools/generate_salvage_meshes.py` (sha256 `{Hash("../../Tools/generate_salvage_meshes.py")}`)  ");
            summary.AppendLine($"Manifest: `Experiments/salvage-lod-assets.csv` (sha256 `{Hash("../../Experiments/salvage-lod-assets.csv")}`)");
            summary.AppendLine();
            summary.AppendLine("| Asset family | Instances | L0 | L1 | L2 | L3 |");
            summary.AppendLine("|---|---:|---:|---:|---:|---:|");
            foreach (var pair in families)
            {
                var costs = pair.Value.costs;
                totalCoarse += costs[0] * pair.Value.instances;
                totalFine += costs[costs.Length - 1] * pair.Value.instances;
                summary.AppendLine($"| {pair.Key} | {pair.Value.instances} | " +
                    string.Join(" | ", costs.Select(cost => cost.ToString())) + " |");
            }
            summary.AppendLine();
            summary.AppendLine($"Totals: **{totalCoarse:N0}** triangles at L0, **{totalFine:N0}** at L3, " +
                $"ratio **{(float)totalFine / totalCoarse:0.0}×**.");
            summary.AppendLine();
            summary.AppendLine(mismatches.Count == 0
                ? "Verification: every scene instance matches the recorded manifest counts."
                : "Verification failures:\n\n" + string.Join("\n", mismatches.Select(line => "- " + line)));
            File.WriteAllText(Path.Combine(directory, "lod-inventory.md"), summary.ToString());

            AssetDatabase.Refresh();
            Debug.Log($"Stage D LOD inventory written to {directory} ({parts.Length} instances, " +
                $"{mismatches.Count} mismatches).");
        }

        static string SerializedId(PartLods part)
        {
            var id = new SerializedObject(part).FindProperty("instanceId").stringValue;
            return string.IsNullOrEmpty(id) ? part.name : id;
        }

        static Mesh[] SerializedMeshes(SerializedObject serialized)
        {
            var property = serialized.FindProperty("meshes");
            var meshes = new Mesh[property.arraySize];
            for (var i = 0; i < meshes.Length; i++)
                meshes[i] = property.GetArrayElementAtIndex(i).objectReferenceValue as Mesh;
            return meshes;
        }

        static int Triangles(Mesh mesh)
        {
            var sum = 0;
            for (var sub = 0; sub < mesh.subMeshCount; sub++) sum += (int)mesh.GetIndexCount(sub) / 3;
            return sum;
        }

        static Dictionary<string, int[]> ReadManifest()
        {
            var result = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Experiments/salvage-lod-assets.csv"));
            if (!File.Exists(path)) return result;
            var lines = File.ReadAllLines(path);
            for (var i = 1; i < lines.Length; i++)
            {
                var cells = lines[i].Split(',');
                if (cells.Length < 6) continue;
                result[cells[0]] = new[]
                {
                    int.Parse(cells[2], CultureInfo.InvariantCulture),
                    int.Parse(cells[3], CultureInfo.InvariantCulture),
                    int.Parse(cells[4], CultureInfo.InvariantCulture),
                    int.Parse(cells[5], CultureInfo.InvariantCulture)
                };
            }
            return result;
        }

        static string Family(string json, string fallback)
        {
            var match = Regex.Match(json, "\"partId\"\\s*:\\s*\"([^\"]+)\"");
            return match.Success ? match.Groups[1].Value : Path.GetFileNameWithoutExtension(fallback);
        }

        static string Hash(string relative)
        {
            var path = Path.IsPathRooted(relative)
                ? relative
                : relative.StartsWith("Assets/", StringComparison.Ordinal) ||
                  relative.StartsWith("Packages/", StringComparison.Ordinal)
                    ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative))
                    : Path.GetFullPath(Path.Combine(Application.dataPath, relative));
            if (!File.Exists(path)) return "missing";
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        // ---- fixed-pose policy comparison ----------------------------------

        [MenuItem("Workbench/Orbital Salvage/Stage D/Capture Policy Comparison")]
        public static void CaptureComparison()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Enter Play Mode in OrbitalSalvage first.");
                return;
            }
            CaptureComparisonNow();
        }

        [MenuItem("Workbench/Orbital Salvage/Stage D/Run Policy Comparison In Play Mode")]
        public static void RunComparisonInPlayMode()
        {
            if (EditorApplication.isPlaying) { CaptureComparisonNow(); return; }
            var scene = SceneManager.GetActiveScene();
            if (scene.path != SalvageScene)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(SalvageScene);
            }
            EditorPrefs.SetBool(ComparisonKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            if (EditorPrefs.GetBool(ComparisonKey, false))
            {
                EditorPrefs.DeleteKey(ComparisonKey);
                deferredAt = EditorApplication.timeSinceStartup + 1.2;
                if (!deferredQueued)
                {
                    deferredQueued = true;
                    EditorApplication.update += DeferredComparison;
                }
            }
            else if (EditorPrefs.GetBool(FlightKey, false))
            {
                EditorPrefs.DeleteKey(FlightKey);
                var flight = UnityEngine.Object.FindAnyObjectByType<SalvageFlight>();
                if (flight == null)
                {
                    Debug.LogError("No SalvageFlight in the active scene.");
                    return;
                }
                var capture = flight.gameObject.AddComponent<StageDFlightCapture>();
                capture.ExitEditorWhenDone = Array.IndexOf(Environment.GetCommandLineArgs(), "-stageD-exit") >= 0;
                capture.Begin(flight);
            }
        }

        static void DeferredComparison()
        {
            if (EditorApplication.timeSinceStartup < deferredAt) return;
            EditorApplication.update -= DeferredComparison;
            deferredQueued = false;
            try
            {
                CaptureComparisonNow();
            }
            finally
            {
                EditorApplication.ExitPlaymode();
            }
        }

        static void CaptureComparisonNow()
        {
            var camera = Camera.main;
            var controller = UnityEngine.Object.FindAnyObjectByType<WorkbenchController>();
            if (camera == null || controller == null)
                throw new InvalidOperationException("OrbitalSalvage needs a main camera and a WorkbenchController.");

            // Fixed dock pose used by the earlier dock-update study, so the comparison is repeatable.
            camera.transform.position = new Vector3(-4, 4, -10);
            camera.transform.rotation = Quaternion.LookRotation(
                new Vector3(1, 4, 10) - camera.transform.position, Vector3.up);
            controller.TriangleBudget = ComparisonBudget;

            var parts = controller.PrepareEvaluation();
            var filters = parts.Select(part => part.GetComponent<MeshFilter>()).ToArray();
            var original = filters.Select(filter => filter.sharedMesh).ToArray();
            var levels = new int[parts.Count];
            var directory = Path.Combine(ResultsRoot(), "flight-stage-d", "policy-comparison");
            Directory.CreateDirectory(directory);

            var target = RenderTexture.GetTemporary(ComparisonWidth, ComparisonHeight, 24);
            var pixels = new Texture2D(ComparisonWidth, ComparisonHeight, TextureFormat.RGB24, false);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                using (var output = new StreamWriter(Path.Combine(directory, "selection.csv")))
                using (var bounds = new StreamWriter(Path.Combine(directory, "part-bounds.csv")))
                {
                    output.WriteLine("policy,cap,spent,feasible,part,level,triangles");
                    bounds.WriteLine("part,min_x,max_x,min_y,max_y");
                    foreach (LodPolicy policy in Enum.GetValues(typeof(LodPolicy)))
                    {
                        var decision = controller.SelectForPose(camera, policy, ComparisonBudget, levels);
                        for (var i = 0; i < parts.Count; i++)
                        {
                            filters[i].sharedMesh = levels[i] < 0 ? original[i] : parts[i].MeshAt(levels[i]);
                            output.WriteLine(string.Join(",", policy, ComparisonBudget, decision.Spent,
                                decision.Feasible, parts[i].Id, levels[i],
                                levels[i] < 0 ? 0 : parts[i].TrianglesAt(levels[i])));
                        }
                        Save(policy.ToString());
                    }

                    for (var i = 0; i < parts.Count; i++)
                    {
                        filters[i].sharedMesh = parts[i].MeshAt(parts[i].FinestLevel);
                        var screen = ScreenBounds(camera, parts[i]);
                        bounds.WriteLine(string.Join(",", parts[i].Id,
                            screen.xMin.ToString("R", CultureInfo.InvariantCulture),
                            screen.xMax.ToString("R", CultureInfo.InvariantCulture),
                            screen.yMin.ToString("R", CultureInfo.InvariantCulture),
                            screen.yMax.ToString("R", CultureInfo.InvariantCulture)));
                    }
                    Save("FullDetail");
                }
                File.WriteAllText(Path.Combine(directory, "pose.txt"),
                    "position=-4,4,-10\nrotation=look-at 1,4,10\nfieldOfView=" +
                    camera.fieldOfView.ToString("R", CultureInfo.InvariantCulture) + "\ncap=" + ComparisonBudget + "\n");
            }
            finally
            {
                for (var i = 0; i < filters.Length; i++) filters[i].sharedMesh = original[i];
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(pixels);
            }
            Debug.Log($"Stage D policy comparison written to {directory}");

            void Save(string title)
            {
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                File.WriteAllBytes(Path.Combine(directory, title + ".png"), pixels.EncodeToPNG());
            }
        }

        static Rect ScreenBounds(Camera camera, PartLods part)
        {
            var bounds = part.GetComponent<Renderer>().bounds;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                var point = camera.WorldToScreenPoint(corner);
                if (point.z <= camera.nearClipPlane) continue;
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // ---- flight capture driver -----------------------------------------

        [MenuItem("Workbench/Flight/Stage D Capture")]
        public static void CaptureFlight()
        {
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(FlightScene.Path);
            EditorPrefs.SetBool(FlightKey, true);
            EditorApplication.EnterPlaymode();
        }
    }
}
