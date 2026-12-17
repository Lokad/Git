# Reader performance against libgit2

In **55 of 97 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
22.1 ms with Lokad.Git and 24.4 ms with libgit2. Selecting the last 100
by a two-dot range took 19.1 ms and 0.32 ms respectively. Lokad.Git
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
| Open loose repository | 17.017 | 28.939 | 0.588 | 0.586–0.600 | 0.590 | 6,776 |
| Open packed repository | 23.881 | 29.075 | 0.822 | 0.811–0.832 | 0.823 | 8,528 |
| Loose release, independent, warm | 33.903 | 34.901 | 0.972 | 0.967–0.976 | 0.966 | 8,504 |
| Packed release, independent, warm | 32.058 | 21.522 | 1.489 | 1.482–1.502 | 1.481 | 7,512 |
| Packed release, paired, warm | 21.104 | 21.509 | 0.982 | 0.977–0.986 | 0.980 | 6,400 |
| Short branch, 10,000 refs, warm | 50.014 | 8.746 | 5.725 | 5.676–5.910 | 5.691 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.032 | 28.440 | 0.986 | 0.981–1.018 | 0.975 | 352 |
| 1,000 commits, first-parent walk, fresh | 1,694.079 | 2,136.509 | 0.788 | 0.777–0.797 | 0.778 | 1,285,000 |
| Same IDs, Git level 1, fresh | 1,706.479 | 2,139.262 | 0.796 | 0.790–0.805 | 0.777 | 1,285,000 |
| Same IDs, Git default without deltas, fresh | 3,481.441 | 3,242.076 | 1.075 | 1.044–1.082 | 1.093 | 1,605,008 |
| Same IDs, Git default with delta search, fresh | 3,466.057 | 3,223.068 | 1.079 | 1.071–1.085 | 1.099 | 1,605,006 |
| 10,000 commits with merges, fresh | 22,051.100 | 24,381.720 | 0.901 | 0.882–0.913 | 0.953 | 14,711,200 |
| First 100 in time order, fresh | 1,128.950 | 23,509.680 | 0.048 | 0.048–0.048 | 0.046 | 1,489,883 |
| Last 100 by two-dot range, fresh | 19,060.017 | 322.835 | 59.125 | 58.823–59.969 | 58.135 | 5,629,549 |
| Full topological walk, fresh | 23,783.260 | 24,267.140 | 0.979 | 0.953–0.996 | 0.937 | 16,260,320 |
| 64 raw reads across 64 packs, warm | 1,418.311 | 688.650 | 2.063 | 2.059–2.090 | 2.059 | 279,555 |
| Absent ID in 64 packs, warm | 236.475 | 65.277 | 3.621 | 3.594–3.678 | 3.564 | 38,288 |
| Path 32 directories deep, fresh | 109.691 | 105.693 | 1.038 | 1.033–1.040 | 1.048 | 171,892 |
| Last of 10,000 files, fresh | 1,294.055 | 1,481.383 | 0.874 | 0.868–0.875 | 0.911 | 867,721 |
| 3,000 shuffled paths, warm | 1,585.742 | 4,176,400.300 | <0.001 | <0.001 | <0.001 | 912,000 |
| Equal roots, warm | 0.052 | 3,166.742 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,213.982 | 3,198.687 | 0.379 | 0.376–0.383 | 0.453 | 22,328 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,004.887 | 3,870.674 | 0.519 | 0.514–0.528 | 0.459 | 2,700,728 |
| 4 KiB packed blob, warm | 0.177 | 7.358 | 0.024 | 0.024–0.024 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 42.913 | 70.233 | 0.610 | 0.609–0.613 | 0.607 | 28,177 |
| 8 MiB loose blob, warm | 19,734.100 | 22,660.820 | 0.864 | 0.862–0.908 | 0.871 | 10,168 |
| 512 KiB text, verified, warm | 452.914 | 1,080.029 | 0.419 | 0.412–0.421 | 0.352 | 526,819 |
| 512 KiB random bytes, verified, warm | 1,349.652 | 2,070.383 | 0.651 | 0.649–0.653 | 0.630 | 526,820 |
| 64 MiB text, verified, warm | 85,690.400 | 173,726.200 | 0.498 | 0.489–0.504 | 0.499 | 3,008 |
| 32 mixed deltas, fresh | 132.251 | 86.199 | 1.535 | 1.523–1.543 | 1.518 | 87,610 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,142.827 | 345.288 | 3.316 | 3.302–3.399 | 3.278 | 532,512 |
| 50 mixed deltas, 256 KiB text, verified, warm | 6,007.435 | 346.732 | 17.316 | 17.256–17.373 | 17.289 | 563,379 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 6,461.358 | 349.627 | 18.473 | 18.381–18.519 | 18.522 | 563,175 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,633.400 | 4,709.685 | 2.903 | 2.886–2.932 | 2.256 | 38,056 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.828 | 0.819–0.843 | 0.850 | 0 |
| `loose-Diff-warm` | 1.204 | 6.046 | 0.199 | 0.197–0.200 | 0.198 | 1,928 |
| `loose-Release-fresh` | 131.941 | 144.091 | 0.915 | 0.911–0.919 | 0.927 | 69,777 |
| `loose-ReleasePair-warm` | 28.121 | 34.636 | 0.812 | 0.808–0.814 | 0.811 | 7,320 |
| `loose-ReleasePair-fresh` | 125.258 | 143.999 | 0.871 | 0.868–0.876 | 0.885 | 68,593 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.823 | 0.821–0.823 | 0.853 | 0 |
| `packed-Diff-warm` | 1.208 | 6.162 | 0.196 | 0.195–0.197 | 0.195 | 1,928 |
| `packed-Release-fresh` | 90.928 | 111.778 | 0.813 | 0.810–0.816 | 0.817 | 38,529 |
| `packed-ReleasePair-fresh` | 79.889 | 111.755 | 0.715 | 0.712–0.717 | 0.719 | 37,417 |
| `wide-Find-warm` | 0.086 | 120.417 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.103 | 1.087 | 0.095 | 0.093–0.095 | 0.093 | 0 |
| `history-Diff-warm` | 119.002 | 299.023 | 0.398 | 0.397–0.399 | 0.418 | 1,304 |
| `wide-Find-fresh` | 186.470 | 197.256 | 0.945 | 0.943–0.948 | 0.947 | 187,445 |
| `history-Diff-fresh` | 385.355 | 422.479 | 0.916 | 0.888–0.929 | 0.920 | 229,758 |
| `Loose4MiB-Blob-warm` | 9,742.467 | 11,240.655 | 0.868 | 0.865–0.875 | 0.860 | 6,048 |
| `Delta32x4KiB-Blob-warm` | 0.177 | 5.839 | 0.030 | 0.030–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 72.630 | 83.981 | 0.864 | 0.855–0.888 | 0.870 | 60,506 |
| `refs10-branch-Reference-warm` | 14.722 | 8.293 | 1.775 | 1.767–1.817 | 1.769 | 2,528 |
| `refs10-branch-Resolve-warm` | 16.289 | 8.540 | 1.906 | 1.901–1.912 | 1.907 | 3,144 |
| `refs10-tag-Reference-warm` | 14.646 | 5.514 | 2.656 | 2.646–2.660 | 2.630 | 2,488 |
| `refs10-tag-Resolve-warm` | 16.200 | 5.850 | 2.752 | 2.684–2.786 | 2.769 | 3,048 |
| `refs10-full-branch-Reference-warm` | 11.334 | 2.844 | 3.984 | 3.922–3.996 | 3.998 | 1,424 |
| `refs10-full-branch-Resolve-warm` | 12.939 | 3.072 | 4.208 | 4.201–4.218 | 4.173 | 2,040 |
| `refs10-full-tag-Reference-warm` | 11.374 | 2.853 | 3.993 | 3.977–4.056 | 3.963 | 1,408 |
| `refs10-full-tag-Resolve-warm` | 12.838 | 3.103 | 4.134 | 4.131–4.165 | 4.131 | 2,000 |
| `refs10-override-Reference-warm` | 20.910 | 10.490 | 1.992 | 1.982–2.000 | 2.014 | 2,976 |
| `refs10-override-Resolve-warm` | 22.316 | 10.666 | 2.093 | 2.076–2.097 | 2.116 | 3,568 |
| `refs10-miss-Reference-warm` | 14.704 | 13.638 | 1.079 | 1.074–1.090 | 1.078 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.829 | 0.808–0.835 | 0.825 | 0 |
| `refs10-Endpoints-warm` | 29.509 | 14.412 | 2.049 | 2.041–2.055 | 2.041 | 5,112 |
| `refs10-EndpointPair-warm` | 18.605 | 14.404 | 1.293 | 1.287–1.325 | 1.290 | 4,000 |
| `refs10000-branch-Resolve-warm` | 51.287 | 9.049 | 5.665 | 5.637–5.742 | 5.913 | 3,144 |
| `refs10000-tag-Reference-warm` | 50.321 | 5.898 | 8.527 | 8.494–8.621 | 8.564 | 2,488 |
| `refs10000-tag-Resolve-warm` | 51.727 | 6.133 | 8.428 | 8.281–8.669 | 8.540 | 3,048 |
| `refs10000-full-branch-Reference-warm` | 46.559 | 2.994 | 15.574 | 15.402–15.800 | 15.724 | 1,424 |
| `refs10000-full-branch-Resolve-warm` | 48.541 | 3.254 | 14.923 | 14.882–15.046 | 15.020 | 2,040 |
| `refs10000-full-tag-Reference-warm` | 46.615 | 3.010 | 15.485 | 15.465–15.738 | 15.365 | 1,408 |
| `refs10000-full-tag-Resolve-warm` | 48.109 | 3.263 | 14.730 | 14.594–15.192 | 14.737 | 2,000 |
| `refs10000-override-Reference-warm` | 56.118 | 10.750 | 5.226 | 5.193–5.345 | 5.254 | 2,976 |
| `refs10000-override-Resolve-warm` | 57.346 | 10.941 | 5.236 | 5.182–5.359 | 5.295 | 3,568 |
| `refs10000-miss-Reference-warm` | 50.473 | 14.377 | 3.507 | 3.479–3.570 | 3.447 | 2,576 |
| `refs10000-Commit-warm` | 0.026 | 0.030 | 0.856 | 0.835–0.857 | 0.819 | 0 |
| `refs10000-Endpoints-warm` | 101.092 | 15.114 | 6.684 | 6.655–6.714 | 6.609 | 5,112 |
| `refs10000-EndpointPair-warm` | 54.607 | 15.166 | 3.605 | 3.594–3.637 | 3.544 | 4,000 |
| `linear10000-History-fresh` | 21,265.917 | 23,958.280 | 0.881 | 0.877–0.892 | 0.927 | 14,303,200 |
| `linear10000-100-History-fresh` | 1,116.787 | 23,082.820 | 0.048 | 0.047–0.049 | 0.047 | 1,485,805 |
| `linear10000-Range-fresh` | 17,212.143 | 322.056 | 53.388 | 53.011–53.818 | 52.623 | 4,773,856 |
| `packs1-RawSeries-warm` | 1,384.198 | 555.215 | 2.494 | 2.487–2.530 | 2.464 | 279,555 |
| `packs1-Missing-warm` | 11.706 | 9.872 | 1.189 | 1.182–1.204 | 1.183 | 2,504 |
| `packs8-RawSeries-warm` | 1,379.666 | 573.067 | 2.408 | 2.402–2.415 | 2.397 | 279,555 |
| `packs8-Missing-warm` | 36.372 | 15.221 | 2.389 | 2.367–2.398 | 2.357 | 6,480 |
| `text64k-RawSeries-warm` | 59.794 | 128.567 | 0.468 | 0.464–0.472 | 0.465 | 67,994 |
| `entropy64k-RawSeries-warm` | 174.886 | 254.238 | 0.689 | 0.685–0.694 | 0.687 | 67,994 |
| `looseEntropy2m-RawSeries-warm` | 6,656.739 | 8,450.607 | 0.788 | 0.783–0.805 | 0.673 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,739.106 | 8,405.193 | 0.802 | 0.798–0.830 | 0.800 | 7,128 |
| `ofs1-RawSeries-warm` | 21.977 | 5.529 | 3.975 | 3.962–3.980 | 3.877 | 11,384 |
| `ofs1-Blob-fresh` | 47.118 | 72.544 | 0.649 | 0.644–0.652 | 0.648 | 33,713 |
| `ofs8-RawSeries-warm` | 40.741 | 5.567 | 7.311 | 7.214–7.330 | 7.229 | 23,905 |
| `ofs8-Blob-fresh` | 66.237 | 75.643 | 0.875 | 0.863–0.878 | 0.874 | 46,713 |
| `mixed32-RawSeries-warm` | 104.444 | 5.793 | 18.018 | 17.944–18.347 | 17.904 | 62,906 |
| `tree10000-first-Find-fresh` | 1,296.620 | 1,483.550 | 0.875 | 0.870–0.895 | 0.907 | 867,722 |
| `tree10000-middle-Find-fresh` | 1,293.354 | 1,481.530 | 0.871 | 0.863–0.878 | 0.909 | 867,722 |
| `tree10000-MissingPath-warm` | 0.350 | 1,390.362 | <0.001 | <0.001 | <0.001 | 104 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
The default Git repack came close to the limit at 1.099 in the repeat.
In two independent runs of just the repack cases, the ratios were
0.774 and 0.783 at level 1, 1.081 and 1.068 at default compression
without delta search, and 1.063 and 1.081 with delta search.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reads current
storage and checks each intermediate delta version. The native reader
uses `git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 747 MiB/s with Lokad.Git and 368 MiB/s with libgit2.
At depth 50 the output was about 256 KiB, but verification covered all
51 versions. The binary workload edits byte zero on every version.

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
| First report, 1 | 18,891.8 | 235.7 | 77.911 | 76.718–84.898 | 79.476 | 5,532,000 |
| Later updates, 7 | 203.0 | 185.5 | 1.091 | 1.039–1.151 | 1.063 | 63,070 |
| Unchanged tips, 56 | 93.2 | 107.9 | 0.864 | 0.852–0.869 | 0.864 | 20,200 |
| All updates including first, 8 | 2,546.0 | 191.6 | 13.256 | 12.821–13.507 | 12.935 | 746,714 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. The first request missed
by a wide margin on both seeds.

**Later updates are borderline.** Four additional processes measured
1.096, 1.101, 1.081 and 1.040 on the default seed. Five of six medians
met the 1.10 limit. The held-out seed (731204) met it in all six runs,
with ratios from 1.035 to 1.085.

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

### Competing tags

The tip merged a one-commit branch with a two-commit branch. Both
branches had tags, with 998 more on their shared history. With increasing
dates, the longer branch won on distance. When both branches predated
their fork, the walk reached the ten-candidate limit before visiting
the longer branch. Both Git and Lokad.Git chose the shorter branch.
Run `--filter tags-competing --git --samples 11`.

| Dates and reader | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | ---: | ---: | ---: |
| Increasing, fresh | 2,704.6 | 2,760.4 | 1,572,952 |
| Increasing, warm | 2,155.3 | 2,150.8 | 998,840 |
| Skewed, fresh | 2,183.7 | 2,205.3 | 1,572,840 |
| Skewed, warm | 1,870.0 | 1,905.1 | 998,304 |

### Pack index capacity

One open reader copied one eight-byte blob per pack in directory order.
Each pack contains 60,000 blobs. The working set includes each index
and its reverse map. Once it exceeds the 256 MiB budget, a pass has to
reload and validate evicted indexes. The final pass for each
hash format adds one lookup after each probe, rotating over four packs.
Each column reports the median of 11 passes in a separate process
(`--large --filter capacity --samples 11`).

| Format | Packs | Reads | Working set B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 96 | 96 | 253,542,912 | 3.428 | 3.396 | 224,280 |
| SHA-1 | 104 | 104 | 274,671,488 | 44.948 | 44.747 | 63,946,992 |
| SHA-1 | 104 | 208 | 274,671,488 | 41.779 | 39.147 | 64,189,936 |
| SHA-256 | 76 | 76 | 255,443,296 | 2.689 | 2.695 | 195,800 |
| SHA-256 | 82 | 82 | 275,609,872 | 43.138 | 42.185 | 71,091,744 |
| SHA-256 | 82 | 164 | 275,609,872 | 39.433 | 38.248 | 71,302,976 |

### Local repository workflows

Each column reports the median of 11 checked operations on .NET 11 with
SHA-1. The two processes used the same quiet VM and separate fixtures.
Allocation is measured on the calling thread in the first process.

| Workload | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| `clone-bare` | 36.67 | 36.10 | 208,216 |
| `clone-working` | 61.29 | 59.01 | 348,920 |
| `checkout-64` | 15.34 | 13.97 | 347,408 |
| `checkout-4096` | 36.45 | 36.38 | 18,581,912 |
| `checkout-dirty` | 21.32 | 19.94 | 348,320 |
| `write-refs` | 20.97 | 19.86 | 98,944 |
| `fetch-first` | 21.37 | 21.41 | 243,856 |
| `fetch-noop` | 0.59 | 0.58 | 142,568 |
| `fetch-incremental` | 15.36 | 15.10 | 238,032 |
| `status-clean-64` | 1.05 | 1.05 | 191,816 |
| `status-dirty-64` | 1.04 | 1.06 | 193,264 |
| `status-clean-4096` | 54.51 | 54.37 | 10,048,320 |
| `status-dirty-4096` | 54.61 | 54.14 | 10,049,768 |
| `stage-all` | 13.66 | 13.98 | 238,936 |
| `commit-tracked` | 30.58 | 30.59 | 539,040 |
| `push-first` | 17.36 | 17.95 | 232,984 |
| `push-noop` | 0.08 | 0.08 | 18,352 |
| `push-incremental` | 14.55 | 15.92 | 275,848 |
| `diff-hunks` | 0.10 | 0.10 | 163,320 |
| `merge-text` | 36.16 | 37.36 | 920,384 |
| `merge-conflict` | 28.71 | 26.73 | 675,168 |
| `rebase-one` | 36.56 | 35.76 | 883,384 |
| `repack` | 10.62 | 10.45 | 157,752 |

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
  On 100,000 refs, a remote lookup took 400 µs for SHA-1 and 591 µs for
  SHA-256 on .NET 11.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. A miss searches the pack directory.
- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.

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

In a separate run, four workers shared one reader. Each verified and
copied the same 2 MiB blob 100 times via private temporary files.
Aggregate throughput was 1,109 MiB/s including byte checks, with
7,128 B allocated per read at the median and 74.3 MiB peak process RSS.
Run `--parallel --large --samples 100 --filter 'concurrent-*'`.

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
performance, network throughput and time waiting for locks remain
unmeasured. Raw measurements, traces and snapshot identifiers stay local.
