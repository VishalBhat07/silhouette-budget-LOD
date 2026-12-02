#!/usr/bin/env python3
"""Summarize the Unity Phase 2 development replay."""
import argparse
import csv
from collections import defaultdict
from itertools import combinations
from pathlib import Path
from statistics import mean

LAYOUTS = ("separated", "clutter")
POLICIES = ("ScreenSize", "ViewAverage", "Silhouette", "ThreeNearest", "FixedBlend", "LearnedBlend")


def read_rows(path):
    with path.open(newline="") as stream:
        return list(csv.DictReader(stream))


def summarize(root):
    decisions = {}
    predictions = defaultdict(list)
    costs = defaultdict(dict)
    experiments = Path(__file__).resolve().parents[1] / "data" / "Experiments"
    for name in ("pilot-meshes.csv", "expanded-meshes.csv"):
        for row in read_rows(experiments / name):
            costs[row["part_id"]][int(row["level"])] = int(row["triangles"])
    for layout in LAYOUTS:
        folder = root / layout
        reference_counts = {}
        for row in read_rows(folder / "observations.csv"):
            pose = layout, row["trace"], int(row["frame"])
            key = *pose, int(row["cap"]), row["policy"]
            record = decisions.setdefault(key, {"spend": int(row["spent"]), "parts": {}, "errors": []})
            part = row["part_id"]
            level, triangles = int(row["level"]), int(row["triangles"])
            if part in record["parts"] or record["spend"] != int(row["spent"]):
                raise ValueError(f"Inconsistent row for {key}: {part}")
            if costs[part][level] != triangles:
                raise ValueError(f"Mesh manifest disagrees with captured cost for {part} L{level}")
            reference_count = int(row["reference_pixels"])
            if reference_counts.setdefault((*pose, part), reference_count) != reference_count:
                raise ValueError(f"Reference mask changed at {pose} for {part}")
            record["parts"][part] = (level, triangles)
            if reference_count >= 16:
                record["errors"].append(1 - int(row["intersection_pixels"]) / int(row["union_pixels"]))

        for row in read_rows(folder / "predictions.csv"):
            predictions[layout, row["trace"], int(row["frame"])].append(row)
    poses = sorted({key[:4] for key in decisions})
    if len(poses) != 216 or len(decisions) != len(poses) * len(POLICIES):
        raise ValueError("Incomplete replay. Expected 216 pose/cap pairs and six policies per pair.")
    for key, record in decisions.items():
        if (len(record["parts"]) != 8 or sum(cost for _, cost in record["parts"].values()) != record["spend"]
                or record["spend"] > key[3]):
            raise ValueError(f"Invalid selection at {key}")
        record["error"] = mean(record["errors"])

    print("## Prediction and upgrade ranking\n")
    print("| Predictor | Mean absolute error (pp) | Upgrade ranking agreement |")
    print("|---|---:|---:|")
    for policy in POLICIES[1:]:
        abs_errors = []
        agreement = []
        for rows in predictions.values():
            upgrades = []
            for part in sorted({row["part_id"] for row in rows}):
                levels = sorted((row for row in rows if row["part_id"] == part), key=lambda row: int(row["level"]))
                for row in levels[:-1]:
                    abs_errors.append(abs(float(row[policy]) - float(row["measured_error"])))
                for lower, higher in combinations(levels, 2):
                    extra = costs[part][int(higher["level"])] - costs[part][int(lower["level"])]
                    upgrades.append(((float(lower["measured_error"]) - float(higher["measured_error"])) / extra,
                                     (float(lower[policy]) - float(higher[policy])) / extra))
            agree = []
            for a, b in combinations(upgrades, 2):
                if a[0] == b[0]:
                    continue
                agree.append(.5 if a[1] == b[1] else float((a[0] > b[0]) == (a[1] > b[1])))
            if agree:
                agreement.append(mean(agree))
        print(f"| {policy} | {100 * mean(abs_errors):.3f} | {100 * mean(agreement):.2f}% |")

    print("\n## Allocated render quality\n")
    print("| Policy | Equal-cap mean error | Mean spend | Matched poses vs learned | Learned gain (pp) |")
    print("|---|---:|---:|---:|---:|")
    learned = [decisions[*pose, "LearnedBlend"] for pose in poses]
    for policy in POLICIES:
        baseline = [decisions[*pose, policy] for pose in poses]
        matched = [100 * (a["error"] - b["error"]) for a, b in zip(baseline, learned)
                   if 50 * abs(a["spend"] - b["spend"]) <= max(a["spend"], b["spend"])]
        gain = f"{mean(matched):+.3f}" if matched else "—"
        print(f'| {policy} | {100 * mean(r["error"] for r in baseline):.3f}% | '
              f'{mean(r["spend"] for r in baseline):.1f} | {len(matched)}/{len(poses)} | {gain} |')

    strongest = min(POLICIES[:-1], key=lambda policy: mean(decisions[*pose, policy]["error"] for pose in poses))
    print(f"\n## Matched comparisons against {strongest}\n")
    print("| Layout | Cap | Matched poses | Learned gain (pp) |")
    print("|---|---:|---:|---:|")
    for layout in LAYOUTS:
        for cap in sorted({pose[3] for pose in poses}):
            pairs = [(decisions[*pose, strongest], decisions[*pose, "LearnedBlend"])
                     for pose in poses if pose[0] == layout and pose[3] == cap]
            gains = [100 * (a["error"] - b["error"]) for a, b in pairs
                     if 50 * abs(a["spend"] - b["spend"]) <= max(a["spend"], b["spend"])]
            gain = f"{mean(gains):+.3f}" if gains else "—"
            print(f"| {layout} | {cap:,} | {len(gains)}/{len(pairs)} | {gain} |")

    print("\n## Allocation examples\n")
    changes = sum(decisions[*pose, "ThreeNearest"]["parts"] != decisions[*pose, "LearnedBlend"]["parts"]
                  for pose in poses)
    print(f"The learned blend changed allocations on {changes}/{len(poses)} pose/cap pairs "
          "relative to three-view interpolation.\n")
    for same in (False, True):
        for pose in poses:
            baseline, candidate = (decisions[*pose, policy] for policy in ("ThreeNearest", "LearnedBlend"))
            if (baseline["parts"] == candidate["parts"]) != same:
                continue
            if same and not any(row["ThreeNearest"] != row["LearnedBlend"]
                                for row in predictions[pose[:3]]):
                continue
            if 50 * abs(baseline["spend"] - candidate["spend"]) > max(baseline["spend"], candidate["spend"]):
                continue
            print(f'- {pose[0]}, {pose[1]}, frame {pose[2]}, cap {pose[3]:,}. '
                  f'ThreeNearest used {baseline["spend"]:,} triangles at {100 * baseline["error"]:.3f}% error. '
                  f'LearnedBlend used {candidate["spend"]:,} at {100 * candidate["error"]:.3f}%.')
            for part, (before, _) in baseline["parts"].items():
                after = candidate["parts"][part][0]
                if before != after:
                    print(f'  - {part} moved from L{before} to L{after}.')
            if same:
                row = next(row for row in predictions[pose[:3]] if row["ThreeNearest"] != row["LearnedBlend"])
                print(f'  - Both selected the same meshes even though the predicted L{row["level"]} error '
                      f'for {row["part_id"]} moved from {100 * float(row["ThreeNearest"]):.2f}% '
                      f'to {100 * float(row["LearnedBlend"]):.2f}%.')
            break
        else:
            print(f'- No spend-matched pair with {"identical" if same else "different"} assignments.')


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    summarize(parser.parse_args().root)
