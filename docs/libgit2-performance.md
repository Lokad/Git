# Reader performance against libgit2

In **55 of 97 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
22.3 ms with Lokad.Git and 24.3 ms with libgit2. Selecting the last 100
by a two-dot range took 18.9 ms and 0.32 ms respectively. Lokad.Git
checks the entire reachable graph for the first range.

| Family | Met in both | Total | Cases over the limit |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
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
| Open loose repository | 16.994 | 28.899 | 0.587 | 0.583–0.591 | 0.587 | 6,784 |
| Open packed repository | 23.914 | 28.962 | 0.826 | 0.821–0.829 | 0.823 | 8,536 |
| Loose release, independent, warm | 33.732 | 34.869 | 0.966 | 0.954–0.972 | 0.970 | 8,504 |
| Packed release, independent, warm | 32.203 | 21.533 | 1.493 | 1.450–1.498 | 1.494 | 7,512 |
| Packed release, paired, warm | 21.042 | 21.533 | 0.977 | 0.971–0.982 | 0.987 | 6,400 |
| Short branch, 10,000 refs, warm | 50.901 | 8.692 | 5.852 | 5.832–5.978 | 5.763 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.142 | 28.514 | 0.987 | 0.980–0.988 | 0.997 | 352 |
| 1,000 commits, first-parent walk, fresh | 1,706.781 | 2,130.561 | 0.801 | 0.790–0.810 | 0.782 | 1,285,008 |
| Same IDs, Git level 1, fresh | 1,684.957 | 2,134.323 | 0.788 | 0.786–0.799 | 0.770 | 1,285,008 |
| Same IDs, Git default without deltas, fresh | 3,487.051 | 3,240.041 | 1.076 | 1.066–1.084 | 1.080 | 1,605,014 |
| Same IDs, Git default with delta search, fresh | 3,470.683 | 3,237.592 | 1.073 | 1.063–1.097 | 1.081 | 1,605,014 |
| 10,000 commits with merges, fresh | 22,319.160 | 24,345.900 | 0.909 | 0.891–0.932 | 0.950 | 14,711,208 |
| First 100 in time order, fresh | 1,134.233 | 23,449.640 | 0.048 | 0.048–0.049 | 0.033 | 1,489,893 |
| Last 100 by two-dot range, fresh | 18,919.333 | 323.177 | 58.570 | 58.317–59.010 | 56.723 | 5,629,557 |
| Full topological walk, fresh | 22,967.180 | 24,127.220 | 0.953 | 0.937–0.966 | 0.942 | 16,260,328 |
| 64 raw reads across 64 packs, warm | 1,418.043 | 689.687 | 2.055 | 2.041–2.107 | 2.057 | 279,555 |
| Absent ID in 64 packs, warm | 235.461 | 64.100 | 3.678 | 3.663–3.692 | 3.648 | 38,288 |
| Path 32 directories deep, fresh | 110.350 | 105.175 | 1.049 | 1.034–1.056 | 1.021 | 171,900 |
| Last of 10,000 files, fresh | 1,283.289 | 1,478.873 | 0.868 | 0.857–0.869 | 0.913 | 867,724 |
| 3,000 shuffled paths, warm | 1,592.321 | 4,175,224.400 | <0.001 | <0.001 | <0.001 | 912,000 |
| Equal roots, warm | 0.051 | 3,177.492 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,203.392 | 3,206.611 | 0.375 | 0.375–0.378 | 0.377 | 22,328 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,000.324 | 3,869.200 | 0.515 | 0.509–0.520 | 0.454 | 2,700,728 |
| 4 KiB packed blob, warm | 0.178 | 7.306 | 0.024 | 0.024–0.025 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 43.626 | 71.056 | 0.613 | 0.611–0.617 | 0.615 | 28,185 |
| 8 MiB loose blob, warm | 19,766.267 | 22,774.520 | 0.867 | 0.853–0.874 | 0.870 | 10,168 |
| 512 KiB text, verified, warm | 481.033 | 1,082.932 | 0.444 | 0.443–0.447 | 0.355 | 526,819 |
| 512 KiB random bytes, verified, warm | 1,453.560 | 2,071.748 | 0.702 | 0.700–0.713 | 0.632 | 526,820 |
| 64 MiB text, verified, warm | 85,849.100 | 171,005.300 | 0.501 | 0.501–0.503 | 0.495 | 3,008 |
| 32 mixed deltas, fresh | 131.848 | 86.109 | 1.531 | 1.524–1.537 | 1.525 | 87,618 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,145.422 | 345.742 | 3.316 | 3.291–3.321 | 3.283 | 532,514 |
| 50 mixed deltas, 256 KiB text, verified, warm | 6,013.000 | 346.838 | 17.363 | 17.289–17.446 | 17.370 | 563,390 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 6,471.824 | 350.065 | 18.459 | 18.000–18.603 | 18.551 | 563,183 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,737.878 | 4,695.888 | 2.924 | 2.912–2.964 | 2.252 | 38,056 |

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
| `loose-Commit-warm` | 0.028 | 0.030 | 0.940 | 0.931–0.950 | 0.817 | 0 |
| `loose-Diff-warm` | 1.189 | 6.121 | 0.195 | 0.193–0.196 | 0.196 | 1,928 |
| `loose-Release-fresh` | 130.596 | 143.372 | 0.910 | 0.902–0.916 | 0.913 | 69,785 |
| `loose-ReleasePair-warm` | 28.220 | 34.964 | 0.806 | 0.784–0.809 | 0.811 | 7,320 |
| `loose-ReleasePair-fresh` | 125.136 | 143.349 | 0.874 | 0.869–0.879 | 0.875 | 68,601 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.833 | 0.831–0.839 | 0.839 | 0 |
| `packed-Diff-warm` | 1.192 | 6.106 | 0.195 | 0.194–0.197 | 0.197 | 1,928 |
| `packed-Release-fresh` | 90.001 | 110.312 | 0.816 | 0.815–0.822 | 0.817 | 38,537 |
| `packed-ReleasePair-fresh` | 79.819 | 112.126 | 0.712 | 0.701–0.717 | 0.716 | 37,425 |
| `wide-Find-warm` | 0.087 | 120.248 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.102 | 1.097 | 0.093 | 0.092–0.094 | 0.093 | 0 |
| `history-Diff-warm` | 120.038 | 299.378 | 0.400 | 0.399–0.403 | 0.392 | 1,304 |
| `wide-Find-fresh` | 186.958 | 197.044 | 0.948 | 0.946–0.953 | 0.938 | 187,453 |
| `history-Diff-fresh` | 386.407 | 420.688 | 0.919 | 0.903–0.924 | 0.902 | 229,766 |
| `Loose4MiB-Blob-warm` | 9,732.533 | 11,244.573 | 0.864 | 0.848–0.867 | 0.862 | 6,048 |
| `Delta32x4KiB-Blob-warm` | 0.176 | 5.999 | 0.030 | 0.029–0.030 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 75.409 | 87.618 | 0.860 | 0.852–0.891 | 0.856 | 60,514 |
| `refs10-branch-Reference-warm` | 14.936 | 8.386 | 1.778 | 1.771–1.790 | 1.773 | 2,528 |
| `refs10-branch-Resolve-warm` | 16.302 | 8.519 | 1.913 | 1.910–1.940 | 1.910 | 3,144 |
| `refs10-tag-Reference-warm` | 14.667 | 5.596 | 2.621 | 2.587–2.636 | 2.660 | 2,488 |
| `refs10-tag-Resolve-warm` | 16.186 | 5.820 | 2.778 | 2.714–2.790 | 2.805 | 3,048 |
| `refs10-full-branch-Reference-warm` | 11.387 | 2.826 | 4.025 | 3.990–4.039 | 4.020 | 1,424 |
| `refs10-full-branch-Resolve-warm` | 12.937 | 3.056 | 4.239 | 4.164–4.255 | 4.246 | 2,040 |
| `refs10-full-tag-Reference-warm` | 11.376 | 2.846 | 4.004 | 3.964–4.035 | 3.991 | 1,408 |
| `refs10-full-tag-Resolve-warm` | 12.870 | 3.085 | 4.169 | 4.159–4.220 | 4.160 | 2,000 |
| `refs10-override-Reference-warm` | 20.975 | 10.471 | 2.004 | 1.993–2.014 | 2.007 | 2,976 |
| `refs10-override-Resolve-warm` | 22.441 | 10.655 | 2.105 | 2.097–2.115 | 2.119 | 3,568 |
| `refs10-miss-Reference-warm` | 14.734 | 13.655 | 1.079 | 1.077–1.082 | 1.088 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.835 | 0.834–0.839 | 0.823 | 0 |
| `refs10-Endpoints-warm` | 29.602 | 14.412 | 2.057 | 2.046–2.108 | 2.072 | 5,112 |
| `refs10-EndpointPair-warm` | 18.588 | 14.403 | 1.291 | 1.285–1.292 | 1.299 | 4,000 |
| `refs10000-branch-Resolve-warm` | 52.222 | 8.992 | 5.822 | 5.799–5.904 | 5.858 | 3,144 |
| `refs10000-tag-Reference-warm` | 49.887 | 5.845 | 8.551 | 8.475–8.829 | 8.649 | 2,488 |
| `refs10000-tag-Resolve-warm` | 52.473 | 6.106 | 8.531 | 8.395–8.698 | 8.543 | 3,048 |
| `refs10000-full-branch-Reference-warm` | 47.069 | 2.948 | 15.974 | 15.928–16.010 | 15.925 | 1,424 |
| `refs10000-full-branch-Resolve-warm` | 48.684 | 3.180 | 15.298 | 15.244–15.534 | 15.391 | 2,040 |
| `refs10000-full-tag-Reference-warm` | 47.001 | 2.974 | 15.838 | 15.544–16.002 | 15.738 | 1,408 |
| `refs10000-full-tag-Resolve-warm` | 49.193 | 3.231 | 15.290 | 15.219–15.517 | 14.903 | 2,000 |
| `refs10000-override-Reference-warm` | 56.906 | 10.684 | 5.350 | 5.286–5.411 | 5.290 | 2,976 |
| `refs10000-override-Resolve-warm` | 58.024 | 10.894 | 5.309 | 5.185–5.349 | 5.331 | 3,568 |
| `refs10000-miss-Reference-warm` | 50.091 | 14.318 | 3.494 | 3.432–3.547 | 3.533 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.822 | 0.821–0.824 | 0.882 | 0 |
| `refs10000-Endpoints-warm` | 100.058 | 15.090 | 6.622 | 6.579–6.692 | 6.689 | 5,112 |
| `refs10000-EndpointPair-warm` | 53.649 | 15.083 | 3.557 | 3.520–3.629 | 3.567 | 4,000 |
| `linear10000-History-fresh` | 21,320.350 | 23,919.680 | 0.887 | 0.876–0.896 | 0.903 | 14,303,208 |
| `linear10000-100-History-fresh` | 1,120.522 | 23,055.620 | 0.049 | 0.048–0.049 | 0.047 | 1,485,813 |
| `linear10000-Range-fresh` | 17,269.443 | 322.501 | 53.552 | 53.043–53.815 | 52.746 | 4,773,864 |
| `packs1-RawSeries-warm` | 1,382.173 | 555.221 | 2.485 | 2.460–2.506 | 2.465 | 279,555 |
| `packs1-Missing-warm` | 11.728 | 10.021 | 1.171 | 1.166–1.176 | 1.186 | 2,504 |
| `packs8-RawSeries-warm` | 1,379.549 | 573.939 | 2.405 | 2.391–2.412 | 2.399 | 279,555 |
| `packs8-Missing-warm` | 36.446 | 15.224 | 2.393 | 2.384–2.455 | 2.391 | 6,480 |
| `text64k-RawSeries-warm` | 57.257 | 122.723 | 0.467 | 0.461–0.468 | 0.464 | 67,994 |
| `entropy64k-RawSeries-warm` | 175.024 | 254.427 | 0.688 | 0.677–0.689 | 0.688 | 67,994 |
| `looseEntropy2m-RawSeries-warm` | 6,684.406 | 8,471.300 | 0.789 | 0.788–0.808 | 0.671 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,746.353 | 8,407.921 | 0.802 | 0.795–0.803 | 0.800 | 7,128 |
| `ofs1-RawSeries-warm` | 21.738 | 5.543 | 3.919 | 3.891–3.938 | 3.856 | 11,384 |
| `ofs1-Blob-fresh` | 47.382 | 72.624 | 0.654 | 0.651–0.656 | 0.647 | 33,721 |
| `ofs8-RawSeries-warm` | 41.173 | 5.569 | 7.335 | 7.268–7.407 | 7.203 | 23,905 |
| `ofs8-Blob-fresh` | 66.519 | 75.320 | 0.882 | 0.880–0.886 | 0.875 | 46,721 |
| `mixed32-RawSeries-warm` | 104.276 | 5.809 | 17.949 | 17.606–18.017 | 17.848 | 62,906 |
| `tree10000-first-Find-fresh` | 1,289.749 | 1,480.390 | 0.872 | 0.865–0.877 | 0.911 | 867,725 |
| `tree10000-middle-Find-fresh` | 1,284.902 | 1,477.164 | 0.870 | 0.868–0.871 | 0.913 | 867,720 |
| `tree10000-MissingPath-warm` | 0.336 | 1,386.348 | <0.001 | <0.001 | <0.001 | 104 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
Two additional processes checked the repacks and two other cases.
Ratios were 0.793 and 0.788 at level 1, 1.085 and 1.083 at default
compression without delta search, and 1.079 and 1.088 with delta search.
The missing name among ten references measured 1.070 in both.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks.

In three cases the higher ratio was at least 25% above the lower one.
Two further processes measured ratios of 0.046 and 0.045 for the first
100 commits in time order and 0.484 and 0.456 for the 512 KiB text blob.
Both met the target throughout. The third case was the depth-eight spill.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reads current
storage and checks each intermediate delta version. The native reader
uses `git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 745 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
At depth 50 the output was about 256 KiB, but verification covered all
51 versions. The binary workload edits byte zero on every version.
For the depth-eight spill, Lokad.Git took
13.7 ms in both, while libgit2 took 4.7 and 6.1 ms. The two additional
processes measured ratios of 2.253 and 2.247.

Separate local Linux profiles sampled .NET 11 SHA-1 reads with
`dotnet-trace` over 450 requests per chain. Within `PackStore.Read`,
excluding fixture generation, cryptographic operations accounted for
92% of sampled thread time for text and 84% for binary at depth 50.
Decompression accounted for 2% and 10% respectively. With eight deltas
and 2 MiB versions, 65% went to hashing, 18% to writes, 5% to reads,
4% to closing files and 6% to decompression. These shares include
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
| First report, 1 | 19,000.8 | 240.2 | 78.168 | 77.096–84.601 | 81.089 | 5,532,000 |
| Later updates, 7 | 200.4 | 188.4 | 1.092 | 1.015–1.128 | 1.048 | 63,070 |
| Unchanged tips, 56 | 93.2 | 108.0 | 0.865 | 0.850–0.890 | 0.859 | 20,200 |
| All updates including first, 8 | 2,550.0 | 193.5 | 13.265 | 12.664–13.700 | 13.421 | 746,714 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. The first request missed
by a wide margin on both seeds.

**Later updates are borderline.** Two additional processes measured
1.107 and 1.108 on the default seed. Two of four medians met the 1.10
limit. The held-out seed (731204) met it in all four runs, with ratios
of 1.032, 1.021, 1.069 and 1.085.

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

## Public repositories

These timings measure Lokad.Git on two complete repositories. Here
libgit2 is the source repository. Git supplies the expected results.
Each run reports medians of 11 requests. The walks and recursive
listings include opening the repository. Paths and blobs use an open
reader. The allocation column reports managed bytes for the first run.

| Repository and operation | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| libgit2, first parents | 31.52 | 31.43 | 12,941,184 |
| libgit2, all parents | 104.47 | 105.20 | 35,198,192 |
| libgit2, 15,631 files | 18.62 | 17.96 | 13,760,792 |
| libgit2, 4,096 shuffled paths | 23.64 | 23.62 | 4,350,296 |
| libgit2, four blobs | 5.11 | 5.13 | 1,819,128 |
| GitHub Explore, first parents | 23.91 | 23.82 | 9,899,288 |
| GitHub Explore, all parents | 76.78 | 76.52 | 27,997,800 |
| GitHub Explore, 2,254 files | 5.97 | 5.92 | 4,405,480 |
| GitHub Explore, 2,254 shuffled paths | 3.48 | 3.49 | 1,490,352 |
| GitHub Explore, four blobs | 1.22 | 1.20 | 657,400 |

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
CPU time. During each run the other three vCPUs were at most 0.07%
busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
