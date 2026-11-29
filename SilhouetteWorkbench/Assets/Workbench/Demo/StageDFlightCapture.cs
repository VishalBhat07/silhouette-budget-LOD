using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Workbench.Demo
{
    /// <summary>
    /// Stage D evidence pass: landmark stills from both flight cameras, a complete clip in each
    /// camera, a clip with a camera switch, an arrival view, and per-landmark framing checks.
    /// Driven from the editor menu so Play Mode and the runtime-built flight scene stay in charge.
    /// </summary>
    public sealed class StageDFlightCapture : MonoBehaviour
    {
        public bool Done { get; private set; }
        public string Folder { get; set; } = "Results/orbital-study/flight-stage-d";
        public int Width { get; set; } = 1600;
        public int Height { get; set; } = 900;
        public int ClipFps { get; set; } = 24;
        public bool QuitPlayer { get; set; }
#if UNITY_EDITOR
        public bool ExitEditorWhenDone { get; set; }
#endif

        SalvageFlight flight;
        string root;

        public void Begin(SalvageFlight target)
        {
            flight = target;
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            root = Path.GetFullPath(Path.Combine(Application.dataPath, "../..", Folder));
            var landmarks = Path.Combine(root, "landmarks");
            var frames = Path.Combine(root, "frames");
            Directory.CreateDirectory(landmarks);
            Directory.CreateDirectory(frames);
            flight.Playing = false;
            bool ranInBackground = Application.runInBackground;
            Application.runInBackground = true;
            var controller = flight.FlightLods;
            controller.enabled = false;
            var originalCockpitAspect = flight.CockpitCamera.aspect;
            var originalChaseAspect = flight.ChaseCamera.aspect;
            flight.CockpitCamera.aspect = flight.ChaseCamera.aspect = Width / (float)Height;
            FlightLodStudy.Run(flight, root, (camera, path) => Save(camera, path, false));
            var levels = new int[controller.PrepareEvaluation().Count];

            void Apply(Camera camera)
            {
                controller.SelectForPose(camera, controller.ActivePolicy, controller.TriangleBudget, levels);
                controller.ApplySelection(levels);
            }

            // 1. Landmark stills from both cameras, plus objective framing checks.
            var checks = new List<string>
            {
                "landmark,view,min_x,max_x,min_y,max_y,fully_inside,near_clipped,width_fraction,height_fraction"
            };
            foreach (var view in new[] { 0, 1 })
            {
                flight.SetView(view);
                var camera = view == 0 ? flight.CockpitCamera : flight.ChaseCamera;
                foreach (var landmark in SalvageFlight.Landmarks)
                {
                    flight.SetClock(landmark.Time);
                    yield return null;
                    checks.Add(Check(camera, landmark.Name, view == 0 ? "cockpit" : "chase"));
                    Apply(camera);
                    Save(camera, Path.Combine(landmarks, $"{landmark.Name}-{(view == 0 ? "cockpit" : "chase")}.png"), false);
                }
            }

            // 2. Complete clip in each camera. Frames are written as JPEG to keep the archive small.
            foreach (var view in new[] { 0, 1 })
            {
                var directory = Path.Combine(frames, view == 0 ? "cockpit" : "chase");
                Directory.CreateDirectory(directory);
                flight.SetView(view);
                yield return CaptureClip(directory, _ => view, Apply);
            }

            // 3. One clip that switches from cockpit to chase at jump entry.
            var switchDirectory = Path.Combine(frames, "switch");
            Directory.CreateDirectory(switchDirectory);
            yield return CaptureClip(switchDirectory, t => t < 3.3f ? 0 : 1, Apply);

            // 4. Arrival views at touchdown: the chase frame and a wide station shot.
            flight.SetView(1);
            flight.SetClock(7.3f);
            yield return null;
            Apply(flight.ChaseCamera);
            Save(flight.ChaseCamera, Path.Combine(root, "arrival.png"), false);

            var station = new GameObject("Stage D station camera").AddComponent<Camera>();
            station.fieldOfView = 55;
            station.nearClipPlane = .1f;
            station.farClipPlane = 900;
            station.transform.position = new Vector3(5, 6.5f, 221);
            station.transform.rotation = Quaternion.LookRotation(
                new Vector3(26, 6, 256) - station.transform.position, Vector3.up);
            station.enabled = false;
            station.aspect = Width / (float)Height;
            Apply(station);
            Save(station, Path.Combine(root, "station-landing.png"), false);
            Destroy(station.gameObject);

            File.WriteAllLines(Path.Combine(root, "camera-checks.csv"), checks);
            flight.SetView(1);
            flight.SetClock(0);
            flight.CockpitCamera.aspect = originalCockpitAspect;
            flight.ChaseCamera.aspect = originalChaseAspect;
            controller.enabled = true;
            Application.runInBackground = ranInBackground;
            Done = true;
            File.WriteAllText(Path.Combine(root, "capture-done.txt"),
                $"landmarks={SalvageFlight.Landmarks.Length} views=2 fps={ClipFps} size={Width}x{Height}\n");
            Debug.Log($"Stage D flight evidence written to {root}");

            if (QuitPlayer) Application.Quit();
#if UNITY_EDITOR
            else if (ExitEditorWhenDone) UnityEditor.EditorApplication.Exit(0);
            else UnityEditor.EditorApplication.ExitPlaymode();
#endif
        }

        IEnumerator CaptureClip(string directory, System.Func<float, int> viewAt, System.Action<Camera> apply)
        {
            int lastView = -1;
            var count = Mathf.RoundToInt(SalvageFlight.Duration * ClipFps);
            for (var i = 0; i <= count; i++)
            {
                var time = i / (float)ClipFps;
                var view = viewAt(time);
                if (view != lastView)
                {
                    flight.SetView(view);
                    lastView = view;
                }
                flight.SetClock(time);
                yield return null;
                var camera = view == 0 ? flight.CockpitCamera : flight.ChaseCamera;
                apply(camera);
                Save(camera, Path.Combine(directory, $"frame-{i:0000}.jpg"), true);
            }
        }

        string Check(Camera camera, string landmark, string view)
        {
            var bounds = ShuttleBounds();
            var minX = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var minY = float.PositiveInfinity;
            var maxY = float.NegativeInfinity;
            var inside = true;
            var near = false;
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                var point = camera.WorldToViewportPoint(corner);
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxY = Mathf.Max(maxY, point.y);
                inside &= point.x is >= 0 and <= 1 && point.y is >= 0 and <= 1 && point.z > camera.nearClipPlane;
                near |= point.z < camera.nearClipPlane;
            }
            var width = Mathf.Clamp01(maxX) - Mathf.Clamp01(minX);
            var height = Mathf.Clamp01(maxY) - Mathf.Clamp01(minY);
            return string.Join(",", landmark, view,
                minX.ToString("R", CultureInfo.InvariantCulture),
                maxX.ToString("R", CultureInfo.InvariantCulture),
                minY.ToString("R", CultureInfo.InvariantCulture),
                maxY.ToString("R", CultureInfo.InvariantCulture),
                inside ? "true" : "false", near ? "true" : "false",
                width.ToString("R", CultureInfo.InvariantCulture),
                height.ToString("R", CultureInfo.InvariantCulture));
        }

        Bounds ShuttleBounds()
        {
            var renderers = flight.Shuttle.Root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(flight.Shuttle.Root.position, Vector3.one * 6);
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        void Save(Camera camera, string path, bool jpeg)
        {
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            var previous = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(path, jpeg ? texture.EncodeToJPG(88) : texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Destroy(texture);
            }
        }
    }
}
