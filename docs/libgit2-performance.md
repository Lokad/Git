# Reader performance against libgit2

In **74 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. All 15 short ranges ran faster than
libgit2. Full branch and tag names accounted for the largest gaps.
Those lookups took about 3.6 times as long as libgit2.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30–0.31 ms and libgit2 took 0.33–0.34 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 14.25 ms with Lokad.Git and 24.54 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.32 ms respectively.

Reference lookups accounted for 25 of the 36 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 6 | 6 | None |
| References | 3 | 28 | All except the miss on 10 names and both cached lookups by commit ID |
| History | 17 | 17 | None |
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
| Open loose repository | 17.064 | 28.935 | 0.588 | 0.585–0.595 | 0.593 | 6,792 |
| Open packed repository | 24.605 | 29.609 | 0.830 | 0.805–0.836 | 0.830 | 8,552 |
| Loose release, independent, warm | 35.798 | 36.789 | 0.973 | 0.969–0.988 | 0.976 | 8,632 |
| Packed release, independent, warm | 32.706 | 21.555 | 1.508 | 1.499–1.525 | 1.508 | 7,640 |
| Packed release, paired, warm | 21.352 | 21.492 | 0.994 | 0.987–0.995 | 1.005 | 6,528 |
| Short branch, 10,000 refs, warm | 16.804 | 8.774 | 1.920 | 1.912–2.034 | 1.922 | 2,528 |
| 1,000 commits, first-parent walk, warm | 27.964 | 28.521 | 0.979 | 0.971–0.984 | 0.983 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,080.040 | 2,181.987 | 0.497 | 0.486–0.504 | 0.503 | 1,280,699 |
| Same IDs, Git level 1, fresh | 1,072.783 | 2,133.604 | 0.501 | 0.495–0.505 | 0.491 | 1,280,700 |
| Same IDs, Git default without deltas, fresh | 1,790.356 | 3,289.517 | 0.540 | 0.529–0.547 | 0.528 | 1,280,698 |
| Same IDs, Git default with delta search, fresh | 1,823.537 | 3,360.835 | 0.540 | 0.533–0.551 | 0.529 | 1,280,697 |
| 10,000 commits with merges, fresh | 14,250.657 | 24,543.820 | 0.586 | 0.551–0.606 | 0.563 | 14,119,816 |
| First 100 in time order, fresh | 686.018 | 23,730.060 | 0.029 | 0.028–0.029 | 0.042 | 1,479,455 |
| Full topological walk, fresh | 14,619.233 | 24,227.800 | 0.607 | 0.579–0.620 | 0.554 | 15,668,987 |
| Range of 100, 1,000 commits with merges, fresh | 162.594 | 318.577 | 0.510 | 0.503–0.515 | 0.511 | 178,810 |
| Range of 100, 10,000 commits with merges, fresh | 178.815 | 322.916 | 0.554 | 0.551–0.557 | 0.551 | 177,034 |
| Range of 100, 20,000 commits with merges, fresh | 255.220 | 335.727 | 0.760 | 0.756–0.779 | 0.757 | 179,202 |
| Range of 100, 25,000 commits with merges, fresh | 253.941 | 322.808 | 0.789 | 0.784–0.795 | 0.785 | 180,114 |
| Range of 100, 100,000 commits with merges, fresh | 297.792 | 329.493 | 0.906 | 0.896–0.922 | 0.904 | 179,786 |
| Range of 100, 10,000 commits, newest first, fresh | 178.962 | 323.299 | 0.554 | 0.550–0.560 | 0.557 | 177,034 |
| Range of 100, 10,000 commits, grouped by type, fresh | 180.188 | 326.536 | 0.553 | 0.550–0.558 | 0.549 | 177,034 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 261.977 | 325.905 | 0.801 | 0.789–0.820 | 0.792 | 177,034 |
| Range of 100, 10,000 commits, shuffled, fresh | 259.053 | 332.656 | 0.781 | 0.775–0.785 | 0.779 | 177,034 |
| Range of 100, 10,000 commits, long fork, fresh | 179.182 | 329.664 | 0.543 | 0.540–0.550 | 0.545 | 176,154 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 170.470 | 353.006 | 0.481 | 0.478–0.489 | 0.481 | 176,154 |
| Range of 100, 10,000 commits, Git level 1, fresh | 182.078 | 337.596 | 0.536 | 0.526–0.545 | 0.534 | 177,034 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 253.126 | 463.828 | 0.546 | 0.542–0.561 | 0.541 | 177,034 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 372.207 | 534.024 | 0.699 | 0.684–0.702 | 0.691 | 326,492 |
| 64 raw reads across 64 packs, warm | 1,437.544 | 684.748 | 2.099 | 2.093–2.119 | 2.100 | 235,523 |
| Absent ID in 64 packs, warm | 150.757 | 64.345 | 2.345 | 2.331–2.350 | 2.323 | 1,936 |
| Path 32 directories deep, fresh | 110.888 | 108.185 | 1.024 | 0.989–1.049 | 1.017 | 167,589 |
| Last of 10,000 files, fresh | 1,341.489 | 1,531.394 | 0.868 | 0.848–0.896 | 0.914 | 863,409 |
| 3,000 shuffled paths, warm | 1,642.094 | 4,195,601.400 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.051 | 3,157.695 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,212.691 | 3,196.195 | 0.380 | 0.374–0.381 | 0.385 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 1,989.954 | 3,877.723 | 0.513 | 0.508–0.516 | 0.483 | 2,700,760 |
| 4 KiB packed blob, warm | 0.173 | 7.275 | 0.024 | 0.024–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.224 | 70.533 | 0.599 | 0.596–0.609 | 0.605 | 19,432 |
| 8 MiB loose blob, warm | 19,904.950 | 22,720.980 | 0.876 | 0.861–0.879 | 0.869 | 10,200 |
| 512 KiB text, verified, warm | 511.203 | 1,081.062 | 0.473 | 0.463–0.476 | 0.351 | 526,450 |
| 512 KiB random bytes, verified, warm | 1,387.356 | 2,075.600 | 0.667 | 0.656–0.672 | 0.634 | 526,451 |
| 64 MiB text, verified, warm | 88,742.800 | 179,387.400 | 0.495 | 0.490–0.501 | 0.501 | 2,640 |
| 32 mixed deltas, fresh | 129.750 | 86.574 | 1.500 | 1.491–1.506 | 1.518 | 45,905 |
| 8 mixed deltas, 256 KiB, verified, warm | 35.027 | 344.314 | 0.102 | 0.101–0.103 | 0.088 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.748 | 346.514 | 0.100 | 0.099–0.101 | 0.089 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 48.968 | 348.747 | 0.141 | 0.140–0.141 | 0.129 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,664.811 | 4,686.808 | 2.912 | 2.894–2.941 | 2.249 | 37,688 |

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
| `loose-Commit-warm` | 0.026 | 0.031 | 0.814 | 0.796–0.827 | 0.872 | 0 |
| `loose-Diff-warm` | 1.224 | 6.210 | 0.195 | 0.192–0.199 | 0.192 | 1,960 |
| `loose-Release-fresh` | 135.454 | 149.707 | 0.910 | 0.892–0.937 | 0.924 | 69,985 |
| `loose-ReleasePair-warm` | 29.433 | 36.160 | 0.813 | 0.804–0.834 | 0.817 | 7,448 |
| `loose-ReleasePair-fresh` | 129.110 | 146.209 | 0.876 | 0.861–0.898 | 0.886 | 68,801 |
| `packed-Commit-warm` | 0.025 | 0.031 | 0.831 | 0.809–0.841 | 0.832 | 0 |
| `packed-Diff-warm` | 1.232 | 6.365 | 0.194 | 0.191–0.201 | 0.192 | 1,960 |
| `packed-Release-fresh` | 87.741 | 111.599 | 0.786 | 0.777–0.797 | 0.803 | 30,273 |
| `packed-ReleasePair-fresh` | 77.525 | 111.539 | 0.692 | 0.686–0.709 | 0.700 | 29,161 |
| `wide-Find-warm` | 0.087 | 120.393 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.102 | 1.098 | 0.093 | 0.092–0.095 | 0.093 | 0 |
| `history-Diff-warm` | 118.905 | 299.422 | 0.398 | 0.393–0.399 | 0.401 | 1,336 |
| `wide-Find-fresh` | 189.176 | 199.151 | 0.942 | 0.925–0.953 | 0.929 | 183,141 |
| `history-Diff-fresh` | 382.286 | 423.068 | 0.903 | 0.898–0.931 | 0.903 | 224,846 |
| `Loose4MiB-Blob-warm` | 9,761.817 | 11,375.936 | 0.861 | 0.833–0.869 | 0.863 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.850 | 0.030 | 0.029–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 74.309 | 84.545 | 0.878 | 0.875–0.881 | 0.879 | 47,641 |
| `refs10-branch-Reference-warm` | 15.147 | 8.427 | 1.802 | 1.773–1.807 | 1.783 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.719 | 8.631 | 1.826 | 1.807–1.855 | 1.832 | 3,176 |
| `refs10-tag-Reference-warm` | 15.042 | 5.618 | 2.665 | 2.621–2.701 | 2.657 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.622 | 5.823 | 2.688 | 2.681–2.693 | 2.682 | 3,080 |
| `refs10-full-branch-Reference-warm` | 10.336 | 2.852 | 3.616 | 3.575–3.730 | 3.638 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.311 | 3.152 | 3.630 | 3.525–3.736 | 3.626 | 2,008 |
| `refs10-full-tag-Reference-warm` | 10.492 | 2.929 | 3.593 | 3.496–3.697 | 3.601 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.214 | 3.084 | 3.613 | 3.576–3.673 | 3.608 | 1,968 |
| `refs10-override-Reference-warm` | 21.386 | 10.635 | 2.021 | 2.001–2.045 | 2.037 | 2,976 |
| `refs10-override-Resolve-warm` | 21.823 | 10.641 | 2.049 | 2.044–2.058 | 2.066 | 3,600 |
| `refs10-miss-Reference-warm` | 14.824 | 13.709 | 1.081 | 1.075–1.085 | 1.078 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.839 | 0.838–0.841 | 0.857 | 0 |
| `refs10-Endpoints-warm` | 29.800 | 14.473 | 2.060 | 2.049–2.069 | 2.075 | 5,176 |
| `refs10-EndpointPair-warm` | 18.816 | 14.477 | 1.300 | 1.294–1.333 | 1.310 | 4,064 |
| `refs10000-branch-Resolve-warm` | 17.744 | 8.914 | 1.990 | 1.975–2.002 | 1.998 | 3,176 |
| `refs10000-tag-Reference-warm` | 16.695 | 5.820 | 2.871 | 2.857–2.881 | 2.870 | 2,488 |
| `refs10000-tag-Resolve-warm` | 17.675 | 6.047 | 2.927 | 2.906–2.934 | 2.926 | 3,080 |
| `refs10000-full-branch-Reference-warm` | 10.475 | 2.939 | 3.566 | 3.535–3.584 | 3.494 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 11.465 | 3.171 | 3.615 | 3.539–3.626 | 3.555 | 2,008 |
| `refs10000-full-tag-Reference-warm` | 10.432 | 2.969 | 3.509 | 3.505–3.602 | 3.520 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 11.441 | 3.186 | 3.593 | 3.580–3.603 | 3.521 | 1,968 |
| `refs10000-override-Reference-warm` | 22.102 | 10.695 | 2.066 | 2.060–2.080 | 2.084 | 2,976 |
| `refs10000-override-Resolve-warm` | 22.995 | 10.874 | 2.115 | 2.110–2.120 | 2.131 | 3,600 |
| `refs10000-miss-Reference-warm` | 16.110 | 14.264 | 1.132 | 1.128–1.139 | 1.140 | 2,576 |
| `refs10000-Commit-warm` | 0.026 | 0.030 | 0.841 | 0.838–0.847 | 0.820 | 0 |
| `refs10000-Endpoints-warm` | 33.552 | 15.053 | 2.232 | 2.229–2.261 | 2.236 | 5,176 |
| `refs10000-EndpointPair-warm` | 21.467 | 15.040 | 1.428 | 1.424–1.443 | 1.428 | 4,064 |
| `linear10000-History-fresh` | 14,272.600 | 24,135.940 | 0.592 | 0.551–0.665 | 0.536 | 14,031,704 |
| `linear10000-100-History-fresh` | 687.779 | 23,073.560 | 0.030 | 0.030–0.030 | 0.043 | 1,478,575 |
| `linear10000-Range-fresh` | 177.876 | 322.691 | 0.552 | 0.548–0.553 | 0.548 | 176,066 |
| `packs1-RawSeries-warm` | 1,430.205 | 555.147 | 2.576 | 2.563–2.599 | 2.564 | 235,523 |
| `packs1-Missing-warm` | 10.102 | 9.911 | 1.019 | 1.009–1.021 | 1.040 | 1,936 |
| `packs8-RawSeries-warm` | 1,420.441 | 572.862 | 2.480 | 2.475–2.487 | 2.472 | 235,523 |
| `packs8-Missing-warm` | 25.678 | 15.229 | 1.685 | 1.680–1.690 | 1.690 | 1,936 |
| `text64k-RawSeries-warm` | 55.360 | 122.669 | 0.451 | 0.449–0.461 | 0.451 | 67,626 |
| `entropy64k-RawSeries-warm` | 174.653 | 253.966 | 0.684 | 0.682–0.701 | 0.685 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,955.889 | 8,789.664 | 0.790 | 0.760–0.799 | 0.673 | 10,136 |
| `entropy2m-RawSeries-warm` | 7,045.517 | 8,640.907 | 0.811 | 0.803–0.844 | 0.801 | 6,760 |
| `ofs1-RawSeries-warm` | 12.725 | 5.555 | 2.281 | 2.267–2.362 | 2.274 | 5,728 |
| `ofs1-Blob-fresh` | 46.623 | 72.559 | 0.644 | 0.633–0.652 | 0.652 | 24,969 |
| `ofs8-RawSeries-warm` | 12.634 | 5.564 | 2.270 | 2.267–2.276 | 2.264 | 5,728 |
| `ofs8-Blob-fresh` | 65.686 | 75.910 | 0.864 | 0.859–0.879 | 0.886 | 29,729 |
| `mixed32-RawSeries-warm` | 12.758 | 5.789 | 2.194 | 2.183–2.250 | 2.181 | 5,728 |
| `tree10000-first-Find-fresh` | 1,314.433 | 1,490.619 | 0.867 | 0.863–0.893 | 0.909 | 863,412 |
| `tree10000-middle-Find-fresh` | 1,332.919 | 1,543.654 | 0.865 | 0.856–0.883 | 0.908 | 863,406 |
| `tree10000-MissingPath-warm` | 0.356 | 1,456.021 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–26.4 ns with Lokad.Git
and 29.8–31.4 ns with libgit2 across the two full runs. Two further runs
measured 24.8–27.1 ns and 29.8–30.8 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.0 and 28.3 µs with Lokad.Git and 28.5 and 28.7 µs with
libgit2. Two additional processes measured ratios of 0.988 and 0.989.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.493 and 0.497 at level 1, 0.523 and 0.533 at default
compression without delta search and 0.523 and 0.537 with delta search.

A missing name among ten references gave ratios of 1.081 and 1.078.
Two extra runs put it at 1.086 and 1.094. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 3.522 and 3.551 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.550 and 0.554 times libgit2's time on the linear graph
and 0.556 and 0.554 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.903 and 0.914.

In the separate 39-case repeats, the ratios for 100,000 commits
were 0.900 and 0.909. Lokad.Git took 0.30 ms across those two processes.
The 20,000-commit case gave ratios of 0.757 and 0.757.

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
copy delivered 721 MiB/s with Lokad.Git and 357 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.7 and 13.6 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 2.912 and 2.249.
Additional runs measured 2.929 and 2.255 for the spill and 0.350 and 0.347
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
| First report, 1 | 170.7 | 227.9 | 0.754 | 0.716–0.788 | 0.749 | 46,744 |
| Later updates, 7 | 178.6 | 185.6 | 0.969 | 0.927–0.992 | 0.954 | 49,848 |
| Unchanged tips, 56 | 73.6 | 108.9 | 0.677 | 0.662–0.687 | 0.673 | 17,232 |
| All updates including first, 8 | 177.2 | 191.0 | 0.934 | 0.902–0.960 | 0.921 | 49,460 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.72–0.76 on first reports,
0.944–0.969 on later updates and 0.661–0.677 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.70–0.76 times libgit2's time. Ratios were 0.946–0.976
for later updates and 0.665–0.682 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 171–174 µs with seed 1729 and 172–185 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.912–0.934.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.59 | 7.71 | 0.725 | 1,360,672 |
| 731204 | 5.70 | 7.86 | 0.718 | 1,360,664 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 213 µs across the seven later updates.
.NET 10 took 0.2 ms and 209 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 41.1 | 39.5 | 2,528 |
| Same lookup after replacing one ID | 312.2 | 302.3 | 1,035,776 |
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
| Start process and read a file | 166.123 | 165.947 | 43,952 |
| Confirm an ancestor | 2.633 | 2.567 | 3,366,792 |
| Rule out an unrelated root | 2.480 | 2.500 | 3,367,584 |
| Find both merge bases | 2.534 | 2.537 | 3,690,528 |
| Walk the symmetric difference | 2.591 | 2.627 | 4,092,552 |
| Read the first commit | 0.092 | 0.093 | 127,952 |
| Walk in time order | 2.498 | 2.513 | 3,447,336 |
| Walk in topological order | 2.552 | 2.556 | 3,771,456 |
| Walk to a shallow boundary | 1.361 | 1.368 | 1,891,232 |
| Stop at the first recursive file | 0.186 | 0.187 | 250,968 |
| Find the last shared file across 128 roots | 0.644 | 0.644 | 619,920 |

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
| Lightweight | Increasing, fresh | 1,937.4 | 1,939.0 | 1,537,840 |
| Lightweight | Increasing, warm | 1,425.0 | 1,351.6 | 969,016 |
| Lightweight | Skewed, fresh | 1,430.5 | 1,431.9 | 1,537,728 |
| Lightweight | Skewed, warm | 1,141.9 | 1,130.3 | 968,480 |
| Lightweight and two annotations | Increasing, fresh | 1,431.2 | 1,436.5 | 1,544,776 |
| Lightweight and two annotations | Increasing, warm | 1,124.4 | 1,134.7 | 969,368 |
| Lightweight and two annotations | Skewed, fresh | 1,413.5 | 1,425.5 | 1,544,632 |
| Lightweight and two annotations | Skewed, warm | 1,123.5 | 1,116.6 | 968,832 |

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
and 75,000 objects in one pack. The default walk stops at the excluded tip. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.25 | 0.24 | 178,808 | 0.24 | 0.24 | 178,752 |
| SHA-1 | 10,000 | 0.19 | 0.18 | 177,032 | 0.18 | 0.18 | 176,976 |
| SHA-1 | 20,000 | 0.33 | 0.34 | 179,200 | 0.33 | 0.33 | 179,144 |
| SHA-1 | 25,000 | 0.28 | 0.26 | 180,112 | 0.28 | 0.25 | 180,056 |
| SHA-1 | 100,000 | 0.30 | 0.30 | 179,784 | 0.30 | 0.29 | 179,728 |
| SHA-256 | 1,000 | 0.25 | 0.28 | 184,688 | 0.26 | 0.25 | 184,632 |
| SHA-256 | 10,000 | 0.20 | 0.20 | 182,912 | 0.20 | 0.19 | 182,856 |
| SHA-256 | 20,000 | 0.27 | 0.27 | 185,080 | 0.26 | 0.27 | 185,024 |
| SHA-256 | 25,000 | 0.26 | 0.27 | 185,992 | 0.35 | 0.34 | 185,936 |
| SHA-256 | 100,000 | 0.35 | 0.36 | 185,664 | 0.35 | 0.36 | 185,608 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 155.77 | 156.77 | 130,023,176 |
| SHA-256 | 166.27 | 169.11 | 138,862,840 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 162.76 and
166.05 ms over 13 full walks each. The first allocated 138,862,840 bytes per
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
| SHA-1 | Newest first | 0.19 | 0.18 | 177,032 | 0.18 | 0.18 | 176,976 |
| SHA-1 | Grouped by type | 0.19 | 0.18 | 177,032 | 0.18 | 0.18 | 176,976 |
| SHA-1 | Even and odd halves | 0.27 | 0.26 | 177,032 | 0.25 | 0.26 | 176,976 |
| SHA-1 | Shuffled | 0.26 | 0.26 | 177,032 | 0.25 | 0.25 | 176,976 |
| SHA-1 | Long fork | 0.18 | 0.18 | 176,152 | 0.18 | 0.18 | 176,096 |
| SHA-1 | Long fork in two packs | 0.17 | 0.17 | 176,152 | 0.17 | 0.17 | 176,096 |
| SHA-256 | Newest first | 0.27 | 0.27 | 182,912 | 0.27 | 0.27 | 182,856 |
| SHA-256 | Grouped by type | 0.20 | 0.20 | 182,912 | 0.19 | 0.19 | 182,856 |
| SHA-256 | Even and odd halves | 0.28 | 0.29 | 182,912 | 0.27 | 0.27 | 182,856 |
| SHA-256 | Shuffled | 0.28 | 0.29 | 182,912 | 0.27 | 0.27 | 182,856 |
| SHA-256 | Long fork | 0.20 | 0.21 | 181,792 | 0.19 | 0.19 | 181,736 |
| SHA-256 | Long fork in two packs | 0.19 | 0.20 | 181,792 | 0.18 | 0.18 | 181,736 |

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
Two independent repeats gave ratios of 0.546 and 0.535 for fixed
blocks, 0.552 and 0.539 for dynamic blocks and 0.708 and 0.696
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.27 | 0.26 | 177,032 |
| .NET 10 | SHA-1 | Dynamic | 0.27 | 0.25 | 177,032 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,976 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.25 | 176,976 |
| .NET 10 | SHA-256 | Fixed | 0.27 | 0.27 | 182,912 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,912 |
| .NET 11 | SHA-256 | Fixed | 0.28 | 0.27 | 182,856 |
| .NET 11 | SHA-256 | Dynamic | 0.29 | 0.28 | 182,856 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
0.19 and 0.18 ms for fixed blocks, 0.26 and 0.25 ms for dynamic blocks.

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
tip. The full walk took 26.28–28.26 ms, or 263–283 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 19 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 0.906 | 0.904 | 83.318 | 79.512 | 10,697,245 |
| `compression-standard-Range-fresh` | 0.699 | 0.691 | 25.210 | 24.671 | 5,168,615 |
| `compression-default-Range-fresh` | 0.546 | 0.541 | 22.321 | 21.658 | 1,518,963 |
| `merge25000-Range-fresh` | 0.789 | 0.785 | 19.787 | 18.320 | 2,822,467 |
| `merge20000-Range-fresh` | 0.760 | 0.757 | 16.861 | 16.304 | 2,844,979 |
| `refs10000-full-branch-Reference-warm` | 3.566 | 3.494 | 13.948 | 14.063 | 1,360 |
| `refs10000-full-tag-Reference-warm` | 3.509 | 3.520 | 13.216 | 13.993 | 1,344 |
| `refs10000-full-branch-Resolve-warm` | 3.615 | 3.555 | 13.154 | 13.602 | 2,008 |
| `refs10000-full-tag-Resolve-warm` | 3.593 | 3.521 | 12.549 | 13.303 | 1,968 |
| `compression-level1-Range-fresh` | 0.536 | 0.534 | 8.617 | 8.268 | 1,518,953 |
| `refs10000-tag-Reference-warm` | 2.871 | 2.870 | 7.684 | 7.811 | 2,488 |
| `refs10000-tag-Resolve-warm` | 2.927 | 2.926 | 7.628 | 7.810 | 3,080 |
| `refs10000-Endpoints-warm` | 2.232 | 2.236 | 6.011 | 6.210 | 5,176 |
| `refs10000-branch-Resolve-warm` | 1.990 | 1.998 | 5.184 | 5.284 | 3,176 |
| `refs10000-branch-Reference-warm` | 1.920 | 1.922 | 5.099 | 5.270 | 2,528 |
| `refs10000-override-Resolve-warm` | 2.115 | 2.131 | 4.744 | 4.899 | 3,600 |
| `refs10000-override-Reference-warm` | 2.066 | 2.084 | 4.720 | 4.888 | 2,976 |
| `refs10000-EndpointPair-warm` | 1.428 | 1.428 | 3.248 | 3.369 | 4,064 |
| `refs10000-miss-Reference-warm` | 1.132 | 1.140 | 3.082 | 3.213 | 2,576 |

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
| SHA-1 | Fresh | 505.39 | 508.81 | 326,432 |
| SHA-1 | Identical | 2.83 | 2.83 | 560 |
| SHA-1 | Alternating | 22.19 | 21.87 | 76,240 |
| SHA-256 | Fresh | 527.57 | 523.34 | 321,184 |
| SHA-256 | Identical | 2.87 | 2.80 | 560 |
| SHA-256 | Alternating | 21.78 | 21.42 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.78 and 2.80 µs
for identical queries, 22.05 and 21.94 µs for alternating endpoints and
0.37 and 0.37 ms for fresh queries.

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
nearest ranks in the first process.

| Names | Calls | Header | Table | Median | p95 | p99 | Repeat median | Allocated B |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Short | Independent | Sorted | Stable | 36.1 | 40.5 | 45.2 | 35.3 | 5,176 |
| Short | Independent | No header | Stable | 79.8 | 88.4 | 92.4 | 80.0 | 5,176 |
| Short | Independent | Sorted | Changed | 397.2 | 919.0 | 1,126.0 | 402.8 | 1,038,680 |
| Short | Independent | No header | Changed | 347.4 | 933.6 | 1,087.7 | 351.4 | 1,038,408 |
| Short | Pair | Sorted | Stable | 20.6 | 24.7 | 26.8 | 21.2 | 4,064 |
| Short | Pair | No header | Stable | 42.6 | 49.7 | 53.5 | 42.5 | 4,064 |
| Short | Pair | Sorted | Changed | 104.2 | 685.3 | 710.7 | 105.6 | 1,037,568 |
| Short | Pair | No header | Changed | 308.2 | 879.6 | 1,072.0 | 311.6 | 1,037,296 |
| Full | Independent | Sorted | Stable | 20.6 | 22.4 | 26.5 | 21.5 | 2,896 |
| Full | Independent | No header | Stable | 21.3 | 21.6 | 27.4 | 21.5 | 2,896 |
| Full | Independent | Sorted | Changed | 383.7 | 966.9 | 1,131.5 | 387.1 | 1,036,400 |
| Full | Independent | No header | Changed | 317.0 | 893.6 | 1,060.2 | 321.4 | 1,036,376 |
| Full | Pair | Sorted | Stable | 14.5 | 17.2 | 20.2 | 15.1 | 2,592 |
| Full | Pair | No header | Stable | 36.6 | 43.2 | 48.3 | 37.5 | 2,592 |
| Full | Pair | Sorted | Changed | 100.2 | 691.7 | 735.6 | 98.5 | 1,036,096 |
| Full | Pair | No header | Changed | 303.2 | 888.9 | 1,075.1 | 309.3 | 1,035,824 |

In the two sorted-table runs, changed short-name pairs triggered
generation 2 collections on 160 requests per run. With SHA-256 the stable pair
took 20.8 and 21.5 µs at the median and allocated 4,064 B. The changed
pair took 115.0 and 115.8 µs and allocated 1,277,568 B.

Local .NET 11 Linux traces on the stable sorted table showed two
reads totaling 288 B for a short-name pair with SHA-1 or 384 B with
SHA-256. Independent short names each read that amount. A full-name
pair read 139 B or 187 B. Without a header, each pair and each short
name read the entire table of 749,961 B or 989,961 B respectively.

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
| libgit2, first parents | 22.32 | 22.18 | 11,129,048 |
| libgit2, all parents | 66.57 | 67.22 | 29,633,344 |
| libgit2, range of 243 commits | 46.08 | 45.91 | 6,197,208 |
| libgit2, 15,631 files | 18.50 | 17.23 | 13,881,736 |
| libgit2, 4,096 shuffled paths | 22.02 | 23.91 | 4,481,368 |
| libgit2, four blobs | 5.12 | 5.10 | 1,817,656 |
| GitHub Explore, first parents | 16.88 | 19.65 | 8,310,536 |
| GitHub Explore, all parents | 53.86 | 54.45 | 23,547,072 |
| GitHub Explore, range of 321 commits | 35.46 | 35.85 | 4,120,208 |
| GitHub Explore, 2,254 files | 6.08 | 6.17 | 4,417,992 |
| GitHub Explore, 2,254 shuffled paths | 3.52 | 3.52 | 1,562,480 |
| GitHub Explore, four blobs | 1.43 | 1.21 | 655,928 |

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
  and pairs, the reader checks the sorted header and every spelling
  on a single new handle. Adjacent records establish a missing name.
  These checks require a previously validated ordering and Git's
  sorted header. A change to a checked record triggers a table check.
  Enumeration and full verification still compare every packed byte.
  If only direct IDs changed, the reader reuses verified names and
  copies the lookup table. Other edits require a full parse.
  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 23.4 and 25.5 µs for SHA-1
  and 23.7 and 23.6 µs for SHA-256.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. Each repeated miss scans the live
  pack directory. A Linux trace showed 64 metadata checks for 64 packs.
  With SHA-1, a miss allocated 1,936 B at 1, 8, 64 and 256 packs.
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
| SHA-1 | 1 | 3,400,560 | 0.053 | 0.050 | 2,528 |
| SHA-1 | 8 | 27,233,824 | 0.411 | 0.423 | 20,224 |
| SHA-1 | 32 | 108,947,872 | 3.551 | 3.187 | 80,896 |
| SHA-256 | 1 | 3,644,936 | 0.060 | 0.059 | 2,528 |
| SHA-256 | 8 | 29,155,296 | 0.527 | 0.510 | 20,224 |
| SHA-256 | 32 | 116,633,760 | 4.317 | 3.912 | 80,896 |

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

On 16–18 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 110 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked all 15 two-dot
ranges, all 28 reference cases, the eight release cases and three
first-parent walks on Git repacks. Two further processes
repeated 39 cases, including those near the limit or with wide spreads.
All 39 stayed on the same side of the limit in both repeats.
Each release seed ran four times alongside the reader comparisons
and four more times separately.

Five load samples before and after each paired run showed at most
1.00% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.07% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 0.545 and 0.545 for fixed blocks, 0.551 and 0.544
for dynamic blocks without delta search and 0.703 and 0.700 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
