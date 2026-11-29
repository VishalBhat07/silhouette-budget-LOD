#!/usr/bin/env python3
"""Validate and summarize a Phase D flight capture, then make labeled comparison sheets."""
import argparse
import csv
from collections import defaultdict
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw

POLICIES = ("FullDetail", "ScreenSize", "ViewAverage", "Silhouette")
CAPS = (32000, 64000, 112000)
VIEWS = ("cockpit", "chase")


def read_csv(path):
    with path.open(newline="") as file:
        return list(csv.DictReader(file))


def verify_routes(root):
    rows = read_csv(root / "routes.csv")
    expected = {(view, frame, policy, cap) for view in VIEWS for frame in range(181)
                for policy in POLICIES[1:] for cap in CAPS}
    groups = defaultdict(list)
    for row in rows:
        view, policy = row["view"], row["policy"]
        frame, cap, spent, coarse, full, active = (
            int(row[key]) for key in ("frame", "cap", "spent", "coarsest_visible", "finest_visible", "active"))
        expected.remove((view, frame, policy, cap))
        if row["feasible"] != "True" or not 0 <= coarse <= spent <= min(cap, full):
            raise ValueError(f"Infeasible or inconsistent flight decision: {row}")
        groups[view, policy, cap].append((spent, coarse, full, active))
    if expected:
        raise ValueError(f"Missing {len(expected)} flight decisions")

    with (root / "summary.csv").open("w", newline="") as file:
        writer = csv.writer(file)
        writer.writerow(("view", "policy", "cap", "poses", "mean_spent", "max_spent",
                         "max_coarsest_visible", "max_finest_visible", "limited_poses"))
        for (view, policy, cap), items in sorted(groups.items()):
            spent, coarse, full, _ = zip(*items)
            writer.writerow((view, policy, cap, len(items), round(sum(spent) / len(items), 2),
                             max(spent), max(coarse), max(full), sum(item > cap for item in full)))
    return len(rows)


def label_sheet(images, labels, path, width):
    height = round(images[0].height * width / images[0].width)
    sheet = Image.new("RGB", (width * 2, (height + 28) * 2), "#141c24")
    draw = ImageDraw.Draw(sheet)
    for index, (image, label) in enumerate(zip(images, labels)):
        x, y = index % 2 * width, index // 2 * (height + 28)
        draw.text((x + 8, y + 7), label, fill="white")
        sheet.paste(image.resize((width, height), Image.Resampling.LANCZOS), (x, y + 28))
    sheet.save(path, quality=91)


def compare(folder):
    images = [Image.open(folder / f"{policy}.png").convert("RGB") for policy in POLICIES]
    width, height = images[0].size
    selection = read_csv(folder / "selection.csv")
    spent = {row["policy"]: int(row["spent"]) for row in selection}
    finest = {row["part"]: int(row["l3"]) for row in read_csv(folder.parent / "inventory.csv")}
    reference_cost = sum(finest[part] for part in {row["part"] for row in selection})
    labels = [f"Full-detail reference | {reference_cost:,} managed triangles"] + [
        f"{policy} | {spent.get(policy, 0):,} selected triangles" for policy in POLICIES[1:]]
    label_sheet(images, labels, folder / "comparison.jpg", 720)
    candidates = []
    for bounds in read_csv(folder / "bounds.csv"):
        part = bounds["part"]
        levels = {row["policy"]: int(row["level"]) for row in selection if row["part"] == part}
        if len(set(levels.values())) < 2:
            continue
        x0, y0, x1, y1 = (float(bounds[key]) for key in ("min_x", "min_y", "max_x", "max_y"))
        rect = (round(x0 * width), round((1 - y1) * height), round(x1 * width), round((1 - y0) * height))
        if rect[2] - rect[0] < 12 or rect[3] - rect[1] < 12:
            continue
        crops = [image.crop(rect) for image in images]
        # Prefer a visible difference over parts whose projected bounds are hidden or too small.
        difference = max(sum(count * value for value, count in enumerate(
            ImageChops.difference(crops[1], crop).convert("L").histogram())) for crop in crops[2:])
        if difference:
            candidates.append((difference, part, levels, crops))
    for _, part, levels, crops in sorted(candidates, reverse=True)[:2]:
        crop_labels = [f"{part} | Full detail"] + [f"{policy} | L{levels.get(policy, '—')}"
                                                    for policy in POLICIES[1:]]
        label_sheet(crops, crop_labels, folder / f"closeup-{part}.jpg", 400)
    return min(2, len(candidates))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="Captured flight-lod directory")
    args = parser.parse_args()
    count = verify_routes(args.root)
    print(f"Verified {count} flight decisions")
    for pose in ("bank", "approach"):
        for view in VIEWS:
            folder = args.root / f"{pose}-{view}"
            count = compare(folder)
            print(f"{folder.name}: {count} policy-differentiated close-ups")


if __name__ == "__main__":
    main()
