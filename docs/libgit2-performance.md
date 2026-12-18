# Reader performance against libgit2

In **85 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. All 15 short ranges ran faster than
libgit2. The largest gap was a lookup of a fully qualified branch among
ten references. It took 2.080 and 2.109 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30 ms and libgit2 took 0.33 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 13.52 ms with Lokad.Git and 24.59 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.32 ms respectively.

Reference lookups accounted for 22 of the 25 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 28 | 28 | None |
| Git repacks | 6 | 6 | None |
| References | 6 | 28 | All except misses, cached lookups by commit ID and paired commit reads |
| History | 17 | 17 | None |
| Storage | 6 | 6 | None |
| Trees | 8 | 8 | None |
| Blobs | 14 | 17 | Repeated raw reads of the three 4 KiB chains |

The count gives each case equal weight. For example, 28 cases exercise
reference lookups. The success rate depends on that selection and says
little about the mix of operations in any one application. We measured
the moving release report separately.

## Paired measurements

Times are in **µs per operation**. A sequence of 3,000 paths or 64 raw
reads counts as one operation. Managed allocations are bytes on the
calling thread, excluding the reusable destination. Fresh includes
opening the repository. Warm reuses an open reader. The filesystem
page cache stayed warm.

Each reader performed three warmup batches and 11 timed batches per case.
The order within each pair alternated. The second process reversed case
order. We checked the full output, including every item in each sequence.

Times, allocations and ratios are independent medians. **Ratio** is
Lokad.Git time divided by libgit2 time within a pair. **Middle nine**
excludes the highest and lowest paired ratios. **Repeat** gives the
second run’s median ratio. The target is 1.10 or lower in each run.

| Operation | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Open loose repository | 16.939 | 29.052 | 0.584 | 0.581–0.587 | 0.587 | 6,784 |
| Open packed repository | 23.859 | 29.167 | 0.818 | 0.815–0.820 | 0.820 | 8,568 |
| Loose release, independent, warm | 31.579 | 35.172 | 0.898 | 0.895–0.899 | 0.901 | 3,632 |
| Packed release, independent, warm | 22.818 | 21.882 | 1.043 | 1.037–1.050 | 1.048 | 2,624 |
| Packed release, paired, warm | 15.648 | 21.753 | 0.720 | 0.711–0.725 | 0.724 | 2,624 |
| Short branch, 10,000 refs, warm | 9.972 | 8.859 | 1.124 | 1.121–1.130 | 1.133 | 0 |
| 1,000 commits, first-parent walk, warm | 28.387 | 28.551 | 0.995 | 0.989–0.996 | 0.975 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,073.794 | 2,154.584 | 0.498 | 0.495–0.503 | 0.506 | 1,280,716 |
| Same IDs, Git level 1, fresh | 1,064.461 | 2,142.221 | 0.496 | 0.491–0.500 | 0.506 | 1,280,716 |
| Same IDs, Git default without deltas, fresh | 1,730.406 | 3,254.168 | 0.531 | 0.529–0.538 | 0.535 | 1,280,712 |
| Same IDs, Git default with delta search, fresh | 1,716.203 | 3,261.259 | 0.527 | 0.522–0.533 | 0.537 | 1,280,712 |
| 10,000 commits with merges, fresh | 13,522.714 | 24,585.760 | 0.542 | 0.541–0.589 | 0.547 | 14,119,864 |
| First 100 in time order, fresh | 656.440 | 23,646.320 | 0.028 | 0.027–0.029 | 0.043 | 1,479,430 |
| Full topological walk, fresh | 14,858.000 | 24,415.640 | 0.603 | 0.594–0.638 | 0.572 | 15,669,024 |
| Range of 100, 1,000 commits with merges, fresh | 161.714 | 317.799 | 0.507 | 0.487–0.511 | 0.513 | 178,802 |
| Range of 100, 10,000 commits with merges, fresh | 177.743 | 322.219 | 0.552 | 0.550–0.555 | 0.554 | 177,026 |
| Range of 100, 20,000 commits with merges, fresh | 253.579 | 336.636 | 0.753 | 0.748–0.761 | 0.750 | 179,194 |
| Range of 100, 25,000 commits with merges, fresh | 254.459 | 325.257 | 0.783 | 0.779–0.786 | 0.786 | 180,106 |
| Range of 100, 100,000 commits with merges, fresh | 297.254 | 331.253 | 0.898 | 0.889–0.909 | 0.909 | 179,778 |
| Range of 100, 10,000 commits, newest first, fresh | 179.840 | 324.669 | 0.551 | 0.536–0.563 | 0.563 | 177,026 |
| Range of 100, 10,000 commits, grouped by type, fresh | 186.704 | 325.816 | 0.574 | 0.569–0.581 | 0.556 | 177,026 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 259.318 | 326.389 | 0.796 | 0.778–0.802 | 0.797 | 177,026 |
| Range of 100, 10,000 commits, shuffled, fresh | 269.116 | 334.535 | 0.803 | 0.790–0.812 | 0.814 | 177,027 |
| Range of 100, 10,000 commits, long fork, fresh | 186.717 | 328.290 | 0.568 | 0.563–0.573 | 0.543 | 176,146 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 168.766 | 353.666 | 0.478 | 0.474–0.482 | 0.481 | 176,146 |
| Range of 100, 10,000 commits, Git level 1, fresh | 180.288 | 333.806 | 0.540 | 0.537–0.547 | 0.542 | 177,026 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 251.017 | 461.647 | 0.544 | 0.541–0.549 | 0.547 | 177,026 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 369.043 | 533.596 | 0.694 | 0.687–0.700 | 0.698 | 326,484 |
| 64 raw reads across 64 packs, warm | 603.202 | 688.166 | 0.875 | 0.871–0.880 | 0.895 | 169,474 |
| Absent ID in 64 packs, warm | 58.172 | 64.652 | 0.898 | 0.895–0.906 | 0.906 | 1,960 |
| Path 32 directories deep, fresh | 108.922 | 107.371 | 1.015 | 1.011–1.019 | 1.014 | 167,604 |
| Last of 10,000 files, fresh | 1,271.640 | 1,478.784 | 0.859 | 0.853–0.861 | 0.946 | 863,418 |
| 3,000 shuffled paths, warm | 1,611.346 | 4,172,326.300 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.051 | 3,171.524 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,199.117 | 3,195.558 | 0.375 | 0.373–0.379 | 0.379 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,036.722 | 3,872.950 | 0.526 | 0.523–0.531 | 0.458 | 2,700,760 |
| 4 KiB packed blob, warm | 0.173 | 7.276 | 0.024 | 0.024–0.024 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 42.529 | 70.916 | 0.599 | 0.598–0.601 | 0.598 | 19,448 |
| 8 MiB loose blob, warm | 19,885.717 | 22,675.700 | 0.874 | 0.866–0.883 | 0.873 | 10,200 |
| 512 KiB text, verified, warm | 535.900 | 1,080.814 | 0.496 | 0.493–0.500 | 0.346 | 525,115 |
| 512 KiB random bytes, verified, warm | 1,316.642 | 2,070.543 | 0.636 | 0.634–0.638 | 0.630 | 525,114 |
| 64 MiB text, verified, warm | 86,040.400 | 171,232.300 | 0.502 | 0.495–0.507 | 0.501 | 1,304 |
| 32 mixed deltas, fresh | 69.568 | 86.014 | 0.809 | 0.805–0.811 | 0.804 | 38,345 |
| 8 mixed deltas, 256 KiB, verified, warm | 29.876 | 345.661 | 0.086 | 0.086–0.087 | 0.073 | 262,459 |
| 50 mixed deltas, 256 KiB text, verified, warm | 29.860 | 346.875 | 0.086 | 0.086–0.086 | 0.073 | 262,467 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 44.817 | 349.377 | 0.128 | 0.126–0.129 | 0.115 | 262,459 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,512.730 | 4,690.412 | 0.536 | 0.534–0.539 | 0.414 | 1,168 |

<details>
<summary>All 63 remaining paired measurements</summary>

Use these case names with `--suite all --filter` in the
[paired runner](../benchmarks/libgit2/README.md#select-and-check-cases).
`Reference` returns the direct ID. `Resolve` follows a tag to its commit.
`Endpoints` uses independent calls and `EndpointPair` shares a snapshot.
`RawSeries` across packs copies 64 objects. In the blob and delta cases
it verifies and copies one object.

| Case | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `loose-Commit-warm` | 0.025 | 0.030 | 0.822 | 0.821–0.823 | 0.854 | 0 |
| `loose-Diff-warm` | 1.173 | 6.144 | 0.191 | 0.191–0.196 | 0.200 | 1,960 |
| `loose-Release-fresh` | 129.805 | 144.322 | 0.903 | 0.897–0.911 | 0.906 | 69,497 |
| `loose-ReleasePair-warm` | 26.080 | 35.095 | 0.744 | 0.725–0.746 | 0.748 | 3,312 |
| `loose-ReleasePair-fresh` | 124.124 | 144.044 | 0.861 | 0.859–0.864 | 0.869 | 69,137 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.818 | 0.818–0.825 | 0.830 | 0 |
| `packed-Diff-warm` | 1.186 | 6.150 | 0.192 | 0.190–0.201 | 0.199 | 1,960 |
| `packed-Release-fresh` | 86.403 | 112.652 | 0.768 | 0.764–0.774 | 0.780 | 30,105 |
| `packed-ReleasePair-fresh` | 76.004 | 112.745 | 0.674 | 0.671–0.683 | 0.684 | 29,817 |
| `wide-Find-warm` | 0.085 | 120.483 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.102 | 1.099 | 0.093 | 0.092–0.093 | 0.094 | 0 |
| `history-Diff-warm` | 119.300 | 298.952 | 0.399 | 0.398–0.402 | 0.411 | 1,336 |
| `wide-Find-fresh` | 185.486 | 198.362 | 0.934 | 0.906–0.938 | 0.928 | 183,157 |
| `history-Diff-fresh` | 381.933 | 422.713 | 0.905 | 0.896–0.915 | 0.907 | 224,894 |
| `Loose4MiB-Blob-warm` | 9,801.858 | 11,231.391 | 0.871 | 0.863–0.876 | 0.866 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.847 | 0.030 | 0.030–0.031 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 67.287 | 85.042 | 0.791 | 0.787–0.795 | 0.801 | 37,897 |
| `refs10-branch-Reference-warm` | 9.894 | 8.497 | 1.165 | 1.163–1.180 | 1.188 | 0 |
| `refs10-branch-Resolve-warm` | 9.994 | 8.683 | 1.151 | 1.147–1.155 | 1.171 | 96 |
| `refs10-tag-Reference-warm` | 9.874 | 5.658 | 1.745 | 1.739–1.750 | 1.778 | 0 |
| `refs10-tag-Resolve-warm` | 9.990 | 5.901 | 1.692 | 1.673–1.751 | 1.729 | 64 |
| `refs10-full-branch-Reference-warm` | 6.018 | 2.894 | 2.080 | 2.077–2.114 | 2.109 | 0 |
| `refs10-full-branch-Resolve-warm` | 6.128 | 3.119 | 1.965 | 1.964–1.983 | 1.977 | 96 |
| `refs10-full-tag-Reference-warm` | 6.006 | 2.892 | 2.076 | 2.073–2.080 | 2.100 | 0 |
| `refs10-full-tag-Resolve-warm` | 6.156 | 3.125 | 1.970 | 1.967–1.983 | 1.987 | 96 |
| `refs10-override-Reference-warm` | 16.059 | 10.600 | 1.517 | 1.498–1.528 | 1.528 | 184 |
| `refs10-override-Resolve-warm` | 16.176 | 10.771 | 1.502 | 1.486–1.515 | 1.510 | 280 |
| `refs10-miss-Reference-warm` | 9.898 | 13.928 | 0.710 | 0.706–0.711 | 0.714 | 0 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.836 | 0.835–0.838 | 0.845 | 0 |
| `refs10-Endpoints-warm` | 20.244 | 14.701 | 1.377 | 1.369–1.384 | 1.388 | 160 |
| `refs10-EndpointPair-warm` | 13.303 | 14.721 | 0.904 | 0.896–0.914 | 0.901 | 160 |
| `refs10000-branch-Resolve-warm` | 9.980 | 9.090 | 1.102 | 1.091–1.122 | 1.117 | 96 |
| `refs10000-tag-Reference-warm` | 9.814 | 5.924 | 1.656 | 1.654–1.699 | 1.675 | 0 |
| `refs10000-tag-Resolve-warm` | 10.005 | 6.127 | 1.635 | 1.620–1.661 | 1.642 | 64 |
| `refs10000-full-branch-Reference-warm` | 6.025 | 3.007 | 2.004 | 1.998–2.017 | 2.019 | 0 |
| `refs10000-full-branch-Resolve-warm` | 6.137 | 3.213 | 1.911 | 1.874–1.931 | 1.925 | 96 |
| `refs10000-full-tag-Reference-warm` | 5.988 | 3.019 | 1.984 | 1.980–1.993 | 1.986 | 0 |
| `refs10000-full-tag-Resolve-warm` | 6.197 | 3.253 | 1.906 | 1.899–1.915 | 1.903 | 96 |
| `refs10000-override-Reference-warm` | 16.103 | 10.829 | 1.484 | 1.476–1.525 | 1.497 | 184 |
| `refs10000-override-Resolve-warm` | 16.164 | 11.036 | 1.465 | 1.462–1.486 | 1.466 | 280 |
| `refs10000-miss-Reference-warm` | 9.789 | 14.498 | 0.676 | 0.674–0.682 | 0.682 | 0 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.823 | 0.810–0.824 | 0.822 | 0 |
| `refs10000-Endpoints-warm` | 19.792 | 15.165 | 1.305 | 1.301–1.338 | 1.325 | 160 |
| `refs10000-EndpointPair-warm` | 12.969 | 15.327 | 0.850 | 0.845–0.868 | 0.866 | 160 |
| `linear10000-History-fresh` | 14,315.650 | 24,146.320 | 0.593 | 0.513–0.638 | 0.543 | 14,031,720 |
| `linear10000-100-History-fresh` | 669.147 | 23,307.900 | 0.029 | 0.028–0.029 | 0.043 | 1,478,562 |
| `linear10000-Range-fresh` | 176.631 | 322.447 | 0.548 | 0.545–0.550 | 0.554 | 176,058 |
| `packs1-RawSeries-warm` | 578.523 | 555.125 | 1.041 | 1.036–1.046 | 1.041 | 150,018 |
| `packs1-Missing-warm` | 10.091 | 10.016 | 1.007 | 1.005–1.010 | 1.015 | 1,960 |
| `packs8-RawSeries-warm` | 580.165 | 572.661 | 1.013 | 1.007–1.018 | 1.008 | 150,018 |
| `packs8-Missing-warm` | 15.115 | 15.228 | 0.994 | 0.991–0.995 | 0.990 | 1,960 |
| `text64k-RawSeries-warm` | 50.224 | 122.631 | 0.410 | 0.409–0.411 | 0.409 | 66,290 |
| `entropy64k-RawSeries-warm` | 169.148 | 254.318 | 0.665 | 0.662–0.683 | 0.663 | 66,290 |
| `looseEntropy2m-RawSeries-warm` | 6,662.100 | 8,462.814 | 0.787 | 0.766–0.788 | 0.669 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,751.217 | 8,401.107 | 0.803 | 0.799–0.804 | 0.800 | 5,424 |
| `ofs1-RawSeries-warm` | 7.705 | 5.533 | 1.392 | 1.390–1.398 | 1.376 | 4,392 |
| `ofs1-Blob-fresh` | 46.916 | 73.080 | 0.642 | 0.640–0.643 | 0.643 | 24,985 |
| `ofs8-RawSeries-warm` | 7.668 | 5.580 | 1.372 | 1.333–1.382 | 1.365 | 4,392 |
| `ofs8-Blob-fresh` | 65.836 | 75.401 | 0.872 | 0.871–0.878 | 0.866 | 29,745 |
| `mixed32-RawSeries-warm` | 7.631 | 5.785 | 1.320 | 1.318–1.327 | 1.314 | 4,392 |
| `tree10000-first-Find-fresh` | 1,271.393 | 1,477.306 | 0.859 | 0.856–0.879 | 0.940 | 863,418 |
| `tree10000-middle-Find-fresh` | 1,271.627 | 1,479.590 | 0.859 | 0.857–0.861 | 0.944 | 863,418 |
| `tree10000-MissingPath-warm` | 0.334 | 1,388.360 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–25.6 ns with Lokad.Git
and 29.8–30.4 ns with libgit2 across the two full runs. Two further runs
measured 25.0–26.6 ns and 29.9–31.6 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.4 and 28.0 µs with Lokad.Git and 28.6 and 28.5 µs with
libgit2. Two additional processes measured ratios of 0.978 and 0.983.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.502 and 0.509 at level 1, 0.526 and 0.532 at default
compression without delta search and 0.530 and 0.532 with delta search.

A missing name among ten references gave ratios of 0.710 and 0.714.
Two extra runs put it at 0.715 and 0.721. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 2.026 and 2.036 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.556 and 0.556 times libgit2's time on the linear graph
and 0.560 and 0.559 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.901 and 0.914.

In the separate 62-case repeats, the ratios for 100,000 commits
were 0.905 and 0.907. Lokad.Git took 0.30 ms across those two processes.
The 20,000-commit case gave ratios of 0.756 and 0.759.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. `ReadObject` reopens the pack. For whole blobs up to
8 KiB, a 1 MiB cache can reuse previously verified payloads when the
full ID and all encoded bytes match. A short fingerprint is only a
hint to admit a blob after repeated reads.

For a delta chain the reader verifies every intermediate version.
For a SHA-1 blob chain with at least 12 deltas, the AVX2 path can
reconstruct directly into a 128 KiB buffer and verify 16 versions
at a time on the calling thread. Each version must fit an 8 KiB slot
with its canonical header and padding. When a larger version or delta
program needs streaming, the reader checks the partial group first.
The fresh 4 KiB chain of 32 mixed deltas took 69.6 and 70.2 µs
against 86.0 and 86.9 µs for libgit2.

Lokad.Git can retain one chain spanning up to 1 MiB under the same validated
index. It compares all current encoded bytes before reusing a result.
The separate 1 MiB payload budget can hold a compressed copy for a
spill up to 8 MiB. Each such read hashes the restored object again.
See [first, second and repeated reads](#edit-position-in-a-delta-chain)
for the cost of populating this cache. The native reader uses
`git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 744 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.5 and 2.5 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 0.536 and 0.414.
Additional runs measured 0.536 and 0.415 for the spill and 0.358 and 0.343
for the 512 KiB text copy.

Separate local Linux profiles sampled .NET 11 SHA-1 reads with
`dotnet-trace`. Each chain had 150 first reads and 150 second reads,
plus the 150 reads to prepare the second case and warmups.
Within `PackStore.Read`, excluding fixture generation, cryptographic
operations occupied 91% of sampled thread time for text and 85% for
binary at depth 50. Decompression accounted for 2% and 9% respectively.
With eight deltas and 2 MiB versions, 63% went to hashing, 18% to writes,
6% to reads, 5% to closing files and 7% to decompression. These shares
include waiting in system calls.

The full replacement changes all 10,000 entries. Both readers copied
660,000 bytes of ordered paths, modes and IDs across 12,500 changes.
The mix includes content changes, executable bits, transitions from
files to symlinks, deletions and additions. Rename detection is off.

## What happens when a release moves

A caller kept one repository open for 64 requests. Every eighth request
followed a pack publication, branch update and tag move. Each report
resolved the names independently, described the tip, walked the range,
skipped merges, compared paths and found where the current version began.
The version file had been changed and reverted. Both callers cached its
text by blob ID. The [replay](../benchmarks/Lokad.Git.Workloads/README.md#paired-release-report-on-linux)
checked both endpoints, every non-merge commit and path, the description,
version, start of the run and caller cache size on every request.

| Requests per pass | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B/request |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| First report, 1 | 173.0 | 232.1 | 0.754 | 0.711–0.766 | 0.765 | 46,264 |
| Later updates, 7 | 175.3 | 185.9 | 0.946 | 0.906–0.972 | 0.929 | 45,056 |
| Unchanged tips, 56 | 69.4 | 109.7 | 0.623 | 0.613–0.642 | 0.627 | 12,208 |
| All updates including first, 8 | 176.2 | 192.0 | 0.923 | 0.878–0.931 | 0.904 | 45,207 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.73–0.77 on first reports,
0.921–0.955 on later updates and 0.617–0.629 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.74–0.77 times libgit2's time. Ratios were 0.925–0.953
for later updates and 0.619–0.640 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 170–173 µs with seed 1729 and 173–182 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.894–0.926.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.24 | 7.64 | 0.685 | 1,045,304 |
| 731204 | 5.26 | 7.67 | 0.686 | 1,045,296 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 213 µs across the seven later updates.
.NET 10 took 0.2 ms and 213 µs. Each runtime ran this sequence once.

## Additional managed workloads

Unless stated otherwise, these are .NET 11 SHA-1 measurements on the
same VM. Each timing column gives the median of 11 requests in one process.
The [scenario runner](../benchmarks/Lokad.Git.Workloads/README.md)
also verified these inputs on .NET 10 and with SHA-256. The allocation
column gives bytes on the calling thread in the first run.

| Request | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | ---: | ---: | ---: |
| 128 files, path-only diff | 51.5 | 51.4 | 58,696 |
| Same files, exact renames | 134.0 | 137.8 | 160,408 |
| Same files, similarity at 50% | 517.6 | 519.9 | 269,384 |
| Unique four-digit prefix | 47.5 | 47.5 | 7,752 |
| Ambiguous four-digit prefix, including exception | 33.7 | 33.9 | 6,656 |
| Short name, 10,000 stable refs without a header | 38.0 | 37.2 | 248 |
| Same lookup after replacing one ID | 301.3 | 312.7 | 1,033,520 |
| 256 shuffled raw reads, 256 packs | 7,583.1 | 7,221.4 | 942,080 |
| Absent ID in those packs | 643.2 | 613.8 | 1,936 |
| Initialize a bare repository | 10,423.4 | 9,097.4 | 21,776 |
| Initialize a working repository | 10,138.4 | 9,786.7 | 22,664 |
| Write a new 4 KiB blob | 4,076.2 | 3,767.2 | 6,680 |
| Write a new 2 MiB blob | 34,013.4 | 33,942.1 | 6,680 |
| Replace two remote URLs | 3,972.3 | 3,791.6 | 22,896 |

The move fixture contains 64 exact moves, 32 edited moves and 32
replacements. The similarity pass scores 4,096 pairs. The reference rows use
55 requests per process. Publication happens outside the timer and
preserves length and timestamp.
The write rows include flushing to disk. A 2 MiB high-entropy blob
delivered 59 MiB/s including compression, readback and ID verification.

An additional size sweep timed opening a reader and copying the last
32-byte blob over 37 requests per process.
Above 65,535 objects, a dense pack can use one bit per
eight bytes to locate entry starts. Each 256-byte block records the
number of earlier starts. Counting the set bits up to an entry gives
its position in pack order. Once the index checksum passes, the reader
reuses the CRC32 table's space for offsets in pack order. It keeps
the original offsets in ID order and checks every lookup for an exact
match. Sparse packs, large offsets and bucket collisions use sorted
offsets.

| Format | Objects | ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: |
| SHA-1 | 65,534 | 1.833 | 1.840 | 2,894,104 |
| SHA-1 | 65,535 | 1.038 | 1.045 | 2,894,152 |
| SHA-1 | 65,536 | 1.194 | 1.189 | 2,196,720 |
| SHA-256 | 65,534 | 1.744 | 1.722 | 3,681,528 |
| SHA-256 | 65,535 | 1.513 | 1.506 | 3,681,360 |
| SHA-256 | 65,536 | 1.660 | 1.664 | 2,983,944 |

Four further runs of 101 requests per size put the 65,536-object
medians at 1.182–1.251 ms for SHA-1 and 1.657–1.716 ms for SHA-256.
At 65,535 objects the SHA-256 median varied with the run length.
It was 2.516–2.587 ms across the longer runs. That difference also
appeared among requests without a generation 2 collection.

### Rename scoring limits

With half the files matched by ID, 632 files leave 316 sources and
316 targets for similarity scoring. The preflight verified every change
and checked that one fewer blob read than the number of distinct IDs
failed. At 636 files, the default 100,000-pair limit stopped the comparison
before any change was returned. Timings include the exception in that
case. Run `--large --filter moves-limit --samples 11`.

| Files | Remaining pairs | Result | Lokad.Git ms | Repeat ms | Lokad.Git B |
| ---: | ---: | --- | ---: | ---: | ---: |
| 632 | 99,856 | Scored | 8.627 | 8.468 | 1,320,856 |
| 636 | 101,124 | Rejected | 0.388 | 0.411 | 781,728 |

### Startup, history and shared trees

Each query starts with a fresh reader. Only the startup row launches
a new process. It resolves `main` and reads a tracked file. Its elapsed
time includes the runner's JIT, output and shutdown. Its allocation
figure covers the read inside the worker. Use
`--filter startup,history-shapes,shared-subtree --samples 11`.

| Fresh query | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| Start process and read a file | 173.348 | 173.647 | 43,888 |
| Confirm an ancestor | 2.535 | 2.529 | 3,366,824 |
| Rule out an unrelated root | 2.454 | 2.448 | 3,367,616 |
| Find both merge bases | 2.534 | 2.530 | 3,690,544 |
| Walk the symmetric difference | 2.607 | 2.593 | 4,092,568 |
| Read the first commit | 0.089 | 0.092 | 127,968 |
| Walk in time order | 2.538 | 2.446 | 3,447,352 |
| Walk in topological order | 2.722 | 2.569 | 3,771,472 |
| Walk to a shallow boundary | 1.423 | 1.364 | 1,891,248 |
| Stop at the first recursive file | 0.190 | 0.186 | 250,984 |
| Find the last shared file across 128 roots | 0.647 | 0.645 | 619,936 |

Two commits branched from a 2,048-commit history and merged in both
parent orders. Both children have earlier dates than their parent.
The shallow walk checks the visible commits and the exception halfway
down the shared history. The file queries use a shared directory of
4,096 entries.

### Repeated paths across changing roots

One open reader looked up the last file of the same 4,096-entry
directory across distinct root trees in order. Retained bytes measure
the change in live managed heap after full collections between loading
the pack index and finishing the first pass. They include commits,
trees and paths. Timings are for subsequent complete passes.
Use `--large --filter subtree-resident-2048 --samples 11`, changing
the suffix in a fresh process for each row.

| Roots | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 422,112 | 0.009 | 0.010 | 0 |
| 2,048 | 3,298,152 | 0.177 | 0.185 | 0 |
| 2,049 | 3,400,488 | 1.175 | 1.186 | 786,816 |
| 4,096 | 4,676,600 | 71.330 | 71.639 | 13,119,936 |

A cyclic scan of 2,049 roots evicts each cached path just before reuse.
Separate Linux system call traces on .NET 11 showed no pack opens at
2,048 or 2,049 roots. At 4,096 roots the reader reopened a pack for
each lookup. Both hash formats showed the same pattern.

### Competing tags

The tip merged a one-commit branch with a two-commit branch. Both
branches had tags, with 998 more on their shared history. With increasing
dates, the longer branch won on distance. When both branches predated
their fork, the walk reached the ten-candidate limit before visiting
the longer branch. Both Git and Lokad.Git chose the shorter branch.
Adding two annotations at each branch tip selected the newer annotation
on the same winning branch in each case.
Run `--filter tags-competing,tags-annotated --git --samples 11`.

| Tags at each tip | Dates and reader | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | --- | ---: | ---: | ---: |
| Lightweight | Increasing, fresh | 1,936.7 | 1,919.3 | 1,537,872 |
| Lightweight | Increasing, warm | 1,378.8 | 1,339.8 | 969,008 |
| Lightweight | Skewed, fresh | 1,419.3 | 1,423.6 | 1,537,760 |
| Lightweight | Skewed, warm | 1,118.9 | 1,133.9 | 968,472 |
| Lightweight and two annotations | Increasing, fresh | 1,433.1 | 1,437.4 | 1,544,808 |
| Lightweight and two annotations | Increasing, warm | 1,122.6 | 1,118.6 | 969,360 |
| Lightweight and two annotations | Skewed, fresh | 1,419.1 | 1,422.6 | 1,544,664 |
| Lightweight and two annotations | Skewed, warm | 1,120.6 | 1,103.7 | 968,824 |

### Pack index capacity

One open reader copied one eight-byte blob per pack in directory order.
Each pack contains 60,000 blobs. The working set includes each index
and its reverse map. Once it exceeds the 256 MiB budget, a pass has to
reload and validate evicted indexes. The final pass for each
hash format adds one lookup after each probe, rotating over four packs.
Each column reports the median of 11 passes in a separate process
(`--large --filter capacity --samples 11`).

The default raw reader keeps the offset supplied by an exact ID match
while it checks the index metadata and reopens the pack. Up to 64 slots
can reuse file paths. Each lookup refreshes the metadata before reading.
The slots retain no indexes or open files.

Above capacity, up to 64 successful searches can supply a path for a
repeated ID after eviction. The reader reloads and validates evicted
indexes. A stale path falls back to directory enumeration.

| Format | Packs | Reads | Working set B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 96 | 96 | 253,542,912 | 2.555 | 2.564 | 79,992 |
| SHA-1 | 104 | 104 | 274,671,488 | 18.890 | 18.741 | 23,860,096 |
| SHA-1 | 104 | 208 | 274,671,488 | 20.794 | 20.772 | 23,896,192 |
| SHA-256 | 76 | 76 | 255,443,296 | 1.959 | 1.945 | 67,704 |
| SHA-256 | 82 | 82 | 275,609,872 | 21.263 | 21.048 | 26,966,344 |
| SHA-256 | 82 | 164 | 275,609,872 | 17.693 | 18.421 | 26,993,336 |

Four more SHA-256 processes measured 33 passes each. The mixed workload
over the cache limit took 16.04, 15.99, 16.85 and 15.94 ms per pass.

### Local repository workflows

Each column reports the median of 11 checked operations on .NET 11 with
SHA-1. The two processes used the same quiet VM and separate fixtures.
Allocation is measured on the calling thread in the first process.

| Workload | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| `clone-bare` | 37.01 | 36.19 | 209,608 |
| `clone-working` | 61.55 | 60.66 | 348,640 |
| `checkout-64` | 14.16 | 15.23 | 349,824 |
| `checkout-4096` | 37.62 | 36.98 | 18,584,776 |
| `checkout-dirty` | 27.30 | 28.21 | 367,696 |
| `write-refs` | 20.97 | 19.86 | 98,944 |
| `fetch-first` | 21.37 | 21.41 | 243,856 |
| `fetch-noop` | 0.59 | 0.58 | 142,568 |
| `fetch-incremental` | 15.36 | 15.10 | 238,032 |
| `status-clean-64` | 0.96 | 0.96 | 192,080 |
| `status-dirty-64` | 0.96 | 0.96 | 193,528 |
| `status-clean-4096` | 54.62 | 54.49 | 10,048,584 |
| `status-dirty-4096` | 54.40 | 54.42 | 10,050,032 |
| `stage-all` | 13.54 | 14.81 | 239,192 |
| `commit-tracked` | 32.02 | 33.71 | 541,096 |
| `push-first` | 17.36 | 17.95 | 232,984 |
| `push-noop` | 0.08 | 0.08 | 18,352 |
| `push-incremental` | 14.55 | 15.92 | 275,848 |
| `diff-hunks` | 0.10 | 0.10 | 163,320 |
| `merge-text` | 36.84 | 36.62 | 920,488 |
| `merge-conflict` | 29.01 | 28.77 | 675,784 |
| `rebase-one` | 36.77 | 36.97 | 883,952 |
| `repack` | 11.80 | 11.13 | 160,896 |

The clones copy three commits into a new pack. The checkout sizes count
tracked files, with one content or executable-bit change every 100 paths.
Dirty reuse resets a tracked edit, removes an ignored build directory and
checks out the other commit. The ref update changes two refs and writes
three reflogs. These operations include verification and disk flushes.
The local mirror receives a 1,377-byte pack on first fetch, no pack when
unchanged and about 222 bytes per forced update adding one commit.
Run with `--large --samples 11 --filter 'write-*,clone-*,checkout-*'` and
`--samples 11 --filter 'fetch-first,fetch-noop,fetch-incremental'`.

With two CPUs, one reader resolved `main` 128 times per update over 100
updates (`--samples 100 --filter fetch-reader`). On .NET 11 with SHA-1,
the 12,800 reads took 17.6 µs at the median, 22.0 µs at p95 and 27.2 µs at
p99. Median allocation was 3,664 B. The process held 56 handles at both
endpoints. Its live managed heap after collection grew from 400,016 B to
606,032 B, including the fixture and caches. Every read returned the old
or new commit and every post-fetch check returned the new one.

Status reads every tracked file. The dirty tree has one edit, one deletion
and one untracked file. In the 64-file fixture, staging includes all three
changes and committing tracked files includes the first two. Reset runs
outside the timer. Use `--large --samples 11 --filter 'status-*,stage-all,commit-tracked'`.

The local push publishes a branch and annotated tag atomically. Its initial
pack is 1,377 bytes. An unchanged push sends no pack. Each leased update
replaces the tip with a sibling commit and sends about 222 bytes.
Use `--samples 11 --filter 'push-*'`.

The text fixture has 2,048 lines. A clean merge commits two independent
edits. Overlapping edits leave conflict stages in the index. The rebase
replays one commit. Abort and reset run outside the timer. Repacking
combines an existing pack with eight loose commits and retains unreachable
objects. Use `--samples 11 --filter 'diff-hunks,merge-*,rebase-one,repack'`.

### Worktree index formats

A mixed reset alternates between two commits with 4,096 files. The
timer includes updating HEAD and writing the index. Git checked the
complete staged listings for both commits. Every reset checked HEAD,
the index version, paths, stages, modes and IDs outside the timer.
Use `--large --git --filter 'worktree-index-*' --samples 11`.

| Object format | Index version | Index B | Reset ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 2 | 327,712 | 37.01 | 37.09 | 10,267,280 |
| SHA-1 | 3 | 327,712 | 37.91 | 37.65 | 10,267,280 |
| SHA-1 | 4 | 283,117 | 37.87 | 36.50 | 10,378,024 |
| SHA-256 | 2 | 360,492 | 38.88 | 39.75 | 11,283,400 |
| SHA-256 | 3 | 360,492 | 39.64 | 37.99 | 11,283,400 |
| SHA-256 | 4 | 332,281 | 39.12 | 42.14 | 11,414,648 |

The table gives medians from two .NET 11 processes and first-process
allocations. Version 4 compresses path prefixes. The two uncompressed
formats have identical sizes here. The savings depend on path names,
object format and entry padding.

### Large local transfers and binary diffs

Each operation transferred an 8 MiB high-entropy file, tree and commit
into an empty bare repository over a local path. Each pack was 8,847,546
bytes. Rates use the file size. Peak RSS is the higher of two processes
and includes fixture setup and byte checks. Each process measured 11
requests for one operation. Use `--large --samples 11` with
`--filter bulk-clone`, `--filter bulk-fetch` or `--filter bulk-push`.

| Transfer | Lokad.Git ms | Repeat ms | MiB/s | Repeat MiB/s | Lokad.Git B | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Clone | 225.386 | 226.648 | 35.5 | 35.3 | 143,472 | 96.2 |
| Fetch | 219.295 | 216.875 | 36.5 | 36.9 | 105,392 | 96.6 |
| Push | 213.449 | 211.823 | 37.5 | 37.8 | 88,992 | 95.9 |

Replacing all 8 MiB on a warm reader cost about 3 µs and 936 B for
paths and IDs alone. Returning a binary patch classification required
verified reads of both versions. It took 53.83 and 53.93 ms with
27,440 B of managed allocation (`--large --filter bulk-binary`).

### File-based refs and reftable

These are Lokad.Git measurements on the quiet VM with SHA-1 and .NET 11.
Each cell gives the median of 33 requests in two separate processes,
in µs. Bytes are median managed allocations per request in the first
process. Both formats use identical packed objects and the same names
and targets. Run `--samples 33 --filter 'ref-storage-*'`.

| Refs | Operation | Files µs | Reftable µs | Files B | Reftable B |
| ---: | --- | ---: | ---: | ---: | ---: |
| 10 | Open and look up main | 45.63 / 46.43 | 54.60 / 55.24 | 15,584 | 15,664 |
| 10 | Warm lookup | 14.75 / 14.92 | 8.07 / 8.14 | 2,536 | 776 |
| 10 | Enumerate | 29.91 / 32.76 | 9.00 / 9.09 | 3,608 | 1,352 |
| 10 | Update two refs | 21,106.44 / 20,544.95 | 8,751.36 / 8,277.01 | 93,200 | 106,872 |
| 10 | First lookup after update | 28.58 / 27.87 | 24.89 / 24.48 | 3,352 | 5,608 |
| 10,000 | Open and look up main | 2,354.25 / 2,360.16 | 1,612.75 / 1,593.13 | 4,673,104 | 3,608,280 |
| 10,000 | Warm lookup | 39.29 / 40.28 | 8.35 / 7.95 | 2,536 | 776 |
| 10,000 | Enumerate | 2,258.03 / 2,275.65 | 2,257.95 / 2,227.40 | 563,208 | 560,952 |
| 10,000 | Update two refs | 21,613.72 / 21,868.68 | 12,369.85 / 12,888.51 | 1,165,312 | 5,712,648 |
| 10,000 | First lookup after update | 56.95 / 55.41 | 64.64 / 66.69 | 3,352 | 288,184 |

Updates move a local and a remote-tracking branch and record three
reflogs. Files start packed and updates write loose overrides. Reftable
publishes refs and logs together. Readers check the table list on each
lookup and reuse unchanged tables after an append. A compaction replaces
the list and requires a full scan. With 10,000 refs the slowest first
lookup after an update took 3.13 ms in the first reftable run.

### History depth and short ranges

Each request opens a repository and reads the last 100 commits by
two-dot range. A merge occurs every ten commits. Each commit adds a
tree and a blob, so the 20,000- and 25,000-commit cases put 60,000
and 75,000 objects in one pack. The default walk stops at the excluded tip. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.25 | 0.25 | 178,800 | 0.24 | 0.24 | 178,744 |
| SHA-1 | 10,000 | 0.18 | 0.18 | 177,024 | 0.18 | 0.18 | 176,968 |
| SHA-1 | 20,000 | 0.34 | 0.34 | 179,192 | 0.33 | 0.33 | 179,136 |
| SHA-1 | 25,000 | 0.26 | 0.26 | 180,104 | 0.26 | 0.25 | 180,048 |
| SHA-1 | 100,000 | 0.30 | 0.31 | 179,776 | 0.30 | 0.29 | 179,720 |
| SHA-256 | 1,000 | 0.25 | 0.26 | 184,680 | 0.25 | 0.25 | 184,624 |
| SHA-256 | 10,000 | 0.20 | 0.20 | 182,904 | 0.19 | 0.19 | 182,848 |
| SHA-256 | 20,000 | 0.27 | 0.26 | 185,072 | 0.26 | 0.26 | 185,016 |
| SHA-256 | 25,000 | 0.26 | 0.27 | 185,984 | 0.35 | 0.34 | 185,928 |
| SHA-256 | 100,000 | 0.36 | 0.36 | 185,656 | 0.35 | 0.35 | 185,600 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 159.02 | 161.60 | 130,023,192 |
| SHA-256 | 166.96 | 168.11 | 138,862,856 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 164.21 and
164.04 ms over 13 full walks each. The first allocated 138,862,856 bytes per
walk at the median.

### Pack order and long branches

Each fresh range returns the last 100 of 10,000 commits. The first
four layouts keep the same objects as the merge graph above. The
interleaved layout puts commits with even and odd sequence numbers
in opposite halves of the pack. The last two layouts use a separate
graph with two long branches. The excluded tip merges them. One
layout puts each branch in a separate pack. Git checked the ordered
answers before timing. Use `--git --large --filter 'range-order-*'`.

| Format | Layout | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | Newest first | 0.19 | 0.18 | 177,024 | 0.18 | 0.18 | 176,968 |
| SHA-1 | Grouped by type | 0.18 | 0.18 | 177,024 | 0.18 | 0.18 | 176,968 |
| SHA-1 | Even and odd halves | 0.26 | 0.27 | 177,024 | 0.25 | 0.26 | 176,968 |
| SHA-1 | Shuffled | 0.26 | 0.26 | 177,024 | 0.27 | 0.26 | 176,968 |
| SHA-1 | Long fork | 0.18 | 0.19 | 176,144 | 0.18 | 0.18 | 176,088 |
| SHA-1 | Long fork in two packs | 0.18 | 0.18 | 176,144 | 0.17 | 0.17 | 176,088 |
| SHA-256 | Newest first | 0.27 | 0.27 | 182,904 | 0.27 | 0.27 | 182,848 |
| SHA-256 | Grouped by type | 0.20 | 0.20 | 182,904 | 0.19 | 0.19 | 182,848 |
| SHA-256 | Even and odd halves | 0.28 | 0.27 | 182,904 | 0.27 | 0.27 | 182,848 |
| SHA-256 | Shuffled | 0.27 | 0.27 | 182,904 | 0.27 | 0.27 | 182,848 |
| SHA-256 | Long fork | 0.19 | 0.20 | 181,784 | 0.19 | 0.19 | 181,728 |
| SHA-256 | Long fork in two packs | 0.19 | 0.19 | 181,784 | 0.20 | 0.18 | 181,728 |

The following pack read counts describe **full verification**. On a
two-parent merge, the reader visits the sibling before following a
single-parent chain. This can keep short branches in the same window
while long branches still run depth first.

The reader can follow two regions of the same pack on one handle.
Each window starts at 16 KiB. On packs larger than 128 KiB, eight
consecutive refills near that window increase its read size to 128 KiB.
An ordinary refill resets that window’s count. Most of the space goes
in the direction of travel, leaving up to 2 KiB for short branches.
A jump outside both regions resets both counts. When a complete commit
with a two-byte header is already buffered, the walk decodes it directly
from the window.

For distant jumps the reader normally fetches just the entry if it fits.
On packs up to 4 MiB, it switches to a buffer for the whole pack after
32 consecutive distant window refills plus one per 32 KiB of pack.
A nearby refill resets that count. The buffers return to the pool
when the traversal changes packs or ends.

The table counts `pread64` calls and bytes returned for pack files in
one separate local Linux trace per SHA-1 request on .NET 11. The counts exclude
index files, fixture setup and the Git checks. They describe the bytes
returned by the OS. Physical disk traffic can differ. Each history has 10,000
commits unless stated otherwise.

| Layout | Pack reads | Bytes read |
| --- | ---: | ---: |
| Oldest first | 38 | 2,982,609 |
| Oldest first, 100,000 commits | 230 | 28,148,520 |
| Newest first | 36 | 2,851,577 |
| Grouped by type | 30 | 2,179,104 |
| Even and odd halves | 119 | 4,101,344 |
| Shuffled | 120 | 2,784,371 |
| Long fork | 42 | 2,924,991 |
| Long fork in two packs | 47 | 2,949,650 |
| Git repack with delta search | 476 | 4,361,731 |

Above 4 MiB a shuffled walk can still need one read per commit.
The first two rows straddle that cutoff. Each pair uses the same
objects and returns the same 100 IDs in Git order.

| SHA-1 commits | Pack bytes | Oldest first reads | Shuffled reads | Oldest first ms | Shuffled ms | Shuffled allocated B |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 15,200 | 4,164,005 | 49 | 257 | 5.18 | 6.08 | 2,207,584 |
| 15,400 | 4,219,271 | 49 | 15,348 | 5.27 | 9.59 | 2,239,376 |
| 25,000 | 6,869,712 | 70 | 24,951 | 7.79 | 16.46 | 3,166,480 |
| 100,000 | 27,577,627 | 230 | 99,947 | 33.44 | 79.95 | 11,041,680 |

These are local Linux measurements with .NET 11 and tiered compilation
disabled. Times and allocations are medians for the third request in
11 processes per layout. Each request opened a new reader. Separate
traces counted pack reads and confirmed the same counts on four requests.

### Compression and fresh ranges

Git 2.54 packed the same 10,000-commit merge graph at level 1 and
default compression with delta search disabled. Every commit at level 1
used fixed Huffman blocks. Every default-compression commit used dynamic
blocks. Each runtime reused the same pack bytes for its hash format.
The runner checked the object set, ran `git fsck --strict` and compared
the last 100 commits in order with `git rev-list`. Each timed request
opened a fresh reader and walked that two-dot range. Use
`--git --filter 'range-repack-*' --samples 11` with
[prepared packs](../benchmarks/Lokad.Git.Workloads/README.md).

The paired runs also cover this range with Git's default delta search.
Two independent repeats gave ratios of 0.541 and 0.547 for fixed
blocks, 0.548 and 0.546 for dynamic blocks and 0.697 and 0.695
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.26 | 0.26 | 177,024 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.26 | 177,024 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,968 |
| .NET 11 | SHA-1 | Dynamic | 0.26 | 0.27 | 176,968 |
| .NET 10 | SHA-256 | Fixed | 0.27 | 0.27 | 182,904 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,904 |
| .NET 11 | SHA-256 | Fixed | 0.27 | 0.28 | 182,848 |
| .NET 11 | SHA-256 | Dynamic | 0.27 | 0.28 | 182,848 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
0.18 and 0.18 ms for fixed blocks, 0.25 and 0.25 ms for dynamic blocks.

### Full verification of excluded commits

The following profiles and memory measurements cover the full traversal
used with `FullVerification` enabled. On AVX2
processors the reader checks up to 16 SHA-1 commits at a time on the
calling thread. One long message extends the work for every commit
in its batch. To limit that cost, the reader groups payloads by size
(up to 300 bytes, 301–492, 493–1,003 and 1,004–2,283). It checks larger
commits individually.

For 94,174 of the 99,899 batched commits in the 100,000-commit
history, the payload length has three decimal digits. The reader
writes these digits directly into the 11-byte Git header. The
corresponding shares were 95% on libgit2 and 79% on GitHub Explore.

The shortest group uses stack storage. The other three share 60 KiB
of a single pooled array. The first rental on local .NET 11 allocated
a 64 KiB array. The reader returns it when the walk ends.
Each commit has its own hash state. The reader compares the five
digest words across all lanes that finish on the current block.
On the benchmark VM, AVX-512 instructions transpose sixteen 64-byte
blocks so each vector holds the same big-endian word from all sixteen
commits. The reader also rotates all sixteen words in one instruction.
On AVX2 processors without AVX-512, it transposes four words from four
commits at a time.

The reader decodes consecutive fixed Huffman blocks in one output
buffer. For runs of eight-bit literals it can decode 32 bytes per
step with AVX2 or 16 with SSSE3. The last step can overlap bytes
already decoded. GFNI can reverse the bits in each byte in one
instruction. On the 100,000-commit graph, a separate local AVX2
trace counted 19,040,166 literal bytes decoded in vectors and 20,519
individually. Back-references supplied the other 14,597,806 bytes.

The reader also handles single dynamic blocks in zlib streams up to
1,024 bytes with literal and length codes up to ten bits and distance
codes up to six bits. The reader loads the 4 to 19 three-bit fields
in the header together. It then reads up to eight code lengths per
load. With vector instructions, it checks all lengths in each small
alphabet together, up to 19 for the code-length alphabet and 30 for
distances. After building the distance table, it clears the distance
lengths and reuses the buffer for the literal and match codes.
Five groups of 64 lengths cover all 286 possible symbols.
Each additional lookup bit doubles the table. Copying entries into
the upper half keeps shorter codes valid for either value of that
bit. Other encodings go through the framework zlib reader.

On AVX2 the reader checks hexadecimal IDs in commit and tag headers
with two 32-byte loads. They cover all 64 digits of a SHA-256 ID.
For SHA-1 they overlap by 24 digits. The reader rejects non-hex
digits and all-zero IDs and decodes each pair of digits directly
into the corresponding byte of the ID. A tree ID in an excluded
commit needs only validation.

On AVX2 the reader computes Adler-32 in groups of 32 bytes. It
masks out any overlap in the first group so each byte contributes
once. We timed just the checksums of the 100,000 commit payloads
(33,658,491 bytes) in memory on .NET 11. Two processes each ran 67
passes. Medians were 1.05 and 1.07 ms on one VM core and 1.62 and 1.69 ms
on one local core, with no managed allocations after warmup.

In dense packs with more than 65,535 objects, the index can map entry
starts to positions in pack order. The reader uses the spacing between
the last two matches to predict the next parent's position. It checks
the entire ID before using the position to locate the compressed bytes.
After 32 consecutive misses it stops predicting for the rest of the walk.

Separate local traces counted 99,897 correct predictions in 99,899
lookups on the 100,000-commit graph packed oldest first. At 25,000
commits, 24,897 of 24,899 predictions succeeded with the same layout
and 23,885 succeeded after a Git repack with delta search. Neither
shuffled layout gave a hit.

Searches by ID can use a pooled 256 KiB table. The reader rents it
after 512 searches on packs of 2,048 to 65,535 objects. From 65,536
through 1,048,576 objects it waits for one search per 32 objects.
Correct predictions skip this search. Each slot points to the last ID
with a given two-byte prefix. The reader checks up to 12 adjacent IDs
in reverse order, then falls back to binary search.

The walk returns the array on exit. The allocation columns reflect
warm pools. The 100,000-commit graph packed oldest first needed no
prefix table. On local Linux the first range allocated 10.94 MB on
.NET 10 and 10.92 MB on .NET 11. Opening a fresh reader for the next
request allocated 10.70 MB on each. Shuffling that pack brought the
first request to 11.07 MB on .NET 11.

On the shuffled 10,000-commit pack, the first range rented a 4 MiB
buffer. On .NET 11 the first and third requests allocated 6.09 and
1.52 MB for SHA-1, and 6.39 and 1.88 MB for SHA-256. Peak process
working sets were 58.8 and 61.0 MiB respectively. With commits packed
oldest first, the peaks were 54.3 and 55.7 MiB. These
are medians over 11 local Linux processes per layout and hash format.
Each process opened four fresh readers in sequence and checked all
100 returned IDs against Git on every request.

### Cost of checking ancestry

For a short two-dot range in time order, Lokad.Git checks the excluded
tip and walks from the included tip. If every path reaches the excluded
tip, no visited descendant can also be its ancestor. The reader buffers
up to 1,024 results within an estimated 12 MiB before yielding the first
commit. Another root, shallow boundaries, five older commits or a buffer
limit triggers the full traversal. Clock skew can cause extra work
without changing the answer.

For a fresh range the reader can search a pack index by name and
check only the entries it uses. It checks the header, fan-out table
and pack trailer, then verifies each compressed entry against its
CRC and each decoded object against its full ID. For offset deltas
this includes every base. A miss or unsupported encoding falls back
to the general pack reader. Full verification checks the index
checksum and constructs a complete reverse map of entry boundaries.

The range reader rents up to 4 MiB to fetch CRCs and offsets together.
It includes the name table if that table fits in 1 MiB. Otherwise it
searches names in 1 KiB windows. If the columns exceed the budget
the reader fetches individual CRCs and offsets. These buffers return
to the pool on exit. The allocation columns measure managed allocations
after warmup and exclude rentals satisfied by the pool.

A separate local check ran the first query in a new process on
.NET 10 and 11, with SHA-1 and SHA-256. At 524,288 objects the offset
and CRC columns occupy 4 MiB. The first query allocated 4.40–4.41 MB
including the buffer. At 524,289 objects individual reads kept this to
0.21–0.22 MB. Both modes also matched Git at the name table boundary
of 52,428 and 52,429 SHA-1 objects and 32,768 and 32,769 SHA-256
objects. Each pack held 101 commits, one tree and distinct blobs.
Git checked each pack and the 100 returned commit IDs.

Libgit2 walks both sides in date order. It can stop after five consecutive
steps with only excluded commits pending and its date checks satisfied.
A separate local libgit2 1.9.7 object database callback counted 106
distinct requested IDs on the merge graphs from 1,000 through 100,000
commits, 107 on linear histories and 108 on the fork and split layouts.
All three Git repacks used 106. The callback let the normal backend
serve each request. Git checked the ordered answers. No counter ran
in the timed processes.

On the 100,000-commit graph, the default walk needs 101 commits.
With `RepositoryOptions.FullVerification` enabled, it checks all
100,000, including missing or corrupt ancestors behind the excluded
tip. The full walk took 26.82–27.82 ms, or 268–278 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 19 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 0.898 | 0.909 | 83.233 | 80.830 | 10,697,261 |
| `compression-standard-Range-fresh` | 0.694 | 0.698 | 25.003 | 24.752 | 5,168,631 |
| `compression-default-Range-fresh` | 0.544 | 0.547 | 21.770 | 21.899 | 1,518,979 |
| `merge25000-Range-fresh` | 0.783 | 0.786 | 19.909 | 18.791 | 2,822,479 |
| `merge20000-Range-fresh` | 0.753 | 0.750 | 17.064 | 16.623 | 2,845,010 |
| `refs10000-full-branch-Reference-warm` | 2.004 | 2.019 | 13.617 | 14.342 | 248 |
| `refs10000-full-tag-Reference-warm` | 1.984 | 1.986 | 13.582 | 14.251 | 248 |
| `refs10000-full-branch-Resolve-warm` | 1.911 | 1.925 | 12.902 | 13.464 | 344 |
| `refs10000-full-tag-Resolve-warm` | 1.906 | 1.903 | 12.451 | 13.268 | 344 |
| `compression-level1-Range-fresh` | 0.540 | 0.542 | 8.710 | 8.501 | 1,518,967 |
| `refs10000-tag-Reference-warm` | 1.656 | 1.675 | 7.527 | 7.974 | 248 |
| `refs10000-tag-Resolve-warm` | 1.635 | 1.642 | 7.221 | 7.604 | 312 |
| `refs10000-Endpoints-warm` | 1.305 | 1.325 | 5.906 | 6.111 | 656 |
| `refs10000-branch-Reference-warm` | 1.124 | 1.133 | 5.057 | 5.336 | 248 |
| `refs10000-branch-Resolve-warm` | 1.102 | 1.117 | 4.947 | 5.252 | 344 |
| `refs10000-override-Reference-warm` | 1.484 | 1.497 | 4.663 | 4.858 | 432 |
| `refs10000-override-Resolve-warm` | 1.465 | 1.466 | 4.593 | 4.795 | 528 |
| `refs10000-EndpointPair-warm` | 0.850 | 0.866 | 3.175 | 3.319 | 408 |
| `refs10000-miss-Reference-warm` | 0.676 | 0.682 | 3.083 | 3.231 | 248 |

The following samples describe full verification.
Verifying commit hashes accounted for 30% of sampled ancestry time
on the 100,000-commit graph. With Git's default compression and delta
search disabled, decompression took 70% of ancestry time, including
12% spent building Huffman tables.

| SHA-1 history | Requests | Commit hash checks | Decompression | Parent ID lookup | Header parsing | Pack buffer refills |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 100,000 commits, oldest first | 90 | 30% | 13% | 18% | 4% | 5% |
| 10,000 commits, shuffled | 440 | 26% | 13% | 18% | 4% | 4% |
| 10,000 commits, Git default compression | 310 | 10% | 70% | 4% | 2% | 1% |

These are shares of sampled thread time inside `CheckTwoDotRange` in
separate local Linux profiles with `dotnet-trace` on .NET 11. The
profiles include validation and warmup calls in addition to the listed
requests. Hash checks include flushing batches and verifying individual
payloads. The profiler attributes inlined batch preparation to the walk.
Parent lookup covers the primary pack's ancestry index.
The columns omit setup, including opening the index, and other
work in the traversal. Sampling includes time waiting in system calls.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 12.11 ms with plain
packs and in 6.59 and 5.63 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.3 ms including process startup. A Git batch across 256
packs took 12.246 and 10.629 ms with individual indexes and
10.907 and 11.274 ms with a multi-pack-index. Batch times include
startup, output collection and a final probe for an absent object.

Lokad.Git uses the underlying objects and individual pack indexes in
each layout. A graph cannot establish that all excluded commits are
present and valid. The tests check that case and discovery of a new
pack after publication of a multi-pack-index. These process timings
measure Git's sensitivity to layout. The paired comparison above uses
libgit2 in process.

### Repeated ranges on a Git repack

Git 2.43 repacked the 10,000-commit merge graph with one pack thread,
default compression and delta search. The SHA-1 pack contained
9,145 dynamic blocks and 855 deltas. SHA-256 had
9,180 dynamic blocks and 820 deltas. Each format used the same pack
across runs. Git checked both packs and the ordered results of both
queries. Use `--git --filter range-repeat --samples 11`.

The fresh reader returns 100 commits. The next two cases use one open
reader to repeat the query or alternate between two right endpoints
returning 98 and 100 commits. The left endpoint stays fixed.

The range, reference, delta and path tables give medians from two
.NET 11 processes and allocations from the first. Each process ran
three warmups and 11 measured passes, except for the longer reference
latency check.

| Format | Query | µs | Repeat µs | Allocated B |
| --- | --- | ---: | ---: | ---: |
| SHA-1 | Fresh | 380.37 | 378.36 | 326,424 |
| SHA-1 | Identical | 2.85 | 2.84 | 560 |
| SHA-1 | Alternating | 22.02 | 22.40 | 76,240 |
| SHA-256 | Fresh | 387.93 | 384.24 | 321,176 |
| SHA-256 | Identical | 2.81 | 2.83 | 560 |
| SHA-256 | Alternating | 21.74 | 22.03 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.97 and 2.76 µs
for identical queries, 22.01 and 21.94 µs for alternating endpoints and
0.38 and 0.38 ms for fresh queries.

### Resolving two names

Each request reads the commits of an annotated tag and a branch from
10,000 packed refs. The same entries appear with Git's sorted header and
without a header. Independent lookups check the current file twice.
`ReadCommitPair` uses one snapshot. On changed requests an atomic
rename moves the branch between two commits before each lookup or
pair of lookups, preserving file length and timestamp. Both IDs are
checked on every request.

Use `--filter 'refs-endpoints*' --samples 1201`. Each process measured
1,201 requests per row. Times are in µs for SHA-1. Percentiles use
nearest ranks in the first process. Allocations are medians.

| Names | Calls | Header | Table | Median | p95 | p99 | Repeat median | Allocated B |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Short | Independent | Sorted | Stable | 31.1 | 31.3 | 37.2 | 31.4 | 656 |
| Short | Independent | No header | Stable | 73.7 | 81.9 | 86.2 | 73.2 | 656 |
| Short | Independent | Sorted | Changed | 35.8 | 43.1 | 50.0 | 36.7 | 656 |
| Short | Independent | No header | Changed | 351.4 | 997.8 | 1,144.1 | 342.6 | 1,033,912 |
| Short | Pair | Sorted | Stable | 19.0 | 19.3 | 24.7 | 19.4 | 408 |
| Short | Pair | No header | Stable | 40.1 | 46.4 | 49.5 | 41.5 | 408 |
| Short | Pair | Sorted | Changed | 24.4 | 29.9 | 34.5 | 24.3 | 408 |
| Short | Pair | No header | Changed | 309.0 | 961.3 | 1,106.5 | 307.6 | 1,033,664 |
| Full | Independent | Sorted | Stable | 20.3 | 23.1 | 26.1 | 20.7 | 688 |
| Full | Independent | No header | Stable | 20.3 | 20.6 | 26.2 | 20.6 | 688 |
| Full | Independent | Sorted | Changed | 24.1 | 29.5 | 34.0 | 24.6 | 1,088 |
| Full | Independent | No header | Changed | 24.4 | 30.7 | 40.1 | 25.2 | 688 |
| Full | Pair | Sorted | Stable | 13.7 | 13.9 | 19.5 | 13.7 | 440 |
| Full | Pair | No header | Stable | 13.7 | 14.0 | 19.9 | 14.2 | 440 |
| Full | Pair | Sorted | Changed | 18.4 | 22.5 | 32.0 | 18.8 | 664 |
| Full | Pair | No header | Changed | 18.3 | 22.3 | 28.4 | 19.1 | 440 |

Neither SHA-1 run recorded a generation 2 collection during changed
short-name pairs on sorted tables. With SHA-256 the stable pair
took 19.2 and 19.9 µs at the median and allocated 408 B. The changed
pair took 25.2 and 24.9 µs and allocated 408 B. Changed short pairs
averaged 608 B per request in both runs for both hash formats.

Local .NET 11 Linux traces during the first second showed two
reads totaling 288 B for a short-name pair with SHA-1 or 384 B with
SHA-256. Independent short names each read that amount. A full-name
pair read 139 B or 187 B. Without a header, two full-name hits read 113 B or 161 B.
Without a header each short name or short pair read the entire table of 749,961 B or 989,961 B respectively.
After the sorted table settled, 20 consecutive full-name lookups checked
its metadata 20 times without opening it, on each runtime and hash format.

### Depth of a small blob chain

In a separate SHA-1 check, the base blob contained 4,096 zero bytes.
Each delta replaced the first byte with its position in the chain,
copied the remaining common bytes and added zeros as needed. The
length was 4,096 plus the step number modulo seven. Odd steps used
offset deltas, even steps reference deltas. Each read included
opening a fresh repository and copying the complete blob.

Four processes per runtime measured 17 batches of 32 reads after
four warmups. Each value is the median of process medians per read.

| Deltas | .NET 10 µs | Allocated B | .NET 11 µs | Allocated B |
| ---: | ---: | ---: | ---: | ---: |
| 11 | 71.8 | 31,088 | 72.8 | 31,032 |
| 12 | 55.2 | 29,944 | 54.6 | 29,888 |
| 16 | 56.2 | 30,936 | 56.4 | 30,880 |
| 17 | 65.7 | 33,232 | 65.7 | 33,176 |
| 32 | 69.6 | 37,752 | 67.5 | 37,696 |
| 33 | 77.9 | 42,104 | 75.6 | 42,048 |
| 128 | 145.9 | 80,136 | 140.3 | 80,080 |

The largest payload fitting one slot is 8,173 bytes. Starting at
8,171 bytes with the same pattern crossed that boundary on step three.
The reader verified and copied the partial group before continuing.
At depth 32 the median was 192.7 µs and 63,888 B on .NET 11.

### Shuffled raw reads

Each pass copies one 2 KiB blob per eight entries from eight packs,
in shuffled order. The larger set exceeds the raw blob cache budget.
Two .NET 11 processes measured 21 passes per row. The first and second
passes start on a fresh repository, with the first pass prepared outside
the timer when measuring the second. The second pass can allocate copies
for reuse. The runner checks every byte outside the timed interval.

Use `--large --filter raw-passes --samples 21`.

| Format | Blobs | Pass | ms | Repeat ms | Allocated B/pass |
| --- | ---: | --- | ---: | ---: | ---: |
| SHA-1 | 64 | First | 1.158 | 1.161 | 196,696 |
| SHA-1 | 64 | Second | 0.984 | 1.011 | 434,424 |
| SHA-1 | 64 | Repeated | 0.595 | 0.632 | 150,016 |
| SHA-1 | 1,024 | First | 17.255 | 17.340 | 2,887,032 |
| SHA-1 | 1,024 | Second | 15.551 | 15.538 | 3,093,424 |
| SHA-1 | 1,024 | Repeated | 14.570 | 14.580 | 2,400,256 |
| SHA-256 | 64 | First | 1.162 | 1.149 | 202,792 |
| SHA-256 | 64 | Second | 0.987 | 0.984 | 390,608 |
| SHA-256 | 64 | Repeated | 0.649 | 0.655 | 150,016 |
| SHA-256 | 1,024 | First | 17.354 | 17.329 | 2,987,400 |
| SHA-256 | 1,024 | Second | 15.539 | 15.648 | 3,010,080 |
| SHA-256 | 1,024 | Repeated | 14.628 | 14.650 | 2,400,256 |

### Edit position in a delta chain

The 256 KiB binary blob receives 50 edits at a fixed position, one byte
per version. The text case varies edit position and length. Both alternate
REF and OFS deltas. The 2 MiB text case uses eight deltas and spills to
disk. Use `--large --filter 'delta-*' --samples 11`.

Each first read uses a newly opened repository. Opening it is outside
the timer. The second read verifies the chain again and can retain the
encoded range and final payload. A spill also includes the cost of
compressing the verified result. A repeated read of a retained spill
still writes a private temporary file and checks the final object ID.

These medians cover individual requests. The paired comparison above
times batches of repeated reads. At depth 50 the two methods give
different absolute times, so use the paired rows for native comparisons.

| Format | Change | Read | µs | Repeat µs | Allocated B |
| --- | --- | --- | ---: | ---: | ---: |
| SHA-1 | First byte | First | 6,439.9 | 6,477.0 | 567,120 |
| SHA-1 | First byte | Second | 6,507.4 | 6,511.0 | 1,103,504 |
| SHA-1 | First byte | Repeated | 117.1 | 114.9 | 262,440 |
| SHA-1 | Middle byte | First | 3,804.8 | 3,811.3 | 567,656 |
| SHA-1 | Middle byte | Second | 3,776.5 | 3,785.1 | 1,104,064 |
| SHA-1 | Middle byte | Repeated | 36.7 | 36.2 | 262,440 |
| SHA-1 | Last byte | First | 1,128.8 | 1,134.7 | 567,256 |
| SHA-1 | Last byte | Second | 1,100.5 | 1,117.9 | 1,103,416 |
| SHA-1 | Last byte | Repeated | 34.4 | 33.5 | 262,440 |
| SHA-1 | Variable text | First | 6,054.1 | 6,076.6 | 568,960 |
| SHA-1 | Variable text | Second | 6,005.4 | 6,029.9 | 857,056 |
| SHA-1 | Variable text | Repeated | 100.2 | 99.7 | 262,448 |
| SHA-1 | 2 MiB spill | First | 13,754.4 | 13,742.2 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 15,092.8 | 15,076.6 | 459,976 |
| SHA-1 | 2 MiB spill | Repeated | 2,531.1 | 2,536.0 | 1,168 |
| SHA-256 | First byte | First | 6,758.8 | 6,783.9 | 568,040 |
| SHA-256 | First byte | Second | 6,841.4 | 6,819.0 | 1,103,896 |
| SHA-256 | First byte | Repeated | 119.9 | 116.1 | 262,440 |
| SHA-256 | Middle byte | First | 3,978.8 | 3,979.6 | 568,576 |
| SHA-256 | Middle byte | Second | 3,958.0 | 4,100.9 | 1,104,456 |
| SHA-256 | Middle byte | Repeated | 36.2 | 36.4 | 262,440 |
| SHA-256 | Last byte | First | 1,164.7 | 1,164.1 | 568,176 |
| SHA-256 | Last byte | Second | 1,139.1 | 1,132.3 | 1,103,808 |
| SHA-256 | Last byte | Repeated | 34.3 | 34.3 | 262,440 |
| SHA-256 | Variable text | First | 6,456.0 | 6,375.9 | 569,880 |
| SHA-256 | Variable text | Second | 6,331.3 | 6,465.9 | 857,456 |
| SHA-256 | Variable text | Repeated | 99.5 | 99.9 | 262,448 |
| SHA-256 | 2 MiB spill | First | 14,201.2 | 14,222.4 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,586.1 | 15,547.1 | 460,120 |
| SHA-256 | 2 MiB spill | Repeated | 2,578.3 | 2,585.9 | 1,168 |

For equal-length versions in memory, the reader can reuse the hash
state of a matching prefix of at least 1 KiB. It compares bytes against
the verified basis and hashes the remaining bytes for each version.
In the local SHA-1 profiles, cryptography occupied 85%, 70% and 14%
of sampled reconstruction time for first, middle and last byte edits.

### Path lookup order

The [repeated path fixture](#repeated-paths-across-changing-roots)
uses short paths charged at 512 B each. Its 1 MiB path cache holds
2,048 entries. A pass looks up the same path 2,049 times under one
root or once under each of 2,049 roots in order or shuffled. The mixed
case adds a lookup among 16 hot roots after each sequential lookup.
The switch case alternates between two disjoint sets of 2,048 roots
after two passes per set. The table separates the five passes after
a switch from the six immediate repeats. Use
`--large --filter subtree-access --samples 11`.

| SHA-1 access order | µs/pass | Repeat µs | Allocated B/pass |
| --- | ---: | ---: | ---: |
| One root | 142.2 | 152.9 | 0 |
| Sequential | 1,209.1 | 1,245.0 | 819,600 |
| Shuffled | 195.9 | 241.0 | 400 |
| Mixed | 1,697.1 | 1,801.7 | 819,600 |
| Switch sets | 33,005.4 | 32,904.9 | 5,841,752 |
| Repeat set | 225.8 | 269.5 | 0 |

A separate model replayed the same 11 passes after three warmups. It
counts path misses only. FIFO admits every miss, random chooses a
uniform victim, and selective FIFO admits a miss with probability 1/16
once full. The timings above use the production FIFO policy.

| Order | Lookups | FIFO misses | Random misses | Selective FIFO misses |
| --- | ---: | ---: | ---: | ---: |
| Single | 22,539 | 0 | 0 | 0 |
| Sequential | 22,539 | 22,539 | 23 | 11 |
| Shuffled | 22,539 | 19 | 15 | 11 |
| Mixed | 45,078 | 22,539 | 23 | 11 |
| Switch | 22,528 | 10,240 | 15,119 | 11,429 |

Both alternatives avoid most misses in a sequential scan one entry
over capacity. Both miss more often after a working set change.
The model excludes the cost of managing replacement and of reloading
trees and commits. Those costs also affect the measured switch times.

## Public repositories

These timings measure Lokad.Git on two complete repositories. Here
libgit2 is the source repository. Git supplies the expected results.
Each run reports medians of 11 requests. The walks and recursive
listings include opening the repository. Paths and blobs use an open
reader. The allocation column reports managed bytes for the first run.

| Repository and operation | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| libgit2, first parents | 22.69 | 22.41 | 11,129,064 |
| libgit2, all parents | 69.14 | 66.97 | 29,633,136 |
| libgit2, range of 243 commits | 45.10 | 46.05 | 6,197,240 |
| libgit2, 15,631 files | 16.49 | 18.24 | 13,881,768 |
| libgit2, 4,096 shuffled paths | 22.20 | 23.91 | 4,481,368 |
| libgit2, four blobs | 4.50 | 4.47 | 1,812,344 |
| GitHub Explore, first parents | 19.05 | 16.95 | 8,310,328 |
| GitHub Explore, all parents | 54.20 | 54.41 | 23,546,864 |
| GitHub Explore, range of 321 commits | 36.55 | 35.76 | 4,119,792 |
| GitHub Explore, 2,254 files | 6.17 | 6.31 | 4,417,576 |
| GitHub Explore, 2,254 shuffled paths | 3.46 | 3.63 | 1,562,480 |
| GitHub Explore, four blobs | 1.18 | 1.19 | 650,648 |

Both ranges include side branches that cross the excluded tip. The
short range check falls back to the full traversal. Encountering five
commits older than the excluded tip triggers this fallback early. A
timestamp never decides range membership.

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27.

The [snapshot runner](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
checked first-parent order and the full reachable set against Git.
For each range it opened a fresh repository and excluded the ancestor
100 first-parent steps behind the tip. It checked the count and set
of commit IDs, including commits brought in by merges. It also checked
every file's path, mode and ID, and shuffled lookups with seed 731204.
It verified the four largest distinct blobs up to 8 MiB each at the tip,
3,191,233 bytes combined for libgit2 and 647,622 for GitHub Explore.

## Reference, storage and concurrency costs

- On a packed table larger than 4 KiB, a warm lookup by full name
  can check just one record, including the peeled ID. For short names
  and short pairs, the reader checks the sorted header and every spelling
  on a single new handle. Adjacent records establish a missing name.
  These checks require a previously validated ordering and Git's
  sorted header. If only direct IDs changed, the reader updates just
  the names requested for this call. Name or peeled-ID changes require
  a table check. Two qualified names can use exact hits without a
  sorted header. Enumeration and full verification compare all bytes.

  On Linux, frequent lookups can reuse a validated sorted table for up
  to one second. The reader compares the bytes on a fresh handle before
  enabling reuse. It checks size, creation time, file and directory
  modification times on each lookup. An in-place edit that restores
  these values can be invisible until expiry. Atomic renames change the
  directory timestamp.
  A reader retains paths for up to two common names on Linux.
  Each lookup still checks parent links and refreshes loose file
  metadata. For short loose files, the reader confirms EOF and compares
  the bytes of the trimmed value before reusing a decoded ASCII string.
  On a settled table, repeated branch and tag lookups
  allocated no managed memory for the direct ID on the VM.
  For a settled packed branch, local traces showed two
  link checks and three metadata queries per full name on both
  runtimes. A short name required three link checks and six metadata
  queries on the same fixtures, including checks for ambiguity.
  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 21.6 and 21.5 µs for SHA-1
  and 20.1 and 19.9 µs for SHA-256.
- On a known raw hit the reader tries the pack before loose objects.
  Every miss still scans the live directory for new pack names. On
  Linux, after a complete negative scan, a known index can exclude an
  ID without a file metadata check for up to one second if the pack
  name matches its checksum and the directory timestamp is unchanged.
  An in-place index edit can go unnoticed until expiry. Full verification
  checks index metadata on every scan and checks loose objects first.
  On both runtimes and hash formats, 20 misses with 64 packs on local
  Linux scanned the directory 20 times and checked no individual index
  metadata during reuse. Full verification checked 1,280 indexes. Both
  modes found a new pack even with the directory timestamp restored.
  At 64 packs a SHA-1 miss allocated 1,960 B.

- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.

### Keeping multiple repositories open

Each repository had 10,000 packed refs in a headerless file and a distinct
`main` ID.
One pass looked up `main` once per repository. Retained bytes give
the change in the live managed heap after full collections before open
and after all first lookups. Process handle counts stayed constant.
Use `--large --filter refs-resident-1 --samples 11`, changing the suffix
in a fresh process for each row.

| Format | Repositories | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1 | 3,402,808 | 0.046 | 0.049 | 248 |
| SHA-1 | 8 | 27,251,808 | 0.400 | 0.389 | 1,984 |
| SHA-1 | 32 | 109,019,808 | 3.111 | 2.807 | 7,936 |
| SHA-256 | 1 | 3,647,184 | 0.059 | 0.058 | 248 |
| SHA-256 | 8 | 29,173,280 | 0.498 | 0.505 | 1,984 |
| SHA-256 | 32 | 116,705,696 | 3.969 | 3.626 | 7,936 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 354,390 reads/s, about 3.4 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 104,820 | 102,668 | 9.0 | 14.9 | 15.7 | 2,344 |
| Shared | Disjoint | 2 | 170,820 | 199,906 | 10.2 | 16.8 | 20.2 | 2,344 |
| Shared | Disjoint | 4 | 354,390 | 329,969 | 10.2 | 11.9 | 17.2 | 2,344 |
| Shared | Same | 1 | 100,574 | 98,643 | 8.7 | 14.5 | 16.6 | 2,344 |
| Shared | Same | 2 | 189,597 | 228,828 | 10.3 | 11.0 | 15.7 | 2,344 |
| Shared | Same | 4 | 348,302 | 342,558 | 10.9 | 12.3 | 16.7 | 2,952 |
| Per worker | Disjoint | 1 | 80,547 | 79,429 | 8.9 | 16.0 | 22.0 | 2,344 |
| Per worker | Disjoint | 2 | 202,097 | 200,436 | 9.4 | 10.3 | 16.3 | 2,344 |
| Per worker | Disjoint | 4 | 382,550 | 364,501 | 9.4 | 10.9 | 16.7 | 2,344 |
| Per worker | Same | 1 | 111,549 | 108,407 | 8.7 | 9.1 | 12.5 | 2,344 |
| Per worker | Same | 2 | 200,478 | 196,319 | 9.7 | 10.3 | 16.0 | 2,344 |
| Per worker | Same | 4 | 360,856 | 353,115 | 10.5 | 11.7 | 16.4 | 2,344 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 35.7 | 43.5 | 88.6 | 248 | 52 / 52 |
| Verify a raw commit during repack | 9.7 | 11.1 | 21.8 | 536 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,116.6 | 1,116.3 | 5,424 | 75.0 |
| Depth eight | 2,918.0 | 2,916.6 | 1,168 | 100.9 |

Three workers kept reading the whole blob as a controller cancelled
a fourth read after a 1 ms delay from its start signal. Latency runs
from calling `Cancel` to catching the exception. Each process issued
1,200 requests. Successful completions were checked and excluded from
the percentiles. Allocations cover the fourth read through cancellation.

| Format | Cancelled | p50 µs | p95 µs | p99 µs | Median B | Repeat cancelled | Repeat p50 µs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,200 | 223.0 | 243.6 | 254.8 | 3,360 | 1,200 | 216.8 |
| SHA-256 | 1,200 | 222.5 | 258.6 | 341.9 | 3,456 | 1,200 | 214.2 |

Use `--parallel --large` with `--samples 100` for `concurrent-spill`
and `concurrent-delta`, or `--samples 1200` for `concurrent-cancel`.
Run each filter in its own process.

### Lock contention and temporary files

Local .NET 11 SHA-1 EventPipe traces included startup and warmup.
With four workers each reading a 2 MiB whole blob 256 times, the runtime
recorded three waits in `PackStore.GetIndex` totalling 20.0 ms and six
in the index cache totalling 1.7 ms. During 200,000 disjoint 2 KiB reads
on one shared reader it recorded six waits totalling 7.5 ms on cache
insertion and six totalling less than 0.1 ms in index access. It recorded
no library lock waits during 25,600 lookups concurrent with packed-ref
replacement. These counts exclude file I/O waits and spinning.

A local sampler counted files and their logical sizes in a dedicated
temporary directory. Four concurrent 2 MiB reads reached four files and
8 MiB. Four depth-eight delta readers reached eight files with observed
peaks of 15.7 MiB for SHA-1 and 15.6 MiB for SHA-256. A reader can
hold the basis and the next version at once. The directory was empty
after each run, including cancellation, for both hashes.

## Scope and reproduction

On 16–18 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 110 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked the three 4 KiB
chains, three shuffled batches and six two-dot ranges. Two further processes
repeated 62 cases, including those near the limit or with wide spreads.
All 62 repeat classifications agreed.
Each release seed ran four times alongside the reader comparisons
and four more times separately.

Five load samples before and after each paired run showed at most
0.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.09% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering six ranges used the same prepared
packs. Their ratios were 0.549 and 0.547 for fixed blocks, 0.550 and 0.551
for dynamic blocks without delta search and 0.704 and 0.697 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
