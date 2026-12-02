# Allocating a Triangle Budget Across Objects: When Does View Direction Improve Silhouette Detail?

Historical draft. See the [current LaTeX paper](../paper/main.pdf).

The expanded manuscript and its editable LaTeX source are in the [paper folder](../paper/README.md). This Markdown draft is retained as a record of the original analysis.

## Abstract

When several objects compete for a fixed triangle budget, increasing detail on one object can leave another with a coarser mesh. We test which estimates of silhouette loss best guide that trade. Six policies share one greedy allocator and four mesh levels per part. We evaluate them on 759 held-out camera poses across two Unity workbench layouts, a spacecraft dock and a deterministic flight, including a separate camera-cut route. All 14,094 greedy decisions fit their caps. At comparable actual triangle spend, using the average silhouette loss over baked views reduced visible-object mask error relative to projected size by 1.575 percentage points in the workbench, 3.367 in the dock and 1.011 on the main flight routes. Interpolating the three nearest directions improved on that average by 0.250 points in the workbench and raised error by 0.300 in the dock and 0.383 in flight. A blend fitted per mesh family and level improved on three-view interpolation by 0.266, 0.223 and 0.127 points, respectively. It improved the exact-cost workbench result by 0.077 points. View Average still led the learned blend in the dock and main flight, and 477 of 479 matched camera-cut comparisons tied between the two three-view methods. The learned blend exceeded a registered 100 µs added-p95 selector ceiling in one of six workbench conditions on one laptop. These results measure transfer to new camera poses on the same mechanical assets.

## 1. Introduction

A renderer that assigns level of detail (LOD) independently by projected size can spend triangles on a large object whose outline survives simplification while a smaller object's teeth or openings disappear. Given a fixed triangle cap, the allocation problem is to decide which parts to upgrade and by how much. An exploratory dock route in Orbital Salvage motivated three questions. Does measuring silhouette loss improve on a projected-size heuristic? How much does a nearby baked view add to an all-view average? Does fitting the influence of nearby views improve on interpolating or blending them uniformly? [Frozen protocol](../paper/context/2026-11-29-allocation-protocol.md)

We test a per-family, per-level blend of nearby-view and all-view silhouette loss. We fit the blend on hidden baked directions and evaluate the resulting allocations in independent perspective renders. We keep the candidate meshes, triangle costs and greedy decision rule fixed across policies. This lets us trace differences in selected meshes and visible shape to the predictor supplied to the allocator.

## 2. Related work

Funkhouser and Séquin formulated adaptive detail selection in terms of visual benefit and rendering cost under a target frame time. Hoppe developed real-time, view-dependent refinement of progressive meshes using viewing-frustum, orientation and screen-space error criteria. [Funkhouser and Séquin, 1993](https://pixl.cs.princeton.edu/pubs/Funkhouser_1993_ADA/index.php) · [Hoppe, 1997](https://hhoppe.com/vdrpm.pdf)

Lindstrom and Turk used images rendered from multiple sample viewpoints to guide mesh simplification. Sander et al. preserved silhouettes by clipping a coarse hull against contours from the detailed mesh. In this study, sampled image error guides the selection of prebuilt meshes under a common triangle cap. The fitted coefficient controls how strongly each family and mesh level uses nearby views. [Lindstrom and Turk, 2000](https://faculty.cc.gatech.edu/~turk/my_papers/image_simp_tog2000.pdf) · [Sander et al., 2000](https://cs.harvard.edu/~sjg/papers/silclip.pdf) · [Protocol literature comparison](../paper/context/2026-11-29-allocation-protocol.md#related-work)

## 3. Method

Each part offers four levels, from L0 (coarsest) through L3 (finest). Each family has a baked table of silhouette mask errors against the finest mesh. For a binary mask from a candidate mesh and the corresponding reference, loss is one minus intersection over union, or 1 − IoU. The finest level has zero baked loss. The workbench tables contain 32 directions per family. At runtime, the camera-to-part relationship is represented by the object-space direction from the part center to the camera. [Family and level lookup](../paper/data/allocation-benchmarks/timing.md#lookup-payload-and-calibration)

The shared allocator starts with the coarsest mesh for every active part whose bounds intersect the camera frustum. It chooses the affordable upgrade with the largest positive predicted loss reduction divided by its additional triangle cost. An upgrade can skip levels. The process repeats until no affordable positive-gain upgrade remains. Stable part and level order resolve ties. The triangle count covers the selected part meshes. Scene geometry outside this managed set can still occlude them in the reference and candidate renders. [Allocator](../SilhouetteWorkbench/Assets/Workbench/Runtime/LodSelector.cs) · [Camera and part selection](../SilhouetteWorkbench/Assets/Workbench/Runtime/WorkbenchController.cs)

| Policy | Predicted loss for a candidate level |
|---|---|
| Screen Size | Squared projected relative height multiplied by the fraction of finest-level triangles removed |
| View Average | Mean baked loss across all directions |
| Directional Silhouette | Baked loss at the nearest object-space direction |
| Three Nearest | Inverse-angular-distance weighted loss from the three nearest directions |
| Fixed Blend | Equal mixture of Three Nearest and View Average |
| Learned Blend | Mixture of Three Nearest and View Average fitted separately for each family and level |

Three Nearest uses the baked sample directly at effectively zero angular distance and preserves bake order on directional ties. For calibration, hide each baked direction in turn. Let *y* be its measured loss, *a* the mean of the remaining views and *n* the three-view prediction from the remaining views. Fit a single coefficient *w* in the interval [0, 1] to minimize the sum of squared residuals of *a* + *w*(*n* − *a*) against *y*. The unconstrained coefficient is Σ[(*n* − *a*)(*y* − *a*)] / Σ[(*n* − *a*)²], clipped to the interval. A denominator at or below 10⁻¹² gives *w* = 0. The deployed estimator uses all baked directions and the resulting fixed family and level coefficients. [Prediction and calibration implementation](../SilhouetteWorkbench/Assets/Workbench/Runtime/PartLods.cs)

## 4. Evaluation

Calibration used the original baked directions. Development poses were available for implementation decisions and for the guided demo. The locked evaluation used modified camera routes on the same asset families. Workbench yaw endpoints were shifted by 37°, dock camera endpoints were translated, and the flight camera was offset locally in each rig. Flight ran from 0 to 7.5 s at 24 Hz. The cut switches from cockpit to chase at frame 104 and reuses poses from those routes. We report it separately. [Frozen camera transforms and data split](../paper/context/2026-11-29-allocation-protocol.md#fixed-data-split)

| Scene | Routes and poses | Triangle caps | Mask resolution |
|---|---|---|---|
| Workbench | Three routes in each of two layouts, 144 poses | 4,064 / 6,400 / 10,300 | 1280 × 720 |
| Dock | Three routes, 72 poses | 16,000 / 24,000 / 40,000 / 64,000 | 640 × 360 |
| Main flight | Cockpit and chase, 362 poses | 32,000 / 64,000 / 112,000 | 1600 × 900 |
| Flight cut | Cockpit-to-chase, 181 poses | 32,000 / 64,000 / 112,000 | 1600 × 900 |

The primary endpoint is visible-object mask error in a perspective render with scene occluders present. The finest meshes provide reference masks. We average 1 − IoU over objects with at least 16 visible reference pixels, giving each eligible object equal weight within a pose. We count smaller nonempty reference masks and false exposures, where a candidate shows pixels for an object with an empty reference mask, separately. The ID pass retains depth-writing geometry and renders alpha-tested surfaces as solid. [Measurement details](locked-allocation-benchmarks.md#measurement-details)

A pair must use the same pose and cap. It qualifies as spend-matched when the absolute difference in actual triangles is at most 2% of the larger spend. We average gains over matched poses within each route and cap, then give each matched route and cap equal weight in the scene summary. Ranges across those groups describe variation. The reported wins, losses and ties count poses, whose errors are correlated within routes. The accompanying results give all equal-cap runs, all-coarse and all-fine anchors, and paired effects by route and family. A workbench control selects at the shared attainable exact cost closest to each target and can spend slightly above its nominal target. A second control pairs the nearest observed Unity LODGroup spend among frozen threshold multipliers, using the same 2% rule. [Quality tables](../paper/data/allocation-benchmarks/quality.md) · [Equal-cap outcomes and anchors](../paper/data/allocation-benchmarks/quality-summary.csv) · [Paired effects by family](../paper/data/allocation-benchmarks/quality-by-family.csv)

Secondary outcomes include symmetric contour distance, shaded RGB error, mesh switches and same-pose transition error. We measure contour and shading at the first, middle and last poses of each route and at frames 103 and 104 around the cut. We measure transitions by rendering consecutive selections at the current pose and computing summed mask symmetric difference divided by summed union, holding newly visible and hidden parts fixed across the two renders. The standalone runtime experiment covers both workbench layouts and three caps, with five interleaved repeats. [Benchmark measurements](locked-allocation-benchmarks.md#measurement-details) · [Timing tables](../paper/data/allocation-benchmarks/timing.md)

## 5. Results

### 5.1 Development predictions and allocation

On workbench development poses, Three Nearest had a mean absolute prediction error of 1.069 percentage points (pp) and 93.51% pairwise upgrade-rank agreement. Learned Blend had 1.240 pp and 92.76% on the same diagnostics. The learned policy changed 96 of 216 equal-cap mesh assignments and lowered mean rendered error by 0.017 pp over the 211 matched pairs. At the 4,064 cap on the clutter dolly, one equal-spend assignment gave the toolbox more detail and the gear less, reducing rendered error from 3.149% to 2.113% at 3,904 triangles. At the same pose and a 10,300 cap, a shift in the predicted coarsest embossed-plate loss from 6.04% to 4.13% left both the mesh assignment and measured error identical. We selected Three Nearest as the directional policy for the playable demo after the development review and retained both methods in the locked benchmark. [Development results](reliability-development.md)

### 5.2 Held-out silhouette quality

All 14,094 greedy selections fit their caps. Table 1 gives percentage-point gains at comparable spend, with positive values favoring the candidate. The ranges of individual route and cap effects, coverage, and win and loss counts are in the linked data. [Paired quality by route and cap](../paper/data/allocation-benchmarks/quality-matched.csv)

**Table 1.** Mean paired gain in percentage points, followed by matched pairs out of all equal-cap pairs.

| Baseline → candidate | Workbench | Dock | Main flight |
|---|---:|---:|---:|
| Screen Size → View Average | +1.575 (271/432) | +3.367 (215/288) | +1.011 (862/1,086) |
| View Average → Directional Silhouette | +0.182 (355/432) | −3.370 (234/288) | −0.344 (909/1,086) |
| View Average → Three Nearest | +0.250 (401/432) | −0.300 (283/288) | −0.383 (922/1,086) |
| Three Nearest → Learned Blend | +0.266 (401/432) | +0.223 (286/288) | +0.127 (925/1,086) |
| Fixed Blend → Learned Blend | +0.443 (400/432) | +0.125 (288/288) | +0.053 (991/1,086) |

View Average reduced mean error relative to Screen Size in all three scene groups. The route-and-cap effects ranged from −8.019 to +4.525 pp in the workbench, −0.926 to +8.521 in the dock and 0 to +4.643 in main flight. Both directional rules improved the workbench mean and raised the dock and main-flight means relative to View Average. A supplementary direct comparison of Learned Blend with View Average, using the same matching and aggregation on the raw observations, gives +0.517 pp on the workbench (432/432), −0.074 pp in the dock (285/288) and −0.252 pp in main flight (1,083/1,086). View Average also leads the learned policy on the all-pose equal-cap means in both play scenes. [Quality results](../paper/data/allocation-benchmarks/quality.md) · [Raw observations](../paper/data/allocation-quality/)

![Mean visible-object mask error versus mean actual triangle spend for the workbench, dock and main flight routes.](../paper/data/allocation-benchmarks/quality-versus-spend.svg)

**Figure 1.** All-pose equal-cap results plotted at the actual mean triangle spend. The paired comparisons in Table 1 restrict each comparison to its own spend-matched poses.

### 5.3 Changed allocations, exact costs and saturation

Relative to Three Nearest, Learned Blend changed the full mesh assignment on 143 of 401 matched workbench pairs, 92 of 286 dock pairs and 89 of 925 main-flight pairs. Wins, losses and ties were 63/80/258, 50/17/219 and 53/12/860, respectively. On the workbench, the positive mean gain coexisted with more losses than wins. Individual workbench route and cap gains ranged from −0.494 to +2.558 pp. On dock route 1 at the 16,000 cap, 18 of 24 matched assignments changed and all 24 pairs tied on mask error. All 161 unmatched main-flight pairs occurred at the 64,000 cap. [Route and cap comparisons](../paper/data/allocation-benchmarks/quality-matched.csv)

The exact-cost workbench control retained a 0.077 pp mean advantage for Learned Blend over Three Nearest (432/432). The greedy selections also yielded favorable and unfavorable trades at identical spend. On frame 12 of the held-out clutter grazing route at the 4,064 cap, both policies spent 3,904 triangles. Learned Blend dropped the gear from L1 to L0 and raised the toolbox from L0 to L1, reducing visible mask error by 9.095 pp. On frame 8 of the held-out clutter high-orbit route at the same cap and spend, assigning more detail to the washer and less to the toolbox raised error by 2.898 pp. Unity LODGroup matched Three Nearest's spend at 5 of 432 pairs. This sparse coverage supports only a descriptive engine comparison. [Exact-cost and engine controls](../paper/data/allocation-benchmarks/quality.md#workbench-controls) · [Workbench observations](../paper/data/allocation-quality/workbench/observations.csv)

A selection saturates when it matches the all-finest assignment for that pose. The workbench recorded zero saturated selections. At the 64,000 dock cap, five policies saturated on 23 of 72 poses each, while Directional Silhouette saturated on zero. At the 112,000 main-flight cap, each policy saturated on 249 of 362 poses. All six saturated at every held-out cockpit pose at that cap. On the shared-pose camera-cut route, Learned Blend changed 24 of 479 spend-matched assignments relative to Three Nearest. Mask error tied on 477 pairs and rose on two, with a mean gain of −0.006 pp. [Saturation and spending by route](../paper/data/allocation-benchmarks/quality-summary.csv) · [Camera-cut pairs](../paper/data/allocation-benchmarks/quality-matched.csv)

### 5.4 Secondary image and transition measurements

On the held-out cockpit route at 32,000 triangles, Three Nearest and Learned Blend each averaged 0.017 switches per active object-second, versus 0.050 for View Average and 0.268 for Screen Size. Both three-view policies had a same-pose switch-error p95 of zero on this route. Directional Silhouette had a switch-error p95 of 0.475 and a mean per-part p95 contour distance of 7.33 pixels on the sampled images. Across the main flight and cut route summaries, switches ranged from zero to 0.570 per active object-second and the mean per-part p95 contour distance ranged from zero to 7.83 pixels. The largest mean absolute RGB difference in those route, cap and policy summaries was 0.00310 on a 0–1 scale. Across all greedy renders, the workbench, dock and flight captured 234, 2,784 and 5,742 tiny-mask observations and 9, 49 and zero false exposures, respectively. These counts include repeat observations of the same part under different policies and caps. [Secondary outcome summaries](../paper/data/allocation-benchmarks/quality-summary.csv)

### 5.5 Standalone runtime and lookup cost

Unity 6000.6.9f1 ran the non-development timing player in a 1280 × 720 window on Ubuntu 24.04, on a Core i5-1135G7 laptop with a GeForce MX450 using Vulkan and a low-power profile on AC. Selector timing includes scoring and assignment. Mesh application was timed separately. All 12,960 standalone selections matched the workbench quality capture in actual spend and assigned levels. There were zero managed bytes allocated on the measured thread during pose update, selection and application. Unity returned 11,520 asynchronous CPU frame samples and 11,393 asynchronous GPU frame samples. Reported timing summaries use medians of block-wise medians and p95s. The quality renders used an Intel Iris Xe with OpenGLCore, with one configuration fixed across policies. [Timing results and environment](../paper/data/allocation-benchmarks/timing.md) · [Benchmark report](locked-allocation-benchmarks.md)

The registered ceiling was 100 µs of added p95 selector time over Directional Silhouette at the same layout and cap. Three Nearest added 75.9–114.6 µs and exceeded the ceiling in three of six conditions. Fixed Blend added 87.0–119.9 µs and exceeded it in one. Learned Blend added 69.1–104.8 µs and exceeded it at the 10,300 cap in the separated layout. View Average met the ceiling in all six conditions and was 16.2–41.5 µs below the baseline. The learned policy's total selector p95 was 164.1–201.2 µs. Its mesh-apply p95 was 7.4–9.7 µs. Its p95 wall, CPU and GPU sample ranges were 5.272–7.183 ms, 4.450–7.176 ms and 1.010–1.030 ms respectively. [Full timing tables](../paper/data/allocation-benchmarks/timing.md)

The learned policy's largest layout-and-cap mean gains over Three Nearest occurred within the ceiling. In clutter at 4,064 triangles, it improved mask error by 0.394 pp over 72 of 72 matched pairs and added 96.2 µs over Directional Silhouette. At 6,400, it gained 1.187 pp over 48 of 72 pairs and added 86.5 µs. In the separated layout at 10,300, the two three-view policies selected identical meshes on all 72 pairs, and Learned Blend added 104.8 µs over Directional Silhouette. [Pairwise quality](../paper/data/allocation-benchmarks/quality-matched.csv) · [Timing by condition](../paper/data/allocation-benchmarks/timing-summary.csv)

![Added p95 selector time over Directional Silhouette, compared with the registered 100 microsecond ceiling.](../paper/data/allocation-benchmarks/selector-timing.svg)

**Figure 2.** Added p95 selector time by workbench layout and cap. The registered ceiling applies to each condition.

Each workbench family used 384 logical bytes for baked directions and 512 for view errors. Derived payloads add 16 bytes for View Average means, 32 bytes for blend means and 16 bytes for learned coefficients, excluding managed object overhead. The player calibrated eight families in 7.30 ms total. A separate repeat bake of those eight families at 32 views and 256 pixels took 10.56 s. The quality and timing captures used the original frozen tables. [Lookup payload](../paper/data/allocation-benchmarks/timing.md#lookup-payload-and-calibration) · [Repeat bake](../paper/data/allocation-benchmarks/repeat-bake.txt)

### 5.6 Guided development example

The Orbital Salvage guide starts paused at 2.45 s on the development bank route in chase view with a 32,000-triangle cap. Screen Size spends 31,960 triangles and selects L1 for the port engine cage and L0 for the aperture coolant assembly. View Average and Three Nearest spend 31,824 and choose L0 and L2 for those parts, respectively. Mean visible mask error is 24.733% for Screen Size and 21.454% for both silhouette policies. In the cockpit at the same time and cap, View Average and Three Nearest both spend 31,584 triangles. Three Nearest gives the aperture coupling L1 and yields 4.281% error, while View Average gives it L2 and yields 3.559%. At a 112,000 cockpit cap, all three select the same full-detail meshes at 91,668 triangles. These development views illustrate a reallocation, a directional reversal and a saturated tie. [Demo report](guided-allocation-demo.md) · [Reviewed player and reproduction](allocation-reproduction.md)

![Fixed-bank chase crops showing the port engine cage for the three policies and the full-detail reference.](../paper/data/guided-development/bank-chase-32000/shuttle-port-engine.png)

**Figure 3.** The engine cage gives up detail when the allocator uses baked silhouette loss at the opening chase pose. The same allocation gives the aperture coolant assembly a finer mesh. [Coolant assembly crops](../paper/data/guided-development/bank-chase-32000/aperture-port-coolant.png)

## 6. Limitations

The study tests unseen viewpoints on existing mechanical assets and four-level ladders. Baked errors from isolated masks omit scene occlusion and can miss close perspective effects. The allocator uses frustum checks, so it can spend triangles on parts that the reference camera fully occludes. The same predicted loss can also lead to different choices as affordable upgrades change with budget. The exact-cost comparison constrains spend on one workbench fixture. The greedy policy's concrete trades and rankings depend on these mesh ladders.

Matched-pair coverage varies across comparisons, particularly for Screen Size, Unity LODGroup and 64,000-cap flight. Different methods can therefore be compared on different subsets. Route and cap averages, all-pose outcomes and exact-cost controls give complementary views of this effect. Poses within a route share motion and scene content. The cut reuses the main-flight poses. Descriptive ranges reflect this limited route coverage.

Mask IoU measures visible shape and openings at the chosen resolutions. Equal weighting of eligible objects emphasizes each mask independently of its screen area. RGB and contour measurements cover selected poses, and same-pose transitions quantify image changes from mesh swaps. Perceived smoothness and preference require viewer measurements. Standalone timings apply to the measured workbench and hardware. Dock and flight timing, end-to-end input latency and energy were outside the runtime experiment.

## 7. Conclusion

Average baked silhouette loss improved on projected size in all three primary scene groups at comparable actual spend. Directional interpolation improved the workbench result and raised mean error in the dock and main flight. Fitting how strongly to trust nearby views reduced error relative to plain interpolation in all three groups, with a smaller gain at identical workbench cost. View Average retained the advantage in both play scenes and had lower workbench selector cost. The largest clutter gains from the learned policy occurred within the registered timing ceiling.

## Reproducibility

The frozen settings, camera poses, calibration coefficients and bake hashes accompany the observations. The reproduction guide provides the analysis command, Unity capture entry points and the verified Linux demo build identifier. An independent rerun on the same host regenerated the tables and figures from the archived measurements and launched the reviewed demo. [Reproduction guide](allocation-reproduction.md) · [Frozen protocol](../paper/context/2026-11-29-allocation-protocol.md) · [Analysis source](../Tools/analyze_locked_allocation.py) · [Results source map](../paper/RESULTS_SOURCES.md)

## References

- Funkhouser, T. A., and Séquin, C. H. (1993). [Adaptive Display Algorithm for Interactive Frame Rates During Visualization of Complex Virtual Environments](https://pixl.cs.princeton.edu/pubs/Funkhouser_1993_ADA/index.php).
- Hoppe, H. (1997). [View-Dependent Refinement of Progressive Meshes](https://hhoppe.com/vdrpm.pdf).
- Lindstrom, P., and Turk, G. (2000). [Image-Driven Simplification](https://faculty.cc.gatech.edu/~turk/my_papers/image_simp_tog2000.pdf).
- Sander, P. V., Gu, X., Gortler, S. J., Hoppe, H., and Snyder, J. (2000). [Silhouette Clipping](https://cs.harvard.edu/~sjg/papers/silclip.pdf).
