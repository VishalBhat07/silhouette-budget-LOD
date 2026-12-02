using UnityEngine;
using UnityEngine.InputSystem;

namespace Workbench.Demo
{
    sealed class SalvageComparison
    {
        readonly WorkbenchController controller;
        readonly bool dockShortcuts;
        readonly int budgetStep;
        int inspected = -1;

        public SalvageComparison(WorkbenchController controller, bool dockShortcuts = false)
        {
            this.controller = controller;
            this.dockShortcuts = dockShortcuts;
            budgetStep = Mathf.Max(100, Mathf.RoundToInt(controller.TriangleBudget / 1600f) * 100);
        }

        public void ReadInput(Keyboard keys)
        {
            if (keys == null) return;
            if (keys.zKey.wasPressedThisFrame || dockShortcuts && keys.digit1Key.wasPressedThisFrame)
                controller.ActivePolicy = LodPolicy.ScreenSize;
            if (keys.xKey.wasPressedThisFrame || dockShortcuts && keys.digit2Key.wasPressedThisFrame)
                controller.ActivePolicy = LodPolicy.Silhouette;
            if (keys.cKey.wasPressedThisFrame || dockShortcuts && keys.digit3Key.wasPressedThisFrame)
                controller.ActivePolicy = LodPolicy.ViewAverage;
            if (keys.vKey.wasPressedThisFrame || dockShortcuts && keys.digit4Key.wasPressedThisFrame)
                controller.ActivePolicy = LodPolicy.ThreeNearest;
            if (keys.minusKey.wasPressedThisFrame || dockShortcuts && keys.leftBracketKey.wasPressedThisFrame)
                controller.TriangleBudget -= budgetStep;
            if (keys.equalsKey.wasPressedThisFrame || dockShortcuts && keys.rightBracketKey.wasPressedThisFrame)
                controller.TriangleBudget += budgetStep;
            if (keys.pKey.wasPressedThisFrame) InspectNextVisiblePart();
        }

        void InspectNextVisiblePart()
        {
            for (int offset = 1; offset <= controller.PartCount; offset++)
            {
                int index = (inspected + offset) % controller.PartCount;
                if (controller.CurrentSelectionAt(index).Level < 0) continue;
                inspected = index;
                return;
            }
            inspected = -1;
        }

        static Rect Bounds(float width) => new Rect(width - 350, width >= 765 ? 20 : 120, 330, 142);

        public Rect PlaceMarker(Rect marker, float width)
        {
            var bounds = Bounds(width);
            if (marker.Overlaps(bounds)) marker.y = bounds.yMax + 6;
            return marker;
        }

        public void Draw(float width, Color panel, GUIStyle body, GUIStyle small)
        {
            var rect = Bounds(width);
            float x = rect.x, y = rect.y;
            var previous = GUI.color;
            GUI.color = panel;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;

            string policy = controller.ActivePolicy switch
            {
                LodPolicy.ScreenSize => "Screen Size",
                LodPolicy.Silhouette => "Directional Silhouette",
                LodPolicy.ViewAverage => "View Average",
                LodPolicy.ThreeNearest => "Three Nearest",
                _ => controller.ActivePolicy.ToString()
            };
            var decision = controller.CurrentDecision;
            string overspend = decision.Feasible ? "" : "   •   Over cap";
            GUI.Label(new Rect(x + 14, y + 7, 302, 19), policy, small);
            GUI.Label(new Rect(x + 14, y + 27, 302, 21),
                $"{decision.Spent:N0} spent / {controller.TriangleBudget:N0} cap • tris{overspend}", body);
            if (inspected < 0 || controller.CurrentSelectionAt(inspected).Level < 0)
                InspectNextVisiblePart();
            string partLabel = "No parts in allocation";
            if (inspected >= 0)
            {
                var (part, level) = controller.CurrentSelectionAt(inspected);
                partLabel = $"{part.Id}   L{level}";
            }
            GUI.Label(new Rect(x + 14, y + 51, 302, 20), partLabel, body);
            GUI.Label(new Rect(x + 14, y + 75, 302, 18), "Z  Screen Size    X  Directional", small);
            GUI.Label(new Rect(x + 14, y + 94, 302, 18), "C  View Average    V  Three Nearest", small);
            GUI.Label(new Rect(x + 14, y + 113, 302, 19), $"- / =  Cap ±{budgetStep:N0}    P  Next part", small);
        }
    }
}
