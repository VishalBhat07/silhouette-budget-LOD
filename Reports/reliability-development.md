# Phase 2 development results

The learned blend produced slightly lower rendered error overall, but its advantage dropped to **0.017 percentage points** at comparable spend versus three-view interpolation. Most of that gain came from the constrained clutter layout. Three-view interpolation predicted single-part errors more accurately and ranked upgrades better. This is a weak result for adding the learned policy across the game. Pause at the Phase 2 review before choosing a direction for runtime integration.

Unity 6000.6.9f1 rendered both expanded workbench layouts on Mesa Intel Iris Xe with OpenGLCore. The run covered 36 development poses per layout, three caps and six policies. All 1,296 allocation decisions respected their cap. The final test routes, dock and flight were outside the scope of this first experiment.

Calibration excluded each hidden direction from both predictions, fitted one coefficient per asset and LOD and recorded the bake hashes. The separated and clutter layouts produced identical calibration CSVs. For the prediction metrics, each measured upgrade swaps only that part against an all-finest scene. For the allocation metrics, Unity renders every part at its selected level together. The ranking percentage compares upgrade pairs by error reduction per triangle within each pose, omitting measured ties and counting predicted ties as half. Reported error is mean per-pose visible-object mask error with a minimum 16 reference pixels.

Positive matched gain favors the learned policy. Matches use the same layout, camera pose and cap, with actual spend within 2% of the larger spend. Frames are correlated and these descriptive results come from two development layouts.

## Prediction and upgrade ranking

| Predictor | Mean absolute error (pp) | Upgrade ranking agreement |
|---|---:|---:|
| ViewAverage | 1.476 | 92.32% |
| Silhouette | 1.095 | 92.94% |
| ThreeNearest | 1.069 | 93.51% |
| FixedBlend | 1.231 | 93.30% |
| LearnedBlend | 1.240 | 92.76% |

## Allocated render quality

| Policy | Equal-cap mean error | Mean spend | Matched poses vs learned | Learned gain (pp) |
|---|---:|---:|---:|---:|
| ScreenSize | 6.794% | 6892.6 | 54/216 | +2.917 |
| ViewAverage | 1.392% | 6717.3 | 216/216 | +0.203 |
| Silhouette | 1.428% | 6727.0 | 208/216 | +0.200 |
| ThreeNearest | 1.233% | 6733.0 | 211/216 | +0.017 |
| FixedBlend | 1.373% | 6720.8 | 209/216 | +0.162 |
| LearnedBlend | 1.189% | 6717.3 | 216/216 | +0.000 |

## Matched comparisons against ThreeNearest

| Layout | Cap | Matched poses | Learned gain (pp) |
|---|---:|---:|---:|
| separated | 4,064 | 36/36 | -0.017 |
| separated | 6,400 | 33/36 | -0.016 |
| separated | 10,300 | 36/36 | -0.000 |
| clutter | 4,064 | 36/36 | +0.117 |
| clutter | 6,400 | 34/36 | +0.019 |
| clutter | 10,300 | 36/36 | -0.001 |

## Allocation examples

The learned blend changed allocations on 96/216 pose/cap pairs relative to three-view interpolation.

- clutter, dolly, frame 0, cap 4,064. ThreeNearest used 3,904 triangles at 3.149% error. LearnedBlend used 3,904 at 2.113%.
  - gear moved from L1 to L0.
  - toolbox moved from L0 to L1.
- clutter, dolly, frame 0, cap 10,300. ThreeNearest used 10,000 triangles at 0.174% error. LearnedBlend used 10,000 at 0.174%.
  - Both selected the same meshes even though the predicted L0 error for embossed_plate moved from 6.04% to 4.13%.

## Reproduce

Run Unity with graphics enabled and call `-executeMethod Workbench.PilotReplay.RunReliabilityDevelopment` from the command line. Supply `-batchmode -quit` and the Unity project path. The replay writes observations, predictions, calibration weights, camera poses, configuration and renderer metadata to `Results/reliability-development/`. Run `python3 Tools/analyze_reliability_development.py Results/reliability-development` to regenerate the tables. The editor experiment uses the existing runtime selector and leaves the candidate policies in the replay.
