# Guided allocation demo

The guide opens in the chase camera at **2.45 s** on the development shuttle bank route, with a **32,000-triangle cap**. Switch policies to inspect how they distribute triangles between the port engine cage and the aperture coolant assembly. The guide draws both crops from the same view and shows the full-detail render beside the selected meshes.

| Policy | Used triangles | Port engine cage | Aperture coolant | Offline visible mask error |
|---|---:|---:|---:|---:|
| Screen Size | 31,960 | L1 | L0 | 24.733% |
| View Average | 31,824 | L0 | L2 | 21.454% |
| Three Nearest | 31,824 | L0 | L2 | 21.454% |
| Learned Blend | 31,824 | L0 | L2 | 21.454% |

The offline masks use the finest meshes as reference and average the eight parts with at least 16 visible reference pixels. The [original development capture](../paper/data/guided-development/bank-chase-32000/) records the pose, cap, and baseline results. The separate Learned Blend capture reproduced the baseline results and agreed with the Linux player on all 16 selected levels and the triangle spend. At this pose, Learned Blend, View Average, and Three Nearest select the same meshes.

The cockpit at the same time supplies a losing case. View Average and Three Nearest both spend **31,584 triangles**, but Three Nearest uses L1 on the aperture coupling and has **4.281%** mean mask error versus **3.559%** for View Average at L2. With the cockpit cap raised to **112,000**, all three policies select the same full-detail meshes at **91,668 triangles**.

[Guided capture verification](../paper/data/guided-development/verification.txt). The reviewed demo archive also includes a fallback recording and keyboard verification log.

## Verify in the player

Build with **Workbench → Build Linux Orbital Salvage**. From the repository root, launch the player.

```bash
./Results/orbital-salvage/OrbitalSalvage.x86_64 -force-glcore
```

1. Select **Run Comparison → Shuttle Sequence**. At the opening, click a policy card or press **Z** for Screen Size, **C** for View Average, **V** for Three Nearest, and **B** for Learned Blend. The time, camera and cap stay fixed. Each card shows the live triangle spend.
2. Advance to replay. Use **Space** to play or pause and **[ / ]** to scrub. Use **1 / 2** to compare cockpit and chase, and **− / =** to change the cap.
3. Advance to the high-cap comparison. All four policies should report identical mesh levels and 91,668 triangles. Select **Replay** to reset the guide or **Choose Another Sequence** to return to the picker. **Back to Main Menu** and **Esc** return directly to the main menu.
4. In free flight, **1 / 2** continue to select cameras. Switch allocation with **Z / X / C / V**. Use **P** to cycle the part shown in the HUD.

From a separate Unity editor session, run `Workbench.GuidedDevelopmentCapture.Run` through `-executeMethod` in graphical batch mode to regenerate the development renders. Omit `-quit` so the helper can enter Play Mode and exit after capture. With Pillow and NumPy available, run `python3 Results/guided-development/verify.py Results/guided-development` to check every saved mask count and allocation.

Use `Workbench.GuidedDevelopmentCapture.VerifyLearnedBlend` to capture the opening pose with all four policies. Its `Results/learned-blend-guide/selection.csv` contains the results of the research benchmark's scoring and selection path. Compare its Learned Blend levels and spend with the `Opening Learned Blend selection` line from the player's `--smoke-allocation-guide` log.

## Dock sequence

Open **Run Comparison → Dock Sequence**. The camera moves along the observation gantry for nine seconds, then holds at route `dock-0`, frame 11, under a 16,000-triangle cap. Switch between the four policies using their cards or **Z**, **C**, **V**, and **B**. Compare the three marked regions for the crane truss and both fans. Each row shows the selected mesh and full-detail reference with the same crop, plus their mesh levels and triangle counts. Press **F** to inspect the full-detail scene. The final view shows archived silhouette error when the live allocations agree with the archived selections.

| Policy | Triangles used | Crane | Relay housing | Port fan | Side fan | Archived silhouette error |
|---|---:|---:|---:|---:|---:|---:|
| Screen Size | 15,944 | L3 | L0 | L0 | L0 | 22.905% |
| View Average | 15,980 | L0 | L3 | L0 | L0 | 20.208% |
| Three Nearest | 15,996 | L0 | L1 | L3 | L0 | 22.509% |
| Learned Blend | 15,968 | L0 | L1 | L3 | L3 | 20.289% |

The four policies spend within 52 triangles of each other and distribute detail differently. Screen Size chooses the finest crane mesh. View Average chooses the finest relay housing, Three Nearest chooses the finest port fan, and Learned Blend chooses the finest meshes for both fans. The recorded error is the mean over 14 parts with at least 16 visible reference pixels. View Average has the lowest error at this particular pose. [Archived pose and per-part observations](../paper/data/allocation-quality/dock/)
