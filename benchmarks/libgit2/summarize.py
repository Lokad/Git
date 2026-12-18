"""Validate a complete paired comparison against the selected case list."""

import csv
import math
import statistics
import sys
from pathlib import Path


def summarize(manifest, samples):
    names = Path(manifest).read_text(encoding="utf-8").splitlines()
    cases = {name: [] for name in names}
    if not cases or "" in cases or len(cases) != len(names):
        raise ValueError("Empty or duplicate cases in manifest")
    verified = set()
    with open(samples, encoding="utf-8") as source:
        def data():
            for line in source:
                if line.startswith("# verified "):
                    name = line.split()[2]
                    if name not in cases or name in verified:
                        raise ValueError(f"Unexpected or duplicate verification for {name}")
                    verified.add(name)
                elif not line.startswith("#"):
                    yield line

        for row in csv.DictReader(data()):
            name = row["case"]
            if name not in verified:
                raise ValueError(f"Unverified or unexpected case {name}")
            pair = len(cases[name]) + 1
            if int(row["pair"]) != pair or row["first"] != ("lokad_git" if pair % 2 else "libgit2"):
                raise ValueError(f"Missing, duplicate or out-of-order pair for {name}")
            for key in ("lokad_git_count", "libgit2_count", "lokad_git_ns", "libgit2_ns", "lokad_git_B", "ratio"):
                value = float(row[key])
                if not math.isfinite(value) or value < 0 or (key != "lokad_git_B" and value == 0):
                    raise ValueError(f"Invalid {key} for {name}")
            cases[name].append(row)

    for name, rows in cases.items():
        if len(rows) != 11:
            raise ValueError(f"Expected 11 pairs for {name}, got {len(rows)}")

    yield ["case", "lokad_git_us", "libgit2_us", "lokad_git_B", "median_ratio", "low", "high"]
    for name, rows in cases.items():
        def median(key):
            return statistics.median(float(row[key]) for row in rows)
        ratios = sorted(float(row["ratio"]) for row in rows)
        yield [name, median("lokad_git_ns") / 1000, median("libgit2_ns") / 1000,
               median("lokad_git_B"), ratios[5], ratios[1], ratios[9]]


def gaps(manifest, first, second):
    def medians(path):
        rows = summarize(manifest, path)
        column = next(rows).index("median_ratio")
        return {row[0]: row[column] for row in rows}

    a, b = medians(first), medians(second)
    ranked = []
    splits = 0
    for case in a:
        x, y = a[case], b[case]
        if max(x, y) <= 1.10:
            continue
        split = min(x, y) <= 1.10
        splits += split
        ranked.append((math.sqrt(x * y), case, split))

    print(f"# within={len(a) - len(ranked)}/{len(a)} over={len(ranked) - splits} split={splits}")
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(["case", "run_1", "run_2", "decision"])
    for rank, (_, case, split) in enumerate(sorted(ranked, reverse=True)):
        if rank < 5 or split:
            writer.writerow([case, a[case], b[case], "split" if split else "over"])


if __name__ == "__main__":
    if len(sys.argv) == 5 and sys.argv[1] == "--gaps":
        gaps(*sys.argv[2:])
    elif len(sys.argv) == 3 and sys.argv[1] != "--gaps":
        csv.writer(sys.stdout, lineterminator="\n").writerows(summarize(*sys.argv[1:]))
    else:
        raise SystemExit("Usage: summarize.py selected.txt pairs.csv\n"
                         "       summarize.py --gaps selected.txt first.csv second.csv")
