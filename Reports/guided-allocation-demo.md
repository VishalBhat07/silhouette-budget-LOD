# Guided allocation demo

The guide opens in the chase camera at **2.45 s** on the development shuttle bank route, with a **32,000-triangle cap**. Switch policies to inspect how they distribute triangles between the port engine cage and the aperture coolant assembly. The guide draws both crops from the same view and shows the full-detail render beside the selected meshes.

| Policy | Used triangles | Port engine cage | Aperture coolant | Offline visible mask error |
|---|---:|---:|---:|---:|
| Screen Size | 31,960 | L1 | L0 | 24.733% |
| View Average | 31,824 | L0 | L2 | 21.454% |
| Three Nearest | 31,824 | L0 | L2 | 21.454% |

The offline masks use the finest meshes as reference and average the eight parts with at least 16 visible reference pixels. The pose, cap, per-part levels and reference render are recorded in the [development capture](../paper/data/guided-development/bank-chase-32000/).

The cockpit at the same time supplies a losing case. View Average and Three Nearest both spend **31,584 triangles**, but Three Nearest uses L1 on the aperture coupling and has **4.281%** mean mask error versus **3.559%** for View Average at L2. With the cockpit cap raised to **112,000**, all three policies select the same full-detail meshes at **91,668 triangles**.

[Guided capture verification](../paper/data/guided-development/verification.txt). The reviewed demo archive also includes a fallback recording and keyboard verification log.

## Verify in the player

The reviewed Linux build is `0c966ccf257749019fb4a5543123d71c`. From the repository root, launch it with:

```bash
./Results/allocation-guide-player/OrbitalSalvage.x86_64
```

1. Launch the Linux player. At the opening, switch among Screen Size, View Average and Three Nearest. The time, camera and cap stay fixed. Check the two levels and triangle spends against the table.
2. Advance to replay. Use **Space** to play or pause and **[ / ]** to scrub. Use **1 / 2** to compare cockpit and chase, and **− / =** to change the cap.
3. Advance to the high-cap comparison. All three policies should report identical mesh levels and 91,668 triangles. Select **Enter the free dock** to hand control to free exploration.
4. In free flight, **1 / 2** continue to select cameras. Switch allocation with **Z / X / C / V**. Use **P** to cycle the part shown in the HUD.

From a separate Unity editor session, run `Workbench.GuidedDevelopmentCapture.Run` through `-executeMethod` in graphical batch mode to regenerate the development renders. Omit `-quit` so the helper can enter Play Mode and exit after capture. With Pillow and NumPy available, run `python3 Results/guided-development/verify.py Results/guided-development` to check every saved mask count and allocation.
