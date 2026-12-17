# Reader performance against libgit2

In **59 of 101 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
13.9 ms with Lokad.Git and 24.4 ms with libgit2. Selecting the last 100
by a two-dot range took 6.04 ms with Lokad.Git and 0.32 ms with libgit2.
At 100,000 commits, the same range size took
65.28 ms with Lokad.Git and 0.33 ms with libgit2.
Lokad.Git checks the entire reachable graph for the first range.

The other 42 cases exceeded the limit in both runs. Reference lookups
accounted for 25 of those, including every lookup by name on the
10,000-reference fixture.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 3 | None |
| References | 3 | 28 | All except the two known-ID reads and the miss on 10 names |
| History | 5 | 11 | All six two-dot ranges |
| Storage | 1 | 6 | All three shuffled raw reads and absent IDs at 8 and 64 packs |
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
| Open loose repository | 16.994 | 29.101 | 0.583 | 0.567–0.585 | 0.597 | 6,792 |
| Open packed repository | 23.607 | 28.806 | 0.819 | 0.814–0.829 | 0.837 | 8,544 |
| Loose release, independent, warm | 33.912 | 34.903 | 0.971 | 0.967–0.975 | 0.978 | 8,568 |
| Packed release, independent, warm | 32.259 | 21.589 | 1.494 | 1.483–1.502 | 1.502 | 7,576 |
| Packed release, paired, warm | 21.374 | 21.580 | 0.984 | 0.977–1.004 | 0.992 | 6,464 |
| Short branch, 10,000 refs, warm | 44.441 | 8.761 | 5.069 | 5.043–5.256 | 5.455 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.307 | 28.544 | 0.991 | 0.985–1.012 | 0.977 | 368 |
| 1,000 commits, first-parent walk, fresh | 1,172.809 | 2,143.800 | 0.545 | 0.536–0.551 | 0.534 | 1,280,612 |
| Same IDs, Git level 1, fresh | 1,172.819 | 2,137.861 | 0.547 | 0.542–0.550 | 0.529 | 1,280,611 |
| Same IDs, Git default without deltas, fresh | 2,071.816 | 3,250.076 | 0.639 | 0.632–0.648 | 0.624 | 1,280,607 |
| Same IDs, Git default with delta search, fresh | 2,116.004 | 3,267.592 | 0.639 | 0.628–0.667 | 0.626 | 1,280,607 |
| 10,000 commits with merges, fresh | 13,880.856 | 24,352.700 | 0.571 | 0.561–0.575 | 0.609 | 14,119,936 |
| First 100 in time order, fresh | 711.684 | 23,592.900 | 0.030 | 0.030–0.031 | 0.028 | 1,479,411 |
| Full topological walk, fresh | 15,211.538 | 24,096.480 | 0.626 | 0.622–0.636 | 0.613 | 15,669,056 |
| Range of 100, 1,000 commits with merges, fresh | 692.980 | 317.968 | 2.179 | 2.166–2.193 | 2.149 | 338,056 |
| Range of 100, 10,000 commits with merges, fresh | 6,039.065 | 323.054 | 18.671 | 18.166–18.722 | 17.801 | 1,599,587 |
| Range of 100, 20,000 commits with merges, fresh | 12,218.090 | 343.276 | 35.661 | 35.524–35.895 | 34.618 | 3,007,578 |
| Range of 100, 25,000 commits with merges, fresh | 15,390.625 | 323.303 | 47.603 | 47.495–48.740 | 46.749 | 3,148,944 |
| Range of 100, 100,000 commits with merges, fresh | 65,275.000 | 331.771 | 196.251 | 191.191–205.317 | 195.941 | 12,006,848 |
| 64 raw reads across 64 packs, warm | 1,660.444 | 689.154 | 2.409 | 2.390–2.420 | 2.407 | 235,523 |
| Absent ID in 64 packs, warm | 152.068 | 65.401 | 2.330 | 2.322–2.345 | 2.292 | 1,936 |
| Path 32 directories deep, fresh | 109.187 | 107.074 | 1.017 | 1.012–1.023 | 0.990 | 167,500 |
| Last of 10,000 files, fresh | 1,295.117 | 1,481.727 | 0.874 | 0.871–0.877 | 0.912 | 863,329 |
| 3,000 shuffled paths, warm | 1,622.761 | 4,175,141.500 | <0.001 | <0.001 | <0.001 | 960,000 |
| Equal roots, warm | 0.051 | 3,162.584 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,214.643 | 3,193.262 | 0.379 | 0.378–0.384 | 0.397 | 22,344 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,066.145 | 3,887.390 | 0.531 | 0.520–0.533 | 0.477 | 2,700,744 |
| 4 KiB packed blob, warm | 0.174 | 7.247 | 0.024 | 0.024–0.025 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 41.695 | 70.519 | 0.591 | 0.589–0.593 | 0.592 | 19,344 |
| 8 MiB loose blob, warm | 19,763.733 | 22,681.700 | 0.871 | 0.864–0.878 | 0.870 | 10,184 |
| 512 KiB text, verified, warm | 451.985 | 1,080.176 | 0.419 | 0.415–0.420 | 0.351 | 526,450 |
| 512 KiB random bytes, verified, warm | 1,350.171 | 2,071.397 | 0.652 | 0.650–0.655 | 0.631 | 526,452 |
| 64 MiB text, verified, warm | 85,257.800 | 171,029.300 | 0.497 | 0.495–0.501 | 0.499 | 2,640 |
| 32 mixed deltas, fresh | 130.083 | 85.765 | 1.517 | 1.513–1.520 | 1.504 | 45,817 |
| 8 mixed deltas, 256 KiB, verified, warm | 34.799 | 344.652 | 0.101 | 0.100–0.102 | 0.089 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.846 | 346.574 | 0.101 | 0.098–0.101 | 0.089 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 49.155 | 348.558 | 0.141 | 0.141–0.143 | 0.129 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,684.311 | 6,109.600 | 2.239 | 2.173–2.246 | 2.243 | 37,688 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.839 | 0.831–0.842 | 0.831 | 0 |
| `loose-Diff-warm` | 1.236 | 6.195 | 0.200 | 0.199–0.201 | 0.196 | 1,944 |
| `loose-Release-fresh` | 130.075 | 143.064 | 0.908 | 0.900–0.914 | 0.920 | 69,889 |
| `loose-ReleasePair-warm` | 28.130 | 34.614 | 0.814 | 0.811–0.815 | 0.819 | 7,384 |
| `loose-ReleasePair-fresh` | 124.644 | 142.699 | 0.873 | 0.871–0.884 | 0.886 | 68,705 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.832 | 0.830–0.834 | 0.828 | 0 |
| `packed-Diff-warm` | 1.244 | 6.145 | 0.202 | 0.202–0.203 | 0.198 | 1,944 |
| `packed-Release-fresh` | 87.909 | 110.703 | 0.793 | 0.780–0.804 | 0.782 | 30,097 |
| `packed-ReleasePair-fresh` | 76.643 | 109.956 | 0.697 | 0.696–0.698 | 0.691 | 28,985 |
| `wide-Find-warm` | 0.087 | 120.450 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.103 | 1.097 | 0.094 | 0.094–0.095 | 0.092 | 0 |
| `history-Diff-warm` | 119.286 | 299.561 | 0.398 | 0.394–0.400 | 0.402 | 1,320 |
| `wide-Find-fresh` | 186.718 | 199.268 | 0.937 | 0.935–0.939 | 0.930 | 183,053 |
| `history-Diff-fresh` | 386.006 | 424.076 | 0.911 | 0.903–0.918 | 0.896 | 224,726 |
| `Loose4MiB-Blob-warm` | 9,733.033 | 11,228.809 | 0.867 | 0.860–0.868 | 0.865 | 6,064 |
| `Delta32x4KiB-Blob-warm` | 0.175 | 5.853 | 0.030 | 0.030–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.973 | 84.598 | 0.875 | 0.862–0.882 | 0.869 | 47,553 |
| `refs10-branch-Reference-warm` | 14.775 | 8.383 | 1.765 | 1.746–1.771 | 1.782 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.751 | 8.543 | 1.842 | 1.836–1.847 | 1.855 | 3,160 |
| `refs10-tag-Reference-warm` | 14.726 | 5.543 | 2.653 | 2.645–2.704 | 2.661 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.623 | 5.817 | 2.682 | 2.673–2.722 | 2.722 | 3,064 |
| `refs10-full-branch-Reference-warm` | 10.196 | 2.828 | 3.607 | 3.587–3.616 | 3.598 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.225 | 3.078 | 3.654 | 3.631–3.662 | 3.686 | 1,992 |
| `refs10-full-tag-Reference-warm` | 10.176 | 2.864 | 3.552 | 3.520–3.563 | 3.601 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.204 | 3.107 | 3.601 | 3.571–3.610 | 3.650 | 1,952 |
| `refs10-override-Reference-warm` | 20.928 | 10.478 | 1.995 | 1.986–1.999 | 2.026 | 2,976 |
| `refs10-override-Resolve-warm` | 21.908 | 10.651 | 2.055 | 2.053–2.091 | 2.078 | 3,584 |
| `refs10-miss-Reference-warm` | 14.816 | 13.696 | 1.085 | 1.072–1.089 | 1.062 | 2,576 |
| `refs10-Commit-warm` | 0.026 | 0.030 | 0.846 | 0.845–0.860 | 0.829 | 0 |
| `refs10-Endpoints-warm` | 29.583 | 14.486 | 2.044 | 1.997–2.057 | 2.081 | 5,144 |
| `refs10-EndpointPair-warm` | 18.543 | 14.474 | 1.280 | 1.277–1.287 | 1.311 | 4,032 |
| `refs10000-branch-Resolve-warm` | 45.809 | 8.909 | 5.145 | 5.117–5.171 | 5.447 | 3,160 |
| `refs10000-tag-Reference-warm` | 43.953 | 5.851 | 7.519 | 7.490–7.609 | 8.193 | 2,488 |
| `refs10000-tag-Resolve-warm` | 46.057 | 6.097 | 7.524 | 7.500–7.648 | 8.032 | 3,064 |
| `refs10000-full-branch-Reference-warm` | 39.918 | 2.948 | 13.576 | 13.478–13.931 | 14.079 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 41.537 | 3.239 | 12.828 | 12.793–12.872 | 13.962 | 1,992 |
| `refs10000-full-tag-Reference-warm` | 39.646 | 3.006 | 13.212 | 13.032–13.323 | 14.404 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 41.799 | 3.237 | 12.910 | 12.848–13.036 | 13.693 | 1,952 |
| `refs10000-override-Reference-warm` | 50.002 | 10.707 | 4.668 | 4.646–4.740 | 4.997 | 2,976 |
| `refs10000-override-Resolve-warm` | 52.822 | 10.905 | 4.833 | 4.728–4.911 | 5.080 | 3,584 |
| `refs10000-miss-Reference-warm` | 46.173 | 14.898 | 3.093 | 3.061–3.144 | 3.339 | 2,576 |
| `refs10000-Commit-warm` | 0.027 | 0.030 | 0.900 | 0.894–0.948 | 0.858 | 0 |
| `refs10000-Endpoints-warm` | 88.103 | 15.032 | 5.855 | 5.830–5.964 | 6.318 | 5,144 |
| `refs10000-EndpointPair-warm` | 48.074 | 15.015 | 3.200 | 3.189–3.241 | 3.417 | 4,032 |
| `linear10000-History-fresh` | 14,035.967 | 24,030.240 | 0.585 | 0.579–0.591 | 0.588 | 14,031,928 |
| `linear10000-100-History-fresh` | 732.343 | 23,213.980 | 0.032 | 0.031–0.032 | 0.028 | 1,478,531 |
| `linear10000-Range-fresh` | 5,665.648 | 322.557 | 17.613 | 17.353–18.152 | 16.666 | 1,516,859 |
| `packs1-RawSeries-warm` | 1,637.616 | 555.797 | 2.942 | 2.911–2.952 | 2.930 | 235,523 |
| `packs1-Missing-warm` | 10.233 | 10.015 | 1.021 | 0.992–1.025 | 1.022 | 1,936 |
| `packs8-RawSeries-warm` | 1,639.162 | 578.163 | 2.836 | 2.769–2.844 | 2.837 | 235,523 |
| `packs8-Missing-warm` | 25.687 | 15.273 | 1.681 | 1.661–1.690 | 1.668 | 1,936 |
| `text64k-RawSeries-warm` | 55.418 | 122.565 | 0.453 | 0.451–0.461 | 0.451 | 67,626 |
| `entropy64k-RawSeries-warm` | 173.807 | 253.968 | 0.685 | 0.682–0.686 | 0.683 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,666.265 | 8,477.086 | 0.786 | 0.785–0.794 | 0.673 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,739.878 | 8,406.750 | 0.802 | 0.796–0.803 | 0.798 | 6,760 |
| `ofs1-RawSeries-warm` | 12.706 | 5.548 | 2.289 | 2.244–2.294 | 2.293 | 5,728 |
| `ofs1-Blob-fresh` | 46.920 | 72.434 | 0.647 | 0.636–0.655 | 0.646 | 24,881 |
| `ofs8-RawSeries-warm` | 12.670 | 5.574 | 2.271 | 2.268–2.277 | 2.287 | 5,728 |
| `ofs8-Blob-fresh` | 65.783 | 74.958 | 0.878 | 0.874–0.881 | 0.877 | 29,641 |
| `mixed32-RawSeries-warm` | 12.685 | 5.797 | 2.188 | 2.164–2.195 | 2.220 | 5,728 |
| `tree10000-first-Find-fresh` | 1,299.366 | 1,481.464 | 0.876 | 0.868–0.879 | 0.911 | 863,330 |
| `tree10000-middle-Find-fresh` | 1,296.031 | 1,482.233 | 0.874 | 0.872–0.883 | 0.912 | 863,330 |
| `tree10000-MissingPath-warm` | 0.335 | 1,400.494 | <0.001 | <0.001 | <0.001 | 120 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
Two additional processes measured 0.987 and 0.992 for the warm walk.
Fresh walks gave ratios of 0.533 and 0.521 at level 1, 0.632 and 0.637
at default compression without delta search, and 0.628 and 0.639 with
delta search. The missing name among ten references came in
at 1.085 and 1.062. Two extra runs put it at 1.076 and 1.077.
Full branch names on the 10,000-reference fixture
measured 13.576 and 14.079 for the direct ID.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 17.418 and 16.842 times libgit2's time on the linear graph
and 18.573 and 17.919 times on the merge graph. For the 100,000-commit
merge graph the ratios were 195.704 and 198.622.

The same runs measured 0.636 and 0.616 for the full topological
walk on the merge graph. The first 100 commits in time order
gave ratios of 0.035 and 0.028. Given the spread, we checked the
100-result limit in two more processes. Both measured 0.028.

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
copy delivered 751 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.7 ms with Lokad.Git and 6.1 ms with libgit2.
The second process measured 13.6 and 6.1 ms respectively.
The paired ratios were 2.239 and 2.243.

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
| First report, 1 | 6,438.6 | 235.9 | 27.205 | 25.605–28.553 | 26.709 | 1,458,784 |
| Later updates, 7 | 185.1 | 186.1 | 0.982 | 0.927–1.043 | 0.966 | 51,730 |
| Unchanged tips, 56 | 92.1 | 109.3 | 0.836 | 0.823–0.858 | 0.834 | 20,200 |
| All updates including first, 8 | 962.1 | 193.8 | 4.964 | 4.688–5.178 | 4.907 | 227,612 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
26.2–27.2 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.973 and 0.958 on the default seed.
The held-out seed (731204) measured 0.966, 0.940, 0.972 and 0.944.

With default runtime settings and the held-out seed, .NET 11 took 17.2 ms
for the first request and averaged 226 µs across the seven later updates.
.NET 10 took 17.9 ms and 261 µs. Each runtime ran this sequence once.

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
| 256 shuffled raw reads, 256 packs | 7,583.1 | 7,221.4 | 942,080 |
| Absent ID in those packs | 643.2 | 613.8 | 1,936 |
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
32-byte blob. Above 65,535 objects, a dense pack can use one bit per
eight bytes to locate entry starts. Each 256-byte block records the
number of earlier starts. Counting the set bits up to an entry gives
its position in pack order. The reader checks the exact offset and
uses sorted offsets for sparse packs, large offsets or bucket collisions.

| Format | Objects | ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: |
| SHA-1 | 65,534 | 1.841 | 1.834 | 2,894,104 |
| SHA-1 | 65,535 | 1.071 | 1.070 | 2,894,152 |
| SHA-1 | 65,536 | 1.354 | 1.347 | 2,196,720 |
| SHA-256 | 65,534 | 2.492 | 2.500 | 3,681,304 |
| SHA-256 | 65,535 | 2.543 | 2.531 | 3,681,360 |
| SHA-256 | 65,536 | 1.867 | 1.819 | 2,983,944 |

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

### History depth and short ranges

Each request opens a repository and reads the last 100 commits by
two-dot range. A merge occurs every ten commits. Each commit adds a
tree and a blob, so the 20,000- and 25,000-commit cases put 60,000
and 75,000 objects in one pack. The reader checks every excluded
ancestor before returning the first result. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.71 | 0.72 | 338,048 | 0.69 | 0.70 | 337,992 |
| SHA-1 | 10,000 | 6.34 | 6.16 | 1,599,408 | 6.11 | 6.14 | 1,599,352 |
| SHA-1 | 20,000 | 12.78 | 12.00 | 3,007,712 | 12.24 | 12.70 | 3,007,656 |
| SHA-1 | 25,000 | 15.90 | 15.45 | 3,148,832 | 15.32 | 15.50 | 3,148,776 |
| SHA-1 | 100,000 | 65.49 | 65.04 | 12,006,624 | 63.26 | 63.39 | 12,006,568 |
| SHA-256 | 1,000 | 1.15 | 1.12 | 379,952 | 1.08 | 1.07 | 379,896 |
| SHA-256 | 10,000 | 10.45 | 10.42 | 1,965,312 | 9.96 | 9.92 | 1,965,256 |
| SHA-256 | 20,000 | 20.94 | 21.10 | 3,733,168 | 19.84 | 19.77 | 3,733,112 |
| SHA-256 | 25,000 | 26.61 | 26.41 | 4,104,680 | 25.48 | 25.18 | 4,104,624 |
| SHA-256 | 100,000 | 110.18 | 113.52 | 15,811,424 | 109.48 | 109.22 | 15,811,368 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 169.08 | 166.53 | 130,023,072 |
| SHA-256 | 185.09 | 187.42 | 138,862,736 |

The full walk uses a separate traversal from the two-dot range. Two
isolated SHA-256 runs of 21 requests each took 185.01 and 183.97 ms.
In two processes that also measured short ranges, 13 full walks per
process gave medians of 191.10 and 187.49 ms. All four runs allocated
138,862,736 bytes per walk at the median.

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
| .NET 10 | SHA-1 | Fixed | 5.89 | 5.91 | 1,599,408 |
| .NET 10 | SHA-1 | Dynamic | 15.92 | 17.11 | 1,599,408 |
| .NET 11 | SHA-1 | Fixed | 5.64 | 5.75 | 1,599,352 |
| .NET 11 | SHA-1 | Dynamic | 15.54 | 15.63 | 1,599,352 |
| .NET 10 | SHA-256 | Fixed | 10.63 | 10.18 | 1,965,312 |
| .NET 10 | SHA-256 | Dynamic | 20.96 | 20.80 | 1,965,536 |
| .NET 11 | SHA-256 | Fixed | 9.75 | 9.66 | 1,965,256 |
| .NET 11 | SHA-256 | Dynamic | 20.57 | 20.62 | 1,965,704 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
5.50 and 5.65 ms for fixed blocks, 15.52 and 15.67 ms for dynamic blocks.

Both layouts verify older ancestry before returning the range. On AVX2
processors the reader checks up to 16 small SHA-1 commits at a time
on the calling thread. Each has its own hash state. The benchmark VM
uses AVX-512 instructions to rotate all 16 words together. Other
processors can have different costs for these vector operations.

The reader decodes consecutive fixed Huffman blocks in one output
buffer. On AVX2 it can decode up to 32 consecutive eight-bit literals
at once. It also handles single dynamic blocks with short codes in zlib
streams up to 512 bytes. Other encodings go through the framework zlib reader.

For long ranges the reader borrows a 256 KiB array from the pool. In
packs of 2,048 to 65,535 objects it does so after 512 lookups. From
65,536 through 1,048,576 objects it waits for one lookup per 32 objects.
Each slot points to the last ID with a given two-byte prefix. The
reader checks up to 12 adjacent IDs in reverse order, then falls back
to binary search. A hit requires an exact match of the entire ID.

The walk returns the array on exit. The allocation columns reflect
warm pools. On a local Linux machine the first 100-result range over
100,000 commits allocated 12.29 MB on both runtimes. Opening a new
reader in the same process for the next request allocated 12.01 MB.

Local Linux profiles on AVX2 hardware without AVX-512 covered 300
fresh .NET 11 SHA-1 requests per pack. Decompression accounted for 25%
of sampled thread time in `CheckTwoDotRange` with fixed blocks and 71%
with dynamic blocks. Payload verification took 37% and 17% respectively.
Parent decoding took 11% and 3%.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 12.11 ms with plain
packs and in 6.59 and 5.63 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.3 ms including process startup. A Git batch across 256
packs took 12.72 and 10.86 ms with individual indexes and 11.62 and
11.36 ms with a multi-pack-index. Batch times include startup, output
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
| SHA-1 | Fresh | 18,508.18 | 18,611.95 | 5,248,544 |
| SHA-1 | Identical | 2.93 | 2.89 | 544 |
| SHA-1 | Alternating | 21.96 | 21.93 | 76,160 |
| SHA-256 | Fresh | 23,486.98 | 23,741.33 | 5,671,256 |
| SHA-256 | Identical | 2.73 | 2.79 | 544 |
| SHA-256 | Alternating | 21.32 | 21.54 | 76,160 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget. A separate local profile of 300 fresh
.NET 11 SHA-1 queries on the Git 2.54 repack with 855 deltas attributed
66% of sampled thread time in `CheckTwoDotRange` to decompression,
19% to verification and 3% to parent decoding.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.84 and 2.83 µs
for identical queries, 21.59 and 20.65 µs for alternating endpoints and
18.41 and 18.90 ms for fresh queries.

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
| libgit2, first parents | 28.47 | 28.39 | 11,846,256 |
| libgit2, all parents | 88.65 | 89.67 | 32,383,728 |
| libgit2, 15,631 files | 17.38 | 17.01 | 13,869,544 |
| libgit2, 4,096 shuffled paths | 23.84 | 21.94 | 4,415,832 |
| libgit2, four blobs | 5.09 | 5.13 | 1,817,656 |
| GitHub Explore, first parents | 25.88 | 23.31 | 9,278,448 |
| GitHub Explore, all parents | 74.97 | 72.16 | 26,407,368 |
| GitHub Explore, 2,254 files | 6.37 | 5.91 | 4,417,992 |
| GitHub Explore, 2,254 shuffled paths | 3.68 | 3.42 | 1,526,416 |
| GitHub Explore, four blobs | 1.45 | 1.22 | 655,928 |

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
  even after an equal-length replacement. The reader compares up to
  128 KiB per read. On the benchmark VM it checks 256 bytes per
  iteration using four 512-bit vectors.
  On 100,000 refs, two .NET 11 processes measured 55 remote lookups
  each. Medians were 351 and 353 µs for SHA-1 and 510 and 535 µs for
  SHA-256.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. Each repeated miss scans the live
  pack directory. A Linux trace showed 64 metadata checks for 64 packs.
  With SHA-1, a miss allocated 1,936 B at 1, 8, 64 and 256 packs.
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

The tables draw on two full runs and focused runs on the same VM
with the same controls and Git 2.54 packs. Focused runs supply 29
of the 101 rows, including all history walks and Git repacks. The other
72 rows come from the full runs. A separate pair of processes checked
all six two-dot ranges, the full history with merges, its topological
order and the 100-commit limit. Each release seed ran four times.

Five load samples before and after each run showed at most 0.50% busy
CPU time. During each reader comparison the other three vCPUs were
at most 0.15% busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
