using System;
using System.Collections.Generic;

namespace Workbench
{
    internal static class AllocationContourMetrics
    {
        static readonly IComparer<(int X, int Y)> ByX =
            Comparer<(int X, int Y)>.Create((a, b) => a.X.CompareTo(b.X));
        static readonly IComparer<(int X, int Y)> ByY =
            Comparer<(int X, int Y)>.Create((a, b) => a.Y.CompareTo(b.Y));

        internal static bool IsSentinelFrame(int frame, int samples) =>
            frame == 0 || frame == samples / 2 || frame == samples - 1;

        // Each visible object contributes a separate pair of contours. Distances are pooled
        // in both directions with one sample per boundary pixel, then ranked at ceil(0.95 N).
        // An empty mask has no contour. The accompanying counts distinguish disappearance,
        // false exposure and absence in both images. Identical nonempty masks return zero.
        internal static float[] Measure(byte[] reference, byte[] candidate, int width, int height,
            PartMaskMetrics.Counts[] counts)
        {
            if (width < 1 || height < 1 || (long)width * height != reference.Length ||
                candidate.Length != reference.Length)
                throw new ArgumentException("Expected two ID buffers at the capture resolution.");

            var distances = new float[counts.Length];
            var changed = new bool[counts.Length + 1];
            bool anyChanged = false;
            for (int part = 0; part < counts.Length; part++)
            {
                var current = counts[part];
                if (current.Reference == 0 || current.Candidate == 0)
                    distances[part] = float.NaN;
                else if (current.Union != current.Intersection)
                {
                    changed[part + 1] = true;
                    anyChanged = true;
                }
            }
            if (!anyChanged) return distances;

            var referenceContours = Contours(reference, width, changed);
            var candidateContours = Contours(candidate, width, changed);
            for (int part = 0; part < counts.Length; part++)
            {
                if (!changed[part + 1]) continue;
                var a = referenceContours[part + 1].ToArray();
                var b = candidateContours[part + 1].ToArray();
                BuildTree(a, 0, a.Length, true);
                BuildTree(b, 0, b.Length, true);

                var squared = new long[a.Length + b.Length];
                for (int i = 0; i < a.Length; i++)
                    squared[i] = NearestSquared(a[i], b, 0, b.Length, true, long.MaxValue);
                for (int i = 0; i < b.Length; i++)
                    squared[a.Length + i] = NearestSquared(b[i], a, 0, a.Length, true, long.MaxValue);
                Array.Sort(squared);
                int rank = squared.Length - squared.Length / 20;
                distances[part] = (float)Math.Sqrt(squared[rank - 1]);
            }
            return distances;
        }

        // Foreground pixel centers with a four-connected neighbor outside the visible ID,
        // including the image border. Each boundary pixel contributes once.
        static List<(int X, int Y)>[] Contours(byte[] pixels, int width, bool[] changed)
        {
            var contours = new List<(int X, int Y)>[changed.Length];
            for (int id = 1; id < changed.Length; id++)
                if (changed[id]) contours[id] = new List<(int X, int Y)>();

            for (int pixel = 0; pixel < pixels.Length; pixel++)
            {
                int id = pixels[pixel];
                if (!changed[id]) continue;
                int x = pixel % width;
                if (x == 0 || x == width - 1 || pixel < width || pixel >= pixels.Length - width ||
                    pixels[pixel - 1] != id || pixels[pixel + 1] != id ||
                    pixels[pixel - width] != id || pixels[pixel + width] != id)
                    contours[id].Add((x, pixel / width));
            }
            return contours;
        }

        // Median splits alternate axes. Query the other half whenever its split plane is
        // closer than the current best point, so the result is an exact Euclidean distance.
        static void BuildTree((int X, int Y)[] points, int start, int end, bool splitX)
        {
            if (end - start <= 1) return;
            Array.Sort(points, start, end - start, splitX ? ByX : ByY);
            int middle = start + (end - start) / 2;
            BuildTree(points, start, middle, !splitX);
            BuildTree(points, middle + 1, end, !splitX);
        }

        static long NearestSquared((int X, int Y) point, (int X, int Y)[] tree, int start, int end,
            bool splitX, long best)
        {
            if (start == end || best == 0) return best;
            int middle = start + (end - start) / 2;
            long dx = point.X - tree[middle].X;
            long dy = point.Y - tree[middle].Y;
            best = Math.Min(best, dx * dx + dy * dy);

            long delta = splitX ? dx : dy;
            bool left = delta < 0;
            best = left
                ? NearestSquared(point, tree, start, middle, !splitX, best)
                : NearestSquared(point, tree, middle + 1, end, !splitX, best);
            if (delta * delta >= best) return best;
            return left
                ? NearestSquared(point, tree, middle + 1, end, !splitX, best)
                : NearestSquared(point, tree, start, middle, !splitX, best);
        }
    }
}
