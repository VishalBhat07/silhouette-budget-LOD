#!/usr/bin/env python3
"""Regenerate the manuscript's vector PDF charts and capture plates."""

import argparse
import csv
from pathlib import Path
from statistics import mean

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.colors import LinearSegmentedColormap
from matplotlib.lines import Line2D
from matplotlib.patches import FancyArrowPatch, Rectangle
from matplotlib.ticker import MaxNLocator
from PIL import Image

from generate_tables import weighted


PAPER = Path(__file__).resolve().parents[1]
INK = "#152840"
MUTED = "#526077"
GRID = "#d7dfe9"
POLICIES = {
    "ScreenSize": ("Screen Size", "#536171", "s", (0, (4, 2))),
    "ViewAverage": ("View Average", "#1564a5", "o", "-"),
    "Silhouette": ("Directional Silhouette", "#087d68", "^", (0, (3, 2, 1, 2))),
    "ThreeNearest": ("Three Nearest", "#bc4b19", "D", (0, (2, 2))),
    "FixedBlend": ("Fixed Blend", "#765394", "v", (0, (1, 2))),
    "LearnedBlend": ("Learned Blend", "#aa2f5e", "P", "-"),
}
SCOPES = ("workbench", "dock", "flight")
LABELS = ("Workbench", "Dock", "Main flight")
MAIN_POLICIES = ("ScreenSize", "ViewAverage", "ThreeNearest", "FixedBlend", "LearnedBlend")

plt.rcParams.update({
    "font.family": "DejaVu Sans", "font.size": 8, "pdf.fonttype": 42,
    "axes.titlesize": 9, "axes.titleweight": "bold", "axes.titlecolor": INK,
    "axes.labelsize": 8, "axes.labelcolor": INK, "axes.edgecolor": GRID,
    "xtick.color": MUTED, "ytick.color": MUTED, "text.color": INK,
    "axes.spines.top": False, "axes.spines.right": False, "legend.fontsize": 7.5,
    "savefig.dpi": 300, "savefig.facecolor": "white",
})


def records(path):
    with path.open(newline="", encoding="utf-8") as stream:
        return list(csv.DictReader(stream))


def save(fig, output, name):
    path = output / f"{name}.pdf"
    fig.savefig(path, metadata={"CreationDate": None, "ModDate": None})
    plt.close(fig)
    print(path)


def plot_policy(axis, policy, x, y):
    label, color, marker, dash = POLICIES[policy]
    axis.plot(x, y, label=label, color=color, marker=marker, linestyle=dash,
              linewidth=1.15, markersize=4, markeredgecolor="white", markeredgewidth=.45)


def policy_legend(fig, axis, extra=()):
    handles, labels = axis.get_legend_handles_labels()
    extra_handles, extra_labels = zip(*extra) if extra else ((), ())
    fig.legend([*handles, *extra_handles], [*labels, *extra_labels], loc="lower center",
               bbox_to_anchor=(.5, .015), ncols=4 if extra else 3, frameon=False, columnspacing=1.45)


def grid(axis):
    axis.set_axisbelow(True)
    axis.grid(axis="y", color=GRID, linewidth=.55)
    axis.tick_params(length=2.5, width=.55)


def cap_label(cap):
    return f"{cap / 1000:g}"


def allocation_pipeline(output):
    fig = plt.figure(figsize=(7.05, 2.25))
    axis = fig.add_axes((.015, .035, .97, .93))
    axis.set(xlim=(0, 4.38), ylim=(0, 2.35))
    axis.axis("off")
    cards = (
        (.05, 1.5, "Bake silhouettes", "Sample object-space views\nCompare each level with L3", "#eef4f9"),
        (1.15, 1.5, "Fit blend weights", "Hide each baked view in turn\nFit per family and mesh level", "#eef4f9"),
        (.05, .30, "Set frame inputs", "Camera, triangle cap and\nfrustum-active meshes", "#f4f6f8"),
        (1.15, .30, "Predict loss", "Apply one of six policies\nto every candidate mesh", "#f4f6f8"),
        (2.25, .30, "Allocate triangles", "Rank affordable upgrades\nby loss reduction per triangle", "#f4f6f8"),
        (3.35, .30, "Evaluate selections", "Render selected meshes\nand L3 at the same pose", "#eaf4f3"),
    )
    width, height = .98, .66
    for x, y, title, detail, fill in cards:
        axis.add_patch(Rectangle((x, y), width, height, facecolor=fill, edgecolor=GRID, linewidth=.8))
        axis.text(x + width / 2, y + .47, title, ha="center", va="center", fontsize=8.5, weight="bold")
        axis.text(x + width / 2, y + .22, detail, ha="center", va="center", fontsize=7.0, color=MUTED)
    for x, y in [(1.03, 1.83), (1.03, .63), (2.13, .63), (3.23, .63)]:
        axis.add_patch(FancyArrowPatch((x, y), (x + .12, y), arrowstyle="-|>", color=MUTED,
                                       mutation_scale=8, linewidth=.8))
    for start, end in [((.54, 1.50), (1.41, .97)), ((1.64, 1.50), (1.64, .97))]:
        axis.add_patch(FancyArrowPatch(start, end, arrowstyle="-|>", color=MUTED,
                                       mutation_scale=8, linewidth=.8))
    axis.text(2.31, 1.81, "Offline calibration on baked views", color=MUTED, va="center", fontsize=8)
    axis.text(.05, .12, "Per-frame selection and held-out measurement", color=MUTED, va="center", fontsize=8)
    save(fig, output, "allocation-pipeline")


def quality_spend(summary, output, *, policies=POLICIES, name="quality-spend", pose_weighted=False):
    greedy = [row for row in summary if row["allocator"] == "greedy" and row["route"] != "flight-cut"]
    fig, axes = plt.subplots(1, 3, figsize=(7.05, 2.75))
    fig.subplots_adjust(left=.085, right=.985, top=.88, bottom=.32, wspace=.33)
    for axis, scope, title in zip(axes, SCOPES, LABELS):
        scoped = [row for row in greedy if row["scope"] == scope]
        caps = sorted({int(row["cap"]) for row in scoped})
        for policy in policies:
            spend, error = [], []
            for cap in caps:
                group = [row for row in scoped if row["policy"] == policy and int(row["cap"]) == cap]
                if pose_weighted:
                    spend.append(weighted(group, "mean_spend", "poses") / 1000)
                    error.append(weighted(group, "mean_error_pct", "scored_poses"))
                else:
                    # Retain the legacy overview's equal route weights.
                    spend.append(mean(float(row["mean_spend"]) for row in group) / 1000)
                    error.append(mean(float(row["mean_error_pct"]) for row in group if row["mean_error_pct"]))
            plot_policy(axis, policy, spend, error)
        axis.set_title(title, loc="left")
        axis.set_ylim(bottom=-.17)
        if pose_weighted:
            axis.xaxis.set_major_locator(MaxNLocator(nbins=4))
        grid(axis)
    axes[0].set_ylabel("Mean silhouette error (%)")
    fig.text(.535, .178, "Mean triangles spent (thousands)", ha="center")
    policy_legend(fig, axes[0])
    save(fig, output, name)


def route_cap_effects(matched, output):
    comparisons = (
        ("ScreenSize", "ViewAverage", "Screen Size\n→ View Average"),
        ("ViewAverage", "ThreeNearest", "View Average\n→ Three Nearest"),
        ("ThreeNearest", "LearnedBlend", "Three Nearest\n→ Learned Blend"),
    )
    greedy = [row for row in matched if row["allocator"] == "greedy"]
    values = {(row["route"], int(row["cap"]), row["baseline"], row["candidate"]): row for row in greedy}
    palette = LinearSegmentedColormap.from_list("paired_gain", ("#a84231", "#fbfbfa", "#176b8d"))
    palette.set_bad("#e1e5eb")
    limit = 9
    fig = plt.figure(figsize=(7.05, 4.95))
    layout = fig.add_gridspec(3, 3, height_ratios=(6, 3, 3), left=.15, right=.93, top=.91,
                              bottom=.13, hspace=.48, wspace=.14)
    route_labels = {"flight-chase": "Chase", "flight-cockpit": "Cockpit", "flight-cut": "Camera cut"}
    for row_index, scope in enumerate(SCOPES):
        scoped = [row for row in greedy if row["scope"] == scope]
        routes = sorted({row["route"] for row in scoped})
        caps = sorted({int(row["cap"]) for row in scoped})
        for col_index, (baseline, candidate, title) in enumerate(comparisons):
            axis = fig.add_subplot(layout[row_index, col_index])
            rows = [[values[(route, cap, baseline, candidate)] for cap in caps] for route in routes]
            gains = np.array([[float(row["gain_pp"]) if row["gain_pp"] else np.nan for row in group]
                              for group in rows])
            heatmap = axis.imshow(gains, aspect="auto", cmap=palette, vmin=-limit, vmax=limit)
            axis.set_xticks(range(len(caps)), [cap_label(cap) for cap in caps])
            labels = [route_labels.get(route, route.removeprefix("workbench-").replace("-high-orbit", " orbit")
                      .replace("-dolly", " dolly").replace("-grazing", " grazing").title()) for route in routes]
            axis.set_yticks(range(len(routes)), labels if col_index == 0 else [])
            axis.tick_params(length=0, labelsize=7)
            axis.set_xticks(np.arange(.5, len(caps)), minor=True)
            axis.set_yticks(np.arange(.5, len(routes)), minor=True)
            axis.grid(which="minor", color="white", linewidth=.8)
            axis.tick_params(which="minor", length=0)
            for spine in axis.spines.values():
                spine.set_visible(False)
            for i, group in enumerate(gains):
                for j, gain in enumerate(group):
                    label = "—" if np.isnan(gain) else f"{gain:+.2f}" if abs(gain) >= .005 else "0.00"
                    axis.text(j, i, label, ha="center", va="center", fontsize=7.2,
                              color="white" if abs(gain) > 5.3 else INK)
            if row_index == 0:
                axis.set_title(title, fontsize=8, loc="center", pad=6)
    colorbar_axis = fig.add_axes([.945, .13, .012, .78])
    fig.colorbar(heatmap, cax=colorbar_axis, ticks=[-9, -6, -3, 0, 3, 6, 9])
    colorbar_axis.tick_params(length=2, labelsize=7)
    fig.text(.54, .045, "Triangle cap (thousands)   ·   Cell values show matched gain (pp)", ha="center")
    save(fig, output, "route-cap-effects")


def switch_and_cut(summary, transitions, output):
    fig, axes = plt.subplots(1, 3, figsize=(7.05, 2.85), gridspec_kw={"width_ratios": [1, 1, 1.13]})
    fig.subplots_adjust(left=.085, right=.98, top=.87, bottom=.30, wspace=.43)
    caps = [32000, 64000, 112000]
    for axis, route in zip(axes, ("flight-cockpit", "flight-chase", "flight-cut")):
        for policy in POLICIES:
            if route == "flight-cut":
                group = [row for row in transitions if row["route"] == route and row["frame"] == "104"
                         and row["policy"] == policy]
                group.sort(key=lambda row: int(row["cap"]))
                y = [float(row["weighted_error"]) * 100 for row in group]
            else:
                group = [row for row in summary if row["route"] == route and row["policy"] == policy
                         and row["allocator"] == "greedy"]
                group.sort(key=lambda row: int(row["cap"]))
                y = [float(row["switches_per_object_second"]) for row in group]
            assert [int(row["cap"]) for row in group] == caps
            plot_policy(axis, policy, range(len(caps)), y)
        axis.set_xticks(range(len(caps)), [cap_label(cap) for cap in caps])
        grid(axis)
    axes[0].set_title("Cockpit route", loc="left")
    axes[1].set_title("Chase route", loc="left")
    axes[2].set_title("Cut at frame 104", loc="left")
    shared_top = max(axis.get_ylim()[1] for axis in axes[:2])
    for axis in axes[:2]:
        axis.set_ylim(-.035, shared_top)
    axes[0].set_ylabel("Switches / active object-second")
    axes[2].set_ylabel("Same-pose mask change (%)")
    fig.text(.535, .17, "Triangle cap (thousands)", ha="center")
    policy_legend(fig, axes[0])
    save(fig, output, "switch-and-cut")


def selector_overhead(timing, output):
    fig, axes = plt.subplots(1, 2, figsize=(7.05, 2.75), sharey=True)
    fig.subplots_adjust(left=.10, right=.98, top=.87, bottom=.32, wspace=.15)
    deltas = [float(row["selector_p95_delta_us"]) for row in timing]
    bottom, top = min(deltas) - 9, max(deltas) + 9
    for axis, layout in zip(axes, ("separated", "clutter")):
        scoped = [row for row in timing if row["layout"] == layout]
        caps = sorted({int(row["cap"]) for row in scoped})
        axis.axhspan(100, top, color="#faebea", zorder=0)
        axis.axhline(100, color="#a84231", linewidth=.8, dashes=(4, 2))
        for policy in POLICIES:
            group = sorted((row for row in scoped if row["policy"] == policy), key=lambda row: int(row["cap"]))
            plot_policy(axis, policy, range(len(caps)), [float(row["selector_p95_delta_us"]) for row in group])
        axis.set_ylim(bottom, top)
        axis.set_xticks(range(len(caps)), [cap_label(cap) for cap in caps])
        axis.set_title(f"{layout.title()} workbench", loc="left")
        grid(axis)
    axes[0].set_ylabel("Added selector p95 (µs)")
    fig.text(.54, .178, "Triangle cap (thousands)", ha="center")
    policy_legend(fig, axes[0], [(Line2D([], [], color="#a84231", dashes=(4, 2)), "100 µs ceiling")])
    save(fig, output, "selector-overhead")


def guide_crops(data, output):
    panels = (
        ("bank-chase-32000", "shuttle-port-engine", "Port engine cage · Chase"),
        ("bank-chase-32000", "aperture-port-coolant", "Port coolant · Chase"),
        ("bank-cockpit-32000", "aperture-port-coupling", "Port coupling · Cockpit"),
    )
    labels = ("Full detail", "Screen Size", "View Average", "Three Nearest")
    keys = ("FullDetail", "ScreenSize", "ViewAverage", "ThreeNearest")
    fig, axes = plt.subplots(3, 4, figsize=(7.05, 5.12))
    fig.subplots_adjust(left=.024, right=.976, bottom=.018, top=.905, wspace=.025, hspace=.62)
    for axes_row, (capture, part, title) in zip(axes, panels):
        folder = data / "guided-development" / capture
        levels = {row["policy"]: row["level"] for row in records(folder / "selection.csv") if row["part"] == part}
        levels["FullDetail"] = "3"
        with Image.open(folder / f"{part}.png") as sheet:
            # The source is a 2×2 plate, each cell containing a 390×390 crop
            # beneath its original label. Render the labels at manuscript size.
            assert sheet.size == (792, 864)
            for i, (axis, key, label) in enumerate(zip(axes_row, keys, labels)):
                left = (i % 2) * 402
                top = (i // 2) * 438 + 36
                image = sheet.crop((left, top, left + 390, top + 390))
                axis.imshow(image, interpolation="nearest")
                axis.axis("off")
                axis.set_title(f"{label}  ·  L{levels[key]}", fontsize=7.4, fontweight="normal", pad=3)
        pos = axes_row[0].get_position()
        fig.text(.025, pos.y1 + .05, title, fontsize=9, fontweight="bold")
    save(fig, output, "guide-crops")


def guide_comparison(data, output, capture, policies, parts, name):
    folder = data / "guided-development" / capture
    selection = records(folder / "selection.csv")
    pose_cap = int(records(folder / "pose.csv")[0]["cap"])
    spends = {policy: {int(row["spent"]) for row in selection if row["policy"] == policy}.pop()
              for policy in policies}
    assert all(spend <= pose_cap for spend in spends.values())
    if capture == "bank-cockpit-32000":
        assert len(set(spends.values())) == 1

    columns = ("FullDetail", *policies)
    labels = ("Full-detail reference", *(POLICIES[policy][0] for policy in policies))
    plate_index = {"FullDetail": 0, "ScreenSize": 1, "ViewAverage": 2, "ThreeNearest": 3}
    num_rows = len(parts) + 1
    fig, axes = plt.subplots(num_rows, len(columns), figsize=(7.05, 1.65 + 1.72 * len(parts)))
    fig.subplots_adjust(left=.025, right=.975, top=.90, bottom=.025, wspace=.035, hspace=.49)

    for axis, key, label in zip(axes[0], columns, labels):
        with Image.open(folder / f"{key}.png") as frame:
            axis.imshow(frame)
        axis.axis("off")
        spend = f"\n{spends[key]:,} triangles" if key in spends else ""
        axis.set_title(f"{label}{spend}", fontsize=8.4, pad=3)

    for axes_row, (part, part_label) in zip(axes[1:], parts):
        levels = {row["policy"]: row["level"] for row in selection if row["part"] == part}
        levels["FullDetail"] = "3"
        with Image.open(folder / f"{part}.png") as sheet:
            assert sheet.size == (792, 864)
            for axis, key in zip(axes_row, columns):
                i = plate_index[key]
                left = (i % 2) * 402
                top = (i // 2) * 438 + 78
                axis.imshow(sheet.crop((left, top, left + 390, top + 306)), interpolation="nearest")
                axis.set_title(f"{part_label} · L{levels[key]}", fontsize=8, pad=3)
                axis.axis("off")
    save(fig, output, name)


def scene_montage(data, output):
    panels = (
        ("departure-chase", "(a) Departure · Chase"),
        ("bank-cockpit", "(b) Bank · Cockpit"),
        ("jump-exit-chase", "(c) Jump exit · Chase"),
        ("touchdown-cockpit", "(d) Touchdown · Cockpit"),
    )
    folder = data / "orbital-study" / "flight-stage-d" / "standalone"
    fig, axes = plt.subplots(2, 2, figsize=(7.05, 4.25))
    fig.subplots_adjust(left=.012, right=.988, top=.95, bottom=.012, wspace=.03, hspace=.16)
    for axis, (name, title) in zip(axes.flat, panels):
        with Image.open(folder / f"standalone-{name}.png") as picture:
            axis.imshow(picture)
        axis.set_title(title, fontsize=8.5, loc="left", pad=3)
        axis.axis("off")
    save(fig, output, "scene-montage")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, default=PAPER / "data")
    parser.add_argument("--output", type=Path, default=PAPER / "figures")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    benchmarks = args.data / "allocation-benchmarks"
    quality = records(benchmarks / "quality-summary.csv")
    transitions = records(args.data / "allocation-quality" / "flight" / "transitions.csv")
    allocation_pipeline(args.output)
    quality_spend(quality, args.output)
    quality_spend(quality, args.output, policies=MAIN_POLICIES, name="main-quality-spend", pose_weighted=True)
    matched = records(benchmarks / "quality-matched.csv")
    timing = records(benchmarks / "timing-summary.csv")
    route_cap_effects(matched, args.output)
    switch_and_cut(quality, transitions, args.output)
    selector_overhead(timing, args.output)
    guide_crops(args.data, args.output)
    guide_comparison(args.data, args.output, "bank-chase-32000", ("ScreenSize", "ViewAverage"),
                     (("shuttle-port-engine", "Port engine cage"),
                      ("aperture-port-coolant", "Coolant assembly")), "chase-allocation")
    guide_comparison(args.data, args.output, "bank-cockpit-32000", ("ViewAverage", "ThreeNearest"),
                     (("aperture-port-coupling", "Aperture coupling"),), "cockpit-equal-spend")
    scene_montage(args.data, args.output)


if __name__ == "__main__":
    main()
