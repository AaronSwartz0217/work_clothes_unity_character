"""Build an offline 32-combination seam-risk table from canonical seam analysis."""

import csv
import itertools
import json
import os
import sys


STYLES = {1: "初始", 2: "久经沙场"}
SEAM_SLOTS = {
    "neck": (0, 1),
    "waist": (1, 3),
    "left_wrist": (1, 2),
    "right_wrist": (1, 2),
    "left_ankle": (3, 4),
    "right_ankle": (3, 4),
}
SEAM_ORDER = tuple(SEAM_SLOTS)


def main():
    if len(sys.argv) != 3:
        raise SystemExit("usage: summarize_ddddd_32_combinations.py INPUT.json OUTPUT.tsv")
    input_path, output_path = sys.argv[1:]
    with open(input_path, encoding="utf-8") as stream:
        source = json.load(stream)

    lookup = {
        (row["seam"], row["anchor_style"], row["moving_style"]): row
        for row in source["rows"]
    }
    rows = []
    for digits in itertools.product((1, 2), repeat=5):
        code = "".join(str(value) for value in digits)
        metrics = {}
        for seam, (anchor_slot, moving_slot) in SEAM_SLOTS.items():
            row = lookup[(seam, STYLES[digits[anchor_slot]], STYLES[digits[moving_slot]])]
            correspondence = row.get("unity_correspondence", {})
            selected = correspondence.get("selected_distance")
            metrics[seam] = (selected or row["best_cyclic"])["max_m"]
        worst_seam = max(metrics, key=metrics.get)
        worst_value = metrics[worst_seam]
        rows.append((code, worst_seam, worst_value, metrics,
                     "PASS" if worst_value <= 0.12 else "FAIL"))

    os.makedirs(os.path.dirname(os.path.abspath(output_path)), exist_ok=True)
    with open(output_path, "w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream, delimiter="\t")
        writer.writerow([
            "code", "result", "worst_seam", "worst_max_m",
            *[f"{seam}_max_m" for seam in SEAM_ORDER],
        ])
        for code, worst_seam, worst_value, metrics, result in rows:
            writer.writerow([
                code, result, worst_seam, f"{worst_value:.9f}",
                *[f"{metrics[seam]:.9f}" for seam in SEAM_ORDER],
            ])

    failures = [item for item in rows if item[-1] != "PASS"]
    worst = max(rows, key=lambda item: item[2])
    print(
        "DDDDD_32_OFFLINE_SUMMARY "
        f"pass={len(rows) - len(failures)}/32 fail={len(failures)} "
        f"worst={worst[0]}:{worst[1]}:{worst[2]:.9f}m"
    )


if __name__ == "__main__":
    main()
