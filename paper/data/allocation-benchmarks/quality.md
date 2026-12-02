# Locked allocation quality

Mask error is averaged over visible objects with at least 16 reference pixels, then over poses within each route. A positive paired gain favors the candidate. The 2% spend rule uses the larger actual spend and includes equality.

| Scope | Routes | Poses | Greedy decisions | Overspends |
|---|---:|---:|---:|---:|
| workbench | 6 | 144 | 2,592 | 0 |
| dock | 3 | 72 | 1,728 | 0 |
| flight | 3 | 543 | 9,774 | 0 |

## Spend-matched quality

The mean gives each matched route and cap equal weight. The range is descriptive. Repeated poses and the flight camera-cut route share scene content.

| Scope | Baseline → candidate | Matched poses | Mean gain (pp) | Route/cap range (pp) | Wins / losses / ties |
|---|---|---:|---:|---:|---:|
| workbench | ScreenSize → ViewAverage | 271/432 | +1.575 | -8.019 to +4.525 | 249 / 22 / 0 |
| workbench | ViewAverage → Silhouette | 355/432 | +0.182 | -2.794 to +4.550 | 130 / 61 / 164 |
| workbench | ViewAverage → ThreeNearest | 401/432 | +0.250 | -2.558 to +6.611 | 113 / 44 / 244 |
| workbench | ThreeNearest → LearnedBlend | 401/432 | +0.266 | -0.494 to +2.558 | 63 / 80 / 258 |
| workbench | FixedBlend → LearnedBlend | 400/432 | +0.443 | -0.147 to +7.220 | 48 / 33 / 319 |
| dock | ScreenSize → ViewAverage | 215/288 | +3.367 | -0.926 to +8.521 | 153 / 30 / 32 |
| dock | ViewAverage → Silhouette | 234/288 | -3.370 | -8.649 to +0.091 | 33 / 158 / 43 |
| dock | ViewAverage → ThreeNearest | 283/288 | -0.300 | -3.907 to +0.816 | 45 / 91 / 147 |
| dock | ThreeNearest → LearnedBlend | 286/288 | +0.223 | +0.000 to +2.358 | 50 / 17 / 219 |
| dock | FixedBlend → LearnedBlend | 288/288 | +0.125 | -0.780 to +2.281 | 35 / 7 / 246 |
| flight | ScreenSize → ViewAverage | 862/1086 | +1.011 | +0.000 to +4.643 | 290 / 107 / 465 |
| flight | ViewAverage → Silhouette | 909/1086 | -0.344 | -2.399 to +0.667 | 120 / 117 / 672 |
| flight | ViewAverage → ThreeNearest | 922/1086 | -0.383 | -2.626 to +0.313 | 95 / 121 / 706 |
| flight | ThreeNearest → LearnedBlend | 925/1086 | +0.127 | -0.073 to +0.833 | 53 / 12 / 860 |
| flight | FixedBlend → LearnedBlend | 991/1086 | +0.053 | -0.041 to +0.232 | 17 / 10 / 964 |
| flight cut | ScreenSize → ViewAverage | 373/543 | +1.055 | -0.009 to +2.436 | 105 / 17 / 251 |
| flight cut | ViewAverage → Silhouette | 469/543 | -0.018 | -0.029 to +0.002 | 16 / 26 / 427 |
| flight cut | ViewAverage → ThreeNearest | 478/543 | +0.091 | -0.042 to +0.312 | 84 / 26 / 368 |
| flight cut | ThreeNearest → LearnedBlend | 479/543 | -0.006 | -0.018 to +0.000 | 0 / 2 / 477 |
| flight cut | FixedBlend → LearnedBlend | 543/543 | +0.076 | -0.003 to +0.232 | 7 / 1 / 535 |

## Workbench controls

| Control | Baseline → candidate | Matched poses | Mean gain (pp) |
|---|---|---:|---:|
| exact | ThreeNearest → LearnedBlend | 432/432 | +0.077 |
| native-vs-greedy | NativeLODGroup → ViewAverage | 2/432 | +3.301 |
| native-vs-greedy | NativeLODGroup → ThreeNearest | 5/432 | +3.578 |
| native-vs-greedy | NativeLODGroup → LearnedBlend | 2/432 | +3.301 |

The CSVs contain the equal-cap outcomes, all-coarse and all-fine anchors and per-family paired effects. Frames without an eligible reference mask are counted in coverage and excluded from mask-error averages. Contour and shaded comparisons use sentinel poses.
