# Locked allocation benchmarks

Phase 4 uses the held-out routes, budgets, and spend matching from the [frozen protocol](../paper/context/2026-11-29-allocation-protocol.md). The six measured policies share the greedy selector. The exact-cost and Unity LODGroup controls use the held-out workbench poses.

## Held-out quality

All 14,094 greedy decisions across 759 camera poses stayed within budget. View Average improved mean silhouette error over Screen Size in all three scene families at comparable spend. Three Nearest improved over View Average on the workbench by 0.250 percentage points. It raised mean error on the dock by 0.300 points and on the main flight routes by 0.383 points.

Learned Blend improved over Three Nearest by 0.266 points on the workbench, 0.223 in the dock and 0.127 on the main flight routes. At identical workbench costs, the mean improvement was 0.077 points. On the camera-cut route, 477 of 479 spend-matched comparisons tied and two favored Three Nearest. The cut shares poses with the two main flight routes and is reported separately.

Unity LODGroup matched Three Nearest within the 2% spend tolerance at five of 432 workbench pose and cap pairs. This coverage supports only a descriptive engine comparison.

[Full quality tables](../paper/data/allocation-benchmarks/quality.md) · [Quality versus actual spend](../paper/data/allocation-benchmarks/quality-versus-spend.svg)

## Standalone timing

The Linux player recorded 12,960 selections across both workbench layouts, three caps and five interleaved repeats. Every recorded spend and mesh assignment matched the quality capture. Unity returned 11,520 CPU frame timings and 11,393 GPU frame timings asynchronously. The camera update, selector and mesh application allocated zero managed bytes on the measured thread during those selections.

Three Nearest added 75.9–114.6 µs of p95 selector time over Directional Silhouette and exceeded the registered 100 µs ceiling in three of six layout and cap conditions. Learned Blend added 69.1–104.8 µs and exceeded the ceiling in one condition. These results measure the current implementations on one laptop. The standalone run used Vulkan on the GeForce MX450 in the laptop's low-power profile on AC. The editor quality run used OpenGLCore on the Intel Iris Xe. Each run kept its graphics configuration fixed across policies.

[Full timing tables](../paper/data/allocation-benchmarks/timing.md) · [Selector timing versus the registered ceiling](../paper/data/allocation-benchmarks/selector-timing.svg)

The eight-family workbench repeat bake took 10.56 s across both bake commands in a disposable editor copy. The original frozen tables were used for quality and timing. The standalone player calibrated their eight families in 7.30 ms.

## Reproduce

To check the saved results, run the final analysis command against the existing CSVs. It verifies route coverage, budget accounting, the interleaved timing order, and the equality of every recorded workbench selection across the two runs.

Run from the repository root with Unity 6000.6.9f1 and Linux Build Support installed. Set `UNITY_EDITOR` to that editor's executable. Use a rendered desktop and close any editor using the same project before the batch commands.

```bash
mkdir -p Results

"$UNITY_EDITOR" -batchmode -force-glcore \
  -projectPath "$PWD/SilhouetteWorkbench" \
  -executeMethod Workbench.AllocationQualityReplay.Run \
  -logFile "$PWD/Results/allocation-quality.log"

"$UNITY_EDITOR" -batchmode -quit \
  -projectPath "$PWD/SilhouetteWorkbench" \
  -executeMethod Workbench.BuildTimingPlayer.BuildLockedLinux \
  -logFile "$PWD/Results/allocation-timing-build.log"

Results/locked-timing-player/SilhouetteTiming.x86_64 -force-vulkan \
  --workbench-locked-timing "$PWD/Results/allocation-timing" \
  "$PWD/Experiments/expanded-replay-config.json" \
  -logFile "$PWD/Results/allocation-timing-player.log"

python3 Tools/analyze_locked_allocation.py \
  --quality Results/allocation-quality --timing Results/allocation-timing \
  --out Results/allocation-benchmarks --figures
```

The quality runner exits after writing all three scopes. To rerun one scope, add `-allocation-quality-scope workbench`, `dock`, or `flight`. Add `-allocation-quality-smoke` to exercise the pipeline with a small subset written to a separate directory. Omit `-quit` for quality because the dock and flight scenes initialize in Play Mode. The analysis command requires Matplotlib only for `--figures`.

## Measurement details

- Mask error is measured at 1280×720 in the workbench, 640×360 in the dock and 1600×900 in flight. Each route uses one resolution for every policy. The ID pass retains depth-writing geometry and treats alpha-test surfaces as solid meshes. The shaded comparison uses the scene camera and materials.
- Contour and shaded comparisons use the first, middle and last pose of each route plus frames 103 and 104 of the cut. Empty mask pairs have no contour score. The shaded metric is mean absolute RGB channel difference normalized to the interval from 0 to 1.
- On the workbench, exact-cost selection uses the shared reachable triangle count nearest to each requested cap. This separate control can land slightly above the nominal cap. The native LODGroup control chooses the nearest observed native spend among the frozen threshold multipliers for each paired pose. It uses the same 2% rule.
- Standalone timing covers both workbench layouts at the three frozen caps, with five interleaved repeats. Per-frame allocations cover camera pose updates, selection, and mesh application on the active thread. Unity's CPU and GPU timing samples are asynchronous. The selectors' p95 comparisons use Directional Silhouette as the same-layout, same-cap baseline.
