# Reproduce the allocation study

Run the analysis from the repository root. The reviewed Linux player and recording are distributed separately in the demo archive.

[Paper PDF](../paper/main.pdf) · [Editable paper draft](reliability-weighted-lod-draft.md)

## Regenerate the tables and figures

Python 3.11 or later is required. Install Matplotlib in your Python environment to regenerate the figures. The same command without `--figures` uses only the standard library.

```sh
python3 Tools/analyze_locked_allocation.py \
  --quality paper/data/allocation-quality \
  --timing paper/data/allocation-timing \
  --out paper/build/reproduced --figures
```

The command should print `Verified 12,960 timing decisions against the workbench quality capture.` Check the four numeric CSV outputs against `paper/data/allocation-benchmarks`. Matplotlib may emit different SVG metadata and element IDs while drawing the same figure.

```sh
for name in quality-summary quality-matched quality-by-family timing-summary; do
  diff -u "paper/data/allocation-benchmarks/$name.csv" "paper/build/reproduced/$name.csv"
done
```

[Run the Unity captures and timing player from source](locked-allocation-benchmarks.md) · [Frozen protocol](../paper/context/2026-11-29-allocation-protocol.md)

## Launch the reviewed demo

On a graphical Linux x86-64 desktop, build the local player in Unity with **Workbench → Build Linux Orbital Salvage**. Keep the executable and its companion files together.

```sh
./Results/orbital-salvage/OrbitalSalvage.x86_64 -force-glcore
```

Open **Run Comparison → Shuttle Sequence**. At **2.45 s** and a **32,000-triangle cap**, press **V** to see Three Nearest move the port engine cage from L1 to L0 and the aperture coolant from L0 to L2 relative to Screen Size. Press **B** to see Learned Blend. In **Same meshes**, all four policies spend **91,668 triangles** at the **112,000 cap**. Choose **Dock Sequence** from the picker to compare the crane and fans at a second fixed view. Select **Play the Game** from the main menu to explore the dock.

[Demo checks](guided-allocation-demo.md)

For an automated check on a graphical desktop, add `--smoke-allocation-guide` to the launch command. The player verifies the shuttle opening, Learned Blend selection, high-cap tie, and handoff to gameplay, then exits. See the [guided capture verification](../paper/data/guided-development/verification.txt).

## Read the evidence

| Evidence | Archive location |
| --- | --- |
| Held-out masks, poses, calibration, transitions and shaded differences | `paper/data/allocation-quality/` |
| Standalone frame samples, platform settings and lookup sizes | `paper/data/allocation-timing/` |
| Published summary CSVs, plots and benchmark source fingerprints | `paper/data/allocation-benchmarks/` |
| Development mask comparisons and opening-shot frames | `paper/data/reliability-development/` and `paper/data/guided-development/` |
| Reviewed player and recorded verification | `Results/allocation-guide-player/` and `Results/allocation-guide/` |

The benchmark fingerprints identify the historical measurement inputs. The archive's `SHA256SUMS` covers the delivered files, including the reviewed demo source and player. From the extracted folder, run `sha256sum -c SHA256SUMS --quiet` to verify them.

## Evidence-backed claims

- **Budget feasibility.** All 14,094 greedy selections across 759 held-out poses stayed within their caps.
- **Average shape loss helped.** At matched spend, View Average reduced mean mask error versus Screen Size in the workbench, dock and main flight routes by 1.575, 3.367 and 1.011 percentage points, respectively.
- **The value of direction depended on the scene.** Three Nearest reduced mean mask error versus View Average in the workbench by 0.250 points. Mean error rose by 0.300 points in the dock and 0.383 points on the main flight routes.
- **Calibration sometimes helped and often tied.** Learned Blend lowered mean error versus Three Nearest in those three scene groups by 0.266, 0.223 and 0.127 points. The exact-cost workbench improvement was 0.077 points. On the camera-cut route, 477 of 479 matched comparisons tied and the other two favored Three Nearest.
- **Selector overhead exceeded the ceiling in some conditions.** Three Nearest exceeded the registered 100 µs added-p95 ceiling in three of six workbench layout and cap conditions. Learned Blend exceeded it in one. The results use one laptop and the listed graphics configuration. Native LODGroup matched Three Nearest's spend at only five of 432 workbench pose and cap pairs.

[Complete results and limitations](reliability-weighted-lod-draft.md)
