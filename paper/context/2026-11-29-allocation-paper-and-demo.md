# Allocating a Triangle Budget Across Objects — paper and demo plan

**Goal.** Determine when measuring shape loss helps a renderer distribute triangles across mechanical parts, and how much knowing the current viewing direction adds. Hold the greedy allocation rule fixed while varying the information it uses to predict the benefit of an upgrade.

**Deliverables.** A research paper draft with reproducible measurements and a playable Orbital Salvage demo that lets a viewer inspect the same allocation decision. Each phase below ends with evidence to review before proceeding.

## Research question

When the current camera falls between baked directions, can a four-level mesh allocator predict which upgrade will preserve the most visible detail per triangle? The dock sweep gives a reason to investigate. At a 24,000 cap, mean silhouette error was 2.94% for View Average, 4.34% for Screen Size and 6.40% for Directional Silhouette. Actual spends differed. The existing bake and layouts have already informed the design, so reserve new routes for final testing.

## Selected method and possible follow-up studies

1. **Selected for this study — Reliability-Weighted Silhouette LOD.** Blend the mean loss with a directional prediction according to how well the baked views predict held-out directions for each asset and level. Expected benefit is avoiding costly upgrades suggested by an unreliable nearest view. Primary scope is static quality at a fixed triangle budget.
2. **Possible extension — contour distance with a switch penalty.** Estimate the screen-pixel displacement of silhouettes and internal openings from the finest mesh. Add a penalty for changing levels proportional to the contour displacement between the old and new meshes at the same camera pose. Evaluate static detail and popping separately. Strongest extension if switching dominates on slow traces. A penalty can delay necessary upgrades. Reset history at a hard camera cut.
3. **Possible extension — visibility-weighted allocation.** Weight predicted upgrade benefits by a lagged estimate of visible coverage from a coarse depth buffer. Validate against independently rendered full-resolution object IDs. This targets clutter and the cockpit frame. Measure GPU and synchronization cost, stale visibility after cuts, and false exposure when a coarse occluder opens a gap.

## First experiment

For each object and candidate level, average the three nearest directional errors with inverse angular-distance weights. Use the exact sample at zero distance. Blend that prediction with the all-view mean. Fit one blend weight per asset and level using out-of-fold squared prediction error on baked directions, constrain it to [0,1], and fall back to the mean when data provide no directional signal. Keep the finest-level error at zero. Use separate, freshly rendered perspective views as ground truth. Track angular distance and disagreement among neighbors as diagnostics. Make a more complex per-pose confidence model conditional on an observed residual pattern.

Keep the existing greedy allocator. Rank affordable upgrades by predicted loss reduction per extra triangle. First compare mean, nearest, three-view interpolation and the calibrated blend with the same allocator. A fixed 50/50 blend is a cheap control. Test whether better predictions actually improve allocation by measuring the ranking of upgrade gains and the rendered quality of the chosen assignment.

## Phased task checklist

### Phase 1 — Define the claim and start the paper

- [x] Write the research question and related-work table. For each closest paper, record its input metric, budget, decision rule and evaluation. Check specifically for earlier work learning per-asset reliability across sampled views.
- [x] Freeze development and final test routes, budget caps, matching rule and test machine. Regenerate the archived selector baseline and register a timing ceiling before tuning. Capture the same-host Linux baseline alongside candidate timings in Phase 4.
- [x] Start the paper draft with introduction, related work, method, experiment design, results and limitations. Label the proposed benefit as a hypothesis.
- **Review output:** a dated protocol, initial draft and a precise description of the candidate contribution.

Artifacts are the [frozen protocol](2026-11-29-allocation-protocol.md) and [paper draft](../../../Reports/reliability-weighted-lod-draft.md).

### Phase 2 — Test the idea offline

- [x] Use the stored silhouette tables. Hide each direction in turn and exclude it from both the nearby-view estimate and the all-view average. Fit the reliability weights on these calibration predictions.
- [x] Evaluate on separate development poses with actual perspective renders. Compare nearest view, all-view mean, three-nearest interpolation, a fixed 50/50 blend and the learned blend.
- [x] Record prediction error, upgrade rankings and actual rendered error after the allocator chooses its meshes. Show one changed decision and one case where changing the estimate has no effect.
- **Decision:** proceed with the fourth policy if it improves rendered quality over the strongest simple baseline on development routes at comparable spend. If the result is weak, document it and review the simpler baseline before building demo controls.

**Phase 2 result.** The gain over plain three-view interpolation was weak at comparable spend. Review the [development results](../../../Reports/reliability-development.md) before choosing a direction for Unity integration.

### Phase 3 — Integrate the method selected for the Unity demo

- [x] Select Three Nearest for the playable demo at the Phase 2 review. Learned Blend lowered mean silhouette error by 0.017 percentage points over 211 spend-matched development pairs. Three Nearest is simpler to explain and had lower prediction error and better upgrade ranking agreement. Both remain in the paper comparison.
- [x] Add Three Nearest to the policy enum and scoring in `PartLods.cs`. Use the existing controller, selector and upgrade priority of predicted error reduction per additional triangle.
- [x] Weight up to three baked views by inverse angular distance. Use the stored value at an exact view and preserve bake order for ties.
- [x] Verify exact sampled views, zero finest-level error, stable ties, deterministic replay and budget feasibility.
- **Review output.** In the Unity Edit Mode Test Runner, run `ThreeNearestReproducesTheOfflineClutterDollyDecision`. It replays `InspectionClutter`, dolly frame 0, with a 4,064-triangle cap. Three Nearest reproduces all eight offline mesh levels and spends 3,904 triangles. All 29 Edit Mode and 6 Play Mode tests passed, including `FlightHardwareHasFourMeasuredLevelsAndFitsEveryPilotCap`.

### Phase 4 — Run the locked quality and timing benchmarks

- [x] Capture all 759 frozen workbench, dock and flight poses, including the camera cut. Record all-coarse and all-fine anchors and all three flight caps. All 14,094 greedy selections fit their caps.
- [x] Compare the six policies and include the workbench exact-cost and native Unity LODGroup controls. Report matched-spend coverage, ties and regressions.
- [x] Measure timing in a separate non-development Linux player across five interleaved repeats. Verify all 12,960 standalone selections against the quality capture. Three Nearest exceeded the registered selector timing ceiling in three of six layout and cap conditions.
- **Review output.** See the [benchmark report and reproduction commands](../../../Reports/locked-allocation-benchmarks.md) for the raw data, summary tables and figures.

### Phase 5 — Show what changes when the policy changes

- [x] Add Three Nearest to the dock and flight comparison controls. Keep the flight camera keys and show active policy, cap, actual spend and selected LOD.
- [x] Use the measured 32,000-triangle chase shot at the shuttle bank. At a fixed camera, verify the port engine cage and aperture coolant LOD trade and show matching full-detail reference crops.
- [x] Replay the same flight with pause, scrub and cap controls. Show the 112,000-cap cockpit tie and retain the 32,000-cap cockpit reversal with an offline mask-error label.
- **Review output.** The [demo report](../../../Reports/guided-allocation-demo.md) documents the development captures, manual player checks and 90-second fallback from the verified Linux build.

### Phase 6 — Finish the paper and reproduce the demo

- [x] Complete the results and limitations using the held-out routes. Report where the learned blend changed allocations, where it improved visible quality within the selector ceiling and where simpler policies led.
- [x] Package the frozen settings, data, analysis code and reviewed build. A separate operator on the same laptop reproduced both figures and verified the demo opening, identical allocation and free-dock handoff.
- **Review output.** The [reproduction guide](../../../Reports/allocation-reproduction.md) links the paper, reviewed player instructions, recorded walkthrough and evidence-backed claims.

## Metrics and decision

Primary endpoint is mean visible-object mask error (1 − IoU) on identical held-out poses with comparable actual spend. Predeclare the 2% spend-matching rule and report coverage plus all-frame equal-cap results. Use common exact costs on the small fixture. Compute p95 symmetric contour distance in pixels, same-pose transition mask change, switches per object-second and shaded-image differences as secondary outcomes. Specify empty masks, tiny objects and false exposure according to the existing replay protocol. Report paired effects per route and by family. Adjacent frames share geometry and motion, so treat routes as sampling units and use descriptive ranges if there are too few independent routes for intervals.

Record actual triangles, unused budget and overspends per frame. Measure CPU selection and mesh-apply time separately in microseconds. Report CPU and GPU frame times separately in milliseconds, using medians and p95 values to expose slow frames. Record lookup bytes per asset, allocated bytes per frame, and offline bake and calibration time in seconds. These timings measure rendering and selection. An input-to-display latency claim would require a separate end-to-end measurement. Collect energy per replay only with supported telemetry and repeated fixed-work runs. Publish whether the quality advantage survives comparison with the strongest baseline, respects the registered timing ceiling and persists on new routes. Report ties, regressions and saturated caps explicitly.

## Deliverables and scope choices

**Paper.** Working title: *Allocating a Triangle Budget Across Objects: When Does View Direction Improve Silhouette Detail?* Use the workbench for controlled comparisons and the held-out dock and flight routes to evaluate the same decisions during play.

| Comparison | Question answered |
|---|---|
| Screen Size vs. View Average | Does knowing each mesh’s average outline loss improve on projected size alone? |
| View Average vs. Directional Silhouette and Three Nearest | How much does the current angle add, using one nearby view or three? |
| Three Nearest vs. Learned Blend, with Fixed Blend as a control | Does learning how strongly to trust nearby views improve on plain interpolation, and does fitting the weight help beyond a fixed mix? |

Write the abstract around the allocation decision, shared rule, tested scenes and budgets, and measured effect of each comparison on held-out routes at comparable spend. Include a tie or reversal where observed and state the asset and hardware limits. Report runtime and popping as secondary outcomes.

**Demo.** Open Orbital Salvage with a 90-second guided comparison drawn from development routes. Use the same sequence for the fallback recording.

| Time | Viewer action and evidence |
|---|---|
| 0–20 s | Start paused on the verified opening pose. Show the full scene, matching crops of the two affected parts and the full-detail reference. |
| 20–50 s | Switch between Screen Size, View Average and the selected directional method at a locked camera and budget. Highlight which part gains detail and which gives it up. Show selected levels and actual triangles used alongside the cap for each policy. |
| 50–70 s | Scrub identical motion under each policy. Pause where a measured difference is visible, such as an opening or a gear tooth. Label offline quality measurements. |
| 70–90 s | Show a second measured pose or cap where the compared policies choose identical meshes. Then hand control to the viewer for free dock exploration, shuttle flight and live budget changes. |

**Prior work.** Constrained benefit/cost allocation is established in [Funkhouser and Séquin](https://gfx.cs.princeton.edu/gfx/pubs/Funkhouser_1993_ADA/index.php). Screen-space refinement and temporal coherence appear in [Hoppe](https://hhoppe.com/vdrpm.pdf). Explicit silhouette preservation appears in [Sander and colleagues](https://cs.harvard.edu/~sjg/papers/silclip.pdf). These motivate the baselines. Establishing originality of the calibrated estimator requires a targeted literature review before submission.
