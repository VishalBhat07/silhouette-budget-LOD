using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Workbench.Demo
{
    public sealed class DockComparison : MonoBehaviour
    {
        public static readonly (Vector3 start, Vector3 end, Vector3 target) GantryLeg =
            (new Vector3(-4, 4, -10), new Vector3(4, 4, -8), new Vector3(1, 4, 10));
        static readonly Vector3 CameraOffset = new(.6f, .25f, -.4f);
        const int Cap = 16000;
        const int FinalFrame = 11;
        const int LastRouteFrame = 23;
        const float Duration = 9;
        const int Reference = 4;
        static readonly LodPolicy[] Baselines = { LodPolicy.ScreenSize, LodPolicy.ViewAverage, LodPolicy.ThreeNearest };
        static readonly string[] Names = { "Screen Size", "View Average", "Three Nearest", "Learned Blend", "Full Detail" };
        static readonly string[] Keys = { "Z", "C", "V", "B", "F" };
        static readonly int[] ArchivedSpend = { 15944, 15980, 15996, 15968 };
        static readonly string[] ArchivedError = { "22.905%", "20.208%", "22.509%", "20.289%" };
        static readonly (string id, string name, Rect region)[] Features =
        {
            ("crane", "Crane truss", new Rect(490, 132, 276, 138)),
            ("port_fan", "Port fan", new Rect(246, 290, 192, 96)),
            ("side_fan", "Side fan", new Rect(619, 309, 200, 100))
        };
        // Archived levels in ordinal part-ID order from dock-0, frame 11.
        static readonly string[] ArchivedLevels =
        {
            "00000000030000000000000000020000",
            "00000000000031111113000000000000",
            "00000000000002331131000000300000",
            "00000000001002222221000000300003"
        };

        static readonly Color Background = new Color32(13, 23, 31, 255);
        static readonly Color Panel = new Color32(20, 38, 47, 255);
        static readonly Color Accent = new Color32(146, 232, 238, 255);
        static readonly Color White = new Color32(235, 244, 241, 255);
        static readonly Color Muted = new Color32(174, 196, 201, 255);

        public static bool Active { get; private set; }
        readonly LodSelector.Decision[] decisions = new LodSelector.Decision[Reference];
        readonly int[] features = new int[Features.Length];
        Camera view;
        WorkbenchController controller;
        IReadOnlyList<PartLods> parts;
        RenderTexture frame, referenceFrame;
        int[][] levels;
        int[] finest;
        float[][] weights;
        int selected, shown = -1;
        float time, shownTime = -1;
        bool playing = true, failed, archivedMatch;
        GUIStyle title, text, small, button;

        internal static void Open()
        {
            Active = true;
            new GameObject("Dock comparison").AddComponent<DockComparison>();
        }

        public static Camera PrepareScene(SalvageMission mission, WorkbenchController controller)
        {
            controller.enabled = false;
            var camera = mission.GetComponent<Camera>();
            camera.aspect = 16f / 9f;
            mission.RestartMission();
            var animation = mission.Player.GetComponentInChildren<Animation>();
            if (animation != null)
            {
                foreach (AnimationState state in animation) state.time = 0;
                animation.Sample();
            }
            mission.SetFrozen(true);
            mission.enabled = false;
            return camera;
        }

        public static void SetCameraPose(Camera camera, (Vector3 start, Vector3 end, Vector3 target) leg, float progress)
        {
            camera.transform.position = Vector3.Lerp(leg.start, leg.end, progress) + CameraOffset;
            camera.transform.LookAt(leg.target);
        }

        IEnumerator Start()
        {
            var mission = FindAnyObjectByType<SalvageMission>();
            if (mission != null && mission.Player == null) yield return null;
            try
            {
                controller = FindAnyObjectByType<WorkbenchController>();
                if (mission == null || mission.Player == null || controller == null)
                    throw new InvalidOperationException("The dock mission did not initialize.");

                view = PrepareScene(mission, controller);
                parts = controller.PrepareEvaluation();
                finest = parts.Select(part => part.FinestLevel).ToArray();
                var ids = parts.Select(part => part.Id).ToList();
                for (int i = 0; i < features.Length; i++) features[i] = ids.IndexOf(Features[i].id);
                weights = parts.Select(part => part.CalibrateNearbyWeights()).ToArray();
                levels = new int[Reference][];
                for (int i = 0; i < levels.Length; i++) levels[i] = new int[parts.Count];
                frame = CreateFrame("Dock comparison view");
                referenceFrame = CreateFrame("Dock full-detail view");
                view.targetTexture = frame;
                Debug.Log("Dock comparison ready.");
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                failed = true;
            }
        }

        static RenderTexture CreateFrame(string name)
        {
            var target = new RenderTexture(1280, 720, 24) { name = name };
            target.Create();
            return target;
        }

        void Update()
        {
            if (frame == null || failed) return;
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.zKey.wasPressedThisFrame) selected = 0;
                if (keys.cKey.wasPressedThisFrame) selected = 1;
                if (keys.vKey.wasPressedThisFrame) selected = 2;
                if (keys.bKey.wasPressedThisFrame) selected = 3;
                if (keys.fKey.wasPressedThisFrame) selected = Reference;
                if (keys.rKey.wasPressedThisFrame) Replay();
                if (keys.spaceKey.wasPressedThisFrame && time < Duration) playing = !playing;
            }
            if (!playing) return;
            time = Mathf.Min(Duration, time + Time.unscaledDeltaTime);
            if (time == Duration) playing = false;
        }

        void LateUpdate()
        {
            if (frame == null || failed || (time == shownTime && selected == shown)) return;
            if (time != shownTime)
            {
                SetCameraPose(view, GantryLeg, (time / Duration) * (FinalFrame / (float)LastRouteFrame));
                for (int i = 0; i < Baselines.Length; i++)
                    decisions[i] = controller.SelectForPose(view, Baselines[i], Cap, levels[i]);
                int blend = Baselines.Length;
                decisions[blend] = controller.SelectBlendForPose(view, Cap, levels[blend], weights);
                if (time == Duration)
                {
                    CaptureReference();
                    VerifyFinalPose();
                }
            }
            // Keep parts outside the current allocation at their reference detail for off-screen shadows.
            controller.ApplySelection(finest);
            if (selected != Reference) controller.ApplySelection(levels[selected]);
            if (time == Duration)
                Debug.Log($"Dock comparison locked view · {Names[selected]}");
            shownTime = time;
            shown = selected;
        }

        void CaptureReference()
        {
            controller.ApplySelection(finest);
            try
            {
                view.targetTexture = referenceFrame;
                view.Render();
            }
            finally { view.targetTexture = frame; }
        }

        void VerifyFinalPose()
        {
            archivedMatch = true;
            for (int i = 0; i < levels.Length; i++)
            {
                string signature = string.Concat(levels[i].Select(level => level < 0 ? "-" : level.ToString(CultureInfo.InvariantCulture)));
                archivedMatch &= decisions[i].Feasible && decisions[i].Spent == ArchivedSpend[i] && signature == ArchivedLevels[i];
                string selection = string.Join(" ", parts.Select((part, index) => $"{part.Id}={levels[i][index]}"));
                Debug.Log($"Dock comparison final {Names[i]} spends {decisions[i].Spent} {selection}");
            }
            Debug.Log($"Dock comparison final pose {view.transform.position.ToString("F6")}, " +
                $"{view.transform.rotation.ToString("F8")} · archive match {archivedMatch}");
        }

        void Replay()
        {
            time = 0;
            playing = true;
            selected = 0;
        }

        void OnDestroy()
        {
            Active = false;
            if (frame == null) return;
            if (view != null) view.targetTexture = null;
            frame.Release();
            Destroy(frame);
            if (referenceFrame != null)
            {
                referenceFrame.Release();
                Destroy(referenceFrame);
            }
        }

        void OnGUI()
        {
            title ??= Style(33, White, true);
            text ??= Style(17, White);
            small ??= Style(14, Muted);
            button ??= Style(16, White, true, TextAnchor.MiddleCenter);
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1280 * scale) / 2,
                (Screen.height - 720 * scale) / 2), Quaternion.identity, new Vector3(scale, scale, 1));
            try
            {
                Fill(new Rect(0, 0, 1280, 720), Background);
                GUI.Label(new Rect(24, 18, 800, 48), "Dock Sequence", title);
                if (Button(new Rect(1062, 26, 194, 40), "Back to Main Menu"))
                    SalvageMenu.Instance.ReturnToMenu();
                if (failed || frame == null)
                {
                    GUI.Label(new Rect(24, 86, 900, 40), failed ? "The dock comparison could not load." : "Loading the dock…", text);
                    return;
                }

                var scene = new Rect(24, 78, 720, 405);
                GUI.DrawTexture(scene, frame, ScaleMode.StretchToFill, false);
                Fill(new Rect(38, 92, 264, 34), Background);
                GUI.Label(new Rect(50, 92, 245, 34), time == Duration ? "Inspection view locked" :
                    $"Camera pass · {time:0.0} / {Duration:0} s", text);
                if (shownTime == Duration) DrawFeatures(scene);
                DrawPolicies();

                if (Button(new Rect(24, 653, 126, 36), "Replay · R")) Replay();
                if (time < Duration && Button(new Rect(158, 653, 164, 36), playing ? "Pause · Space" : "Play · Space"))
                    playing = !playing;
                if (Button(new Rect(1012, 653, 244, 36), "Choose Another Sequence"))
                    SalvageMenu.Instance.ReturnToMenu(showComparisons: true);
            }
            finally { GUI.matrix = previous; }
        }

        void DrawPolicies()
        {
            GUI.Label(new Rect(24, 491, 420, 28), $"{Cap:N0}-triangle cap", text);
            if (Button(new Rect(555, 490, 189, 32), "Full Detail  ·  F", selected == Reference))
                selected = Reference;
            for (int i = 0; i < Reference; i++)
            {
                float x = 24 + i * 182;
                if (Button(new Rect(x, 532, 174, 38), $"{Names[i]}  ·  {Keys[i]}", selected == i))
                    selected = i;
                GUI.Label(new Rect(x + 8, 573, 163, 24), $"{decisions[i].Spent:N0} triangles used", small);
            }
            if (shown == Reference)
                GUI.Label(new Rect(24, 606, 700, 28), "Full-detail reference uses the finest meshes.", small);
            else if (shownTime == Duration && archivedMatch)
                GUI.Label(new Rect(24, 606, 720, 28),
                    $"Archived mean silhouette error · {ArchivedError[shown]} over 14 scored parts", small);
        }

        void DrawFeatures(Rect scene)
        {
            var displayed = shown == Reference ? finest : levels[shown];
            for (int i = 0; i < Features.Length; i++)
            {
                var feature = Features[i];
                var region = feature.region;
                var uv = new Rect(region.x / 960, 1 - region.yMax / 540, region.width / 960, region.height / 540);
                var box = new Rect(scene.x + region.x * .75f, scene.y + region.y * .75f,
                    region.width * .75f, region.height * .75f);
                Outline(box);
                Fill(new Rect(box.x, box.y, 20, 20), Background);
                GUI.Label(new Rect(box.x + 5, box.y, 15, 20), $"{(char)('A' + i)}", small);

                float y = 78 + i * 184;
                Fill(new Rect(768, y, 488, 176), Panel);
                GUI.Label(new Rect(780, y + 4, 464, 22), $"{(char)('A' + i)}  {feature.name}", text);
                int index = features[i];
                if (index >= 0)
                {
                    GUI.Label(new Rect(780, y + 30, 228, 22), $"Selected · {LevelLabel(index, displayed[index])}", small);
                    GUI.Label(new Rect(1020, y + 30, 224, 22), $"Full detail · {LevelLabel(index, finest[index])}", small);
                }
                GUI.DrawTextureWithTexCoords(new Rect(780, y + 55, 224, 112), frame, uv, false);
                GUI.DrawTextureWithTexCoords(new Rect(1020, y + 55, 224, 112), referenceFrame, uv, false);
            }
        }

        string LevelLabel(int index, int level) =>
            level >= 0 ? $"L{level} · {parts[index].TrianglesAt(level):N0} tris" : "Outside allocation";

        static void Outline(Rect rect)
        {
            Fill(new Rect(rect.x, rect.y, rect.width, 1), Accent);
            Fill(new Rect(rect.x, rect.yMax - 1, rect.width, 1), Accent);
            Fill(new Rect(rect.x, rect.y, 1, rect.height), Accent);
            Fill(new Rect(rect.xMax - 1, rect.y, 1, rect.height), Accent);
        }

        bool Button(Rect rect, string label, bool active = false)
        {
            Fill(rect, active || rect.Contains(Event.current.mousePosition) ? Accent : Panel);
            Color foreground = active || rect.Contains(Event.current.mousePosition) ? Background : White;
            button.normal.textColor = button.hover.textColor = button.active.textColor = foreground;
            return GUI.Button(rect, label, button);
        }

        static GUIStyle Style(int size, Color color, bool bold = false, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = alignment, wordWrap = false
            };
            style.normal.textColor = color;
            return style;
        }

        static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
