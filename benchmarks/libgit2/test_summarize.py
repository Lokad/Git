import tempfile
import unittest
from pathlib import Path

from summarize import gaps, summarize


class ComparisonTests(unittest.TestCase):
    def summary(self, managed, native, ratio):
        with tempfile.TemporaryDirectory() as root:
            manifest, samples = Path(root) / "selected.txt", Path(root) / "pairs.csv"
            manifest.write_text("open\n", encoding="utf-8")
            with samples.open("w", encoding="utf-8") as output:
                output.write("case,pair,first,lokad_git_count,libgit2_count,lokad_git_ns,libgit2_ns,lokad_git_B,ratio\n")
                output.write("# verified open\n")
                for pair in range(1, 12):
                    first = "lokad_git" if pair % 2 else "libgit2"
                    output.write(f"open,{pair},{first},1,1,{managed},{native},0,{ratio}\n")
            header, row = summarize(manifest, samples)
            return row[header.index("median_ratio")]

    def test_repeat_requires_distinct_inputs_same_mode_and_reverse_order(self):
        with tempfile.TemporaryDirectory() as root:
            manifest, a, b = [Path(root) / name for name in ("cases", "a", "b")]
            manifest.write_text("open\nread\n", encoding="utf-8")

            def run(names):
                lines = ["case,pair,first,lokad_git_count,libgit2_count,lokad_git_ns,libgit2_ns,lokad_git_B,ratio"]
                for name in names:
                    lines.append(f"# verified {name}")
                    for pair in range(1, 12):
                        first = "lokad_git" if pair % 2 else "libgit2"
                        lines.append(f"{name},{pair},{first},1,1,1,1,0,1")
                return "\n".join(lines)

            forward, reverse = run(["open", "read"]), run(["read", "open"])
            a.write_text(forward, encoding="utf-8")
            b.write_text(forward, encoding="utf-8")
            for duplicate in (a, b):
                with self.assertRaisesRegex(ValueError, "independent runs"):
                    gaps(manifest, a, duplicate)
            b.write_text("# repeat\n" + forward, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "reverse case order"):
                gaps(manifest, a, b)
            b.write_text("# Lokad.Git full verification\n" + reverse, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "verification modes"):
                gaps(manifest, a, b)

    def test_inconsistent_ratio(self):
        with self.assertRaisesRegex(ValueError, "Inconsistent ratio for open pair 1"):
            self.summary(55360, 28700, 0.1)

    def test_independent_rounding_of_short_times(self):
        self.assertAlmostEqual(self.summary(24.844, 29.834, 0.83277), 24.844 / 29.834)


if __name__ == "__main__":
    unittest.main()
