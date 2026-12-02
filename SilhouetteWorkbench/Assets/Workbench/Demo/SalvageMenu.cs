using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Workbench.Demo
{
    public sealed class SalvageMenu : MonoBehaviour
    {
        public const string SceneName = "OrbitalSalvageMenu";
        public static SalvageMenu Instance { get; private set; }

        static readonly Color Background = new Color32(13, 23, 31, 255);
        static readonly Color Panel = new Color32(20, 38, 47, 255);
        static readonly Color Accent = new Color32(146, 232, 238, 255);
        static readonly Color Text = new Color32(235, 244, 241, 255);
        static readonly Color Muted = new Color32(174, 196, 201, 255);

        bool comparisons, loading;
        int focus;
        Camera menuCamera;
        GUIStyle title, hint, button, navigationButton;
        bool InMenu => SceneManager.GetActiveScene().name == SceneName;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartMenu()
        {
            if (SceneManager.GetActiveScene().name != SceneName) return;
            var args = Environment.GetCommandLineArgs();
            if (AllocationGuideState.ShouldStart(SceneName, args, Application.isEditor) ||
                Array.IndexOf(args, "-stageD-shot") >= 0) return;
            if (Array.IndexOf(args, "--free-orbital-salvage") >= 0)
            {
                AllocationGuide.Load(AllocationGuideState.DockScene);
                return;
            }

            var root = new GameObject("Orbital Salvage menu");
            DontDestroyOnLoad(root);
            Instance = root.AddComponent<SalvageMenu>();
            var camera = root.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.cullingMask = 0;
            Instance.menuCamera = camera;
            ShowPointer();
        }

        void OnDestroy() => Instance = null;

        static void ShowPointer()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Update()
        {
            var keys = Keyboard.current;
            if (keys == null || loading) return;
            if (keys.escapeKey.wasPressedThisFrame && (!InMenu || comparisons))
            {
                ReturnToMenu();
                return;
            }
            if (!InMenu) return;
            if (keys.tabKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame ||
                keys.downArrowKey.wasPressedThisFrame || keys.leftArrowKey.wasPressedThisFrame ||
                keys.rightArrowKey.wasPressedThisFrame)
            {
                int count = comparisons ? 3 : 2;
                bool backwards = keys.upArrowKey.wasPressedThisFrame || keys.leftArrowKey.wasPressedThisFrame ||
                    (keys.tabKey.wasPressedThisFrame && keys.shiftKey.isPressed);
                focus = (focus + (backwards ? count - 1 : 1)) % count;
            }
            if (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame)
                Choose(focus);
        }

        void Choose(int index)
        {
            if (comparisons && index == 0)
                StartCoroutine(Load(AllocationGuideState.FlightScene, AllocationGuide.Open));
            else if (comparisons && index == 1)
                StartCoroutine(Load(AllocationGuideState.DockScene, DockComparison.Open));
            else if (comparisons)
                ReturnToMenu();
            else if (index == 0)
                StartCoroutine(Load(AllocationGuideState.DockScene));
            else
            {
                comparisons = true;
                focus = 0;
            }
        }

        internal void ReturnToMenu(bool showComparisons = false)
        {
            if (loading) return;
            comparisons = showComparisons;
            focus = 0;
            if (!InMenu) StartCoroutine(Load(SceneName));
        }

        IEnumerator Load(string scene, Action afterLoad = null)
        {
            loading = true;
            Time.timeScale = 1;
            ShowPointer();
            yield return AllocationGuide.Load(scene);
            menuCamera.enabled = InMenu;
            afterLoad?.Invoke();
            loading = false;
        }

        void OnGUI()
        {
            if (!InMenu && (AllocationGuide.Active || DockComparison.Active)) return;
            if (title == null)
            {
                title = Label(52, Text, FontStyle.Bold);
                hint = Label(18, Muted);
                button = Label(22, Text, FontStyle.Bold);
                button.alignment = TextAnchor.MiddleCenter;
                navigationButton = new GUIStyle(button) { fontSize = 16 };
            }

            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            var matrix = GUI.matrix;
            int depth = GUI.depth;
            GUI.depth = -10;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1280 * scale) / 2,
                (Screen.height - 720 * scale) / 2), Quaternion.identity, new Vector3(scale, scale, 1));
            try
            {
                if (InMenu) DrawMenu();
                else if (!loading && DrawButton(new Rect(536, 20, 208, 40), "Back to Main Menu",
                    false, navigationButton))
                    ReturnToMenu();
            }
            finally
            {
                GUI.depth = depth;
                GUI.matrix = matrix;
            }
        }

        void DrawMenu()
        {
            Fill(new Rect(0, 0, 1280, 720), Background);
            Fill(new Rect(320, 126, 640, 464), Panel);
            Fill(new Rect(320, 126, 640, 4), Accent);
            GUI.Label(new Rect(374, 163, 534, 75), comparisons ? "Run Comparison" : "Orbital Salvage", title);
            if (loading)
            {
                GUI.Label(new Rect(374, 253, 534, 42), "Loading…", hint);
                return;
            }

            if (DrawButton(new Rect(374, 254, 532, 60),
                comparisons ? "Shuttle Sequence" : "Play the Game", focus == 0))
            {
                Choose(0);
                return;
            }

            float secondTop = 330;
            if (comparisons)
            {
                if (DrawButton(new Rect(374, secondTop, 532, 60), "Dock Sequence", focus == 1))
                {
                    Choose(1);
                    return;
                }
                secondTop += 76;
            }
            if (DrawButton(new Rect(374, secondTop, 532, 60),
                comparisons ? "Back to Main Menu" : "Run Comparison", focus == (comparisons ? 2 : 1)))
                Choose(comparisons ? 2 : 1);

            GUI.Label(new Rect(374, 505, 532, 40), "Tab or arrows to move  ·  Enter to select", hint);
        }

        bool DrawButton(Rect rect, string label, bool selected, GUIStyle style = null)
        {
            bool highlighted = selected || rect.Contains(Event.current.mousePosition);
            Fill(rect, highlighted ? Accent : Background);
            style ??= button;
            style.normal.textColor = highlighted ? Background : Text;
            return GUI.Button(rect, label, style);
        }

        static GUIStyle Label(int size, Color color, FontStyle font = FontStyle.Normal)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = font,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false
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
