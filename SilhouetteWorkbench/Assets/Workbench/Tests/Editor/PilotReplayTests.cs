using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Workbench.Tests
{
    public class PilotReplayTests
    {
        [Test]
        public void ThreeNearestUsesTheStoredLossAtAnExactBakeDirection()
        {
            var scores = ScoreThreeNearest(Vector3.right);
            Assert.That(scores, Is.EqualTo(new[] { .3f, .2f, 0f }));
        }

        [Test]
        public void ThreeNearestWeightsByInverseAngleAndUsesBakeOrderOnTies()
        {
            var scores = ScoreThreeNearest(Vector3.forward);
            var closeWeight = 1f / 36.8698976f;
            var middleWeight = 1f / 53.1301024f;
            var tieWeight = 1f / 90f;
            var totalWeight = closeWeight + middleWeight + tieWeight;
            Assert.That(scores[0], Is.EqualTo((.7f * closeWeight + .5f * middleWeight + .3f * tieWeight)
                / totalWeight).Within(1e-6f));
            Assert.That(scores[1], Is.EqualTo((.1f * closeWeight + .4f * middleWeight + .2f * tieWeight)
                / totalWeight).Within(1e-6f));
            Assert.That(scores[2], Is.Zero);
        }

        static float[] ScoreThreeNearest(Vector3 direction)
        {
            var partObject = new GameObject("Three Nearest test part");
            var cameraObject = new GameObject("Three Nearest test camera");
            var meshes = new Mesh[3];
            var table = new TextAsset(@"{
                ""schemaVersion"": 1, ""partId"": ""test_part"", ""referenceLevel"": 2,
                ""referenceCenter"": {""x"": 0, ""y"": 0, ""z"": 0}, ""referenceRadius"": 1,
                ""triangles"": [1, 2, 3],
                ""views"": [
                    {""direction"": {""x"": 1, ""y"": 0, ""z"": 0}, ""errorByLevel"": [0.3, 0.2, 0]},
                    {""direction"": {""x"": 0.8, ""y"": 0, ""z"": 0.6}, ""errorByLevel"": [0.5, 0.4, 0]},
                    {""direction"": {""x"": -1, ""y"": 0, ""z"": 0}, ""errorByLevel"": [0.9, 0.8, 0]},
                    {""direction"": {""x"": 0, ""y"": 0.6, ""z"": 0.8}, ""errorByLevel"": [0.7, 0.1, 0]}
                ]
            }");
            try
            {
                for (var level = 0; level < meshes.Length; level++)
                {
                    meshes[level] = new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right } };
                    meshes[level].triangles = Enumerable.Range(0, (level + 1) * 3).Select(i => i % 3).ToArray();
                }

                var part = partObject.AddComponent<PartLods>();
                part.Configure("test_part", meshes, table);
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.transform.SetPositionAndRotation(direction * 5f, Quaternion.LookRotation(-direction));
                var controller = partObject.AddComponent<WorkbenchController>();
                controller.Configure(camera, new[] { part }, 3);
                var scores = new[] { new float[3] };
                var visible = new bool[1];
                controller.ScorePose(camera, LodPolicy.ThreeNearest, scores, visible);
                Assert.That(visible[0], Is.True);
                return scores[0];
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(partObject);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(table);
                foreach (var mesh in meshes) UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void ThreeNearestReproducesTheOfflineClutterDollyDecision()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Workbench/Scenes/InspectionClutter.unity");
            try
            {
                var roots = scene.GetRootGameObjects();
                var controller = roots.Single(root => root.name == "Inspection Parts").GetComponent<WorkbenchController>();
                var parts = controller.PrepareEvaluation();
                var camera = roots.Single(root => root.CompareTag("MainCamera")).GetComponent<Camera>();
                camera.fieldOfView = 50f;
                camera.aspect = 16f / 9f;
                camera.nearClipPlane = .05f;
                camera.farClipPlane = 50f;
                // Frame zero of the development dolly trace and its offline selection in ordinal part ID order.
                camera.transform.SetPositionAndRotation(new Vector3(1.22667909f, 3.1f, -5.771071f),
                    new Quaternion(.157305092f, -.103212632f, .0165334325f, .9820025f));
                Assert.That(parts.Select(part => part.Id), Is.EqualTo(new[]
                {
                    "embossed_plate", "gear", "handwheel", "hex_nut", "pulley", "slotted_bracket", "toolbox", "washer"
                }));
                const int cap = 4064;
                var levels = new int[parts.Count];
                var decision = controller.SelectForPose(camera, LodPolicy.ThreeNearest, cap, levels);
                Assert.That(decision.Feasible, Is.True);
                Assert.That(decision.Spent, Is.LessThanOrEqualTo(cap));
                Assert.That(decision.Spent, Is.EqualTo(3904));
                Assert.That(levels, Is.EqualTo(new[] { 1, 1, 0, 2, 1, 0, 0, 1 }));
                var replayed = new int[parts.Count];
                var replay = controller.SelectForPose(camera, LodPolicy.ThreeNearest, cap, replayed);
                Assert.That(replay.Feasible, Is.True);
                Assert.That(replay.Spent, Is.EqualTo(decision.Spent));
                Assert.That(replayed, Is.EqualTo(levels));
                controller.ApplySelection(replayed);
                for (var i = 0; i < parts.Count; i++)
                    Assert.That(parts[i].GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(parts[i].MeshAt(replayed[i])));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void AChangeOfObjectIdCountsAgainstBothObjects()
        {
            var reference = new byte[] { 0, 1, 1, 2, 0 };
            var candidate = new byte[] { 0, 2, 1, 0, 2 };
            var result = PartMaskMetrics.Measure(reference, candidate, 2);
            Assert.That(result[0].Error, Is.EqualTo(.5f));
            Assert.That(result[1].Error, Is.EqualTo(1f));
        }

        [Test]
        public void PerspectiveCaptureUsesDepthForIdsAndBlackOccluders()
        {
            var cameraObject = new GameObject("Replay test camera");
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.aspect = 1;
                var mesh = box.GetComponent<MeshFilter>().sharedMesh;
                var matrices = new[]
                {
                    Matrix4x4.Translate(new Vector3(0, 0, 2)),
                    Matrix4x4.Translate(new Vector3(0, 0, 4))
                };
                using var capture = new PerspectiveIdCapture(48, 48);
                byte[] Render(Matrix4x4[] transforms, byte[] ids) =>
                    capture.Capture(camera, new[] { mesh, mesh }, transforms, ids);
                const int center = 24 * 48 + 24;
                Assert.That(Render(matrices, new byte[] { 1, 2 })[center], Is.EqualTo(1));
                Assert.That(Render(new[] { matrices[1], matrices[0] }, new byte[] { 2, 1 })[center], Is.EqualTo(1));
                Assert.That(Render(matrices, new byte[] { 0, 2 })[center], Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(box);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
