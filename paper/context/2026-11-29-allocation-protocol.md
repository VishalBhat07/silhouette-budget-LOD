# Phase 1 research protocol

Recorded 2026-11-29. Baseline revision `5adf1fe`, Unity `6000.6.9f1`.

## Question and hypothesis

Can an object-specific blend of nearby-view silhouette errors and the all-view average reduce rendered shape error under a hard triangle cap? The hypothesis is that some mesh levels benefit from directional evidence and others benefit from the average. The candidate contribution is the use of held-out baked directions to calibrate that blend per mesh family and level, followed by a test of whether the calibration improves discrete scene-wide allocations.

## Related work

| Work | Input metric | Budget and decision | Evaluation and relation to this study |
|---|---|---|---|
| Funkhouser and Séquin, 1993 | Heuristic visual benefit and estimated rendering cost | Choose object LODs and rendering algorithms under a target frame time | Interactive architectural walkthroughs assess frame-rate consistency. Establishes budgeted benefit/cost selection. [Paper](https://gfx.cs.princeton.edu/gfx/pubs/Funkhouser_1993_ADA/index.php) |
| Hoppe, 1997 | Screen-space geometric error, viewing frustum and orientation | Refine or coarsen a progressive mesh under a view-dependent tolerance with frame-rate regulation | Real-time refinement and smooth mesh transitions on several models. Establishes viewpoint-based refinement. [Paper](https://hhoppe.com/vdrpm.pdf) |
| Lindstrom and Turk, 2000 | Rendered image differences aggregated across sample viewpoints | Guide mesh simplification toward target face counts | Demonstrates effects on silhouettes, hidden surfaces, texture and shading. Closest precedent here for measuring image error across a set of sample views. [Paper](https://faculty.cc.gatech.edu/~turk/my_papers/image_simp_tog2000.pdf) |
| Sander et al., 2000 | Difference in silhouette under mesh simplification | Clip a coarse enclosing mesh using extracted silhouettes | Demonstrates silhouette preservation on simplified models. Establishes silhouettes as an explicit quality target. [Paper](https://cs.harvard.edu/~sjg/papers/silclip.pdf) |

The targeted search combined view-dependent LOD, sampled-view error interpolation, silhouette metrics and calibration. The papers above establish the ingredients. The search did not identify a direct match for the per-family, per-level blend fitted to hidden directions. This is a preliminary related-work result. Extend the search through citations of the closest papers before submission.

## Fixed data split

- **Calibration.** Use the original baked directions in the existing silhouette tables. Remove the held-out direction from both estimates for each prediction. Fit one coefficient per family and level, constrained to the interval from zero to one. Save the coefficients and hashes of the bake inputs.
- **Development.** Use the existing expanded workbench routes in both layouts, the existing dock routes, and the Stage D cockpit and chase captures. The 2.94%, 4.34% and 6.40% dock observations came from this pool. Use the bank pose for demo development.
- **Final workbench.** Use both existing layouts. Take each trace in `Experiments/expanded-replay-config.json`, add 37° to both yaw endpoints, use 24 equally spaced poses including the endpoints, and preserve radius, height, gaze target and field of view. Render at the original 1280 × 720 resolution.
- **Final dock.** Use the three gaze targets in `SalvageStudy.cs`. Move between each existing pair of endpoints with 24 equally spaced samples including the endpoints. Add (+0.6, +0.25, −0.4) metres to both camera endpoints. Freeze the default loaded dock state before capturing.
- **Final flight.** Start each run from a fresh flight scene. Apply a camera-local translation of (+0.12, +0.08, 0) metres in cockpit and (−1.0, +0.65, 0) metres in chase after each deterministic flight pose is set, with orientation held as computed by the rig. Sample 181 poses from 0 to 7.5 seconds at 24 Hz. Capture both views and a separate run that cuts from cockpit to chase at frame 104. Archive resolved transforms. Treat the cut as its own descriptive test since it shares poses with the two other routes.
- **Scope of generalization.** The main study tests unseen camera poses on the existing assets. Any future unseen-family experiment reports separately how its bake and weights were obtained.

## Comparison and decision rules

Use caps of 4,064, 6,400 and 10,300 for the workbench, 16,000, 24,000, 40,000 and 64,000 for the dock, and 32,000, 64,000 and 112,000 for flight. Use the same available mesh levels and greedy selector for Screen Size, View Average, Directional Silhouette, three-nearest interpolation, the fixed half-and-half blend and the learned blend. Use common exact costs on a small fixture and report Unity LODGroup separately at comparable spend.

Measure mean per-object silhouette error against reference masks from the finest meshes, then average objects within each pose and poses within each route. Use reference objects with at least 16 visible pixels and report smaller masks and false exposures separately. Include scene occluders in both renders. Match identical poses at the same cap when the absolute difference in actual spend divided by the larger spend is at most 2%. Report counts and coverage, and publish all equal-cap results. Show paired differences by route and budget. Treat routes rather than frames as the units when summarizing uncertainty.

Advance from Phase 2 if the learned policy cuts rendered error against the strongest simple development baseline on spend-matched poses. If the difference is weak or coverage is thin, bring the decision to the phase review. Keep final test renders and scores closed until the policy and benchmark code are frozen. Record failures, saturated caps, and cases where prediction improves while the allocation stays the same.

## Runtime budget and test machine

The final timing target is the workspace Ubuntu 24.04 laptop with an Intel Core i5-1135G7, running a non-development windowed Linux player at 1280 × 720. Use the same active GPU, driver, graphics API and power mode for all policies. Record those values from the first successful rendered run and use the same configuration thereafter. NVIDIA telemetry was unavailable during Phase 1, so GPU identity and GPU timing must be confirmed from the player.

The archived Apple M2 bench regenerated byte-for-byte from the raw timing run. At 6,400 triangles, the existing selector's highest reported p95 across the three policies and two layouts was 41.2 µs. The archive establishes the order of magnitude. The Linux comparison will measure every method together and uses a prospective ceiling of **100 µs additional p95 selector time over Directional Silhouette** per layout and cap, about 0.6% of a 60 Hz frame budget. This is a project target, not a measured Linux result. Record CPU selection and mesh-update time, wall/CPU/GPU frame time as available, lookup bytes, managed allocations, bake time and calibration time. Run warm-up and five interleaved repeats, with image capture and HUD disabled. [Timing archive](../../../Reports/standalone-timing.md)
