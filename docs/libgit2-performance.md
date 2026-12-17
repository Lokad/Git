# Reader performance against libgit2

In **58 of 97 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
15.9 ms with Lokad.Git and 24.5 ms with libgit2. Selecting the last 100
by a two-dot range took 6.74 ms and 0.32 ms respectively. Lokad.Git
checks the entire reachable graph for the first range.

The other 39 cases exceeded the limit in both runs. Reference lookups
accounted for 25 of those, including every lookup by name on the
10,000-reference fixture.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 3 | None |
| References | 3 | 28 | All except the two known-ID reads and the miss on 10 names |
| History | 5 | 7 | Both two-dot ranges |
| Storage | 0 | 6 | Shuffled raw reads and absent IDs at 1, 8 and 64 packs |
| Trees | 8 | 8 | None |
| Blobs | 12 | 17 | Raw reads of the three 4 KiB chains and the 2 MiB spill, plus a fresh open of the mixed 32-delta chain |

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
| Open loose repository | 17.107 | 29.134 | 0.589 | 0.586–0.594 | 0.586 | 6,792 |
| Open packed repository | 23.646 | 28.665 | 0.825 | 0.818–0.832 | 0.813 | 8,544 |
| Loose release, independent, warm | 35.876 | 36.810 | 0.973 | 0.958–0.984 | 0.962 | 8,568 |
| Packed release, independent, warm | 32.488 | 21.593 | 1.494 | 1.479–1.512 | 1.483 | 7,576 |
| Packed release, paired, warm | 21.284 | 21.447 | 0.992 | 0.978–0.997 | 0.978 | 6,464 |
| Short branch, 10,000 refs, warm | 47.201 | 8.729 | 5.407 | 5.312–5.558 | 5.264 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.475 | 28.553 | 0.992 | 0.988–1.004 | 0.994 | 368 |
| 1,000 commits, first-parent walk, fresh | 1,210.033 | 2,145.021 | 0.564 | 0.561–0.569 | 0.556 | 1,280,577 |
| Same IDs, Git level 1, fresh | 1,208.095 | 2,147.750 | 0.558 | 0.551–0.570 | 0.550 | 1,280,580 |
| Same IDs, Git default without deltas, fresh | 2,077.259 | 3,233.051 | 0.640 | 0.636–0.647 | 0.633 | 1,280,575 |
| Same IDs, Git default with delta search, fresh | 2,067.095 | 3,233.511 | 0.639 | 0.634–0.646 | 0.635 | 1,280,575 |
| 10,000 commits with merges, fresh | 15,901.263 | 24,494.960 | 0.652 | 0.641–0.660 | 0.604 | 14,119,896 |
| First 100 in time order, fresh | 897.134 | 23,579.460 | 0.038 | 0.037–0.038 | 0.042 | 1,479,379 |
| Last 100 by two-dot range, fresh | 6,744.800 | 324.126 | 20.776 | 20.666–21.033 | 20.528 | 1,599,542 |
| Full topological walk, fresh | 16,040.337 | 24,310.440 | 0.658 | 0.647–0.667 | 0.626 | 15,669,016 |
| 64 raw reads across 64 packs, warm | 1,674.271 | 688.395 | 2.432 | 2.425–2.435 | 2.412 | 235,523 |
| Absent ID in 64 packs, warm | 234.216 | 64.658 | 3.622 | 3.611–3.673 | 3.616 | 38,256 |
| Path 32 directories deep, fresh | 110.057 | 106.676 | 1.030 | 1.027–1.050 | 0.998 | 167,468 |
| Last of 10,000 files, fresh | 1,282.133 | 1,478.705 | 0.867 | 0.865–0.870 | 0.907 | 863,293 |
| 3,000 shuffled paths, warm | 1,607.084 | 4,162,503.500 | <0.001 | <0.001 | <0.001 | 960,000 |
| Equal roots, warm | 0.051 | 3,153.158 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,226.693 | 3,189.500 | 0.384 | 0.377–0.388 | 0.377 | 22,344 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,019.724 | 3,858.897 | 0.524 | 0.519–0.526 | 0.462 | 2,700,744 |
| 4 KiB packed blob, warm | 0.177 | 7.318 | 0.024 | 0.024–0.025 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 43.779 | 70.979 | 0.616 | 0.611–0.627 | 0.608 | 19,632 |
| 8 MiB loose blob, warm | 19,688.517 | 22,661.460 | 0.868 | 0.865–0.875 | 0.865 | 10,184 |
| 512 KiB text, verified, warm | 450.600 | 1,081.907 | 0.418 | 0.414–0.419 | 0.351 | 526,451 |
| 512 KiB random bytes, verified, warm | 1,319.201 | 2,070.586 | 0.637 | 0.636–0.640 | 0.633 | 526,453 |
| 64 MiB text, verified, warm | 85,161.400 | 171,218.000 | 0.498 | 0.493–0.503 | 0.496 | 2,640 |
| 32 mixed deltas, fresh | 131.135 | 86.374 | 1.519 | 1.511–1.524 | 1.521 | 45,786 |
| 8 mixed deltas, 256 KiB, verified, warm | 34.869 | 345.117 | 0.101 | 0.100–0.101 | 0.083 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.769 | 345.708 | 0.101 | 0.100–0.101 | 0.083 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 48.961 | 348.215 | 0.141 | 0.140–0.143 | 0.124 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,705.133 | 6,071.965 | 2.256 | 2.249–2.264 | 2.238 | 37,688 |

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
| `loose-Commit-warm` | 0.027 | 0.030 | 0.889 | 0.886–0.890 | 0.830 | 0 |
| `loose-Diff-warm` | 1.204 | 6.184 | 0.194 | 0.191–0.197 | 0.191 | 1,944 |
| `loose-Release-fresh` | 130.786 | 143.296 | 0.912 | 0.905–0.916 | 0.910 | 69,889 |
| `loose-ReleasePair-warm` | 28.261 | 34.960 | 0.808 | 0.800–0.813 | 0.802 | 7,384 |
| `loose-ReleasePair-fresh` | 125.990 | 145.161 | 0.869 | 0.836–0.885 | 0.875 | 68,705 |
| `packed-Commit-warm` | 0.027 | 0.030 | 0.877 | 0.877–0.878 | 0.836 | 0 |
| `packed-Diff-warm` | 1.192 | 6.132 | 0.194 | 0.192–0.195 | 0.189 | 1,944 |
| `packed-Release-fresh` | 88.199 | 110.990 | 0.795 | 0.792–0.799 | 0.801 | 30,065 |
| `packed-ReleasePair-fresh` | 77.270 | 110.838 | 0.694 | 0.692–0.702 | 0.700 | 28,953 |
| `wide-Find-warm` | 0.089 | 120.763 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.107 | 1.093 | 0.098 | 0.098–0.098 | 0.094 | 0 |
| `history-Diff-warm` | 120.958 | 300.102 | 0.404 | 0.401–0.406 | 0.397 | 1,320 |
| `wide-Find-fresh` | 188.192 | 198.530 | 0.946 | 0.932–0.952 | 0.926 | 183,021 |
| `history-Diff-fresh` | 386.580 | 421.867 | 0.919 | 0.913–0.924 | 0.889 | 224,694 |
| `Loose4MiB-Blob-warm` | 9,696.742 | 11,222.627 | 0.864 | 0.857–0.866 | 0.863 | 6,064 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.880 | 0.030 | 0.029–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.173 | 84.684 | 0.864 | 0.859–0.866 | 0.884 | 47,521 |
| `refs10-branch-Reference-warm` | 14.985 | 8.356 | 1.792 | 1.778–1.807 | 1.740 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.960 | 8.545 | 1.868 | 1.861–1.876 | 1.810 | 3,160 |
| `refs10-tag-Reference-warm` | 14.807 | 5.562 | 2.660 | 2.650–2.667 | 2.612 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.868 | 5.797 | 2.735 | 2.720–2.741 | 2.671 | 3,064 |
| `refs10-full-branch-Reference-warm` | 10.405 | 2.855 | 3.628 | 3.520–3.706 | 3.590 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.289 | 3.047 | 3.707 | 3.701–3.718 | 3.640 | 1,992 |
| `refs10-full-tag-Reference-warm` | 10.266 | 2.851 | 3.612 | 3.591–3.625 | 3.554 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.250 | 3.073 | 3.668 | 3.640–3.744 | 3.620 | 1,952 |
| `refs10-override-Reference-warm` | 21.011 | 10.440 | 2.013 | 2.011–2.090 | 1.988 | 2,976 |
| `refs10-override-Resolve-warm` | 21.965 | 10.623 | 2.068 | 2.064–2.071 | 2.041 | 3,584 |
| `refs10-miss-Reference-warm` | 15.362 | 14.237 | 1.078 | 1.059–1.089 | 1.076 | 2,576 |
| `refs10-Commit-warm` | 0.028 | 0.030 | 0.911 | 0.909–0.912 | 0.882 | 0 |
| `refs10-Endpoints-warm` | 29.659 | 14.383 | 2.061 | 2.053–2.066 | 2.025 | 5,144 |
| `refs10-EndpointPair-warm` | 18.705 | 14.393 | 1.300 | 1.279–1.306 | 1.269 | 4,032 |
| `refs10000-branch-Resolve-warm` | 47.981 | 8.943 | 5.366 | 5.347–5.428 | 5.316 | 3,160 |
| `refs10000-tag-Reference-warm` | 47.203 | 5.856 | 8.058 | 8.034–8.193 | 7.960 | 2,488 |
| `refs10000-tag-Resolve-warm` | 47.684 | 6.069 | 7.883 | 7.821–7.960 | 7.751 | 3,064 |
| `refs10000-full-branch-Reference-warm` | 42.235 | 2.960 | 14.324 | 14.250–14.388 | 14.072 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 43.763 | 3.159 | 13.850 | 13.789–13.925 | 13.502 | 1,992 |
| `refs10000-full-tag-Reference-warm` | 42.488 | 2.970 | 14.314 | 14.031–14.484 | 14.028 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 43.977 | 3.222 | 13.673 | 13.635–13.918 | 13.382 | 1,952 |
| `refs10000-override-Reference-warm` | 53.219 | 10.744 | 4.951 | 4.919–5.003 | 4.913 | 2,976 |
| `refs10000-override-Resolve-warm` | 54.751 | 10.898 | 5.027 | 5.008–5.107 | 4.917 | 3,584 |
| `refs10000-miss-Reference-warm` | 47.151 | 14.280 | 3.308 | 3.273–3.337 | 3.218 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.833 | 0.832–0.842 | 0.830 | 0 |
| `refs10000-Endpoints-warm` | 94.770 | 15.212 | 6.225 | 6.131–6.314 | 6.064 | 5,144 |
| `refs10000-EndpointPair-warm` | 51.475 | 15.197 | 3.395 | 3.383–3.418 | 3.320 | 4,032 |
| `linear10000-History-fresh` | 14,712.212 | 24,066.900 | 0.613 | 0.603–0.619 | 0.605 | 14,031,896 |
| `linear10000-100-History-fresh` | 879.068 | 23,103.360 | 0.038 | 0.038–0.038 | 0.042 | 1,478,500 |
| `linear10000-Range-fresh` | 6,337.821 | 323.966 | 19.566 | 19.503–19.687 | 19.364 | 1,516,837 |
| `packs1-RawSeries-warm` | 1,640.097 | 555.981 | 2.950 | 2.941–2.964 | 2.926 | 235,523 |
| `packs1-Missing-warm` | 11.524 | 9.864 | 1.167 | 1.166–1.178 | 1.143 | 2,472 |
| `packs8-RawSeries-warm` | 1,629.897 | 578.663 | 2.816 | 2.773–2.820 | 2.848 | 235,523 |
| `packs8-Missing-warm` | 36.016 | 15.308 | 2.356 | 2.350–2.380 | 2.362 | 6,448 |
| `text64k-RawSeries-warm` | 55.342 | 122.708 | 0.451 | 0.447–0.453 | 0.448 | 67,626 |
| `entropy64k-RawSeries-warm` | 173.776 | 253.953 | 0.684 | 0.683–0.685 | 0.683 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,664.228 | 8,481.386 | 0.786 | 0.784–0.786 | 0.670 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,732.056 | 8,401.479 | 0.801 | 0.770–0.803 | 0.801 | 6,760 |
| `ofs1-RawSeries-warm` | 12.669 | 5.541 | 2.286 | 2.272–2.318 | 2.270 | 5,728 |
| `ofs1-Blob-fresh` | 47.030 | 73.086 | 0.643 | 0.642–0.649 | 0.649 | 24,849 |
| `ofs8-RawSeries-warm` | 12.624 | 5.569 | 2.268 | 2.224–2.275 | 2.269 | 5,728 |
| `ofs8-Blob-fresh` | 66.568 | 76.306 | 0.872 | 0.852–0.876 | 0.876 | 29,609 |
| `mixed32-RawSeries-warm` | 12.937 | 5.787 | 2.236 | 2.234–2.242 | 2.214 | 5,728 |
| `tree10000-first-Find-fresh` | 1,282.901 | 1,479.119 | 0.868 | 0.864–0.881 | 0.901 | 863,292 |
| `tree10000-middle-Find-fresh` | 1,285.127 | 1,480.526 | 0.870 | 0.861–0.876 | 0.909 | 863,292 |
| `tree10000-MissingPath-warm` | 0.337 | 1,382.808 | <0.001 | <0.001 | <0.001 | 120 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
Two additional processes measured 0.996 and 0.985 for the warm walk.
Fresh walks gave ratios of 0.559 and 0.558 at level 1, 0.636 and 0.634
at default compression without delta search, and 0.632 and 0.637 with
delta search. Two extra runs put the missing name among ten references
at 1.085 and 1.094. Full branch names on the 10,000-reference fixture
measured 14.006 and 13.310 for the direct ID.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 19.605 and 19.310 times libgit2's time on the linear graph
and 20.810 and 20.657 times on the merge graph.

All 97 pairs of median ratios in the tables differed by less than 25%.
Two additional runs of the first 100 commits in time order on the
merge graph gave 0.045 and 0.028. Two further checks gave 0.043 and 0.028.
That query met the target throughout.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reopens storage
even on repeated reads. It checks every intermediate version during
reconstruction. For a repeated delta read, it can reuse the verified
result after matching the complete encoded chain under the same validated
index. Both the encoded range and the result must fit in 1 MiB each.
See [first, second and repeated reads](#edit-position-in-a-delta-chain)
for the cost of populating this cache. The native reader uses
`git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 752 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
For the depth-eight spill, Lokad.Git took
13.7 ms in both runs, while libgit2 took 6.1 ms in both. Two additional
processes measured ratios of 2.256 and 2.252.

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
| First report, 1 | 7,089.9 | 237.0 | 29.893 | 28.808–31.154 | 30.388 | 1,458,736 |
| Later updates, 7 | 187.6 | 187.5 | 1.016 | 0.932–1.055 | 0.996 | 53,719 |
| Unchanged tips, 56 | 91.4 | 108.6 | 0.844 | 0.828–0.852 | 0.838 | 20,200 |
| All updates including first, 8 | 1,055.5 | 194.6 | 5.338 | 5.076–5.700 | 5.468 | 229,346 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
29.9–30.7 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.979 and 1.017 on the default seed.
The held-out seed (731204) measured 0.979, 0.972, 0.992 and 0.960.

With default runtime settings and the held-out seed, .NET 11 took 18.6 ms
for the first request and averaged 236 µs across the seven later updates.
.NET 10 took 18.7 ms and 240 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable packed refs | 42.7 | 48.4 | 2,528 |
| Same lookup after replacing one ID | 127.2 | 120.4 | 1,035,768 |
| 256 shuffled raw reads, 256 packs | 6,876.8 | 7,006.1 | 942,080 |
| Absent ID in those packs | 934.6 | 938.2 | 147,312 |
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
| Start process and read a file | 153.427 | 153.835 | 35,928 |
| Confirm an ancestor | 4.061 | 4.087 | 3,366,632 |
| Rule out an unrelated root | 3.003 | 3.037 | 3,367,424 |
| Find both merge bases | 3.065 | 3.103 | 3,690,408 |
| Walk the symmetric difference | 3.188 | 3.199 | 4,092,368 |
| Read the first commit | 0.097 | 0.088 | 127,808 |
| Walk in time order | 2.985 | 2.980 | 3,447,192 |
| Walk in topological order | 3.020 | 3.110 | 3,771,336 |
| Walk to a shallow boundary | 1.505 | 1.526 | 1,891,088 |
| Stop at the first recursive file | 0.239 | 0.229 | 250,832 |
| Find the last shared file across 128 roots | 0.676 | 0.678 | 617,768 |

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
| Lightweight | Increasing, fresh | 1,558.6 | 1,571.0 | 1,540,944 |
| Lightweight | Increasing, warm | 1,263.1 | 1,262.2 | 972,232 |
| Lightweight | Skewed, fresh | 1,509.3 | 1,511.2 | 1,540,832 |
| Lightweight | Skewed, warm | 1,247.3 | 1,254.5 | 971,696 |
| Lightweight and two annotations | Increasing, fresh | 1,534.2 | 1,557.2 | 1,547,880 |
| Lightweight and two annotations | Increasing, warm | 1,264.6 | 1,272.0 | 972,584 |
| Lightweight and two annotations | Skewed, fresh | 1,511.8 | 1,520.7 | 1,547,736 |
| Lightweight and two annotations | Skewed, warm | 1,260.4 | 1,279.6 | 972,048 |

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
| .NET 10 | SHA-1 | Fixed | 6.87 | 6.71 | 1,599,368 |
| .NET 10 | SHA-1 | Dynamic | 16.57 | 16.42 | 1,599,368 |
| .NET 11 | SHA-1 | Fixed | 6.57 | 6.46 | 1,599,312 |
| .NET 11 | SHA-1 | Dynamic | 15.80 | 15.84 | 1,599,312 |
| .NET 10 | SHA-256 | Fixed | 11.11 | 11.05 | 1,965,272 |
| .NET 10 | SHA-256 | Dynamic | 21.36 | 21.21 | 1,965,720 |
| .NET 11 | SHA-256 | Fixed | 10.57 | 10.61 | 1,965,216 |
| .NET 11 | SHA-256 | Dynamic | 20.65 | 20.87 | 1,965,664 |

Both layouts verify older ancestry before returning the range. On AVX2
processors the reader checks up to 16 small SHA-1 commits at a time
on the calling thread. Each has its own hash state. The benchmark VM
supports AVX-512. Other processors can have different costs for these
vector operations.

The reader decodes consecutive fixed Huffman blocks in one output
buffer. It also handles
single dynamic blocks with short codes in zlib streams up to 512 bytes.
Other encodings go through the framework zlib reader.

After 512 lookups in a pack of 2,048 to 65,535 objects, a range walk
borrows 128 KiB from the array pool. It uses the first two bytes of each
ID to predict a position in the index. The reader checks the full ID
and falls back to binary search on a mismatch. The walk returns the
array to the pool on exit.

Local Linux profiles on AVX2 hardware without AVX-512 covered 300
fresh .NET 11 SHA-1 requests per pack. They attributed 26% of sampled
thread time inside `CheckTwoDotRange` to
decompression for fixed blocks and 72% for dynamic blocks. Payload
verification accounted for 37% and 12%, and parent decoding for 10% and 4%.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 12.11 ms with plain
packs and in 6.59 and 5.63 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.3 ms including process startup. A Git batch across 256
packs took 13.11 and 11.86 ms with individual indexes and 10.77 and
10.91 ms with a multi-pack-index. Batch times include startup, output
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
| SHA-1 | Fresh | 18,538.27 | 18,567.74 | 5,248,504 |
| SHA-1 | Identical | 4.13 | 2.88 | 544 |
| SHA-1 | Alternating | 21.58 | 21.92 | 76,160 |
| SHA-256 | Fresh | 23,657.49 | 23,757.67 | 5,671,664 |
| SHA-256 | Identical | 2.69 | 2.75 | 544 |
| SHA-256 | Alternating | 22.39 | 21.74 | 76,160 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget. A separate local profile of 300 fresh
.NET 11 SHA-1 queries on the Git 2.54 repack with 855 deltas attributed
66% of sampled thread time in `CheckTwoDotRange` to decompression,
18% to verification and 3% to parent decoding.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.87 and 2.86 µs
for identical queries, 20.69 and 20.72 µs for alternating endpoints and
18.72 and 19.59 ms for fresh queries.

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
| Short | Independent | Stable | 77.9 | 85.9 | 90.6 | 78.7 | 5,144 |
| Short | Independent | Changed | 346.6 | 1,013.8 | 1,117.9 | 348.4 | 1,038,368 |
| Short | Pair | Stable | 42.2 | 49.7 | 54.8 | 42.0 | 4,032 |
| Short | Pair | Changed | 307.6 | 968.6 | 1,037.9 | 309.0 | 1,037,256 |
| Full | Independent | Stable | 65.7 | 73.5 | 74.7 | 65.4 | 2,864 |
| Full | Independent | Changed | 339.0 | 906.3 | 1,082.1 | 338.8 | 1,036,088 |
| Full | Pair | Stable | 37.2 | 44.6 | 48.0 | 36.8 | 2,560 |
| Full | Pair | Changed | 303.9 | 864.0 | 1,039.8 | 303.9 | 1,035,784 |

After replacement, either approach allocates about 1 MiB to refresh
the table. For the full-name pair, 115 requests in each SHA-1 run
included a generation 2 collection. No stable request did. With
SHA-256, the same changed pair took 99.2 and 95.9 µs at the median
and allocated 1,275,784 B. The first run's p99 was 681.3 µs.

Local .NET 11 Linux system call traces counted two complete table reads
per independent request and one per pair, even after replacement. Each
table was 749,961 B with SHA-1 or 989,961 B with SHA-256. With full
names both approaches made four `readlink` calls and two `newfstatat`
calls under `refs/`. Short names required six link checks and eight
metadata probes independently, or three and seven as a pair.

### Edit position in a delta chain

The 256 KiB binary blob receives 50 edits at a fixed position, one byte
per version. The text case varies edit position and length. Both alternate
REF and OFS deltas. The 2 MiB text case uses eight deltas and spills to
disk. Use `--large --filter 'delta-*' --samples 11`.

Each first read uses a newly opened repository. Opening it is outside
the timer. The second read verifies the chain again and can retain the
encoded range and final payload if each fits in 1 MiB. Repeated reads
compare the current encoded bytes under the same validated index before
copying a verified payload. Spilled objects require full reconstruction
on every read.

These medians cover individual requests. The paired comparison above
times batches of repeated reads. At depth 50 the two methods give
different absolute times, so use the paired rows for native comparisons.

| Format | Change | Read | µs | Repeat µs | Allocated B |
| --- | --- | --- | ---: | ---: | ---: |
| SHA-1 | First byte | First | 6,437.5 | 6,428.4 | 567,048 |
| SHA-1 | First byte | Second | 6,512.2 | 6,513.8 | 1,103,688 |
| SHA-1 | First byte | Repeated | 121.6 | 121.2 | 263,776 |
| SHA-1 | Middle byte | First | 3,785.2 | 3,794.0 | 567,584 |
| SHA-1 | Middle byte | Second | 4,121.2 | 4,123.7 | 1,104,248 |
| SHA-1 | Middle byte | Repeated | 42.2 | 41.0 | 263,776 |
| SHA-1 | Last byte | First | 1,152.9 | 1,146.7 | 567,184 |
| SHA-1 | Last byte | Second | 1,104.9 | 1,103.3 | 1,103,824 |
| SHA-1 | Last byte | Repeated | 39.6 | 38.2 | 263,776 |
| SHA-1 | Variable text | First | 6,071.9 | 6,065.9 | 568,888 |
| SHA-1 | Variable text | Second | 6,025.3 | 6,027.6 | 857,240 |
| SHA-1 | Variable text | Repeated | 107.5 | 105.3 | 263,784 |
| SHA-1 | 2 MiB spill | First | 14,253.8 | 13,705.2 | 40,192 |
| SHA-1 | 2 MiB spill | Second | 13,709.6 | 13,705.7 | 37,688 |
| SHA-1 | 2 MiB spill | Repeated | 13,700.6 | 13,681.9 | 37,688 |
| SHA-256 | First byte | First | 6,758.0 | 6,764.5 | 567,968 |
| SHA-256 | First byte | Second | 6,836.9 | 7,264.8 | 1,104,224 |
| SHA-256 | First byte | Repeated | 121.1 | 120.9 | 264,016 |
| SHA-256 | Middle byte | First | 3,961.9 | 3,959.7 | 568,504 |
| SHA-256 | Middle byte | Second | 4,310.0 | 4,293.2 | 1,104,784 |
| SHA-256 | Middle byte | Repeated | 41.1 | 41.2 | 264,016 |
| SHA-256 | Last byte | First | 1,185.4 | 1,179.2 | 568,104 |
| SHA-256 | Last byte | Second | 1,201.5 | 1,140.8 | 1,104,360 |
| SHA-256 | Last byte | Repeated | 38.8 | 39.1 | 264,016 |
| SHA-256 | Variable text | First | 6,380.8 | 6,375.5 | 569,808 |
| SHA-256 | Variable text | Second | 6,334.5 | 6,332.1 | 857,784 |
| SHA-256 | Variable text | Repeated | 106.8 | 107.4 | 264,024 |
| SHA-256 | 2 MiB spill | First | 14,208.9 | 14,189.1 | 40,608 |
| SHA-256 | 2 MiB spill | Second | 14,196.5 | 14,262.3 | 37,928 |
| SHA-256 | 2 MiB spill | Repeated | 14,198.3 | 14,798.6 | 37,928 |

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
| libgit2, first parents | 27.60 | 27.42 | 11,846,216 |
| libgit2, all parents | 88.03 | 88.76 | 32,383,912 |
| libgit2, 15,631 files | 17.19 | 16.89 | 13,869,504 |
| libgit2, 4,096 shuffled paths | 22.52 | 22.09 | 4,415,832 |
| libgit2, four blobs | 5.12 | 4.98 | 1,817,656 |
| GitHub Explore, first parents | 23.17 | 26.10 | 9,278,632 |
| GitHub Explore, all parents | 73.37 | 75.23 | 26,407,328 |
| GitHub Explore, 2,254 files | 5.89 | 6.31 | 4,418,176 |
| GitHub Explore, 2,254 shuffled paths | 3.53 | 3.51 | 1,526,416 |
| GitHub Explore, four blobs | 1.20 | 1.43 | 655,928 |

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27. In two additional processes, first-parent
walks took 28.14 and 27.91 ms for libgit2 and 24.85 and 23.53 ms for
GitHub Explore. Full traversals took 87.09 and 86.74 ms for libgit2
and 75.27 and 73.91 ms for GitHub Explore.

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
  even after an equal-length replacement. The reader compares up to
  128 KiB per read. On the benchmark VM it checks 256 bytes per
  iteration using four 512-bit vectors.
  On 100,000 refs, two .NET 11 processes measured 55 remote lookups
  each. Medians were 351 and 353 µs for SHA-1 and 510 and 535 µs for
  SHA-256.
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
| SHA-1 | 1 | 3,400,552 | 0.052 | 0.048 | 2,528 |
| SHA-1 | 8 | 27,233,760 | 0.421 | 0.426 | 20,224 |
| SHA-1 | 32 | 108,947,616 | 2.849 | 2.909 | 80,896 |
| SHA-256 | 1 | 3,644,928 | 0.062 | 0.064 | 2,528 |
| SHA-256 | 8 | 29,155,232 | 0.514 | 0.520 | 20,224 |
| SHA-256 | 32 | 116,633,504 | 4.083 | 3.884 | 80,896 |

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
| Resolve main during packed-ref replacement | 37.4 | 45.8 | 113.2 | 2,528 | 52 / 52 |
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

The tables combine two full runs with focused runs on the same VM
using the same controls and Git 2.54 packs. We remeasured 35 cases
in two processes, including all history and Git repack cases. A second
pair of processes covered 16 of those cases. Separate runs measured
the two fresh ranges, 16 reference cases and both release report seeds.
The tables use the most specific run for each case.

Five load samples before and after each run showed at most 0.75% busy
CPU time. During each reader comparison the other three vCPUs were
at most 0.26% busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
