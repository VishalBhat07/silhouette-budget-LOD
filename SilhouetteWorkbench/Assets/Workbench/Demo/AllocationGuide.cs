using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Workbench.Demo
{
    public sealed partial class AllocationGuide : MonoBehaviour
    {
        static readonly LodPolicy[] BaselinePolicies = { LodPolicy.ScreenSize, LodPolicy.ViewAverage, LodPolicy.ThreeNearest };
        static readonly string[][] PartIds =
        {
            new[] { "aperture-port-coupling", "aperture-port-coolant" },
            new[] { "shuttle-port-engine", "aperture-port-coolant" }
        };
        static readonly string[] FirstFeatureNames = { "Aperture coupling", "Port engine cage" };
        const int RenderWidth = 1600, RenderHeight = 900;

        public static bool Active { get; private set; }

        readonly AllocationGuideState state = new();
        readonly LodSelector.Decision[] decisions = new LodSelector.Decision[AllocationGuideState.PolicyCount];
        readonly int[] featured = new int[2];
        readonly Rect[] crops = new Rect[2];
        readonly string[] spending = new string[AllocationGuideState.PolicyCount];
        readonly string[] featureStats = new string[2];
        readonly string[] featureChanges = new string[2];
        SalvageFlight flight;
        Camera clearCamera;
        WorkbenchController controller;
        IReadOnlyList<PartLods> parts;
        RenderTexture selectedFrame, referenceFrame;
        int[][] levels;
        int[] finest;
        float[][] learnedWeights;
        int framePolicy = -1, frameCap, frameView;
        float frameTime;
        AllocationGuideStep frameStep;
        string sceneSummary;
        double readyAt;
        bool automatic, smoke, recordingStarted, haveFrame, failed, done, changingScene, dockVisible;
        bool verifiedOpening, verifiedTie, verifiedLearnedBlend;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartGuide()
        {
            var args = Environment.GetCommandLineArgs();
            var scene = SceneManager.GetActiveScene();
            if (!AllocationGuideState.ShouldStart(scene.name, args, Application.isEditor)) return;
            Open();
        }

        internal static void Open()
        {
            if (Active) return;
            var args = Environment.GetCommandLineArgs();
            Active = true;
            var root = new GameObject("Orbital Salvage allocation guide");
            DontDestroyOnLoad(root);
            var guide = root.AddComponent<AllocationGuide>();
            guide.smoke = Array.IndexOf(args, AllocationGuideState.SmokeFlag) >= 0;
            guide.automatic = guide.smoke || Array.IndexOf(args, AllocationGuideState.RecordingFlag) >= 0;
        }

        IEnumerator Start()
        {
            clearCamera = gameObject.AddComponent<Camera>();
            clearCamera.depth = -100;
            clearCamera.cullingMask = 0;
            clearCamera.clearFlags = CameraClearFlags.SolidColor;
            clearCamera.backgroundColor = Background;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (SceneManager.GetActiveScene().name != AllocationGuideState.FlightScene)
                yield return Load(AllocationGuideState.FlightScene);

            try
            {
                flight = FindAnyObjectByType<SalvageFlight>();
                if (flight == null) throw new InvalidOperationException("The guide requires a loaded shuttle flight.");
                flight.SetPlaying(false);
                controller = flight.FlightLods;
                controller.enabled = false;
                parts = controller.PrepareEvaluation();
                levels = new int[AllocationGuideState.PolicyCount][];
                for (int i = 0; i < levels.Length; i++) levels[i] = new int[parts.Count];
                learnedWeights = new float[parts.Count][];
                for (int i = 0; i < parts.Count; i++) learnedWeights[i] = parts[i].CalibrateNearbyWeights();
                finest = new int[parts.Count];
                selectedFrame = NewFrame("Selected meshes");
                referenceFrame = NewFrame("Full-detail reference");
                UpdateFrame();
                readyAt = Time.unscaledTimeAsDouble;
                Debug.Log("Allocation guide ready.");
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        internal static AsyncOperation Load(string scene)
        {
#if UNITY_EDITOR
            return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                $"Assets/Workbench/Scenes/{scene}.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            return SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
#endif
        }

        static RenderTexture NewFrame(string name)
        {
            var target = new RenderTexture(RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB) { name = name };
            target.Create();
            return target;
        }

        int FindPart(string id)
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Id == id) return i;
            throw new InvalidOperationException($"The shuttle flight is missing guide feature {id}.");
        }

        void Update()
        {
            if (failed || changingScene || !haveFrame) return;
            var keyboard = Keyboard.current;
            if (automatic)
            {
                if (smoke && !recordingStarted && !verifiedLearnedBlend &&
                    state.Policy != AllocationGuideState.LearnedBlendIndex)
                {
                    state.SelectPolicy(AllocationGuideState.LearnedBlendIndex);
                    return;
                }

                float elapsed = (float)(Time.unscaledTimeAsDouble - readyAt) - (smoke ? .5f : 5f);
                if (elapsed < 0) return;
                if (!recordingStarted)
                {
                    recordingStarted = true;
                    Debug.Log("Allocation guide recording started");
                }
                elapsed *= smoke ? 10 : 1;
                if (elapsed >= AllocationGuideState.RecordingDockAt)
                {
                    done = true;
                    StartCoroutine(HandOff());
                }
                else state.ApplyRecording(elapsed);
                return;
            }

            if (keyboard != null)
            {
                if (keyboard.zKey.wasPressedThisFrame) state.SelectPolicy(0);
                if (keyboard.cKey.wasPressedThisFrame) state.SelectPolicy(1);
                if (keyboard.vKey.wasPressedThisFrame) state.SelectPolicy(2);
                if (keyboard.bKey.wasPressedThisFrame) state.SelectPolicy(AllocationGuideState.LearnedBlendIndex);
                if (keyboard.spaceKey.wasPressedThisFrame) state.TogglePlaying();
                if (keyboard.digit1Key.wasPressedThisFrame) state.ChangeView(0);
                if (keyboard.digit2Key.wasPressedThisFrame) state.ChangeView(1);
                if (keyboard.leftBracketKey.wasPressedThisFrame) state.Scrub(state.Time - .1f);
                if (keyboard.rightBracketKey.wasPressedThisFrame) state.Scrub(state.Time + .1f);
                if (keyboard.minusKey.wasPressedThisFrame) state.ChangeBudget(state.Cap - 2000);
                if (keyboard.equalsKey.wasPressedThisFrame) state.ChangeBudget(state.Cap + 2000);
                if (keyboard.enterKey.wasPressedThisFrame) AdvanceSection();
            }
            state.Advance(Time.unscaledDeltaTime);
        }

        void LateUpdate()
        {
            if (failed || changingScene || !haveFrame) return;
            if (state.Step == frameStep && state.Policy == framePolicy && state.Cap == frameCap &&
                state.View == frameView && state.Time == frameTime)
                return;
            try { UpdateFrame(); }
            catch (Exception error) { Fail(error); }
        }

        void UpdateFrame()
        {
            bool newPose = !haveFrame || state.Time != frameTime || state.View != frameView;
            bool compareAgain = newPose || state.Cap != frameCap;
            bool log = state.Step != frameStep || state.Policy != framePolicy || !haveFrame;
            if (newPose)
            {
                flight.SetView(state.View);
                flight.SetClock(state.Time);
                flight.CockpitCamera.enabled = flight.ChaseCamera.enabled = false;
                if (!haveFrame || state.View != frameView)
                    for (int i = 0; i < featured.Length; i++) featured[i] = FindPart(PartIds[state.View][i]);
            }

            var camera = state.View == 0 ? flight.CockpitCamera : flight.ChaseCamera;
            camera.aspect = RenderWidth / (float)RenderHeight;
            if (compareAgain)
            {
                for (int i = 0; i < BaselinePolicies.Length; i++)
                    decisions[i] = controller.SelectForPose(camera, BaselinePolicies[i], state.Cap, levels[i]);
                int blend = AllocationGuideState.LearnedBlendIndex;
                decisions[blend] = controller.SelectBlendForPose(camera, state.Cap, levels[blend], learnedWeights);
                for (int i = 0; i < decisions.Length; i++)
                    spending[i] = $"{decisions[i].Spent:N0} triangles";
                for (int i = 0; i < parts.Count; i++)
                    finest[i] = parts[i].FinestLevel;
            }

            if (newPose)
            {
                controller.ApplySelection(finest);
                for (int i = 0; i < featured.Length; i++)
                    crops[i] = Crop(camera, parts[featured[i]].GetComponent<MeshRenderer>().bounds);
                Render(camera, referenceFrame);
            }
            controller.ApplySelection(levels[state.Policy]);
            if (compareAgain || state.Policy != framePolicy) Render(camera, selectedFrame);

            UpdateEvidence();
            if (log) LogSelection();
            frameTime = state.Time;
            framePolicy = state.Policy;
            frameCap = state.Cap;
            frameView = state.View;
            frameStep = state.Step;
            haveFrame = true;
        }

        static void Render(Camera camera, RenderTexture target)
        {
            try
            {
                camera.targetTexture = target;
                camera.Render();
            }
            finally { camera.targetTexture = null; }
        }

        static Rect Crop(Camera camera, Bounds bounds)
        {
            // Project the finest mesh's bounds once, then use the exact crop for both exposures.
            var center = camera.WorldToViewportPoint(bounds.center);
            if (center.z <= camera.nearClipPlane || center.x < 0 || center.x > 1 || center.y < 0 || center.y > 1)
                return default;
            var extents = bounds.extents;
            var reach = Vector2.zero;
            foreach (int x in new[] { -1, 1 })
            foreach (int y in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
            {
                var corner = camera.WorldToViewportPoint(bounds.center + new Vector3(x * extents.x, y * extents.y, z * extents.z));
                if (corner.z <= camera.nearClipPlane) return default;
                reach.x = Mathf.Max(reach.x, Mathf.Abs(corner.x - center.x));
                reach.y = Mathf.Max(reach.y, Mathf.Abs(corner.y - center.y));
            }
            const float cropRatio = (208f / 150f) / (RenderWidth / (float)RenderHeight);
            float height = Mathf.Clamp(Mathf.Max(2.12f * reach.x / cropRatio, 2.12f * reach.y), .03f, 1f);
            float width = height * cropRatio;
            return new Rect(Mathf.Clamp(center.x - width / 2, 0, 1 - width),
                Mathf.Clamp(center.y - height / 2, 0, 1 - height), width, height);
        }

        void UpdateEvidence()
        {
            int finer = 0, coarser = 0, visible = 0, atFinest = 0;
            bool same = true;
            var active = levels[state.Policy];
            for (int i = 0; i < parts.Count; i++)
            {
                for (int policy = 1; policy < levels.Length; policy++)
                    same &= levels[0][i] == levels[policy][i];
                if (active[i] < 0) continue;
                visible++;
                if (active[i] == finest[i]) atFinest++;
                if (active[i] > levels[0][i]) finer++;
                if (active[i] < levels[0][i]) coarser++;
            }
            for (int i = 0; i < featured.Length; i++)
            {
                var part = featured[i];
                featureStats[i] = active[part] < 0 ? "Outside selection" :
                    $"L{active[part]}  ·  {parts[part].TrianglesAt(active[part]):N0} tris";
                featureChanges[i] = active[part] < 0 || state.Policy == 0 ? "" :
                    active[part] > levels[0][part] ? "Finer than Screen Size" :
                    active[part] < levels[0][part] ? "Coarser than Screen Size" : "Same as Screen Size";
            }

            if (!decisions[state.Policy].Feasible)
                sceneSummary = "Cap below the coarsest visible meshes. The fallback exceeds the cap.";
            else if (same && visible == atFinest)
                sceneSummary = $"All four choose the same meshes. All {visible} in-view parts are at full detail.";
            else if (same)
                sceneSummary = $"All four policies choose identical levels across {visible} in-view parts.";
            else if (state.Policy == 0)
                sceneSummary = "Use Screen Size as the baseline, then compare the same frame.";
            else
                sceneSummary = $"Compared with Screen Size  ·  {finer} parts finer  ·  {coarser} parts coarser";

            if (state.Step == AllocationGuideStep.Opening)
            {
                verifiedOpening |= !same && levels[0][featured[0]] != levels[2][featured[0]] &&
                    levels[0][featured[1]] != levels[2][featured[1]];
                if (state.Policy == AllocationGuideState.LearnedBlendIndex)
                    verifiedLearnedBlend = decisions[state.Policy].Feasible && visible > 0;
            }
            if (state.Step == AllocationGuideStep.Tie) verifiedTie |= same && visible > 0 && visible == atFinest;
        }

        void LogSelection()
        {
            var log = new StringBuilder($"Allocation guide {state.Step}, {state.Time:0.00}s, view {state.View}, cap {state.Cap}, active {PolicyNames[state.Policy]}");
            for (int i = 0; i < decisions.Length; i++)
            {
                log.Append($" | {PolicyNames[i]} spends {decisions[i].Spent}");
                foreach (int part in featured) log.Append($" {parts[part].Id}=L{levels[i][part]}");
            }
            Debug.Log(log.ToString());
            if (smoke && state.Step == AllocationGuideStep.Opening &&
                state.Policy == AllocationGuideState.LearnedBlendIndex)
            {
                var selection = new StringBuilder($"Opening Learned Blend selection: {decisions[state.Policy].Spent}");
                for (int i = 0; i < parts.Count; i++) selection.Append($" {parts[i].Id}={levels[state.Policy][i]}");
                Debug.Log(selection.ToString());
            }
        }

        void AdvanceSection()
        {
            if (state.Step != AllocationGuideStep.Tie)
                state.MoveTo(state.Step + 1);
            else if (SalvageMenu.Instance != null)
                ReturnToMenu(showComparisons: true);
            else
                StartCoroutine(HandOff());
        }

        void ReturnToMenu(bool showComparisons = false)
        {
            changingScene = true;
            SalvageMenu.Instance.ReturnToMenu(showComparisons);
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != SalvageMenu.SceneName) return;
            dockVisible = true;
            if (clearCamera != null) clearCamera.enabled = false;
            Destroy(gameObject);
        }

        IEnumerator HandOff()
        {
            if (changingScene) yield break;
            changingScene = true;
            var loading = Load(AllocationGuideState.DockScene);
            if (loading != null) yield return loading;
            Active = false;
            var mission = FindAnyObjectByType<SalvageMission>();
            if (mission != null) Debug.Log("Allocation guide handed control to free dock exploration.");
            dockVisible = true;
            clearCamera.enabled = false;
            if (smoke)
            {
                bool passed = done && verifiedOpening && verifiedLearnedBlend && verifiedTie && mission != null;
                Debug.Log($"Allocation guide smoke {(passed ? "passed" : "failed")} · opening {verifiedOpening}, Learned Blend {verifiedLearnedBlend}, tie {verifiedTie}, dock {mission != null}");
                Application.Quit(passed ? 0 : 1);
            }
            if (done)
            {
                if (!smoke)
                    yield return new WaitForSecondsRealtime(
                        Mathf.Max(0, (float)(readyAt + 5 + AllocationGuideState.RecordingDuration - Time.unscaledTimeAsDouble)));
                Debug.Log("Allocation guide recording ended");
            }
            Destroy(gameObject);
        }

        void Fail(Exception error)
        {
            Debug.LogException(error);
            failed = true;
            if (smoke) Application.Quit(1);
        }

        void OnDestroy()
        {
            Active = false;
            if (selectedFrame != null) { selectedFrame.Release(); Destroy(selectedFrame); }
            if (referenceFrame != null) { referenceFrame.Release(); Destroy(referenceFrame); }
        }
    }
}
