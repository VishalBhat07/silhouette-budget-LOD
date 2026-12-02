# How silhouette-guided allocation works

Orbital Salvage uses a shared triangle cap for selected mechanical parts. Each part has four prebuilt mesh levels. The allocator tries to spend the available triangles where an upgrade is expected to preserve the most visible shape.

## From baked masks to runtime selection

1. **Bake silhouette errors.** Render each mesh level and the full-detail mesh from sampled directions. Store the proportion of silhouette pixels on which the masks disagree. Each instance shares the bake for its mesh family. [Workbench baker](../SilhouetteWorkbench/Assets/Workbench/Editor/SilhouetteBaker.cs) · [Salvage mesh generator](../Tools/generate_salvage_meshes.py)
2. **Score candidate levels.** Screen Size uses projected height and triangle reduction. View Average uses the mean baked error. Directional Silhouette uses the nearest view, and Three Nearest interpolates the three nearest views. Fixed Blend gives the mean and interpolation equal weight. Learned Blend fits one weight per family and level by withholding each baked direction in turn. The fit uses the stored measurements. [Policy implementation](../SilhouetteWorkbench/Assets/Workbench/Runtime/PartLods.cs)
3. **Allocate and apply meshes.** The controller checks which managed parts are eligible at the current camera pose. The selector starts with the coarsest meshes, repeatedly picks the affordable upgrade with the greatest score improvement per extra triangle, and stops when no positive upgrade fits. The controller then applies the selections. [Controller](../SilhouetteWorkbench/Assets/Workbench/Runtime/WorkbenchController.cs) · [Selector](../SilhouetteWorkbench/Assets/Workbench/Runtime/LodSelector.cs)

## What runs in the demo and in the benchmark

| Where | What it does |
| --- | --- |
| **Playable guides** | Shuttle and dock comparisons switch among Screen Size, View Average, Three Nearest, and Learned Blend. They show live triangle spend and matched part close-ups with full-detail references. [Shuttle guide](../SilhouetteWorkbench/Assets/Workbench/Demo/AllocationGuide.cs) · [Dock guide](../SilhouetteWorkbench/Assets/Workbench/Demo/DockComparison.cs) |
| **Quality replay** | Tests all six policies on fixed workbench, dock, and flight routes. It renders each assignment and a full-detail reference from the same camera pose. The workbench also includes an exact-cost solver and a native Unity LODGroup control. [Quality replay](../SilhouetteWorkbench/Assets/Workbench/Editor/AllocationQualityReplay.cs) · [Exact-cost solver](../SilhouetteWorkbench/Assets/Workbench/Editor/ExactCostLod.cs) |
| **Standalone timing** | Replays the workbench conditions with capture and HUD work disabled. It times mesh selection and application separately and records CPU and GPU frame samples. [Timing runner](../SilhouetteWorkbench/Assets/Workbench/Runtime/LockedStandaloneTiming.cs) |

## How the analysis supports the paper

The quality analyzer computes silhouette error over parts with at least 16 visible pixels in the full-detail reference. It reports outcomes under the same cap for all poses. To compare policies at similar actual spend, it pairs the same pose and cap only when the triangle-count difference is within 2% of the larger count. It also checks that the timing player reproduced the workbench quality capture's mesh choices and actual spend. [Analysis code](../Tools/analyze_locked_allocation.py) · [Results source map](../paper/RESULTS_SOURCES.md)

Learned Blend gave the lowest pooled workbench silhouette error and improved on Fixed Blend and Three Nearest in the spend-matched comparisons for the three main scene groups. View Average gave lower error than Learned Blend in the dock and main flight. Timing results come from the standalone workbench on one laptop. [Paper](../paper/main.pdf) · [Run the demo and analysis](../README.md#run-the-orbital-salvage-presentation-demo)
