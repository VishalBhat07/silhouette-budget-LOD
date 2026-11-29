using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Workbench.Demo
{
    /// <summary>
    /// Standalone verification hook. Run the built player with
    /// <c>-stageD-shot &lt;folder&gt;</c> to load the flight scene, capture shaded frames and quit.
    /// Uses a RenderTexture so the capture does not depend on window focus or compositor state.
    /// </summary>
    public static class StageDPlayerBoot
    {
        static bool sceneRequested;
        static bool started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            var args = System.Environment.GetCommandLineArgs();
            var index = System.Array.IndexOf(args, "-stageD-shot");
            if (index < 0 || index + 1 >= args.Length) return;

            var folder = args[index + 1];
            SceneManager.sceneLoaded += (scene, mode) => CaptureScene(scene, folder);
        }

        static void CaptureScene(Scene scene, string folder)
        {
            if (scene.name != "ShuttleFlight")
            {
                if (sceneRequested) return;
                sceneRequested = true;
                Debug.Log("[StageD] loading ShuttleFlight for standalone capture");
                SceneManager.LoadScene("ShuttleFlight");
                return;
            }

            if (started) return;
            var flight = Object.FindAnyObjectByType<SalvageFlight>();
            if (flight == null)
            {
                Debug.LogError("[StageD] no SalvageFlight in ShuttleFlight");
                return;
            }
            started = true;
            Debug.Log($"[StageD] starting standalone capture into {folder}");
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-stageD-full") >= 0)
            {
                var capture = flight.gameObject.AddComponent<StageDFlightCapture>();
                capture.Folder = folder;
                capture.Width = StageDPlayerShot.Width;
                capture.Height = StageDPlayerShot.Height;
                capture.QuitPlayer = true;
                capture.Begin(flight);
            }
            else
            {
                flight.gameObject.AddComponent<StageDPlayerShot>().Begin(flight, folder);
            }
        }
    }

    public sealed class StageDPlayerShot : MonoBehaviour
    {
        internal const int Width = 1280;
        internal const int Height = 720;

        public void Begin(SalvageFlight flight, string folder) => StartCoroutine(Run(flight, folder));

        IEnumerator Run(SalvageFlight flight, string folder)
        {
            Directory.CreateDirectory(folder);
            flight.Playing = false;
            yield return null;
            var controller = flight.FlightLods;
            controller.enabled = false;
            var levels = new int[controller.PrepareEvaluation().Count];

            foreach (var landmark in SalvageFlight.Landmarks)
            {
                Shot(flight, 0, landmark.Time, levels, Path.Combine(folder, $"standalone-{landmark.Name}-cockpit.png"));
                Shot(flight, 1, landmark.Time, levels, Path.Combine(folder, $"standalone-{landmark.Name}-chase.png"));
            }

            File.WriteAllText(Path.Combine(folder, "standalone-done.txt"),
                $"resolution={Width}x{Height}\nlandmarks={SalvageFlight.Landmarks.Length}\nviews=2\n");
            Debug.Log($"[StageD] standalone capture complete: {folder}");
            Application.Quit();
        }

        void Shot(SalvageFlight flight, int view, float time, int[] levels, string path)
        {
            flight.SetView(view);
            flight.SetClock(time);
            var camera = view == 0 ? flight.CockpitCamera : flight.ChaseCamera;
            camera.aspect = Width / (float)Height;
            var controller = flight.FlightLods;
            controller.SelectForPose(camera, controller.ActivePolicy, controller.TriangleBudget, levels);
            controller.ApplySelection(levels);
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32,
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
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = previousActive;
                Destroy(target);
                Destroy(texture);
            }
        }
    }
}
