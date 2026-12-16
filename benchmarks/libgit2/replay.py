"""Summarize complete SHA-1 report replays, separating changed and unchanged tips."""

import csv
import math
from pathlib import Path
from statistics import median
import sys


def summarize(path):
    lines = Path(path).read_text(encoding="utf-8").splitlines()
    if lines.count("# verified release-replay") != 1:
        raise ValueError(f"{path}: missing or duplicate verification")
    rows = list(csv.DictReader(line for line in lines if not line.startswith("#")))
    if len(rows) != 64 * 11:
        raise ValueError(f"{path}: expected 11 full passes")
    reverse = rows[0]["first"] == "libgit2"
    for index, row in enumerate(rows):
        pair, request = divmod(index, 64)
        first = "ngit" if (pair % 2 == 0) != reverse else "libgit2"
        if (int(row["pair"]), int(row["request"]), row["first"]) != (pair + 1, request, first):
            raise ValueError(f"{path}: unexpected order at row {index + 1}")
        for key in ("ngit_ns", "libgit2_ns", "ngit_B"):
            value = float(row[key])
            if not math.isfinite(value) or value < 0 or (key != "ngit_B" and value == 0):
                raise ValueError(f"{path}: invalid {key}")
    for group, include in (
        ("updated", lambda i: i % 8 == 0),
        ("first-open", lambda i: i == 0),
        ("later-update", lambda i: i > 0 and i % 8 == 0),
        ("unchanged", lambda i: i % 8 != 0),
    ):
        means = []
        for i in range(0, len(rows), 64):
            sample = [r for r in rows[i:i + 64] if include(int(r["request"]))]
            means.append([sum(float(r[key]) for r in sample) / len(sample)
                          for key in ("ngit_ns", "libgit2_ns", "ngit_B")])
        ngit, native, allocation = map(median, zip(*means))
        ratios = sorted(a / b for a, b, _ in means)
        yield [Path(path).name, group, ngit / 1000, native / 1000, allocation, ratios[5], ratios[1], ratios[9]]


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: replay.py replay.csv [repeat.csv ...]")
    output = csv.writer(sys.stdout, lineterminator="\n")
    output.writerow(["run", "group", "ngit_us", "libgit2_us", "ngit_B", "median_ratio", "low", "high"])
    for filename in sys.argv[1:]:
        output.writerows(summarize(filename))
