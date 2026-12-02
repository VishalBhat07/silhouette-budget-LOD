using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Workbench.Demo;
using Object = UnityEngine.Object;

namespace Workbench
{
    internal sealed class AllocationSalvageRoutes
    {
        const string DockScene = "Assets/Workbench/Scenes/OrbitalSalvage.unity";
        const int DockSamples = 24;
        const int FlightRate = 24;
        const int CutFrame = 104;
        const float Aspect = 16f / 9f;

        static readonly Vector3 DockOffset = new(.6f, .25f, -.4f);
        static readonly Vector3 CockpitOffset = new(.12f, .08f, 0);
        static readonly Vector3 ChaseOffset = new(-1f, .65f, 0);
        static readonly string[] FlightRoutes = { "flight-cockpit", "flight-chase", "flight-cut" };

        static AllocationSalvageRoutes active;

        readonly Action<string, int, Camera, WorkbenchController> capture;
        readonly Action<Exception> finished;
        readonly string scenePath;
        readonly SceneAsset previousStartScene = EditorSceneManager.playModeStartScene;
        readonly bool previousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        readonly EnterPlayModeOptions previousOptions = EditorSettings.enterPlayModeOptions;
        AsyncOperation sceneLoad;
        double readyDeadline;
        int flightRoute;
        SceneHandle previousFlightSceneHandle;
        bool ranRoutes;
        Exception failure;

        AllocationSalvageRoutes(string scope, Action<string, int, Camera, WorkbenchController> capture,
            Action<Exception> finished)
        {
            this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
            this.finished = finished ?? throw new ArgumentNullException(nameof(finished));
            scenePath = scope switch
            {
                "dock" => DockScene,
                "flight" => FlightScene.Path,
                _ => throw new ArgumentException("Expected dock or flight.", nameof(scope))
            };
        }

        internal static void Visit(string scope, Action<string, int, Camera, WorkbenchController> capture,
            Action<Exception> finished)
        {
            if (active != null || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Start allocation salvage capture from Edit Mode.");

            var run = new AllocationSalvageRoutes(scope, capture, finished);
            var start = AssetDatabase.LoadAssetAtPath<SceneAsset>(run.scenePath);
            if (start == null) throw new InvalidOperationException($"Missing capture scene {run.scenePath}.");
            active = run;
            try
            {
                // Keep the output callbacks across Play Mode while fully reloading the scene.
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSceneManager.playModeStartScene = start;
                EditorApplication.playModeStateChanged += run.OnPlayModeChanged;
                EditorApplication.EnterPlaymode();
            }
            catch
            {
                run.RestoreEditor();
                throw;
            }
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                readyDeadline = EditorApplication.timeSinceStartup + 60;
                EditorApplication.update += Tick;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                RestoreEditor();
                if (!ranRoutes && failure == null)
                    failure = new InvalidOperationException("Play Mode ended before all salvage routes were captured.");
                EditorApplication.delayCall += () => finished(failure);
            }
        }

        void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            try
            {
                if (EditorApplication.timeSinceStartup > readyDeadline)
                    throw new TimeoutException($"Capture scene did not initialize: {scenePath}.");
                var scene = SceneManager.GetActiveScene();
                if (scene.path != scenePath || (sceneLoad != null && !sceneLoad.isDone))
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }

                if (scenePath == DockScene)
                {
                    var mission = Require<SalvageMission>();
                    if (mission.Player == null)
                    {
                        // The mission creates its runtime occluders in Start.
                        EditorApplication.QueuePlayerLoopUpdate();
                        return;
                    }
                    VisitDock(mission);
                }
                else
                {
                    if (flightRoute > 0 && scene.handle == previousFlightSceneHandle)
                        throw new InvalidOperationException("Flight did not reload for the next route.");
                    previousFlightSceneHandle = scene.handle;
                    VisitFlight(Require<SalvageFlight>(), flightRoute);
                    if (++flightRoute < FlightRoutes.Length)
                    {
                        sceneLoad = EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath,
                            new LoadSceneParameters(LoadSceneMode.Single));
                        if (sceneLoad == null)
                            throw new InvalidOperationException($"Could not reload {scenePath}.");
                        readyDeadline = EditorApplication.timeSinceStartup + 60;
                        return;
                    }
                }
                ranRoutes = true;
            }
            catch (Exception error)
            {
                failure = error;
            }

            EditorApplication.update -= Tick;
            EditorApplication.ExitPlaymode();
        }

        void RestoreEditor()
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorSceneManager.playModeStartScene = previousStartScene;
            EditorSettings.enterPlayModeOptions = previousOptions;
            EditorSettings.enterPlayModeOptionsEnabled = previousOptionsEnabled;
            active = null;
        }

        void VisitDock(SalvageMission mission)
        {
            var camera = mission.GetComponent<Camera>();
            var controller = Require<WorkbenchController>();
            controller.enabled = false;
            camera.aspect = Aspect;

            // Restore the load-time actor positions and idle sample independent of Start timing.
            mission.RestartMission();
            var animation = mission.Player.GetComponentInChildren<Animation>();
            if (animation != null)
            {
                foreach (AnimationState state in animation) state.time = 0;
                animation.Sample();
            }
            mission.SetFrozen(true);
            mission.enabled = false;

            for (int segment = 0; segment < SalvageStudy.Segments.Length; segment++)
            {
                var leg = SalvageStudy.Segments[segment];
                var route = $"dock-{segment}";
                for (int frame = 0; frame < DockSamples; frame++)
                {
                    camera.transform.position = Vector3.Lerp(leg.start, leg.end, frame / (DockSamples - 1f))
                        + DockOffset;
                    camera.transform.LookAt(leg.target);
                    capture(route, frame, camera, controller);
                }
            }
        }

        void VisitFlight(SalvageFlight flight, int route)
        {
            flight.Playing = false;
            flight.enabled = false;
            var controller = flight.FlightLods;
            controller.enabled = false;
            var cockpit = flight.CockpitCamera;
            var chase = flight.ChaseCamera;
            cockpit.aspect = chase.aspect = Aspect;
            var cockpitPosition = cockpit.transform.localPosition;
            int samples = Mathf.RoundToInt(SalvageFlight.Duration * FlightRate) + 1;
            for (int frame = 0; frame < samples; frame++)
            {
                bool chaseView = route == 1 || (route == 2 && frame >= CutFrame);
                flight.SetView(chaseView ? 1 : 0);
                cockpit.transform.localPosition = cockpitPosition;
                flight.SetClock(frame / (float)FlightRate);
                var camera = chaseView ? chase : cockpit;
                camera.transform.position += camera.transform.rotation * (chaseView ? ChaseOffset : CockpitOffset);
                capture(FlightRoutes[route], frame, camera, controller);
            }
        }

        static T Require<T>() where T : Component
        {
            var component = Object.FindAnyObjectByType<T>();
            if (component == null) throw new InvalidOperationException($"Capture scene has no {typeof(T).Name}.");
            return component;
        }
    }
}
