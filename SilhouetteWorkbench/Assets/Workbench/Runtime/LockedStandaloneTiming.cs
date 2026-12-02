using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Workbench
{
    public sealed class LockedStandaloneTiming : MonoBehaviour
    {
        public const string Flag = "--workbench-locked-timing";
        const int FrameTimingGuard = 8;
        static readonly string[] Scenes = { "InspectionExpanded", "InspectionClutter" };
        static readonly string[] Layouts = { "separated", "clutter" };
        static readonly int[] Caps = { 4064, 6400, 10300 };
        static readonly string[] Policies =
            { "ScreenSize", "Silhouette", "ViewAverage", "ThreeNearest", "FixedBlend", "LearnedBlend" };
        static readonly double MillisecondsPerTick = 1000d / Stopwatch.Frequency;
        string output, source;

        [Serializable]
        sealed class Protocol
        {
            public int width, height, framesPerTrace, warmupFrames, repeats;
            public float verticalFieldOfView, targetY, yawOffset;
            public int[] caps;
            public string[] partIds, policies;
            public ReplayMotion.Trace[] traces;
        }

        [Serializable]
        sealed class EnvironmentReport
        {
            public string unity, buildGuid, os, osRelease, cpu, gpu, graphicsApi, driver, device;
            public string powerMode, powerModeAfter, configSha256;
            public int width, height, vSync, targetFrameRate, qualityLevel, frameTimingGuard;
            public bool development, windowed, frameTimingEnabled;
        }

        struct Sample
        {
            public int repeat, layout, cap, slot, policy, frame, spent;
            public string trace;
            public double selectorMs, swapMs;
            public float frameMs;
            public long allocatedBytes;
        }

        struct FrameTimingSample
        {
            public int repeat, layout, cap, policy;
            public FrameTiming timing;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, Flag);
            if (Application.isEditor || index < 0) return;
            if (index + 2 >= args.Length || Array.IndexOf(args, "--workbench-timing") >= 0)
            {
                Debug.LogError($"{Flag} requires an output directory and the expanded replay config path, with no legacy timing flag.");
                Application.Quit(2);
                return;
            }
            var runner = new GameObject("Locked standalone timing runner");
            DontDestroyOnLoad(runner);
            var timing = runner.AddComponent<LockedStandaloneTiming>();
            timing.output = Path.GetFullPath(args[index + 1]);
            timing.source = Path.GetFullPath(args[index + 2]);
        }

        IEnumerator Start()
        {
            var replay = Run();
            while (true)
            {
                object step;
                try
                {
                    if (!replay.MoveNext()) yield break;
                    step = replay.Current;
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    Application.Quit(2);
                    yield break;
                }
                yield return step;
            }
        }

        IEnumerator Run()
        {
            if (Application.platform != RuntimePlatform.LinuxPlayer || Debug.isDebugBuild ||
                Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Timing requires a rendered, non-development Linux player.");

            var sourceBytes = File.ReadAllBytes(source);
            var config = JsonUtility.FromJson<Protocol>(Encoding.UTF8.GetString(sourceBytes));
            if (config == null || config.width != 1280 || config.height != 720 || !Caps.SequenceEqual(config.caps) ||
                config.partIds.Length != 8 || !config.traces.Select(trace => trace.id)
                    .SequenceEqual(new[] { "high-orbit", "grazing", "dolly" }))
                throw new InvalidOperationException("Expected the expanded workbench replay protocol.");
            config.framesPerTrace = 24;
            config.warmupFrames = 60;
            config.repeats = 5;
            config.yawOffset = 37;
            config.policies = Policies;
            foreach (var trace in config.traces)
            {
                trace.firstYaw += config.yawOffset;
                trace.lastYaw += config.yawOffset;
            }
            var motion = new ReplayMotion
            {
                width = config.width, height = config.height, framesPerTrace = config.framesPerTrace,
                verticalFieldOfView = config.verticalFieldOfView, targetY = config.targetY
            };

            Screen.SetResolution(config.width, config.height, FullScreenMode.Windowed);
            Application.runInBackground = true;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            for (var attempt = 0; attempt < 120 && !AtRequiredResolution(config); attempt++)
                yield return null;
            if (!AtRequiredResolution(config))
                throw new InvalidOperationException($"Expected a {config.width}×{config.height} window; got {Screen.width}×{Screen.height}.");

            var environment = new EnvironmentReport
            {
                unity = Application.unityVersion, buildGuid = Application.buildGUID, os = SystemInfo.operatingSystem,
                osRelease = ReadSystem("/etc/os-release"), cpu = SystemInfo.processorType,
                device = SystemInfo.deviceModel, gpu = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(), driver = SystemInfo.graphicsDeviceVersion,
                width = Screen.width, height = Screen.height, windowed = true,
                vSync = QualitySettings.vSyncCount, targetFrameRate = Application.targetFrameRate,
                qualityLevel = QualitySettings.GetQualityLevel(), development = Debug.isDebugBuild,
                frameTimingEnabled = FrameTimingManager.IsFeatureEnabled(), frameTimingGuard = FrameTimingGuard,
                powerMode = PowerMode()
            };
            using (var hash = SHA256.Create())
                environment.configSha256 = BitConverter.ToString(hash.ComputeHash(sourceBytes)).Replace("-", "").ToLowerInvariant();

            var capacity = config.repeats * Scenes.Length * Caps.Length * Policies.Length *
                config.traces.Length * config.framesPerTrace;
            var samples = new List<Sample>(capacity);
            var selectionRows = new int[capacity * config.partIds.Length];
            var frameTimings = new List<FrameTimingSample>(capacity);
            var latest = new FrameTiming[1];
            ulong lastTimestamp = 0;
            var byFamily = new Dictionary<string, float[]>();
            var lookup = new StringBuilder(
                "family,views,levels,baked_direction_bytes,baked_error_bytes,mean_bytes,blend_mean_bytes,learned_weight_bytes,calibration_seconds\n");
            var selection = new int[config.partIds.Length];
            var weights = new float[selection.Length][];
            for (var repeat = 0; repeat < config.repeats; repeat++)
            for (var layoutSlot = 0; layoutSlot < Layouts.Length; layoutSlot++)
            {
                var layout = (layoutSlot + repeat) % Layouts.Length;
                if (SceneManager.GetActiveScene().name != Scenes[layout])
                    yield return SceneManager.LoadSceneAsync(Scenes[layout]);
                var camera = Camera.main;
                var controller = GameObject.Find("Inspection Parts").GetComponent<WorkbenchController>();
                controller.enabled = false;
                motion.Configure(camera);
                var parts = controller.PrepareEvaluation();
                if (!parts.Select(part => part.Id).SequenceEqual(config.partIds))
                    throw new InvalidOperationException("The timing scene differs from the frozen part list.");

                for (var i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    if (!byFamily.TryGetValue(part.FamilyId, out weights[i]))
                    {
                        var start = Stopwatch.GetTimestamp();
                        weights[i] = part.CalibrateNearbyWeights();
                        var seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
                        byFamily.Add(part.FamilyId, weights[i]);
                        var views = part.BakedViewCount;
                        var levels = weights[i].Length;
                        lookup.Append(FormattableString.Invariant(
                            $"{part.FamilyId},{views},{levels},{3 * views * sizeof(float)},{views * levels * sizeof(float)},{levels * sizeof(float)},{levels * sizeof(double)},{levels * sizeof(float)},{seconds:R}\n"));
                    }
                }

                for (var capSlot = 0; capSlot < Caps.Length; capSlot++)
                {
                    var capIndex = (capSlot + repeat + layout) % Caps.Length;
                    var cap = Caps[capIndex];
                    for (var slot = 0; slot < Policies.Length; slot++)
                    {
                        var policy = (slot + repeat + layout + capIndex) % Policies.Length;
                        for (var frame = 0; frame < config.warmupFrames; frame++)
                        {
                            motion.SetPose(camera, config.traces[0], frame % config.framesPerTrace);
                            Select(controller, camera, policy, cap, selection, weights);
                            controller.ApplySelection(selection);
                            if (environment.frameTimingEnabled) FrameTimingManager.CaptureFrameTimings();
                            yield return null;
                        }

                        var blockFrame = 0;
                        foreach (var trace in config.traces)
                        for (var frame = 0; frame < config.framesPerTrace; frame++, blockFrame++)
                        {
                            var allocationStart = GC.GetAllocatedBytesForCurrentThread();
                            motion.SetPose(camera, trace, frame);
                            var start = Stopwatch.GetTimestamp();
                            var decision = Select(controller, camera, policy, cap, selection, weights);
                            var selected = Stopwatch.GetTimestamp();
                            controller.ApplySelection(selection);
                            var swapped = Stopwatch.GetTimestamp();
                            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
                            if (!decision.Feasible || decision.Spent <= 0 || decision.Spent > cap)
                                throw new InvalidOperationException($"Infeasible timing pose {Layouts[layout]}/{trace.id}/{frame} at {cap}.");

                            Array.Copy(selection, 0, selectionRows, samples.Count * selection.Length, selection.Length);
                            if (environment.frameTimingEnabled) FrameTimingManager.CaptureFrameTimings();
                            yield return null;
                            samples.Add(new Sample
                            {
                                repeat = repeat, layout = layout, cap = cap, slot = slot, policy = policy,
                                trace = trace.id, frame = frame, spent = decision.Spent,
                                selectorMs = (selected - start) * MillisecondsPerTick,
                                swapMs = (swapped - selected) * MillisecondsPerTick,
                                frameMs = Time.unscaledDeltaTime * 1000, allocatedBytes = allocated
                            });
                            // Unity returns delayed timings. Skip the warm-up boundary and report only per block.
                            if (environment.frameTimingEnabled && blockFrame >= FrameTimingGuard &&
                                FrameTimingManager.GetLatestTimings(1, latest) > 0 &&
                                latest[0].frameStartTimestamp > lastTimestamp)
                            {
                                lastTimestamp = latest[0].frameStartTimestamp;
                                if (latest[0].cpuFrameTime > 0 || latest[0].gpuFrameTime > 0)
                                    frameTimings.Add(new FrameTimingSample
                                    {
                                        repeat = repeat, layout = layout, cap = cap, policy = policy, timing = latest[0]
                                    });
                            }
                        }
                    }
                }
            }
            environment.powerModeAfter = PowerMode();
            if (environment.powerMode != environment.powerModeAfter || !AtRequiredResolution(config) ||
                QualitySettings.vSyncCount != 0 || Application.targetFrameRate != -1)
                throw new InvalidOperationException("The timing environment changed within the run.");

            Directory.CreateDirectory(output);
            var rows = new StringBuilder(
                "repeat,layout,cap,slot,policy,trace,frame,spent,selector_ms,swap_ms,frame_ms,allocated_bytes,levels\n");
            for (var i = 0; i < samples.Count; i++)
            {
                var row = samples[i];
                rows.Append(FormattableString.Invariant(
                    $"{row.repeat},{Layouts[row.layout]},{row.cap},{row.slot},{Policies[row.policy]},{row.trace},{row.frame},{row.spent},{row.selectorMs:R},{row.swapMs:R},{row.frameMs:R},{row.allocatedBytes},"));
                for (var part = 0; part < selection.Length; part++)
                {
                    if (part > 0) rows.Append('|');
                    rows.Append(selectionRows[i * selection.Length + part]);
                }
                rows.Append('\n');
            }
            var timingRows = new StringBuilder("repeat,layout,cap,policy,timestamp,cpu_ms,gpu_ms\n");
            foreach (var row in frameTimings)
            {
                timingRows.Append(FormattableString.Invariant(
                    $"{row.repeat},{Layouts[row.layout]},{row.cap},{Policies[row.policy]},{row.timing.frameStartTimestamp},"));
                if (row.timing.cpuFrameTime > 0)
                    timingRows.Append(FormattableString.Invariant($"{row.timing.cpuFrameTime:R}"));
                timingRows.Append(',');
                if (row.timing.gpuFrameTime > 0)
                    timingRows.Append(FormattableString.Invariant($"{row.timing.gpuFrameTime:R}"));
                timingRows.Append('\n');
            }
            File.WriteAllText(Path.Combine(output, "frames.csv"), rows.ToString());
            File.WriteAllText(Path.Combine(output, "gpu.csv"), timingRows.ToString());
            File.WriteAllText(Path.Combine(output, "lookup.csv"), lookup.ToString());
            File.WriteAllText(Path.Combine(output, "config.json"), JsonUtility.ToJson(config, true) + "\n");
            File.WriteAllText(Path.Combine(output, "environment.json"), JsonUtility.ToJson(environment, true) + "\n");
            Debug.Log($"Locked timing complete: {samples.Count} rendered poses, {frameTimings.Count} asynchronous frame timings.");
            Application.Quit();
        }

        static LodSelector.Decision Select(WorkbenchController controller, Camera camera, int policy, int cap,
            int[] selection, float[][] learnedWeights)
        {
            switch (policy)
            {
                case 0: return controller.SelectForPose(camera, LodPolicy.ScreenSize, cap, selection);
                case 1: return controller.SelectForPose(camera, LodPolicy.Silhouette, cap, selection);
                case 2: return controller.SelectForPose(camera, LodPolicy.ViewAverage, cap, selection);
                case 3: return controller.SelectForPose(camera, LodPolicy.ThreeNearest, cap, selection);
                case 4: return controller.SelectBlendForPose(camera, cap, selection);
                case 5: return controller.SelectBlendForPose(camera, cap, selection, learnedWeights);
                default: throw new ArgumentOutOfRangeException(nameof(policy));
            }
        }

        static bool AtRequiredResolution(Protocol config) =>
            Screen.width == config.width && Screen.height == config.height && Screen.fullScreenMode == FullScreenMode.Windowed;

        static string ReadSystem(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : "unavailable";

        static string PowerMode()
        {
            const string profile = "/sys/firmware/acpi/platform_profile";
            const string cpu = "/sys/devices/system/cpu/cpu0/cpufreq";
            var sources = Directory.Exists("/sys/class/power_supply")
                ? Directory.GetDirectories("/sys/class/power_supply").OrderBy(path => path, StringComparer.Ordinal)
                    .Where(path => File.Exists(Path.Combine(path, "online")))
                    .Select(path => $"{Path.GetFileName(path)}={ReadSystem(Path.Combine(path, "online"))}").ToArray()
                : Array.Empty<string>();
            return $"platform={ReadSystem(profile)},governor={ReadSystem(Path.Combine(cpu, "scaling_governor"))}," +
                $"EPP={ReadSystem(Path.Combine(cpu, "energy_performance_preference"))},AC={string.Join("|", sources)}";
        }
    }
}
