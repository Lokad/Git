# Reader performance against libgit2

In **54 of 97 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
22.5 ms with Lokad.Git and 24.5 ms with libgit2. Selecting the last 100
by a two-dot range took 18.7 ms and 0.33 ms respectively. Lokad.Git
checks the entire reachable graph for the first range.

Of the remaining 43 cases, 42 exceeded the limit in both runs. The
warm first-parent walk split, with ratios of 1.166 and 0.972.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 26 | 28 | Warm packed release with two independent lookups and warm first-parent walk |
| Git repacks | 3 | 3 | None |
| References | 3 | 28 | All except the two known-ID reads and the miss on 10 names |
| History | 5 | 7 | Both two-dot ranges |
| Storage | 0 | 6 | Shuffled raw reads and absent IDs at 1, 8 and 64 packs |
| Trees | 8 | 8 | None |
| Blobs | 9 | 17 | Verified raw reads of all seven delta chains and a fresh open of the mixed 32-delta chain |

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
| Open loose repository | 16.980 | 28.961 | 0.586 | 0.585–0.590 | 0.591 | 6,784 |
| Open packed repository | 23.727 | 28.800 | 0.823 | 0.818–0.826 | 0.820 | 8,536 |
| Loose release, independent, warm | 33.933 | 34.890 | 0.969 | 0.936–0.988 | 0.969 | 8,504 |
| Packed release, independent, warm | 31.998 | 21.561 | 1.487 | 1.480–1.494 | 1.482 | 7,512 |
| Packed release, paired, warm | 21.270 | 21.689 | 0.979 | 0.973–0.988 | 0.969 | 6,400 |
| Short branch, 10,000 refs, warm | 49.829 | 8.811 | 5.675 | 5.639–5.810 | 5.662 | 2,528 |
| 1,000 commits, first-parent walk, warm | 34.291 | 29.433 | 1.166 | 1.160–1.173 | 0.972 | 352 |
| 1,000 commits, first-parent walk, fresh | 1,668.685 | 2,161.907 | 0.773 | 0.762–0.779 | 0.789 | 1,285,008 |
| Same IDs, Git level 1, fresh | 1,664.553 | 2,145.843 | 0.776 | 0.768–0.782 | 0.783 | 1,285,013 |
| Same IDs, Git default without deltas, fresh | 3,436.206 | 3,246.719 | 1.058 | 1.039–1.064 | 1.066 | 1,605,014 |
| Same IDs, Git default with delta search, fresh | 3,449.577 | 3,268.843 | 1.058 | 1.047–1.086 | 1.080 | 1,605,014 |
| 10,000 commits with merges, fresh | 22,537.540 | 24,537.700 | 0.917 | 0.911–0.931 | 0.915 | 14,711,208 |
| First 100 in time order, fresh | 1,123.863 | 23,622.600 | 0.048 | 0.047–0.048 | 0.032 | 1,489,893 |
| Last 100 by two-dot range, fresh | 18,712.571 | 326.319 | 57.180 | 56.067–57.723 | 56.316 | 5,629,568 |
| Full topological walk, fresh | 23,285.260 | 24,293.980 | 0.966 | 0.942–0.980 | 0.937 | 16,260,328 |
| 64 raw reads across 64 packs, warm | 1,420.982 | 686.794 | 2.065 | 2.060–2.074 | 2.061 | 279,555 |
| Absent ID in 64 packs, warm | 236.507 | 65.953 | 3.579 | 3.417–3.595 | 3.645 | 38,288 |
| Path 32 directories deep, fresh | 111.423 | 107.623 | 1.035 | 1.032–1.038 | 1.030 | 171,901 |
| Last of 10,000 files, fresh | 1,295.220 | 1,483.114 | 0.873 | 0.854–0.876 | 0.913 | 867,729 |
| 3,000 shuffled paths, warm | 1,610.269 | 4,184,024.800 | <0.001 | <0.001 | <0.001 | 912,000 |
| Equal roots, warm | 0.051 | 3,163.224 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,202.864 | 3,197.895 | 0.376 | 0.374–0.377 | 0.377 | 22,328 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,061.972 | 3,878.694 | 0.532 | 0.521–0.533 | 0.460 | 2,700,728 |
| 4 KiB packed blob, warm | 0.176 | 7.241 | 0.024 | 0.024–0.025 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 43.196 | 70.856 | 0.610 | 0.607–0.626 | 0.615 | 28,185 |
| 8 MiB loose blob, warm | 19,759.200 | 22,655.100 | 0.872 | 0.866–0.878 | 0.877 | 10,168 |
| 512 KiB text, verified, warm | 450.689 | 1,082.826 | 0.417 | 0.413–0.419 | 0.352 | 526,819 |
| 512 KiB random bytes, verified, warm | 1,318.887 | 2,071.736 | 0.638 | 0.635–0.638 | 0.632 | 526,818 |
| 64 MiB text, verified, warm | 85,163.700 | 171,357.200 | 0.497 | 0.492–0.499 | 0.501 | 3,008 |
| 32 mixed deltas, fresh | 130.827 | 86.292 | 1.516 | 1.509–1.519 | 1.517 | 54,658 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,159.245 | 345.575 | 3.352 | 3.340–3.390 | 3.300 | 532,786 |
| 50 mixed deltas, 256 KiB text, verified, warm | 6,069.950 | 345.955 | 17.553 | 17.504–17.661 | 17.477 | 565,022 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 6,471.026 | 348.349 | 18.558 | 18.318–18.801 | 18.522 | 563,175 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,681.578 | 4,699.077 | 2.911 | 2.896–2.919 | 2.247 | 38,056 |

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
| `loose-Commit-warm` | 0.025 | 0.036 | 0.691 | 0.685–0.692 | 0.724 | 0 |
| `loose-Diff-warm` | 1.178 | 6.175 | 0.191 | 0.187–0.192 | 0.187 | 1,928 |
| `loose-Release-fresh` | 130.611 | 143.837 | 0.908 | 0.905–0.917 | 0.914 | 69,785 |
| `loose-ReleasePair-warm` | 28.387 | 35.183 | 0.807 | 0.803–0.841 | 0.805 | 7,320 |
| `loose-ReleasePair-fresh` | 125.065 | 144.112 | 0.869 | 0.864–0.875 | 0.875 | 68,601 |
| `packed-Commit-warm` | 0.025 | 0.033 | 0.773 | 0.765–0.802 | 0.718 | 0 |
| `packed-Diff-warm` | 1.174 | 6.126 | 0.191 | 0.191–0.192 | 0.185 | 1,928 |
| `packed-Release-fresh` | 90.251 | 111.944 | 0.805 | 0.798–0.810 | 0.814 | 38,537 |
| `packed-ReleasePair-fresh` | 79.830 | 112.895 | 0.707 | 0.704–0.714 | 0.721 | 37,425 |
| `wide-Find-warm` | 0.089 | 120.292 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.106 | 1.104 | 0.096 | 0.095–0.096 | 0.091 | 0 |
| `history-Diff-warm` | 119.269 | 298.985 | 0.399 | 0.396–0.401 | 0.394 | 1,304 |
| `wide-Find-fresh` | 189.194 | 199.644 | 0.947 | 0.931–0.952 | 0.936 | 187,453 |
| `history-Diff-fresh` | 386.505 | 423.601 | 0.912 | 0.909–0.921 | 0.900 | 229,766 |
| `Loose4MiB-Blob-warm` | 9,728.442 | 11,267.255 | 0.862 | 0.858–0.867 | 0.860 | 6,048 |
| `Delta32x4KiB-Blob-warm` | 0.175 | 5.847 | 0.030 | 0.030–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.778 | 83.723 | 0.879 | 0.856–0.883 | 0.874 | 56,394 |
| `refs10-branch-Reference-warm` | 14.809 | 8.355 | 1.777 | 1.771–1.784 | 1.766 | 2,528 |
| `refs10-branch-Resolve-warm` | 16.339 | 8.592 | 1.900 | 1.897–1.906 | 1.902 | 3,144 |
| `refs10-tag-Reference-warm` | 14.745 | 5.585 | 2.640 | 2.633–2.652 | 2.632 | 2,488 |
| `refs10-tag-Resolve-warm` | 16.228 | 5.841 | 2.776 | 2.771–2.784 | 2.771 | 3,048 |
| `refs10-full-branch-Reference-warm` | 11.393 | 2.855 | 4.002 | 3.977–4.051 | 3.972 | 1,424 |
| `refs10-full-branch-Resolve-warm` | 13.008 | 3.099 | 4.206 | 4.158–4.240 | 4.176 | 2,040 |
| `refs10-full-tag-Reference-warm` | 11.456 | 2.883 | 3.974 | 3.962–3.987 | 3.962 | 1,408 |
| `refs10-full-tag-Resolve-warm` | 12.984 | 3.123 | 4.154 | 4.108–4.168 | 4.141 | 2,000 |
| `refs10-override-Reference-warm` | 21.074 | 10.496 | 2.008 | 1.962–2.012 | 2.002 | 2,976 |
| `refs10-override-Resolve-warm` | 22.708 | 10.780 | 2.104 | 2.078–2.108 | 2.111 | 3,568 |
| `refs10-miss-Reference-warm` | 15.016 | 13.904 | 1.079 | 1.076–1.088 | 1.070 | 2,576 |
| `refs10-Commit-warm` | 0.026 | 0.033 | 0.776 | 0.764–0.779 | 0.716 | 0 |
| `refs10-Endpoints-warm` | 29.922 | 14.602 | 2.046 | 2.029–2.053 | 2.058 | 5,112 |
| `refs10-EndpointPair-warm` | 18.808 | 14.580 | 1.290 | 1.278–1.292 | 1.287 | 4,000 |
| `refs10000-branch-Resolve-warm` | 51.607 | 8.967 | 5.764 | 5.598–5.823 | 5.719 | 3,144 |
| `refs10000-tag-Reference-warm` | 49.109 | 5.877 | 8.357 | 8.333–8.442 | 8.312 | 2,488 |
| `refs10000-tag-Resolve-warm` | 50.990 | 6.069 | 8.406 | 8.382–8.479 | 8.421 | 3,048 |
| `refs10000-full-branch-Reference-warm` | 45.773 | 2.962 | 15.482 | 15.416–15.730 | 15.420 | 1,424 |
| `refs10000-full-branch-Resolve-warm` | 47.882 | 3.197 | 14.993 | 14.668–15.306 | 15.566 | 2,040 |
| `refs10000-full-tag-Reference-warm` | 45.606 | 2.973 | 15.350 | 15.233–15.444 | 15.505 | 1,408 |
| `refs10000-full-tag-Resolve-warm` | 47.970 | 3.238 | 14.758 | 14.718–14.957 | 15.544 | 2,000 |
| `refs10000-override-Reference-warm` | 55.511 | 10.726 | 5.178 | 5.090–5.231 | 5.150 | 2,976 |
| `refs10000-override-Resolve-warm` | 57.345 | 10.912 | 5.250 | 5.229–5.364 | 5.258 | 3,568 |
| `refs10000-miss-Reference-warm` | 48.959 | 14.348 | 3.412 | 3.391–3.452 | 3.394 | 2,576 |
| `refs10000-Commit-warm` | 0.026 | 0.033 | 0.797 | 0.787–0.800 | 0.720 | 0 |
| `refs10000-Endpoints-warm` | 99.953 | 15.162 | 6.504 | 6.463–6.785 | 6.525 | 5,112 |
| `refs10000-EndpointPair-warm` | 53.100 | 15.170 | 3.494 | 3.486–3.520 | 3.523 | 4,000 |
| `linear10000-History-fresh` | 21,407.800 | 24,145.000 | 0.890 | 0.877–0.902 | 0.858 | 14,303,208 |
| `linear10000-100-History-fresh` | 1,111.042 | 23,234.380 | 0.048 | 0.047–0.048 | 0.047 | 1,485,811 |
| `linear10000-Range-fresh` | 17,099.486 | 325.134 | 52.433 | 51.939–52.851 | 52.486 | 4,773,864 |
| `packs1-RawSeries-warm` | 1,385.502 | 555.174 | 2.494 | 2.480–2.511 | 2.487 | 279,555 |
| `packs1-Missing-warm` | 11.681 | 9.966 | 1.174 | 1.170–1.199 | 1.170 | 2,504 |
| `packs8-RawSeries-warm` | 1,399.515 | 572.767 | 2.444 | 2.433–2.482 | 2.406 | 279,555 |
| `packs8-Missing-warm` | 36.425 | 15.292 | 2.375 | 2.347–2.385 | 2.385 | 6,480 |
| `text64k-RawSeries-warm` | 57.258 | 122.678 | 0.467 | 0.466–0.467 | 0.468 | 67,994 |
| `entropy64k-RawSeries-warm` | 174.728 | 253.874 | 0.688 | 0.687–0.690 | 0.688 | 67,994 |
| `looseEntropy2m-RawSeries-warm` | 6,662.433 | 8,476.414 | 0.786 | 0.785–0.788 | 0.672 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,728.422 | 8,408.629 | 0.800 | 0.790–0.805 | 0.800 | 7,128 |
| `ofs1-RawSeries-warm` | 21.756 | 5.567 | 3.903 | 3.819–3.960 | 3.929 | 11,384 |
| `ofs1-Blob-fresh` | 47.044 | 72.627 | 0.648 | 0.646–0.650 | 0.651 | 33,721 |
| `ofs8-RawSeries-warm` | 40.378 | 5.590 | 7.223 | 7.216–7.230 | 7.178 | 15,664 |
| `ofs8-Blob-fresh` | 65.907 | 75.449 | 0.874 | 0.871–0.883 | 0.877 | 38,481 |
| `mixed32-RawSeries-warm` | 103.978 | 5.808 | 17.873 | 17.782–17.959 | 17.856 | 29,945 |
| `tree10000-first-Find-fresh` | 1,298.275 | 1,480.556 | 0.876 | 0.870–0.880 | 0.907 | 867,730 |
| `tree10000-middle-Find-fresh` | 1,295.712 | 1,484.596 | 0.871 | 0.867–0.886 | 0.912 | 867,730 |
| `tree10000-MissingPath-warm` | 0.337 | 1,389.405 | <0.001 | <0.001 | <0.001 | 104 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
Two additional processes measured 0.956 and 0.947 for the warm walk.
The first full run took 34.3 µs, compared with 27.9–28.6 µs in the
other three. We count this case as inconclusive. The two extra runs
gave ratios of 0.792 and 0.777 at level 1, 1.064 and 1.079 at default
compression without delta search, and 1.072 and 1.076 with delta search.
The missing name among ten references measured 1.075 and 1.094.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks.

In two cases the higher ratio was at least 25% above the lower one.
The first 100 commits in time order measured 0.042 and 0.032 in two
additional processes and met the target throughout. The other case
was the depth-eight spill.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reads current
storage and checks each intermediate delta version. The native reader
uses `git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 751 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
At depth 50 the output was about 256 KiB, but verification covered all
51 versions. The binary workload edits byte zero on every version.
For the depth-eight spill, Lokad.Git took
13.7 ms in both runs, while libgit2 took 4.7 and 6.1 ms. The two additional
processes measured ratios of 2.250 and 2.245.

Separate local Linux profiles sampled .NET 11 SHA-1 reads with
`dotnet-trace` over 450 requests per chain. Within `PackStore.Read`,
excluding fixture generation, cryptographic operations accounted for
90% of sampled thread time for text and 83% for binary at depth 50.
Decompression accounted for 2% and 12% respectively. With eight deltas
and 2 MiB versions, 67% went to hashing, 17% to writes, 5% to reads,
3% to closing files and 6% to decompression. These shares include
waiting in system calls.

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
| First report, 1 | 18,926.8 | 239.0 | 79.682 | 75.558–83.852 | 80.003 | 5,532,000 |
| Later updates, 7 | 199.6 | 185.2 | 1.076 | 1.032–1.147 | 1.044 | 63,070 |
| Unchanged tips, 56 | 92.1 | 107.9 | 0.857 | 0.831–0.868 | 0.861 | 20,200 |
| All updates including first, 8 | 2,540.5 | 192.4 | 13.228 | 12.689–13.477 | 13.212 | 746,714 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. The first request missed
by a wide margin on both seeds.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 1.097 and 1.041 on the default seed.
The held-out seed (731204) measured 1.031, 1.054, 1.070 and 1.061.

With default runtime settings and the held-out seed, .NET 11 took 45.9 ms
for the first request and averaged 258 µs across the seven later updates.
.NET 10 took 37.0 ms and 288 µs. Each runtime ran this sequence once.

## Additional managed workloads

Unless stated otherwise, these are .NET 11 SHA-1 measurements on the
same VM. Each timing column gives the median of 11 requests in one process.
The [scenario runner](../benchmarks/Lokad.Git.Workloads/README.md)
also verified these inputs on .NET 10 and with SHA-256. The allocation
column gives bytes on the calling thread in the first run.

| Request | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | ---: | ---: | ---: |
| 128 files, path-only diff | 51.4 | 53.8 | 58,680 |
| Same files, exact renames | 133.4 | 133.2 | 160,392 |
| Same files, similarity at 50% | 530.1 | 515.3 | 269,368 |
| Unique four-digit prefix | 53.1 | 54.8 | 8,456 |
| Ambiguous four-digit prefix, including exception | 41.6 | 41.8 | 6,992 |
| Short name, 10,000 stable packed refs | 42.3 | 42.4 | 2,528 |
| Same lookup after replacing one ID | 412.0 | 426.5 | 1,035,768 |
| 256 shuffled raw reads, 256 packs | 6,295.4 | 6,376.3 | 1,118,208 |
| Absent ID in those packs | 944.9 | 941.3 | 147,344 |
| Initialize a bare repository | 10,423.4 | 9,097.4 | 21,776 |
| Initialize a working repository | 10,138.4 | 9,786.7 | 22,664 |
| Write a new 4 KiB blob | 4,076.2 | 3,767.2 | 6,680 |
| Write a new 2 MiB blob | 34,013.4 | 33,942.1 | 6,680 |
| Replace two remote URLs | 3,972.3 | 3,791.6 | 22,896 |

The move fixture contains 64 exact moves, 32 edited moves and 32
replacements. The similarity pass scores 4,096 pairs. Ref publication
happens outside the lookup timings and preserves length and timestamp.
The write rows include flushing to disk. A 2 MiB high-entropy blob
delivered 59 MiB/s including compression, readback and ID verification.

An additional size sweep timed opening a reader and copying the last
32-byte blob. At 65,534, 65,535 and 65,536 entries the medians were
1.86, 1.10 and 4.22 ms for SHA-1 and 2.52, 2.55 and 4.60 ms for SHA-256.
The last size exceeds the dense reverse map's 16-bit ordinal limit.
Each size ran in one process.

### Rename scoring limits

With half the files matched by ID, 632 files leave 316 sources and
316 targets for similarity scoring. The preflight verified every change
and checked that one fewer blob read than the number of distinct IDs
failed. At 636 files, the default 100,000-pair limit stopped the comparison
before any change was returned. Timings include the exception in that
case. Run `--large --filter moves-limit --samples 11`.

| Files | Remaining pairs | Result | Lokad.Git ms | Repeat ms | Lokad.Git B |
| ---: | ---: | --- | ---: | ---: | ---: |
| 632 | 99,856 | Scored | 8.872 | 9.031 | 1,320,840 |
| 636 | 101,124 | Rejected | 0.414 | 0.395 | 781,712 |

### Startup, history and shared trees

Each query starts with a fresh reader. Only the startup row launches
a new process. It resolves `main` and reads a tracked file. Its elapsed
time includes the runner's JIT, output and shutdown. Its allocation
figure covers the read inside the worker. Use
`--filter startup,history-shapes,shared-subtree --samples 11`.

| Fresh query | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| Start process and read a file | 144.454 | 144.700 | 44,160 |
| Confirm an ancestor | 4.284 | 4.203 | 3,426,096 |
| Rule out an unrelated root | 4.293 | 4.038 | 3,426,888 |
| Find both merge bases | 4.379 | 4.133 | 3,749,872 |
| Walk the symmetric difference | 4.443 | 4.148 | 4,151,816 |
| Read the first commit | 0.100 | 0.092 | 132,552 |
| Walk in time order | 4.341 | 4.071 | 3,506,336 |
| Walk in topological order | 4.510 | 4.260 | 3,830,480 |
| Walk to a shallow boundary | 2.237 | 2.181 | 1,923,032 |
| Stop at the first recursive file | 0.203 | 0.204 | 255,240 |
| Find the last shared file across 128 roots | 0.763 | 0.759 | 623,680 |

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
| Lightweight | Increasing, fresh | 2,171.1 | 2,156.9 | 1,572,960 |
| Lightweight | Increasing, warm | 1,852.4 | 1,839.5 | 998,840 |
| Lightweight | Skewed, fresh | 2,196.8 | 2,185.2 | 1,572,848 |
| Lightweight | Skewed, warm | 1,851.2 | 1,820.4 | 998,304 |
| Lightweight and two annotations | Increasing, fresh | 2,160.8 | 2,169.6 | 1,579,896 |
| Lightweight and two annotations | Increasing, warm | 1,880.1 | 1,879.2 | 999,192 |
| Lightweight and two annotations | Skewed, fresh | 2,167.3 | 2,169.7 | 1,579,752 |
| Lightweight and two annotations | Skewed, warm | 1,880.8 | 1,869.9 | 998,656 |

### Pack index capacity

One open reader copied one eight-byte blob per pack in directory order.
Each pack contains 60,000 blobs. The working set includes each index
and its reverse map. Once it exceeds the 256 MiB budget, a pass has to
reload and validate evicted indexes. The final pass for each
hash format adds one lookup after each probe, rotating over four packs.
Each column reports the median of 11 passes in a separate process
(`--large --filter capacity --samples 11`).

Each lookup reopens the index and pack. After eviction, up to 64
successful searches can supply a path for a repeated ID. A stale
path falls back to directory enumeration. A separate local Linux
`strace` captured three warm passes per case on .NET 11. Neither
working set that fit needed index reloads. Above capacity, both
the sequential and mixed passes reloaded nine indexes for SHA-1
(15,129,648 bytes) and eight for SHA-256 (19,208,768 bytes) per pass.
None of these repeated passes enumerated the pack directory.

| Format | Packs | Reads | Working set B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 96 | 96 | 253,542,912 | 3.369 | 3.382 | 224,280 |
| SHA-1 | 104 | 104 | 274,671,488 | 20.151 | 20.305 | 24,052,864 |
| SHA-1 | 104 | 208 | 274,671,488 | 23.030 | 23.011 | 24,295,808 |
| SHA-256 | 76 | 76 | 255,443,296 | 2.706 | 2.714 | 195,800 |
| SHA-256 | 82 | 82 | 275,609,872 | 22.544 | 22.509 | 27,135,800 |
| SHA-256 | 82 | 164 | 275,609,872 | 20.009 | 19.512 | 27,347,032 |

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
| 10 | Open and look up main | 46.28 / 46.83 | 55.38 / 55.80 | 15,568 | 15,648 |
| 10 | Warm lookup | 14.77 / 15.01 | 8.02 / 8.13 | 2,536 | 776 |
| 10 | Enumerate | 33.05 / 33.15 | 8.96 / 9.08 | 3,608 | 1,352 |
| 10 | Update two refs | 21,266.90 / 22,309.09 | 9,242.87 / 8,932.92 | 93,936 | 107,192 |
| 10 | First lookup after update | 28.70 / 29.48 | 25.48 / 24.76 | 3,352 | 5,608 |
| 10,000 | Open and look up main | 2,645.21 / 2,656.64 | 1,734.34 / 1,731.27 | 4,673,088 | 3,608,264 |
| 10,000 | Warm lookup | 43.35 / 43.07 | 8.05 / 8.26 | 2,536 | 776 |
| 10,000 | Enumerate | 2,240.09 / 2,239.14 | 2,248.51 / 2,422.30 | 563,208 | 560,952 |
| 10,000 | Update two refs | 22,462.34 / 22,258.09 | 12,125.34 / 13,017.40 | 1,166,048 | 5,712,744 |
| 10,000 | First lookup after update | 57.60 / 57.52 | 68.94 / 72.55 | 3,352 | 288,184 |

Updates move a local and a remote-tracking branch and record three
reflogs. Files start packed and updates write loose overrides. Reftable
publishes refs and logs together. Readers check the table list on each
lookup and reuse unchanged tables after an append. A compaction replaces
the list and requires a full scan. With 10,000 refs the slowest first
lookup after an update took 2.57 ms in the first reftable run.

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

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 17.01 | 16.92 | 3,330,192 |
| .NET 10 | SHA-1 | Dynamic | 36.31 | 36.34 | 11,558,000 |
| .NET 11 | SHA-1 | Fixed | 17.00 | 16.72 | 3,330,136 |
| .NET 11 | SHA-1 | Dynamic | 37.92 | 38.64 | 11,557,944 |
| .NET 10 | SHA-256 | Fixed | 19.82 | 19.58 | 3,696,096 |
| .NET 10 | SHA-256 | Dynamic | 38.22 | 38.30 | 12,422,768 |
| .NET 11 | SHA-256 | Fixed | 19.52 | 19.23 | 3,696,040 |
| .NET 11 | SHA-256 | Dynamic | 38.85 | 38.65 | 12,422,712 |

In separate local Linux profiles of 300 fresh .NET 11 SHA-1 requests
per pack, decompression occupied 52% of sampled thread time inside
`CheckTwoDotRange` for fixed blocks and 70% for dynamic blocks.
Payload verification accounted for 26% and 14%, and parent decoding
for 5% and 2% respectively. Both layouts verify older ancestry before
returning the range.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 12.11 ms with plain
packs and in 6.59 and 5.63 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.3 ms including process startup. A Git batch across 256
packs took 11.82 and 10.76 ms with individual indexes and 11.60 and
10.39 ms with a multi-pack-index. Batch times include startup, output
collection and a final probe for an absent object.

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
| SHA-1 | Fresh | 104,140.70 | 104,289.24 | 23,347,768 |
| SHA-1 | Identical | 2.96 | 2.88 | 528 |
| SHA-1 | Alternating | 21.65 | 21.34 | 76,128 |
| SHA-256 | Fresh | 100,885.87 | 100,795.85 | 22,883,176 |
| SHA-256 | Identical | 2.76 | 2.73 | 528 |
| SHA-256 | Alternating | 22.24 | 21.72 | 76,128 |

A separate local profile of 300 fresh .NET 11 SHA-1 queries on the Git
2.54 repack with 855 deltas attributed 72% of sampled thread time in
`CheckTwoDotRange` to decompression, 17% to verification and 1% to
parent decoding. An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.

### Resolving two names

Each request reads the commits of an annotated tag and a branch from
10,000 packed refs. Independent lookups each check the current file.
`ReadCommitPair` shares one snapshot. In the replacement case an atomic
rename moves the branch between two commits before every request,
preserving file length and timestamp. Both IDs are checked each time.
Use `--filter refs-endpoints --samples 1201` for the latency check.
Each process measured 1,201 requests per row. Times are in µs for
SHA-1. Percentiles use nearest ranks in the first process.

| Names | Calls | Table | Median | p95 | p99 | Repeat median | Allocated B |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Short | Independent | Stable | 91.3 | 101.7 | 107.4 | 85.1 | 5,112 |
| Short | Independent | Changed | 432.1 | 765.2 | 2,188.0 | 423.6 | 1,038,336 |
| Short | Pair | Stable | 51.3 | 57.6 | 62.7 | 45.7 | 4,000 |
| Short | Pair | Changed | 379.5 | 710.9 | 2,013.4 | 378.3 | 1,037,224 |
| Full | Independent | Stable | 74.3 | 81.9 | 86.0 | 74.0 | 2,960 |
| Full | Independent | Changed | 413.2 | 747.5 | 2,036.9 | 416.5 | 1,036,184 |
| Full | Pair | Stable | 42.6 | 49.7 | 53.7 | 43.1 | 2,656 |
| Full | Pair | Changed | 376.3 | 713.2 | 1,995.0 | 380.7 | 1,035,880 |

After replacement, either approach allocates about 1 MiB to refresh
the table. For the full-name pair, 70 requests in each SHA-1 run
included a generation 2 collection. No stable request did. With SHA-256,
the same changed pair took 383.5 and 385.0 µs at the median and allocated
1,275,880 B. The first run's p99 was 1,259.7 µs.

Local .NET 11 Linux system call traces counted two complete table reads
per independent request and one per pair, even after replacement. Each
table was 749,961 B with SHA-1 or 989,961 B with SHA-256. With full
names both approaches made six `newfstatat` calls under `refs/`.
Short names required eight calls independently and seven as a pair.

### Edit position in a delta chain

The same seeded 256 KiB binary blob receives 50 edits at a fixed
position, one byte per version. The text case varies edit position and
length. Both alternate REF and OFS deltas. Every intermediate ID is
checked. Use `--filter 'delta-mixed50*' --samples 11`.

| Format | Change | ms | Repeat ms | Allocated B |
| --- | --- | ---: | ---: | ---: |
| SHA-1 | First byte | 6.440 | 6.437 | 563,104 |
| SHA-1 | Middle byte | 3.786 | 3.777 | 563,640 |
| SHA-1 | Last byte | 1.142 | 1.163 | 563,240 |
| SHA-1 | Variable text | 6.201 | 6.210 | 564,944 |
| SHA-256 | First byte | 7.063 | 6.752 | 563,344 |
| SHA-256 | Middle byte | 3.948 | 3.948 | 563,880 |
| SHA-256 | Last byte | 1.154 | 1.226 | 563,480 |
| SHA-256 | Variable text | 6.528 | 6.524 | 565,184 |

For equal-length versions in memory, the reader can reuse the hash
state of a matching prefix of at least 1 KiB. It compares bytes against
the verified basis and hashes the remaining bytes for each version.
In the local SHA-1 profiles, cryptography occupied 83%, 70% and 16%
of sampled read time for first, middle and last byte edits respectively.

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
| One root | 130.8 | 126.7 | 0 |
| Sequential | 1,202.7 | 1,219.7 | 786,816 |
| Shuffled | 187.2 | 195.6 | 384 |
| Mixed | 1,372.6 | 1,379.3 | 786,816 |
| Switch sets | 38,891.2 | 38,553.3 | 6,551,832 |
| Repeat set | 234.1 | 222.7 | 0 |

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
| libgit2, first parents | 31.23 | 30.71 | 12,394,168 |
| libgit2, all parents | 105.12 | 103.88 | 34,468,528 |
| libgit2, 15,631 files | 18.03 | 17.75 | 13,884,816 |
| libgit2, 4,096 shuffled paths | 24.12 | 23.73 | 4,350,296 |
| libgit2, four blobs | 5.52 | 5.12 | 1,819,128 |
| GitHub Explore, first parents | 23.55 | 23.79 | 9,301,528 |
| GitHub Explore, all parents | 76.31 | 77.37 | 27,016,792 |
| GitHub Explore, 2,254 files | 6.02 | 6.32 | 4,422,928 |
| GitHub Explore, 2,254 shuffled paths | 3.49 | 3.68 | 1,490,352 |
| GitHub Explore, four blobs | 1.21 | 1.46 | 657,400 |

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27.

The [snapshot runner](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
checked first-parent order, the full reachable set, every file's path,
mode and ID, and shuffled lookups with seed 731204. It verified all
bytes of the four largest distinct blobs up to 8 MiB each at the tip,
3,191,233 bytes combined for libgit2 and 647,622 for GitHub Explore.

## Reference, storage and concurrency costs

- A warm reference lookup compares the current packed-ref bytes on a
  newly opened handle. This detects same-size updates with preserved
  timestamps. If only direct IDs changed, the reader reuses verified
  names and copies the lookup table. Other edits require a full parse.
  In a local .NET 11 Linux trace, resolving `main` on 10,000 names made
  three link checks and four metadata probes on loose paths, then one
  link check, one open and two metadata checks on the packed table.
  Each lookup read 749,982 bytes for SHA-1 or 989,982 for SHA-256,
  even after an equal-length replacement.
  On 100,000 refs, a remote lookup took 400 µs for SHA-1 and 591 µs for
  SHA-256 on .NET 11.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. A miss searches the pack directory.
- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.

### Keeping multiple repositories open

Each repository had 10,000 packed refs and a distinct `main` ID.
One pass looked up `main` once per repository. Retained bytes give
the change in the live managed heap after full collections before open
and after all first lookups. Process handle counts stayed constant.
Use `--large --filter refs-resident-1 --samples 11`, changing the suffix
in a fresh process for each row.

| Format | Repositories | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1 | 3,400,544 | 0.054 | 0.055 | 2,528 |
| SHA-1 | 8 | 27,233,696 | 0.431 | 0.431 | 20,224 |
| SHA-1 | 32 | 108,947,360 | 2.975 | 3.385 | 80,896 |
| SHA-256 | 1 | 3,644,920 | 0.064 | 0.065 | 2,528 |
| SHA-256 | 8 | 29,155,168 | 0.535 | 0.542 | 20,224 |
| SHA-256 | 32 | 116,633,248 | 4.357 | 4.185 | 80,896 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 149,275 reads/s, about 3.3 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 45,799 | 46,054 | 21.6 | 21.9 | 28.7 | 4,368 |
| Shared | Disjoint | 2 | 90,095 | 90,126 | 21.4 | 22.1 | 29.0 | 4,368 |
| Shared | Disjoint | 4 | 149,275 | 153,012 | 23.4 | 27.3 | 31.9 | 4,368 |
| Shared | Same | 1 | 43,266 | 43,358 | 21.4 | 28.1 | 31.2 | 4,368 |
| Shared | Same | 2 | 90,179 | 89,833 | 21.2 | 22.2 | 27.8 | 4,368 |
| Shared | Same | 4 | 158,081 | 154,167 | 24.0 | 26.8 | 31.4 | 4,368 |
| Per worker | Disjoint | 1 | 41,747 | 41,794 | 23.6 | 28.9 | 34.9 | 4,368 |
| Per worker | Disjoint | 2 | 83,350 | 89,863 | 23.0 | 24.9 | 30.8 | 4,368 |
| Per worker | Disjoint | 4 | 156,113 | 141,370 | 22.9 | 26.3 | 30.7 | 4,368 |
| Per worker | Same | 1 | 46,455 | 46,382 | 21.3 | 21.6 | 27.2 | 4,368 |
| Per worker | Same | 2 | 90,508 | 90,692 | 21.2 | 21.9 | 27.5 | 4,368 |
| Per worker | Same | 4 | 159,559 | 153,829 | 23.6 | 27.1 | 30.9 | 4,368 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 42.1 | 49.9 | 94.7 | 2,528 | 50 / 50 |
| Verify a raw commit during repack | 17.9 | 21.2 | 35.6 | 2,240 | 54 / 54 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reconstructs text through eight mixed deltas. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,100.4 | 1,089.7 | 7,128 | 75.1 |
| Depth eight | 505.7 | 508.4 | 38,056 | 110.5 |

Three workers kept reading the whole blob as a controller cancelled
a fourth read after a 1 ms delay from its start signal. Latency runs
from calling `Cancel` to catching the exception. Each process issued
1,200 requests. Successful completions were checked and excluded from
the percentiles. Allocations cover the fourth read through cancellation.

| Format | Cancelled | p50 µs | p95 µs | p99 µs | Median B | Repeat cancelled | Repeat p50 µs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,200 | 226.8 | 254.3 | 338.3 | 4,216 | 1,200 | 230.6 |
| SHA-256 | 1,200 | 219.2 | 234.4 | 243.2 | 4,456 | 1,200 | 232.0 |

Use `--parallel --large` with `--samples 100` for `concurrent-spill`
and `concurrent-delta`, or `--samples 1200` for `concurrent-cancel`.
Run each filter in its own process.

### Lock contention and temporary files

Separate .NET 11 SHA-1 EventPipe traces on local Linux included startup
and warmup. With four workers each reading a 2 MiB blob 256 times, the
runtime recorded three waits in `PackStore.GetIndex` totalling 19.3 ms
and six in `PackIndexCache.Candidate` totalling 1.3 ms. All nine began
within the first 210 ms of a 2.15 s process. No managed lock waits
were recorded during 200,000 disjoint 2 KiB reads on a shared reader,
or during 25,600 lookups concurrent with packed-ref replacement.
These events exclude file I/O waits and spinning.

For scratch usage, a separate local sampler counted files and their
logical lengths in a dedicated temporary directory. Four simultaneous
2 MiB raw reads reached four files and 8 MiB. Four depth-eight delta
reads reached eight files and 16 MiB. Each worker can hold its basis
and the next version at once. These are observed peaks. The directory
was empty after each run, including cancellation, for both hashes.

## Scope and reproduction

On 16–17 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

Both full runs used the same binaries and prepared Git 2.54 packs.
Five load samples before and after each run showed at most 0.25% busy
CPU time. During each run the other three vCPUs were at most 0.10%
busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
