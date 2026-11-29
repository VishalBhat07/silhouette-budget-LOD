#!/usr/bin/env python3
"""Assemble the Stage D flight JPEG frame folders into animated WebP clips.

The capture pass writes one JPEG per rendered frame so the clips can be rebuilt
without re-entering Unity. Animated WebP matches the Stage B review artefacts and
needs no external encoder.
"""
from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_ROOT = ROOT / "Results" / "orbital-study" / "flight-stage-d"


def frame_files(directory: Path) -> list[Path]:
    files = sorted(directory.glob("frame-*.jpg"))
    if not files:
        raise SystemExit(f"No frame-*.jpg files in {directory}")
    return files


def save_clip(directory: Path, output: Path, fps: int, quality: int, scale: float) -> None:
    files = frame_files(directory)
    if len(files) < 2:
        raise SystemExit(f"At least two frames are required in {directory}")
    images = []
    for path in files:
        image = Image.open(path).convert("RGB")
        if scale < 1:
            image = image.resize((round(image.width * scale), round(image.height * scale)),
                                 Image.LANCZOS)
        images.append(image)
    output.parent.mkdir(parents=True, exist_ok=True)
    # The capture includes the endpoint. Split the last interval between its two poses.
    duration_ms = round((len(images) - 1) * 1000 / fps)
    times = [round(i * 1000 / fps) for i in range(len(images) - 1)]
    times.extend([round((times[-1] + duration_ms) / 2), duration_ms])
    durations = [stop - start for start, stop in zip(times, times[1:])]
    images[0].save(
        output,
        save_all=True,
        append_images=images[1:],
        duration=durations,
        loop=0,
        quality=quality,
        method=4,
    )
    print(f"{output.relative_to(ROOT)}  {len(images)} frames  {duration_ms / 1000:.2f}s", flush=True)


def label(draw: ImageDraw.ImageDraw, text: str, xy: tuple[int, int], size: int) -> None:
    try:
        font = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", size)
    except OSError:
        font = ImageFont.load_default()
    draw.text(xy, text, fill=(255, 255, 255), font=font)


def contact_sheet(directory: Path, output: Path, columns: int = 6) -> None:
    files = frame_files(directory)
    picks = [files[round(i * (len(files) - 1) / (columns - 1))] for i in range(columns)]
    thumbs = [Image.open(path).convert("RGB") for path in picks]
    width = 320
    height = round(thumbs[0].height * width / thumbs[0].width)
    gutter = 8
    sheet = Image.new("RGB", (columns * width + (columns - 1) * gutter, height + 34), (10, 18, 24))
    draw = ImageDraw.Draw(sheet)
    for index, (path, image) in enumerate(zip(picks, thumbs)):
        x = index * (width + gutter)
        sheet.paste(image.resize((width, height), Image.LANCZOS), (x, 30))
        label(draw, f"{int(path.stem.split('-')[1]) / 24:.2f}s", (x + 6, 6), 16)
    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(output, quality=88)
    print(f"{output.relative_to(ROOT)}  {columns} keyframes")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=DEFAULT_ROOT)
    parser.add_argument("--fps", type=int, default=24)
    parser.add_argument("--quality", type=int, default=78)
    parser.add_argument("--scale", type=float, default=0.6,
                        help="Resize factor before encoding; 0.6 turns 1600x900 into 960x540.")
    parser.add_argument("--only", default="", help="Comma-separated clip names to build.")
    args = parser.parse_args()

    frames = args.root / "frames"
    clips = args.root / "clips"
    names = [name.strip() for name in args.only.split(",") if name.strip()] or ["cockpit", "chase", "switch"]
    for name in names:
        save_clip(frames / name, clips / f"{name}.webp", args.fps, args.quality, args.scale)
    if "cockpit" in names:
        contact_sheet(frames / "cockpit", clips / "cockpit-contact.jpg")
    if "chase" in names:
        contact_sheet(frames / "chase", clips / "chase-contact.jpg")


if __name__ == "__main__":
    main()
