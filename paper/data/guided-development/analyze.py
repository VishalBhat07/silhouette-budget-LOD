import csv
from pathlib import Path
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFont

root = Path(sys.argv[1])
policies = ("ScreenSize", "ViewAverage", "ThreeNearest")
labels = dict(FullDetail="Full detail", ScreenSize="Screen Size", ViewAverage="View Average", ThreeNearest="Three Nearest")
for folder in sorted(root.iterdir()):
    selection = folder / "selection.csv"
    if not selection.exists():
        continue
    rows = list(csv.DictReader(selection.open()))
    if not rows or len(rows) % 3 or rows[-1]["policy"] != policies[-1]:
        continue
    parts = {p: {r["part"]: r for r in rows if r["policy"] == p} for p in policies}
    full = list(parts[policies[0]])
    print(folder.name, [next(iter(parts[p].values()))["spent"] for p in policies])
    for policy, records in parts.items():
        observed = [r for r in records.values() if int(r["reference_pixels"]) >= 16]
        error = sum((1 - int(r["intersection"]) / int(r["union"])) for r in observed) / len(observed)
        print("  ", policy, f"error={error:.3%}", f"parts={len(observed)}", f"cost={sum(int(r['triangles']) for r in records.values())}")
    for index, part in enumerate(full):
        data = [parts[p][part] for p in policies]
        levels = [r["level"] for r in data]
        if len(set(levels)) == 1 or max(int(r["reference_pixels"]) for r in data) < 16:
            continue
        errors = [f"{1 - int(r['intersection']) / int(r['union']):.2%}" for r in data]
        print("  ", index + 1, part, levels, errors, data[0]["reference_pixels"])

if len(sys.argv) < 4:
    sys.exit()
folder = root / sys.argv[2]
output = Path(sys.argv[3])
output.mkdir(parents=True, exist_ok=True)
rows = list(csv.DictReader((folder / "selection.csv").open()))
parts = [r["part"] for r in rows if r["policy"] == policies[0]]
renders = {p: Image.open(folder / f"{p}.png").convert("RGB") for p in ("FullDetail",) + policies}
masks = {p: Image.open(folder / f"{p}-mask.png").convert("RGB").getchannel("R") for p in renders}
font = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", 19)
for part in sys.argv[4:]:
    pid = parts.index(part) + 1
    union = Image.new("L", renders["FullDetail"].size)
    for mask in masks.values():
        union = ImageChops.lighter(union, mask.point([255 if i == pid else 0 for i in range(256)]))
    x1, y1, x2, y2 = union.getbbox()
    margin = max(5, round(max(x2 - x1, y2 - y1) * 0.12))
    x1, y1 = max(0, x1 - margin), max(0, y1 - margin)
    x2, y2 = min(union.width, x2 + margin), min(union.height, y2 + margin)
    print(part, "top-down pixel bounds:", (x1, y1, x2, y2), "normalized bottom-up:", (x1/union.width, (union.height-y2)/union.height, x2/union.width, (union.height-y1)/union.height))
    size = 390
    gutter, heading = 12, 36
    strip = Image.new("RGB", (2 * size + gutter, 2 * (size + heading) + gutter), "#151e28")
    for i, (policy, frame) in enumerate(renders.items()):
        left, top = (i % 2) * (size + gutter), (i // 2) * (size + heading + gutter)
        crop = frame.crop((x1, y1, x2, y2))
        crop.thumbnail((size, size))
        if max(crop.size) < size:
            scale = size / max(crop.size)
            crop = crop.resize(tuple(round(v * scale) for v in crop.size), Image.Resampling.NEAREST)
        strip.paste(crop, (left + (size - crop.width) // 2, top + heading + (size - crop.height) // 2))
        level = next((r["level"] for r in rows if r["part"] == part and r["policy"] == policy), "3")
        ImageDraw.Draw(strip).text((left + 10, top + 6), f"{labels[policy]}  ·  L{level}", font=font, fill="#eef3fa")
    strip.save(output / f"{part}.png", optimize=True)

width, height = 720, 405
header, gutter = 32, 10
sheet = Image.new("RGB", (width*2 + gutter, (height+header)*2 + gutter), "#151e28")
draw = ImageDraw.Draw(sheet)
for i, (policy, frame) in enumerate(renders.items()):
    x, y = (i % 2) * (width + gutter), (i // 2) * (height + header + gutter)
    spent = next((int(r["spent"]) for r in rows if r["policy"] == policy), None)
    label = labels[policy] if spent is None else f"{labels[policy]}  ·  {spent:,} triangles"
    draw.text((x+9, y+5), label, font=font, fill="#eef3fa")
    sheet.paste(frame.resize((width, height), Image.Resampling.LANCZOS), (x,y+header))
sheet.save(output / "comparison.jpg", quality=93)
