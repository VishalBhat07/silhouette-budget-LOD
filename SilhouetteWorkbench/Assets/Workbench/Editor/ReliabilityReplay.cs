using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Workbench
{
    // Development experiment. The shipped policy enum and score path are independent of this replay.
    sealed class ReliabilityReplay
    {
        internal static readonly string[] Methods = { "ThreeNearest", "FixedBlend", "LearnedBlend" };
        internal readonly float[][][] Scores;

        [Serializable]
        sealed class Sample
        {
            public Vector3 direction;
            public float[] errorByLevel;
        }

        [Serializable]
        sealed class Bake
        {
            public Vector3 referenceCenter;
            public Sample[] views;
        }

        readonly IReadOnlyList<PartLods> parts;
        readonly Bake[] bakes;
        readonly float[][] means, weights;
        readonly StringBuilder predictions = new StringBuilder(
            "trace,frame,part_id,level,reference_pixels,measured_error,ViewAverage,Silhouette,ThreeNearest,FixedBlend,LearnedBlend\n");
        readonly StringBuilder calibration = new StringBuilder("part_id,level,nearby_weight,bake_sha256\n");

        internal ReliabilityReplay(IReadOnlyList<PartLods> parts)
        {
            this.parts = parts;
            bakes = new Bake[parts.Count];
            means = new float[parts.Count][];
            weights = new float[parts.Count][];
            Scores = Methods.Select(_ => parts.Select(part => new float[part.FinestLevel + 1]).ToArray()).ToArray();

            for (int i = 0; i < parts.Count; i++)
            {
                var asset = (TextAsset)new SerializedObject(parts[i]).FindProperty("silhouetteTable").objectReferenceValue;
                var bake = bakes[i] = JsonUtility.FromJson<Bake>(asset.text);
                if (bake.views.Length < 4) throw new InvalidOperationException("Calibration needs four baked directions.");
                var hash = BitConverter.ToString(SHA256.Create().ComputeHash(asset.bytes)).Replace("-", "").ToLowerInvariant();
                int count = parts[i].FinestLevel + 1;
                means[i] = new float[count];
                weights[i] = new float[count];
                var neighbors = bake.views.Select((sample, index) => Neighbors(bake, sample.direction, index)).ToArray();
                for (int level = 0; level < count; level++)
                {
                    double mean = bake.views.Average(view => (double)view.errorByLevel[level]);
                    means[i][level] = (float)mean;
                    double numerator = 0, denominator = 0;
                    for (int sample = 0; sample < bake.views.Length; sample++)
                    {
                        double actual = bake.views[sample].errorByLevel[level];
                        double otherMean = (mean * bake.views.Length - actual) / (bake.views.Length - 1);
                        double difference = Nearby(bake, neighbors[sample], level) - otherMean;
                        numerator += difference * (actual - otherMean);
                        denominator += difference * difference;
                    }
                    float weight = denominator > 1e-12 ? Mathf.Clamp01((float)(numerator / denominator)) : 0;
                    weights[i][level] = weight;
                    calibration.Append(FormattableString.Invariant($"{parts[i].Id},{level},{weight:R},{hash}\n"));
                }
            }
        }

        static (int index, float angle)[] Neighbors(Bake bake, Vector3 direction, int excluded = -1)
            => bake.views.Select((view, index) => (index, angle: Vector3.Angle(direction, view.direction)))
                .Where(view => view.index != excluded).OrderBy(view => view.angle).Take(3).ToArray();

        static float Nearby(Bake bake, (int index, float angle)[] neighbors, int level)
        {
            if (neighbors[0].angle <= 1e-4f) return bake.views[neighbors[0].index].errorByLevel[level];
            double total = 0, sum = 0;
            foreach (var (index, angle) in neighbors)
            {
                double weight = 1d / angle;
                total += weight * bake.views[index].errorByLevel[level];
                sum += weight;
            }
            return (float)(total / sum);
        }

        internal void ScorePose(Camera camera, string trace, int frame, PerspectiveIdCapture capture,
            byte[] reference, Mesh[] meshes, Matrix4x4[] transforms, byte[] ids, int minimumPixels)
        {
            var full = PartMaskMetrics.Measure(reference, reference, parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var bake = bakes[i];
                var center = part.transform.TransformPoint(bake.referenceCenter);
                var local = Quaternion.Inverse(part.transform.rotation) * (camera.transform.position - center);
                var nearby = Neighbors(bake, local);
                for (int level = 0; level <= part.FinestLevel; level++)
                {
                    var mean = means[i][level];
                    var directional = bake.views[nearby[0].index].errorByLevel[level];
                    var predicted = Nearby(bake, nearby, level);
                    Scores[0][i][level] = predicted;
                    Scores[1][i][level] = Mathf.Lerp(mean, predicted, .5f);
                    Scores[2][i][level] = Mathf.Lerp(mean, predicted, weights[i][level]);
                    if (full[i].Reference < minimumPixels) continue;
                    float error = 0;
                    if (level != part.FinestLevel)
                    {
                        meshes[i] = part.MeshAt(level);
                        error = PartMaskMetrics.Measure(reference, capture.Capture(camera, meshes, transforms, ids), parts.Count)[i].Error;
                        meshes[i] = part.MeshAt(part.FinestLevel);
                    }
                    predictions.Append(FormattableString.Invariant(
                        $"{trace},{frame},{part.Id},{level},{full[i].Reference},{error:R},{mean:R},{directional:R},{predicted:R},{Scores[1][i][level]:R},{Scores[2][i][level]:R}\n"));
                }
            }
        }

        internal void Write(string folder)
        {
            File.WriteAllText(Path.Combine(folder, "calibration.csv"), calibration.ToString());
            File.WriteAllText(Path.Combine(folder, "predictions.csv"), predictions.ToString());
        }
    }
}
