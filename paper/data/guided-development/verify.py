import csv, pathlib, sys
from PIL import Image
import numpy as np

root = pathlib.Path(sys.argv[1])
policies = ("ScreenSize", "ViewAverage", "ThreeNearest")
for folder in sorted(root.iterdir()):
    if not folder.is_dir():
        continue
    with (folder/"selection.csv").open() as source:
        rows = list(csv.DictReader(source))
    assert len(rows) % len(policies) == 0
    n_parts = len(rows) // len(policies)
    reference = np.array(Image.open(folder / "FullDetail-mask.png"))[:,:,0]
    assert reference.shape == (900, 1600)
    ref_counts = np.bincount(reference.ravel(), minlength=n_parts + 1)
    selections = []
    for policy in policies:
        picked = [r for r in rows if r["policy"] == policy]
        assert len(picked) == n_parts
        selections.append([r["level"] for r in picked])
        assert all(r["feasible"] == "True" for r in picked)
        assert sum(int(r["triangles"]) for r in picked) == int(picked[0]["spent"]) <= int(picked[0]["cap"])
        candidate = np.array(Image.open(folder / f"{policy}-mask.png"))[:,:,0]
        assert candidate.shape == reference.shape
        counts = np.bincount(candidate.ravel(), minlength=n_parts + 1)
        same = np.bincount(reference[reference == candidate], minlength=n_parts + 1)
        for part, r in enumerate(picked, 1):
            expected = (ref_counts[part], counts[part], same[part], ref_counts[part] + counts[part] - same[part])
            measured = tuple(int(r[k]) for k in ("reference_pixels", "candidate_pixels", "intersection", "union"))
            assert expected == measured, (folder, policy, r, expected)
        assert Image.open(folder/f"{policy}.png").size == (1600, 900)
    print(f"{folder.name}: verified feasible costs, pixel counts and 16:9 renders" + ("; identical levels across all three policies" if selections[0] == selections[1] == selections[2] else ""))
