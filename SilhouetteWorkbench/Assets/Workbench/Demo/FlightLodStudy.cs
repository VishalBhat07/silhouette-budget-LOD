using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Workbench.Demo
{
    static class FlightLodStudy
    {
        internal static void Run(SalvageFlight flight, string root, Action<Camera, string> save)
        {
            var directory = Path.Combine(root, "flight-lod");
            Directory.CreateDirectory(directory);
            var controller = flight.FlightLods;
            var parts = controller.PrepareEvaluation();
            var levels = new int[parts.Count];
            var finest = new int[parts.Count];
            using var inventory = File.CreateText(Path.Combine(directory, "inventory.csv"));
            inventory.WriteLine("part,family,l0,l1,l2,l3");
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                finest[i] = part.FinestLevel;
                inventory.WriteLine($"{part.Id},{part.FamilyId},{part.TrianglesAt(0)},{part.TrianglesAt(1)},{part.TrianglesAt(2)},{part.TrianglesAt(3)}");
            }

            LodPolicy[] policies = { LodPolicy.ScreenSize, LodPolicy.ViewAverage, LodPolicy.Silhouette };
            int[] caps = { 32000, 64000, 112000 };
            using var sweep = File.CreateText(Path.Combine(directory, "routes.csv"));
            sweep.WriteLine("view,frame,time_s,policy,cap,spent,coarsest_visible,finest_visible,active,feasible");
            for (int view = 0; view < 2; view++)
            {
                flight.SetView(view);
                var camera = view == 0 ? flight.CockpitCamera : flight.ChaseCamera;
                var label = view == 0 ? "cockpit" : "chase";
                for (int frame = 0; frame <= 180; frame++)
                {
                    flight.SetClock(frame / 24f);
                    foreach (int cap in caps)
                    foreach (var policy in policies)
                    {
                        var decision = controller.SelectForPose(camera, policy, cap, levels);
                        int coarse = 0, full = 0, active = 0;
                        for (int i = 0; i < levels.Length; i++)
                        {
                            if (levels[i] < 0) continue;
                            coarse += parts[i].TrianglesAt(0);
                            full += parts[i].TrianglesAt(finest[i]);
                            active++;
                        }
                        sweep.WriteLine(FormattableString.Invariant(
                            $"{label},{frame},{flight.Clock:F5},{policy},{cap},{decision.Spent},{coarse},{full},{active},{decision.Feasible}"));
                    }
                }

                foreach (var landmark in new[] { (Name: "bank", Time: 2.45f), (Name: "approach", Time: 6.25f) })
                {
                    flight.SetClock(landmark.Time);
                    var folder = Path.Combine(directory, $"{landmark.Name}-{label}");
                    Directory.CreateDirectory(folder);
                    using var selection = File.CreateText(Path.Combine(folder, "selection.csv"));
                    selection.WriteLine("policy,cap,spent,part,level,triangles");
                    using var bounds = File.CreateText(Path.Combine(folder, "bounds.csv"));
                    bounds.WriteLine("part,min_x,min_y,max_x,max_y");
                    controller.ApplySelection(finest);
                    save(camera, Path.Combine(folder, "FullDetail.png"));
                    foreach (var part in parts) WriteBounds(camera, part, bounds);
                    foreach (var policy in policies)
                    {
                        // Reset off-frustum objects too so rendering is independent of policy order.
                        controller.ApplySelection(finest);
                        var decision = controller.SelectForPose(camera, policy, caps[0], levels);
                        controller.ApplySelection(levels);
                        save(camera, Path.Combine(folder, $"{policy}.png"));
                        for (int i = 0; i < levels.Length; i++)
                            if (levels[i] >= 0)
                                selection.WriteLine($"{policy},{caps[0]},{decision.Spent},{parts[i].Id},{levels[i]},{parts[i].TrianglesAt(levels[i])}");
                    }
                }
            }
        }

        static void WriteBounds(Camera camera, PartLods part, TextWriter writer)
        {
            var range = part.MeshAt(part.FinestLevel).bounds;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int corner = 0; corner < 8; corner++)
            {
                var local = new Vector3((corner & 1) == 0 ? range.min.x : range.max.x,
                    (corner & 2) == 0 ? range.min.y : range.max.y,
                    (corner & 4) == 0 ? range.min.z : range.max.z);
                var screen = camera.WorldToViewportPoint(part.transform.TransformPoint(local));
                if (screen.z <= camera.nearClipPlane) return;
                min = Vector2.Min(min, screen);
                max = Vector2.Max(max, screen);
            }
            if (min.x >= 1 || min.y >= 1 || max.x <= 0 || max.y <= 0) return;
            writer.WriteLine(string.Join(",", part.Id,
                Mathf.Clamp01(min.x).ToString("R", CultureInfo.InvariantCulture),
                Mathf.Clamp01(min.y).ToString("R", CultureInfo.InvariantCulture),
                Mathf.Clamp01(max.x).ToString("R", CultureInfo.InvariantCulture),
                Mathf.Clamp01(max.y).ToString("R", CultureInfo.InvariantCulture)));
        }
    }
}
