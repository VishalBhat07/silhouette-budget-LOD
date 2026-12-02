# Reproduce the allocation study

Start in the project root or in the extracted `orbital-salvage-allocation` folder. The archive includes Unity source, frozen settings, raw measurements, analysis code, the paper, and the reviewed Linux player and recording.

[Paper PDF](../Results/allocation-paper/allocation-paper.pdf) · [Editable paper draft](reliability-weighted-lod-draft.md)

## Regenerate the tables and figures

Python 3.11 or later is required. Install Matplotlib in your Python environment to regenerate the figures. The same command without `--figures` uses only the standard library.

```sh
python3 Tools/analyze_locked_allocation.py \
  --quality Results/allocation-quality \
  --timing Results/allocation-timing \
  --out Results/reproduced --figures
```

The command should print `Verified 12,960 timing decisions against the workbench quality capture.` Check the four numeric CSV outputs against `Results/allocation-benchmarks`. Matplotlib may emit different SVG metadata and element IDs while drawing the same figure.

```sh
for name in quality-summary quality-matched quality-by-family timing-summary; do
  diff -u "Results/allocation-benchmarks/$name.csv" "Results/reproduced/$name.csv"
done
```

[Run the Unity captures and timing player from source](locked-allocation-benchmarks.md) · [Frozen protocol](../docs/superpowers/plans/2026-11-29-allocation-protocol.md)

## Launch the reviewed demo

Use a graphical Linux x86-64 desktop. Keep the executable and its companion files together. The packaged build ID is `0c966ccf257749019fb4a5543123d71c`.

```sh
./Results/allocation-guide-player/OrbitalSalvage.x86_64 -force-glcore
```

At the opening, press **V** to select Three Nearest. At **2.45 s** and a **32,000-triangle cap**, the port engine cage drops from L1 to L0 and the aperture coolant rises from L0 to L2. Open **Same meshes** to check that all three policies spend **91,668 triangles** and choose identical meshes at the **112,000 cap**, then select **Enter the free dock**.

[Demo checks](guided-allocation-demo.md) · [90-second recording](../Results/allocation-guide/allocation-guide.mp4)

For an automated check on a graphical desktop, add `--smoke-allocation-guide` to the launch command. The player verifies the opening, tie and dock handoff, then exits. See the [independent verification record](../Results/allocation-paper/independent-verification.md).

## Read the evidence

| Evidence | Archive location |
| --- | --- |
| Held-out masks, poses, calibration, transitions and shaded differences | `Results/allocation-quality/` |
| Standalone frame samples, platform settings and lookup sizes | `Results/allocation-timing/` |
| Published summary CSVs, plots and benchmark source fingerprints | `Results/allocation-benchmarks/` |
| Development mask comparisons and opening-shot frames | `Results/reliability-development/` and `Results/guided-development/` |
| Reviewed player and recorded verification | `Results/allocation-guide-player/` and `Results/allocation-guide/` |

The benchmark fingerprints identify the historical measurement inputs. The archive's `SHA256SUMS` covers the delivered files, including the reviewed demo source and player. From the extracted folder, run `sha256sum -c SHA256SUMS --quiet` to verify them.

## Evidence-backed claims

- **Budget feasibility.** All 14,094 greedy selections across 759 held-out poses stayed within their caps.
- **Average shape loss helped.** At matched spend, View Average reduced mean mask error versus Screen Size in the workbench, dock and main flight routes by 1.575, 3.367 and 1.011 percentage points, respectively.
- **The value of direction depended on the scene.** Three Nearest reduced mean mask error versus View Average in the workbench by 0.250 points. Mean error rose by 0.300 points in the dock and 0.383 points on the main flight routes.
- **Calibration sometimes helped and often tied.** Learned Blend lowered mean error versus Three Nearest in those three scene groups by 0.266, 0.223 and 0.127 points. The exact-cost workbench improvement was 0.077 points. On the camera-cut route, 477 of 479 matched comparisons tied and the other two favored Three Nearest.
- **Selector overhead exceeded the ceiling in some conditions.** Three Nearest exceeded the registered 100 µs added-p95 ceiling in three of six workbench layout and cap conditions. Learned Blend exceeded it in one. The results use one laptop and the listed graphics configuration. Native LODGroup matched Three Nearest's spend at only five of 432 workbench pose and cap pairs.

[Complete results and limitations](reliability-weighted-lod-draft.md)
