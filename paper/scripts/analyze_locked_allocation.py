#!/usr/bin/env python3
"""Validate and summarize the Phase 4 Unity quality and standalone timing captures."""

import argparse
import csv
import hashlib
import json
import math
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from statistics import mean

from analyze_standalone_timing import across_repeats, rows
from analyze_temporal_replay import p95

POLICIES = ("ScreenSize", "ViewAverage", "Silhouette", "ThreeNearest", "FixedBlend", "LearnedBlend")
COMPARISONS = (
    ("ScreenSize", "ViewAverage"),
    ("ViewAverage", "Silhouette"),
    ("ViewAverage", "ThreeNearest"),
    ("ThreeNearest", "LearnedBlend"),
    ("FixedBlend", "LearnedBlend"),
)
QUALITY_PROTOCOL = {
    "workbench": (6, 24, (4064, 6400, 10300)),
    "dock": (3, 24, (16000, 24000, 40000, 64000)),
    "flight": (3, 181, (32000, 64000, 112000)),
}
DOCK_ENDPOINTS = (
    ((-4, 4, -10), (4, 4, -8)),
    ((-3, 1.7, 7), (-3, 1.7, 12)),
    ((-3, 2.1, 16), (.5, 2.1, 17.4)),
)


@dataclass
class Decision:
    spend: int
    feasible: bool
    errors: list = field(default_factory=list)
    contours: list = field(default_factory=list)
    families: dict = field(default_factory=dict)
    levels: dict = field(default_factory=dict)
    tiny: int = 0
    exposed: int = 0
    triangle_sum: int = 0

    @property
    def error(self):
        return mean(self.errors) if self.errors else None


def match_spend(first, second):
    return 50 * abs(first - second) <= max(first, second)


def paired_quality(baseline, candidate):
    gains = []
    changed = 0
    for frame, before in baseline.items():
        after = candidate.get(frame)
        if after is None or not match_spend(before.spend, after.spend):
            continue
        if not (before.feasible and after.feasible) or before.error is None or after.error is None:
            continue
        gains.append(100 * (before.error - after.error))
        changed += before.levels != after.levels
    return dict(matched=len(gains), poses=len(baseline), gain_pp=mean(gains) if gains else None,
                wins=sum(gain > 1e-10 for gain in gains), losses=sum(gain < -1e-10 for gain in gains),
                ties=sum(abs(gain) <= 1e-10 for gain in gains), changed=changed)


def read_quality(folder):
    with (folder / "observations.csv").open(newline="", encoding="utf-8") as stream:
        return parse_observations(csv.DictReader(stream))


def parse_observations(observations):
    groups = defaultdict(dict)
    reference_counts = {}
    for row in observations:
        route, allocator, policy, part = (row[key] for key in ("route", "allocator", "policy", "part_id"))
        frame = int(row["frame"])
        cap = int(row["cap"] or "0")
        setting = row.get("threshold_scale", "") if allocator == "native" else ""
        if allocator == "exact":
            cap = int(row.get("requested_cap") or cap)
        spend, level, triangles, ref, candidate, intersection, union = (
            int(row[key]) for key in ("spent", "level", "triangles", "reference_pixels", "candidate_pixels",
                                      "intersection_pixels", "union_pixels")
        )
        feasibility = row["feasible"].lower()
        if feasibility not in ("true", "false"):
            raise ValueError(f"Invalid feasibility flag at {route}/{frame}")
        feasible = feasibility == "true"
        key = (route, allocator, cap, policy, setting)
        decision = groups[key].setdefault(frame, Decision(spend, feasible))
        if (part in decision.levels or spend != decision.spend or feasible != decision.feasible or
                min(spend, triangles, ref, candidate, intersection, union) < 0 or level < -1 or
                intersection > min(ref, candidate) or union != ref + candidate - intersection):
            raise ValueError(f"Invalid mask or duplicate selection at {key}/{frame}/{part}")
        reference_key = route, frame, part
        if reference_counts.setdefault(reference_key, ref) != ref:
            raise ValueError(f"Reference changed between policies at {reference_key}")
        decision.levels[part] = level
        decision.triangle_sum += triangles
        decision.tiny += 0 < ref < 16
        decision.exposed += ref == 0 and candidate > 0
        if ref >= 16:
            error = 1 - intersection / union
            decision.errors.append(error)
            family = row.get("family_id", part)
            decision.families.setdefault(family, []).append(error)
            contour = row.get("contour_p95_px", "")
            if contour:
                distance = float(contour)
                if not math.isfinite(distance) or distance < 0:
                    raise ValueError(f"Invalid contour distance at {reference_key}")
                decision.contours.append(distance)

    for (route, allocator, cap, policy, setting), frames in groups.items():
        for frame, decision in frames.items():
            if (decision.spend != decision.triangle_sum or
                    allocator == "greedy" and decision.feasible != (decision.spend <= cap)):
                raise ValueError(f"Invalid triangle accounting at {route}/{frame}/{allocator}/{policy}/{setting}")
    return groups


def check_frozen_poses(scope, folder, poses):
    positions = ("px", "py", "pz")
    if scope == "flight":
        keyed = {(row["route"], int(row["frame"])): row for row in poses}
        for frame in range(181):
            declared = keyed["flight-cockpit" if frame < 104 else "flight-chase", frame]
            cut = keyed["flight-cut", frame]
            for key in (*positions, "qx", "qy", "qz", "qw", "vertical_fov_deg"):
                if abs(float(cut[key]) - float(declared[key])) > 2e-5:
                    raise ValueError(f"Camera cut differs from the frozen source pose at frame {frame}: {key}")
        return
    if scope == "workbench":
        config = json.loads((folder / "config.json").read_text())
        traces = {trace["id"]: trace for trace in config["traces"]}
    for row in poses:
        t = int(row["frame"]) / 23
        if scope == "workbench":
            trace = traces[row["route"].split("-", 2)[-1]]
            angle = math.radians(37 + (1 - t) * trace["firstYaw"] + t * trace["lastYaw"])
            radius = (1 - t) * trace["firstRadius"] + t * trace["lastRadius"]
            height = (1 - t) * trace["firstHeight"] + t * trace["lastHeight"]
            expected = (radius * math.sin(angle), height, -radius * math.cos(angle))
        else:
            start, end = DOCK_ENDPOINTS[int(row["route"].rsplit("-", 1)[-1])]
            expected = tuple((1 - t) * a + t * b + offset for a, b, offset in zip(start, end, (.6, .25, -.4)))
        if any(abs(float(row[key]) - value) > 2e-5 for key, value in zip(positions, expected)):
            raise ValueError(f"Position differs from the frozen route at {row['route']}/{row['frame']}")


def quality_tables(root):
    summary, pairs, families = [], [], []
    for scope, (route_count, frame_count, caps) in QUALITY_PROTOCOL.items():
        folder = root / scope
        if not folder.is_dir():
            continue
        run = json.loads((folder / "run.json").read_text())
        if not run.get("complete") or run.get("smoke") or run["minimumReferencePixels"] != 16:
            raise ValueError(f"{scope} is not a complete frozen run")
        groups = read_quality(folder)
        shaded = defaultdict(list)
        for row in rows(folder, "shaded.csv"):
            allocator = row["allocator"]
            cap = int(row.get("requested_cap") or row["cap"])
            setting = row["threshold_scale"] if allocator == "native" else ""
            key = row["route"], allocator, cap, row["policy"], setting
            error = float(row["rgb_mean_absolute_error"])
            if not math.isfinite(error) or not 0 <= error <= 1 or int(row["frame"]) not in groups[key]:
                raise ValueError(f"Invalid shaded comparison at {key}")
            shaded[key].append(error)
        transitions = defaultdict(dict)
        for row in rows(folder, "transitions.csv"):
            key = row["route"], int(row["cap"]), row["policy"]
            frame = int(row["frame"])
            switched, active, pixels = (int(row[k]) for k in ("switched_parts", "active_parts", "changed_id_pixels"))
            change = float(row["weighted_error"])
            if (frame in transitions[key] or not 0 <= switched <= active or pixels < 0 or
                    not 0 <= change <= 1 or (pixels == 0) != (change == 0) or (not switched and pixels)):
                raise ValueError(f"Invalid same-pose transition at {key}/{frame}")
            transitions[key][frame] = switched, active, change
        resolved = rows(folder, "poses.csv")
        poses = [(row["route"], int(row["frame"])) for row in resolved]
        roster = Counter(route for route, _ in poses)
        if (len(roster) != route_count or set(roster.values()) != {frame_count} or
                set(poses) != {(route, frame) for route in roster for frame in range(frame_count)}):
            raise ValueError(f"Incomplete or duplicate {scope} poses")
        check_frozen_poses(scope, folder, resolved)
        for route in roster:
            for cap in caps:
                for policy in POLICIES:
                    captured = groups.get((route, "greedy", cap, policy, ""), {})
                    if set(captured) != set(range(frame_count)) or set(transitions[route, cap, policy]) != set(captured):
                        raise ValueError(f"Incomplete {route}/{cap}/{policy}")
                    if scope == "workbench":
                        exact = groups.get((route, "exact", cap, policy, ""), {})
                        baseline = groups.get((route, "exact", cap, POLICIES[0], ""), {})
                        if set(exact) != set(captured) or any(
                                exact[frame].spend != baseline[frame].spend for frame in exact):
                            raise ValueError(f"No shared exact-cost control at {route}/{cap}/{policy}")
            for anchor in ("AllCoarse", "AllFine"):
                if set(groups.get((route, "anchor", 0, anchor, ""), {})) != set(range(frame_count)):
                    raise ValueError(f"Incomplete {route}/{anchor}")
            if scope == "workbench":
                thresholds = json.loads((folder / "native-config.json").read_text())["multipliers"]
                native = [f for (name, engine, _, _, _), f in groups.items()
                          if name == route and engine == "native"]
                if len(native) != len(thresholds) or any(set(f) != set(range(frame_count)) for f in native):
                    raise ValueError(f"Incomplete Unity LODGroup control at {route}")

        for (route, allocator, cap, policy, setting), frames in sorted(groups.items()):
            eligible = [d.error for d in frames.values() if d.error is not None]
            contour = [value for decision in frames.values() for value in decision.contours]
            changes = transitions[route, cap, policy].values() if allocator == "greedy" else ()
            switches = sum(row[0] for row in changes)
            active_intervals = sum(row[1] for row in changes)
            shaded_errors = shaded[route, allocator, cap, policy, setting]
            finest = groups[route, "anchor", 0, "AllFine", ""] if allocator == "greedy" else {}
            summary.append(dict(scope=scope, route=route, allocator=allocator, cap=cap, policy=policy,
                                threshold_scale=setting, poses=len(frames), scored_poses=len(eligible),
                                mean_spend=mean(d.spend for d in frames.values()),
                                mean_error_pct=100 * mean(eligible) if eligible else None,
                                mean_unused=mean(cap - d.spend for d in frames.values()) if allocator == "greedy" else None,
                                overspends=sum(d.spend > cap for d in frames.values()) if allocator == "greedy" else 0,
                                infeasible=sum(not d.feasible for d in frames.values()),
                                saturated=sum(d.levels == finest[frame].levels for frame, d in frames.items())
                                if finest else None,
                                tiny_masks=sum(d.tiny for d in frames.values()),
                                false_exposures=sum(d.exposed for d in frames.values()), switches=switches,
                                switches_per_object_second=24 * switches / active_intervals
                                if scope == "flight" and active_intervals else None,
                                same_pose_switch_error_p95=p95([row[2] for row in changes if row[0]]),
                                contour_samples=len(contour), mean_part_contour_p95_px=mean(contour) if contour else None,
                                shaded_poses=len(shaded_errors),
                                mean_rgb_absolute_error=mean(shaded_errors) if shaded_errors else None))

        def compare(route, allocator, cap, baseline, candidate, before, after):
            if before and after:
                pairs.append(dict(scope=scope, route=route, allocator=allocator, cap=cap,
                                  baseline=baseline, candidate=candidate, **paired_quality(before, after)))
            if not before or not after or allocator != "greedy":
                return
            by_family = defaultdict(list)
            for frame, first in before.items():
                second = after.get(frame)
                if second is None or not (first.feasible and second.feasible and match_spend(first.spend, second.spend)):
                    continue
                for family in first.families.keys() & second.families.keys():
                    by_family[family].append(100 * (mean(first.families[family]) - mean(second.families[family])))
            for family, gains in sorted(by_family.items()):
                families.append(dict(scope=scope, route=route, cap=cap, baseline=baseline, candidate=candidate,
                                     family=family, matched_poses=len(gains), gain_pp=mean(gains)))

        for route in sorted(roster):
            native = [frames for (name, allocator, _, _, _), frames in sorted(groups.items())
                      if name == route and allocator == "native"]
            for cap in caps:
                for allocator in ("greedy", "exact"):
                    for baseline, candidate in COMPARISONS:
                        compare(route, allocator, cap, baseline, candidate,
                                groups.get((route, allocator, cap, baseline, "")),
                                groups.get((route, allocator, cap, candidate, "")))
                for policy in POLICIES if native else ():
                    greedy = groups[route, "greedy", cap, policy, ""]
                    nearest = {}
                    for frame, decision in greedy.items():
                        options = [variant[frame] for variant in native if frame in variant]
                        if options:
                            nearest[frame] = min(options, key=lambda d: abs(d.spend - decision.spend))
                    compare(route, "native-vs-greedy", cap, "NativeLODGroup", policy, nearest, greedy)
    return summary, pairs, families


def write_csv(path, records):
    if not records:
        return
    with path.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(records[0]))
        writer.writeheader()
        for record in records:
            writer.writerow({key: f"{value:.8g}" if isinstance(value, float) else value
                             for key, value in record.items()})


def quality_markdown(summary, paired):
    lines = ["# Locked allocation quality", "",
             "Mask error is averaged over visible objects with at least 16 reference pixels, "
             "then over poses within each route. A positive paired gain favors the candidate. "
             "The 2% spend rule uses the larger actual spend and includes equality.", "",
             "| Scope | Routes | Poses | Greedy decisions | Overspends |",
             "|---|---:|---:|---:|---:|"]
    greedy = [row for row in summary if row["allocator"] == "greedy"]
    for scope in QUALITY_PROTOCOL:
        group = [row for row in greedy if row["scope"] == scope]
        if group:
            route_poses = {row["route"]: row["poses"] for row in group}
            lines.append(f"| {scope} | {len(route_poses)} | {sum(route_poses.values())} | "
                         f"{sum(row['poses'] for row in group):,} | {sum(row['overspends'] for row in group)} |")
    lines += ["", "## Spend-matched quality", "",
              "The mean gives each matched route and cap equal weight. The range is descriptive. "
              "Repeated poses and the flight camera-cut route share scene content.", "",
              "| Scope | Baseline → candidate | Matched poses | Mean gain (pp) | Route/cap range (pp) | Wins / losses / ties |",
              "|---|---|---:|---:|---:|---:|"]
    for scope, cut in (("workbench", False), ("dock", False), ("flight", False), ("flight", True)):
        for baseline, candidate in COMPARISONS:
            group = [r for r in paired if (r["scope"], r["allocator"], r["baseline"], r["candidate"])
                     == (scope, "greedy", baseline, candidate) and (r["route"] == "flight-cut") == cut]
            if not group:
                continue
            gains = [r["gain_pp"] for r in group if r["gain_pp"] is not None]
            avg_gain = f"{mean(gains):+.3f}" if gains else "—"
            gain_range = f"{min(gains):+.3f} to {max(gains):+.3f}" if gains else "—"
            count = " / ".join(str(sum(r[k] for r in group)) for k in ("wins", "losses", "ties"))
            label = "flight cut" if cut else scope
            lines.append(f"| {label} | {baseline} → {candidate} | "
                         f"{sum(r['matched'] for r in group)}/{sum(r['poses'] for r in group)} | "
                         f"{avg_gain} | {gain_range} | {count} |")
    lines.extend(["", "## Workbench controls", "",
                  "| Control | Baseline → candidate | Matched poses | Mean gain (pp) |",
                  "|---|---|---:|---:|"])
    for control, baseline, candidate in (
        ("exact", "ThreeNearest", "LearnedBlend"),
        ("native-vs-greedy", "NativeLODGroup", "ViewAverage"),
        ("native-vs-greedy", "NativeLODGroup", "ThreeNearest"),
        ("native-vs-greedy", "NativeLODGroup", "LearnedBlend"),
    ):
        group = [r for r in paired if (r["allocator"], r["baseline"], r["candidate"])
                 == (control, baseline, candidate)]
        if group:
            gains = [r["gain_pp"] for r in group if r["gain_pp"] is not None]
            gain = f"{mean(gains):+.3f}" if gains else "—"
            lines.append(f"| {control} | {baseline} → {candidate} | {sum(r['matched'] for r in group)}/"
                         f"{sum(r['poses'] for r in group)} | {gain} |")
    lines.extend(["", "The CSVs contain the equal-cap outcomes, all-coarse and all-fine anchors and per-family paired effects. "
                  "Frames without an eligible reference mask are counted in coverage and excluded from mask-error averages. "
                  "Contour and shaded comparisons use sentinel poses.", ""])
    return "\n".join(lines)


def check_timing_parity(quality_folder, timing_folder):
    config = json.loads((timing_folder / "config.json").read_text())
    environment = json.loads((timing_folder / "environment.json").read_text())
    quality_config = (quality_folder / "workbench" / "config.json").read_bytes()
    if environment["configSha256"] != hashlib.sha256(quality_config).hexdigest():
        raise ValueError("Quality and timing used different source workbench protocols")
    groups = read_quality(quality_folder / "workbench")
    count = 0
    for row in rows(timing_folder, "frames.csv"):
        route = f"workbench-{row['layout']}-{row['trace']}"
        key = route, "greedy", int(row["cap"]), row["policy"], ""
        decision = groups[key][int(row["frame"])]
        levels = "|".join(str(decision.levels[part]) for part in config["partIds"])
        if int(row["spent"]) != decision.spend or row["levels"] != levels:
            raise ValueError(f"Quality and timing picks differ at {key}/{row['frame']}")
        count += 1
    return count


def timing_table(folder):
    config = json.loads((folder / "config.json").read_text())
    environment = json.loads((folder / "environment.json").read_text())
    caps = (4064, 6400, 10300)
    layouts = ("separated", "clutter")
    order = ("ScreenSize", "Silhouette", "ViewAverage", "ThreeNearest", "FixedBlend", "LearnedBlend")
    if (config["repeats"] != 5 or config["framesPerTrace"] != 24 or
            tuple(config["caps"]) != caps or tuple(config["policies"]) != order or
            config["warmupFrames"] <= 0 or environment["development"] or environment["vSync"] != 0 or
            environment["targetFrameRate"] != -1 or not environment["windowed"] or
            environment.get("powerMode") != environment.get("powerModeAfter") or
            (config["width"], config["height"], environment["width"], environment["height"]) !=
            (1280, 720, 1280, 720)):
        raise ValueError("Timing environment or config differs from the locked protocol")

    expected_order = []
    for repeat in range(5):
        for layout_slot in range(2):
            layout = (layout_slot + repeat) % 2
            for cap_slot in range(3):
                cap_index = (cap_slot + repeat + layout) % 3
                for slot in range(6):
                    policy = order[(slot + repeat + layout + cap_index) % 6]
                    expected_order.append((repeat, layouts[layout], caps[cap_index], slot, policy))
    poses = [(trace["id"], frame) for trace in config["traces"] for frame in range(24)]
    blocks = defaultdict(list)
    actual_order = []
    for row in rows(folder, "frames.csv"):
        block = (int(row["repeat"]), row["layout"], int(row["cap"]), int(row["slot"]), row["policy"])
        if not actual_order or block != actual_order[-1]:
            actual_order.append(block)
        spent = int(row["spent"])
        metrics = tuple(float(row[k]) for k in ("selector_ms", "swap_ms", "frame_ms", "allocated_bytes"))
        if spent < 0 or spent > block[2] or not all(math.isfinite(x) and x >= 0 for x in metrics):
            raise ValueError(f"Invalid timing measurement in {block}")
        blocks[block].append(((row["trace"], int(row["frame"])), (spent, row["levels"]), metrics))
    if expected_order != actual_order or any([r[0] for r in block] != poses for block in blocks.values()):
        raise ValueError("Missing or out-of-order timing block or pose")

    asynchronous = defaultdict(lambda: [[], []])
    valid_async = {(layout, cap, policy, repeat) for repeat, layout, cap, _, policy in expected_order}
    timestamp = 0
    for row in rows(folder, "gpu.csv"):
        key = row["layout"], int(row["cap"]), row["policy"], int(row["repeat"])
        observed = int(row["timestamp"])
        if key not in valid_async or observed <= timestamp:
            raise ValueError(f"Unexpected asynchronous timing sample at {key}")
        timestamp = observed
        for sample, metric in zip(asynchronous[key], ("cpu_ms", "gpu_ms")):
            if row[metric]:
                value = float(row[metric])
                if not math.isfinite(value) or value <= 0:
                    raise ValueError(f"Invalid {metric} in {key}")
                sample.append(value)
    indexed = {(layout, cap, policy, repeat): block
               for (repeat, layout, cap, _, policy), block in blocks.items()}
    summary = []
    for layout in layouts:
        for cap in caps:
            for policy in POLICIES:
                repeated = [indexed[layout, cap, policy, rep] for rep in range(5)]
                spending = [[r[1] for r in block] for block in repeated]
                if any(spend != spending[0] for spend in spending[1:]):
                    raise ValueError(f"Repeated timing passes selected different levels at {layout}/{cap}/{policy}")
                result = dict(layout=layout, cap=cap, policy=policy, repeats=len(repeated),
                              frames=sum(map(len, repeated)), mean_spend=mean(spend for spend, _ in spending[0]))
                samples = {name: [[r[2][i] * scale for r in block] for block in repeated]
                           for i, (name, scale) in enumerate(
                    (("selector_us", 1000), ("apply_us", 1000), ("wall_ms", 1), ("allocated_bytes", 1)))}
                for i, name in enumerate(("cpu_ms", "gpu_ms")):
                    samples[name] = [asynchronous[layout, cap, policy, rep][i] for rep in range(5)]
                for name, measurements in samples.items():
                    stats = across_repeats(measurements)
                    result[f"{name}_samples"] = sum(map(len, measurements))
                    result[f"{name}_median"] = stats["median"] if stats else None
                    result[f"{name}_p95"] = stats["p95"] if stats else None
                summary.append(result)

    baselines = {(r["layout"], r["cap"]): r["selector_us_p95"] for r in summary if r["policy"] == "Silhouette"}
    for row in summary:
        row["selector_p95_delta_us"] = row["selector_us_p95"] - baselines[row["layout"], row["cap"]]
        row["within_ceiling"] = row["selector_p95_delta_us"] <= 100
    return summary, environment


def timing_markdown(summary, environment, folder):
    power_file = folder / "power-source.txt"
    power = power_file.read_text().strip().replace("\n", ", ") if power_file.exists() else environment.get(
        "powerMode", "unrecorded")
    lines = ["# Locked standalone timing", "",
             f"{environment.get('os', 'Unknown OS')} · {environment.get('cpu', 'Unknown CPU')} · "
             f"{environment.get('gpu', 'Unknown GPU')} · {environment.get('graphicsApi', 'Unknown graphics API')}.",
             f"Unity {environment['unity']} · build `{environment['buildGuid']}` · "
             f"{environment['width']}×{environment['height']} windowed · VSync {environment['vSync']}.",
             f"Driver. {environment['driver']}.", f"Power settings. {power}.", "",
             "Values are medians of block-wise medians and block-wise p95s. The selector ceiling is "
             "100 µs of additional p95 time relative to Directional Silhouette at the same layout and cap. "
             "Frame timing samples from Unity are asynchronous.", "",
             "| Layout | Cap | Policy | Selector median / p95 (µs) | Apply median / p95 (µs) | "
             "Wall median / p95 (ms) | CPU median / p95 (ms) | GPU median / p95 (ms) | Selector p95 delta (µs) |",
             "|---|---:|---|---:|---:|---:|---:|---:|---:|"]

    def span(row, key):
        return ("—" if row[f"{key}_median"] is None else
                f"{row[f'{key}_median']:.3f} / {row[f'{key}_p95']:.3f}")

    for row in summary:
        values = " | ".join(span(row, key) for key in ("selector_us", "apply_us", "wall_ms", "cpu_ms", "gpu_ms"))
        delta = row["selector_p95_delta_us"]
        lines.append(f"| {row['layout']} | {row['cap']:,} | {row['policy']} | {values} | {delta:+.3f} |")
    lookup = rows(folder, "lookup.csv")
    calibration = sum(float(asset["calibration_seconds"]) for asset in lookup)
    lines.extend(["", "## Lookup payload and calibration", "",
                  f"The player calibrated {len(lookup)} families in {calibration:.6f} s total. The table lists "
                  "logical payload bytes by family. It excludes managed object overhead.", "",
                  "| Family | Directions (B) | View errors (B) | View means (B) | Blend means (B) | Learned weights (B) |",
                  "|---|---:|---:|---:|---:|---:|"])
    for asset in lookup:
        values = " | ".join(asset[key] for key in ("baked_direction_bytes", "baked_error_bytes", "mean_bytes",
                                                   "blend_mean_bytes", "learned_weight_bytes"))
        lines.append(f"| {asset['family']} | {values} |")
    return "\n".join(lines) + "\n"


def figures(output, quality, timing):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    names = ("Screen Size", "View Average", "Directional Silhouette", "Three Nearest", "Fixed Blend", "Learned Blend")
    colors = ("#5f6368", "#355f99", "#4b7f52", "#b4632a", "#8b66a0", "#a53553")
    if quality:
        scopes = [scope for scope in QUALITY_PROTOCOL if any(r["scope"] == scope for r in quality)]
        fig, axes = plt.subplots(1, len(scopes), layout="constrained", squeeze=False, figsize=(4.4 * len(scopes), 4))
        for axis, scope in zip(axes[0], scopes):
            for name, color, policy in zip(names, colors, POLICIES):
                points = defaultdict(list)
                for row in quality:
                    if (row["scope"] == scope and row["route"] != "flight-cut" and row["policy"] == policy and row["allocator"] == "greedy"
                            and row["mean_error_pct"] is not None):
                        points[row["cap"]].append((row["mean_spend"], row["mean_error_pct"]))
                if points:
                    xs, ys = zip(*(tuple(mean(values) for values in zip(*points[cap])) for cap in sorted(points)))
                    axis.plot(xs, ys, "o-", color=color, label=name, linewidth=1.3, markersize=3)
            axis.set(title=scope.capitalize(), xlabel="Actual triangles spent", ylabel="Mean silhouette error (%)")
            axis.grid(alpha=.2)
        axes[0][0].legend(fontsize=7, frameon=False)
        fig.savefig(output / "quality-versus-spend.svg")
        plt.close(fig)
    if timing:
        fig, axes = plt.subplots(1, 2, layout="constrained", sharey=True, figsize=(8.8, 4))
        for axis, layout in zip(axes, ("separated", "clutter")):
            for name, color, policy in zip(names, colors, POLICIES):
                records = [r for r in timing if r["layout"] == layout and r["policy"] == policy]
                axis.plot([r["cap"] for r in records], [r["selector_p95_delta_us"] for r in records],
                          "o-", color=color, label=name, linewidth=1.3, markersize=3)
            axis.axhline(100, linewidth=.8, color="#a83030", linestyle="--", label="Registered ceiling")
            axis.set(title=layout.capitalize(), xlabel="Triangle cap", ylabel="Additional selector p95 (µs)")
            axis.grid(alpha=.2)
        axes[0].legend(fontsize=7, frameon=False)
        fig.savefig(output / "selector-timing.svg")
        plt.close(fig)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--quality", type=Path)
    parser.add_argument("--timing", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--figures", action="store_true")
    args = parser.parse_args()
    if not (args.quality or args.timing):
        parser.error("provide --quality or --timing")
    args.out.mkdir(parents=True, exist_ok=True)
    quality, timing = [], []
    if args.quality:
        quality, pairs, families = quality_tables(args.quality)
        if not quality:
            raise ValueError(f"No quality captures under {args.quality}")
        write_csv(args.out / "quality-summary.csv", quality)
        write_csv(args.out / "quality-matched.csv", pairs)
        write_csv(args.out / "quality-by-family.csv", families)
        (args.out / "quality.md").write_text(quality_markdown(quality, pairs), encoding="utf-8")
    if args.timing:
        timing, environment = timing_table(args.timing)
        if args.quality and (args.quality / "workbench").is_dir():
            count = check_timing_parity(args.quality, args.timing)
            print(f"Verified {count:,} timing decisions against the workbench quality capture.")
        write_csv(args.out / "timing-summary.csv", timing)
        (args.out / "timing.md").write_text(timing_markdown(timing, environment, args.timing), encoding="utf-8")
    if args.figures:
        figures(args.out, quality, timing)


if __name__ == "__main__":
    main()
