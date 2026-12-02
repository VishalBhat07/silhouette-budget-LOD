using UnityEngine;

namespace Workbench.Demo
{
    public sealed partial class AllocationGuide
    {
        static readonly Color Background = new Color32(13, 23, 31, 255);
        static readonly Color Panel = new Color32(20, 38, 47, 255);
        static readonly Color Border = new Color32(49, 77, 87, 255);
        static readonly Color Cyan = new Color32(146, 232, 238, 255);
        static readonly Color Orange = new Color32(255, 172, 105, 255);
        static readonly Color White = new Color32(235, 244, 241, 255);
        static readonly Color Muted = new Color32(174, 196, 201, 255);
        static readonly Color[] FeatureColors = { Cyan, Orange };
        static readonly string[] StepLabels = { "Opening pose", "Compare policies", "Replay motion", "Same meshes" };
        static readonly string[] Titles =
        {
            "Where does the shuttle’s detail go?",
            "Change the policy. Keep the pose and cap.",
            "Replay the same flight under each policy.",
            "With more triangles, the policies can agree."
        };
        static readonly string[] PolicyNames = { "Screen Size", "View Average", "Three Nearest", "Learned Blend" };
        static readonly string[] PolicyKeys = { "Z", "C", "V", "B" };
        static readonly string[] PolicyDescriptions =
        {
            "Uses projected size to decide where extra triangles go.",
            "Uses the average outline error from all baked angles.",
            "Interpolates outline error from the three nearest baked views.",
            "Fits how much to trust nearby views for each mesh family and detail level."
        };

        GUIStyle title, label, medium, small, signal, button;

        void OnGUI()
        {
            if (dockVisible) return;
            if (title == null)
            {
                title = TextStyle(33, White, true);
                medium = TextStyle(17, White, true);
                label = TextStyle(16, White);
                small = TextStyle(13, Muted);
                signal = TextStyle(13, Cyan, true);
                button = TextStyle(15, White, true);
                button.alignment = TextAnchor.MiddleCenter;
            }

            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1280 * scale) / 2,
                (Screen.height - 720 * scale) / 2), Quaternion.identity, new Vector3(scale, scale, 1));

            try
            {
                if (!haveFrame || failed || changingScene)
                {
                    DrawLoading();
                    return;
                }
                DrawHeader();
                DrawFlightFrame();
                DrawFeatures();
                DrawPolicies();
                DrawTransport();
            }
            finally
            {
                GUI.matrix = matrix;
            }
        }

        void DrawLoading()
        {
            GUI.Label(new Rect(24, 28, 900, 24), "ORBITAL SALVAGE  /  LOD ALLOCATION", signal);
            var status = failed ? "The allocation guide could not load." :
                changingScene ? (SalvageMenu.Instance != null ? "Returning to the menu…" : "Returning to the salvage dock…") :
                "Loading the shuttle flight…";
            GUI.Label(new Rect(24, 58, 950, 50), status, title);
            if (SalvageMenu.Instance != null && !changingScene &&
                Control(new Rect(26, 136, 218, 42), "Back to Main Menu", true))
                ReturnToMenu();
            else if (failed && SalvageMenu.Instance == null &&
                Control(new Rect(26, 136, 218, 42), "Enter the salvage dock", true))
                StartCoroutine(HandOff());
        }

        void DrawHeader()
        {
            GUI.Label(new Rect(24, 12, 450, 21), "ORBITAL SALVAGE  /  LOD ALLOCATION", signal);
            GUI.Label(new Rect(24, 34, 1150, 48), Titles[(int)state.Step], title);
            if (SalvageMenu.Instance != null &&
                Control(new Rect(1062, 26, 194, 40), "Back to Main Menu"))
                ReturnToMenu();
            else if (SalvageMenu.Instance == null && !automatic &&
                Control(new Rect(1062, 26, 194, 40), "Skip to free dock"))
                StartCoroutine(HandOff());
            if (automatic)
                GUI.Label(new Rect(1082, 37, 170, 24), "GUIDED COMPARISON", signal);
            for (int i = 0; i < StepLabels.Length; i++)
            {
                if (Control(new Rect(24 + i * 166, 86, 156, 34), StepLabels[i], (int)state.Step == i))
                    state.MoveTo((AllocationGuideStep)i);
            }
            GUI.Label(new Rect(804, 89, 452, 27), "MATCHED CLOSE-UPS  /  SAME CAMERA AND POSE", signal);
        }

        void DrawFlightFrame()
        {
            var rect = new Rect(24, 126, 752, 423);
            GUI.DrawTexture(rect, selectedFrame, ScaleMode.StretchToFill, false);
            Outline(rect, Border);
            for (int i = 0; i < featured.Length; i++)
            {
                var uv = crops[i];
                if (uv.width <= 0) continue;
                var box = new Rect(rect.x + uv.x * rect.width, rect.y + (1f - uv.yMax) * rect.height,
                    uv.width * rect.width, uv.height * rect.height);
                Outline(box, FeatureColors[i]);
                Fill(new Rect(box.x, box.y, 20, 17), Background);
                Write(new Rect(box.x + 5, box.y, 20, 17), i == 0 ? "A" : "B", signal, FeatureColors[i]);
            }

            Fill(new Rect(34, 136, 260, 28), Background);
            string camera = frameView == 0 ? "Cockpit" : "Chase";
            GUI.Label(new Rect(45, 138, 241, 24), $"{camera} camera   ·   {frameTime:0.00} s", medium);
            if (state.Step != AllocationGuideStep.Replay)
            {
                Fill(new Rect(34, 507, 225, 31), Background);
                GUI.Label(new Rect(45, 510, 205, 25), "PAUSED  /  LOCKED POSE", signal);
            }
        }

        void DrawFeatures()
        {
            const float left = 802;
            for (int i = 0; i < featured.Length; i++)
            {
                float top = 126 + i * 226;
                Fill(new Rect(left, top, 454, 217), Panel);
                Fill(new Rect(left, top, 4, 217), FeatureColors[i]);
                Write(new Rect(left + 13, top + 4, 24, 25), i == 0 ? "A" : "B", medium, FeatureColors[i]);
                GUI.Label(new Rect(left + 36, top + 4, 380, 25),
                    i == 0 ? FirstFeatureNames[frameView] : "Aperture coolant exchanger", medium);
                float cropTop = top + 52;
                float liveX = left + 12;
                float referenceX = left + 234;
                GUI.Label(new Rect(liveX, top + 28, 211, 20), $"LIVE  /  {featureStats[i]}", small);
                GUI.Label(new Rect(referenceX, top + 28, 211, 20), $"FINEST  /  L{parts[featured[i]].FinestLevel}", small);
                var live = new Rect(liveX, cropTop, 208, 150);
                var reference = new Rect(referenceX, cropTop, 208, 150);
                if (crops[i].width > 0)
                {
                    GUI.DrawTextureWithTexCoords(live, selectedFrame, crops[i], false);
                    GUI.DrawTextureWithTexCoords(reference, referenceFrame, crops[i], false);
                    Outline(live, Border);
                    Outline(reference, Border);
                }
                else
                {
                    Fill(live, Background);
                    Fill(reference, Background);
                    GUI.Label(new Rect(live.x + 18, live.y + 58, 172, 34), "Outside this camera", small);
                }
                if (featureChanges[i].Length > 0)
                {
                    var badge = new Rect(live.x, live.yMax - 23, live.width, 23);
                    Fill(badge, Background);
                    GUI.Label(new Rect(badge.x + 8, badge.y, badge.width - 12, badge.height), featureChanges[i], small);
                }
            }
        }

        void DrawPolicies()
        {
            string capSuffix = state.CanScrub ? "" : "   ·   LOCKED";
            GUI.Label(new Rect(24, 555, 750, 27),
                $"Budgeted hardware cap  {frameCap:N0} triangles{capSuffix}", medium);
            for (int i = 0; i < PolicyNames.Length; i++)
            {
                var card = new Rect(24 + i * 190, 585, 182, 56);
                bool selected = framePolicy == i;
                Fill(card, Panel);
                Outline(card, selected ? Cyan : Border);
                if (!automatic && GUI.Button(card, GUIContent.none, GUIStyle.none)) state.SelectPolicy(i);
                Write(new Rect(card.x + 10, card.y + 4, 145, 22), PolicyNames[i], medium, selected ? Cyan : White);
                GUI.Label(new Rect(card.x + 10, card.y + 29, 156, 20), spending[i], small);
                GUI.Label(new Rect(card.x + 163, card.y + 6, 18, 22), PolicyKeys[i], signal);
            }

            GUI.Label(new Rect(24, 644, 752, 26), sceneSummary, medium);
            GUI.Label(new Rect(24, 671, 752, 22), PolicyDescriptions[framePolicy], label);
            if (frameView == AllocationGuideState.OpeningView && frameTime == AllocationGuideState.OpeningTime &&
                frameCap == AllocationGuideState.OpeningCap)
            {
                GUI.Label(new Rect(24, 694, 754, 19),
                    "Offline baseline errors (8 parts)   ·   Screen Size 24.73%   ·   View Average 21.45%   ·   Three Nearest 21.45%", small);
            }
            else if (frameView == 0 && frameTime == AllocationGuideState.OpeningTime &&
                frameCap == AllocationGuideState.OpeningCap)
            {
                GUI.Label(new Rect(24, 694, 754, 19),
                    "Offline cockpit counterexample   ·   View Average 3.56% vs Three Nearest 4.28%   ·   Both spend 31,584 triangles", small);
            }
        }

        void DrawTransport()
        {
            const float left = 802;
            if (state.CanScrub)
            {
                float time = GUI.HorizontalSlider(new Rect(left + 92, 583, 360, 20), state.Time, 0, SalvageFlight.Duration);
                if (!automatic && state.Time != time) state.Scrub(time);
                if (Control(new Rect(left, 575, 78, 28), state.Playing ? "Pause" : "Play"))
                    state.TogglePlaying();
                if (Control(new Rect(left, 611, 37, 26), "−")) state.ChangeBudget(state.Cap - 2000);
                if (Control(new Rect(left + 42, 611, 37, 26), "+")) state.ChangeBudget(state.Cap + 2000);
                GUI.Label(new Rect(left + 91, 610, 150, 27), "Change budget", small);
                if (Control(new Rect(left + 239, 610, 101, 26), "1  Cockpit", state.View == 0)) state.ChangeView(0);
                if (Control(new Rect(left + 348, 610, 104, 26), "2  Chase", state.View == 1)) state.ChangeView(1);
                GUI.Label(new Rect(left, 642, 452, 23), "Space  Play / pause     [ ]  Step     − / =  Budget", small);
            }
            else
            {
                var note = state.Step == AllocationGuideStep.Tie ?
                    "The full-detail reference uses the finest mesh of every part." :
                    "The close-ups follow the colored boxes in the flight view.";
                GUI.Label(new Rect(left, 574, 452, 24), note, small);
            }
            if (state.Step == AllocationGuideStep.Tie && SalvageMenu.Instance != null &&
                Control(new Rect(left, 668, 112, 33), "Replay"))
            {
                state.MoveTo(AllocationGuideStep.Opening);
                state.SelectPolicy(0);
            }
            if (Control(new Rect(left + 228, 668, 224, 33), state.Step == AllocationGuideStep.Tie ?
                (SalvageMenu.Instance != null ? "Choose Another Sequence" : "Enter the free dock  →") : "Next   ↵", true))
                AdvanceSection();
        }

        static GUIStyle TextStyle(int size, Color color, bool bold = false)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, padding = new RectOffset(), alignment = TextAnchor.MiddleLeft, wordWrap = false,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal
            };
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            style.focused.textColor = color;
            return style;
        }

        bool Control(Rect rect, string copy, bool selected = false)
        {
            var stroke = selected ? Cyan : Border;
            Fill(rect, selected ? new Color32(30, 61, 69, 255) : Panel);
            Outline(rect, stroke);
            if (automatic)
            {
                GUI.Label(rect, copy, button);
                return false;
            }
            return GUI.Button(rect, copy, button);
        }

        static void Write(Rect rect, string copy, GUIStyle style, Color color)
        {
            var saved = style.normal.textColor;
            style.normal.textColor = color;
            GUI.Label(rect, copy, style);
            style.normal.textColor = saved;
        }

        static void Outline(Rect rect, Color color)
        {
            Fill(new Rect(rect.x, rect.y, rect.width, 1), color);
            Fill(new Rect(rect.x, rect.yMax - 1, rect.width, 1), color);
            Fill(new Rect(rect.x, rect.y, 1, rect.height), color);
            Fill(new Rect(rect.xMax - 1, rect.y, 1, rect.height), color);
        }

        static void Fill(Rect rect, Color color)
        {
            var saved = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = saved;
        }
    }
}
