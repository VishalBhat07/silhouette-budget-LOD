#!/usr/bin/env python3
"""Annotate the Stage D fixed-pose policy comparison.

Reads the selection CSV and per-part screen bounds written by the Unity capture,
then builds a labelled contact sheet plus two assembly close-ups. Every tile shows
the selected LOD and the actual triangle count, not just the cap.
"""
from __future__ import annotations

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
DEFAULT = ROOT / "Results" / "orbital-study" / "flight-stage-d" / "policy-comparison"

POLICIES = ["ScreenSize", "Silhouette", "ViewAverage", "FullDetail"]
TITLES = {
    "ScreenSize": "1  Screen Size",
    "Silhouette": "2  Directional Silhouette",
    "ViewAverage": "3  View Average",
    "FullDetail": "Full detail reference",
}
BACKGROUND = (14, 20, 26)
INK = (238, 242, 244)
MUTED = (150, 198, 205)
ACCENT = (255, 176, 96)


def font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont:
    name = "DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf"
    try:
        return ImageFont.truetype(f"/usr/share/fonts/truetype/dejavu/{name}", size)
    except OSError:
        return ImageFont.load_default()


def read_selection(path: Path) -> dict[str, dict[str, tuple[int, int]]]:
    data: dict[str, dict[str, tuple[int, int]]] = {}
    with path.open(newline="") as handle:
        for row in csv.DictReader(handle):
            data.setdefault(row["policy"], {})[row["part"]] = (int(row["level"]), int(row["triangles"]))
    return data


def read_bounds(path: Path) -> dict[str, tuple[float, float, float, float]]:
    data = {}
    with path.open(newline="") as handle:
        for row in csv.DictReader(handle):
            data[row["part"]] = (
                float(row["min_x"]),
                float(row["max_x"]),
                float(row["min_y"]),
                float(row["max_y"]),
            )
    return data


def spend(selection: dict[str, dict[str, tuple[int, int]]], policy: str) -> int:
    return sum(triangles for _, triangles in selection[policy].values())


def choose_parts(selection: dict[str, dict[str, tuple[int, int]]],
                 bounds: dict[str, tuple[float, float, float, float]]) -> list[str]:
    scored = []
    for part, box in bounds.items():
        levels = [selection[policy].get(part, (0, 0))[0] for policy in POLICIES[:-1]]
        spread = max(levels) - min(levels)
        area = max(0.0, box[1] - box[0]) * max(0.0, box[3] - box[2])
        scored.append((spread * area, spread, part))
    scored.sort(reverse=True)
    chosen = [part for _, spread, part in scored if spread > 0][:2]
    return chosen or [part for _, _, part in scored[:2]]


def crop(image: Image.Image, box: tuple[float, float, float, float], padding: int = 28) -> Image.Image:
    width, height = image.size
    min_x = max(0, int(box[0]) - padding)
    max_x = min(width, int(box[1]) + padding)
    min_y = max(0, int(height - box[3]) - padding)
    max_y = min(height, int(height - box[2]) + padding)
    if max_x - min_x < 8 or max_y - min_y < 8:
        return image.resize((320, 240), Image.LANCZOS)
    return image.crop((min_x, min_y, max_x, max_y))


def fit(image: Image.Image, width: int, height: int) -> Image.Image:
    scale = min(width / image.width, height / image.height)
    resized = image.resize((max(1, round(image.width * scale)), max(1, round(image.height * scale))),
                           Image.LANCZOS)
    canvas = Image.new("RGB", (width, height), BACKGROUND)
    canvas.paste(resized, ((width - resized.width) // 2, (height - resized.height) // 2))
    return canvas


def finest_triangles(selection: dict[str, dict[str, tuple[int, int]]], part: str) -> int:
    return max((levels.get(part, (0, 0))[1] for levels in selection.values()), default=0)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=DEFAULT)
    parser.add_argument("--parts", default="",
                        help="Comma-separated assembly IDs; defaults to the two strongest competitors.")
    args = parser.parse_args()
    directory = args.directory

    selection = read_selection(directory / "selection.csv")
    bounds = read_bounds(directory / "part-bounds.csv")
    parts = [part.strip() for part in args.parts.split(",") if part.strip()]
    if not parts:
        parts = choose_parts(selection, bounds)
    images = {policy: Image.open(directory / f"{policy}.png").convert("RGB") for policy in POLICIES}

    tile_w, tile_h = 420, 236
    gutter = 14
    margin = 24
    header_h = 74
    row_gap = 20
    closeup_h = 250

    columns = len(POLICIES)
    sheet_w = margin * 2 + columns * tile_w + (columns - 1) * gutter
    sheet_h = header_h + tile_h + row_gap + len(parts) * (closeup_h + 40 + row_gap) + margin
    sheet = Image.new("RGB", (sheet_w, sheet_h), BACKGROUND)
    draw = ImageDraw.Draw(sheet)

    draw.text((margin, 18), "Stage D  ·  fixed dock pose  ·  24,000-triangle cap", fill=INK, font=font(26, True))
    draw.text((margin, 50), "Same viewpoint and geometry; only the LOD selection changes.",
              fill=MUTED, font=font(16))

    for index, policy in enumerate(POLICIES):
        x = margin + index * (tile_w + gutter)
        sheet.paste(fit(images[policy], tile_w, tile_h), (x, header_h))
        draw.text((x, header_h + tile_h + 4), TITLES[policy], fill=INK, font=font(17, True))
        if policy == "FullDetail":
            detail = "all L3 meshes"
        else:
            detail = f"{spend(selection, policy):,} triangles selected"

        draw.text((x, header_h + tile_h + 24), detail, fill=MUTED, font=font(15))

    y = header_h + tile_h + 58
    for part in parts:
        draw.text((margin, y), part.replace("_", " "), fill=ACCENT, font=font(18, True))
        y += 28
        for index, policy in enumerate(POLICIES):
            x = margin + index * (tile_w + gutter)
            image = crop(images[policy], bounds[part])
            sheet.paste(fit(image, tile_w, closeup_h), (x, y))
            if policy == "FullDetail":
                text = f"L3 (reference)  ·  {finest_triangles(selection, part):,} tris"
            else:
                level, triangles = selection[policy][part]
                text = f"L{level}  ·  {triangles:,} tris"
            draw.text((x, y + closeup_h + 4), text, fill=INK, font=font(15))
        y += closeup_h + 40 + row_gap

    sheet.save(directory / "stage-d-comparison.jpg", quality=90)
    print(f"{(directory / 'stage-d-comparison.jpg').relative_to(ROOT)}  parts={parts}")

    for part in parts:
        crops = []
        for policy in POLICIES:
            image = crop(images[policy], bounds[part])
            crops.append(fit(image, 520, 380))
        width = len(crops) * 520 + (len(crops) - 1) * gutter + margin * 2
        strip = Image.new("RGB", (width, 380 + 70), BACKGROUND)
        strip_draw = ImageDraw.Draw(strip)
        strip_draw.text((margin, 14), f"{part.replace('_', ' ')}  ·  close-up", fill=INK, font=font(22, True))
        for index, (policy, image) in enumerate(zip(POLICIES, crops)):
            x = margin + index * (520 + gutter)
            strip.paste(image, (x, 48))
            if policy == "FullDetail":
                text = f"L3 reference · {finest_triangles(selection, part):,} tris"
            else:
                level, triangles = selection[policy][part]
                text = f"L{level} · {triangles:,} tris"
            strip_draw.text((x + 4, 48 + 380 + 4), f"{TITLES[policy].split('  ')[-1]}: {text}",
                            fill=MUTED, font=font(14))
        output = directory / f"closeup-{part}.jpg"
        strip.save(output, quality=90)
        print(f"{output.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
