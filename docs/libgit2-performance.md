# Reader performance against libgit2

In **59 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs.

The largest gap was a two-dot range
returning 100 commits from a history of 100,000. It took 25.40 ms with
Lokad.Git and 0.33 ms with libgit2. Lokad.Git checked all 100,000
commits on the first request. Libgit2 requested
[106 distinct commits](#cost-of-checking-ancestry).

On a fresh repository with 10,000 commits and regular merges, walking
the full history took 14.1 ms with Lokad.Git and 24.5 ms with libgit2.
Selecting the last 100 by a two-dot range took 2.83 ms with Lokad.Git
and 0.33 ms with libgit2.

Of the 51 cases that exceeded the limit in both runs, 25 were reference
lookups, including every lookup by name on the 10,000-reference fixture.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 6 | All three two-dot ranges |
| References | 3 | 28 | All except the miss on 10 names and both cached lookups by commit ID |
| History | 5 | 17 | All 12 two-dot ranges |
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
| Open loose repository | 16.965 | 28.782 | 0.588 | 0.578–0.590 | 0.592 | 6,792 |
| Open packed repository | 23.697 | 28.872 | 0.820 | 0.818–0.824 | 0.828 | 8,544 |
| Loose release, independent, warm | 34.055 | 35.028 | 0.972 | 0.952–0.986 | 0.966 | 8,600 |
| Packed release, independent, warm | 32.110 | 21.554 | 1.489 | 1.407–1.492 | 1.480 | 7,608 |
| Packed release, paired, warm | 21.138 | 21.571 | 0.980 | 0.974–0.982 | 0.982 | 6,496 |
| Short branch, 10,000 refs, warm | 46.863 | 8.760 | 5.361 | 5.341–5.489 | 5.433 | 2,528 |
| 1,000 commits, first-parent walk, warm | 27.816 | 28.546 | 0.975 | 0.969–0.989 | 0.984 | 376 |
| 1,000 commits, first-parent walk, fresh | 1,077.954 | 2,131.014 | 0.505 | 0.501–0.515 | 0.510 | 1,280,628 |
| Same IDs, Git level 1, fresh | 1,068.427 | 2,132.154 | 0.500 | 0.495–0.508 | 0.503 | 1,280,624 |
| Same IDs, Git default without deltas, fresh | 1,736.858 | 3,241.200 | 0.536 | 0.533–0.542 | 0.532 | 1,280,624 |
| Same IDs, Git default with delta search, fresh | 1,738.409 | 3,247.268 | 0.535 | 0.527–0.545 | 0.524 | 1,280,625 |
| 10,000 commits with merges, fresh | 14,084.356 | 24,546.120 | 0.579 | 0.563–0.591 | 0.594 | 14,119,944 |
| First 100 in time order, fresh | 710.261 | 23,551.580 | 0.030 | 0.030–0.030 | 0.032 | 1,479,426 |
| Full topological walk, fresh | 14,059.250 | 24,250.560 | 0.571 | 0.560–0.591 | 0.595 | 15,669,064 |
| Range of 100, 1,000 commits with merges, fresh | 419.883 | 318.310 | 1.312 | 1.306–1.336 | 1.304 | 329,049 |
| Range of 100, 10,000 commits with merges, fresh | 2,826.826 | 326.210 | 8.701 | 8.439–8.744 | 8.879 | 1,518,825 |
| Range of 100, 20,000 commits with merges, fresh | 5,505.055 | 337.325 | 16.313 | 16.243–16.366 | 17.129 | 2,844,743 |
| Range of 100, 25,000 commits with merges, fresh | 5,988.695 | 323.298 | 18.492 | 18.251–18.867 | 19.522 | 2,822,130 |
| Range of 100, 100,000 commits with merges, fresh | 25,400.140 | 329.964 | 76.929 | 75.643–79.677 | 80.118 | 10,697,147 |
| Range of 100, 10,000 commits, newest first, fresh | 2,810.674 | 321.198 | 8.749 | 8.734–8.775 | 8.612 | 1,518,829 |
| Range of 100, 10,000 commits, grouped by type, fresh | 2,791.463 | 325.851 | 8.598 | 8.539–8.662 | 8.395 | 1,518,825 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 3,016.695 | 325.589 | 9.274 | 9.241–9.385 | 9.160 | 1,518,899 |
| Range of 100, 10,000 commits, shuffled, fresh | 3,005.782 | 332.718 | 9.015 | 8.858–9.072 | 8.904 | 1,518,866 |
| Range of 100, 10,000 commits, long fork, fresh | 2,810.635 | 328.209 | 8.551 | 8.542–8.587 | 8.839 | 1,516,957 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 3,399.575 | 352.071 | 9.646 | 9.583–9.722 | 9.838 | 2,339,956 |
| Range of 100, 10,000 commits, Git level 1, fresh | 2,802.156 | 333.155 | 8.412 | 8.339–8.455 | 8.332 | 1,518,825 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 10,172.383 | 463.911 | 21.906 | 21.750–22.370 | 21.714 | 1,518,835 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 13,188.278 | 533.803 | 24.727 | 24.393–25.036 | 24.424 | 5,168,487 |
| 64 raw reads across 64 packs, warm | 1,447.333 | 689.572 | 2.098 | 2.089–2.141 | 2.111 | 235,523 |
| Absent ID in 64 packs, warm | 153.458 | 66.644 | 2.303 | 2.294–2.310 | 2.324 | 1,936 |
| Path 32 directories deep, fresh | 107.895 | 105.834 | 1.020 | 1.010–1.025 | 1.013 | 167,516 |
| Last of 10,000 files, fresh | 1,295.437 | 1,484.983 | 0.872 | 0.868–0.876 | 0.913 | 863,342 |
| 3,000 shuffled paths, warm | 1,597.835 | 4,174,182.600 | <0.001 | <0.001 | <0.001 | 984,000 |
| Equal roots, warm | 0.050 | 3,170.763 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,218.678 | 3,195.613 | 0.381 | 0.381–0.385 | 0.385 | 22,352 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,026.283 | 3,865.065 | 0.524 | 0.522–0.527 | 0.462 | 2,700,752 |
| 4 KiB packed blob, warm | 0.173 | 7.304 | 0.024 | 0.023–0.024 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 41.557 | 70.972 | 0.585 | 0.581–0.588 | 0.589 | 19,360 |
| 8 MiB loose blob, warm | 19,720.300 | 22,628.640 | 0.866 | 0.863–0.874 | 0.873 | 10,192 |
| 512 KiB text, verified, warm | 452.404 | 1,080.990 | 0.417 | 0.415–0.420 | 0.352 | 526,450 |
| 512 KiB random bytes, verified, warm | 1,352.183 | 2,071.281 | 0.653 | 0.650–0.658 | 0.633 | 526,452 |
| 64 MiB text, verified, warm | 85,853.200 | 171,575.100 | 0.502 | 0.495–0.511 | 0.499 | 2,640 |
| 32 mixed deltas, fresh | 129.332 | 85.337 | 1.513 | 1.508–1.539 | 1.498 | 45,833 |
| 8 mixed deltas, 256 KiB, verified, warm | 35.152 | 345.658 | 0.102 | 0.101–0.103 | 0.089 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.857 | 345.516 | 0.101 | 0.099–0.102 | 0.089 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 50.211 | 348.242 | 0.144 | 0.140–0.145 | 0.129 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,670.767 | 4,689.248 | 2.913 | 2.881–2.922 | 2.259 | 37,688 |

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
| `loose-Commit-warm` | 0.026 | 0.030 | 0.864 | 0.862–0.867 | 0.872 | 0 |
| `loose-Diff-warm` | 1.191 | 6.134 | 0.194 | 0.193–0.197 | 0.191 | 1,952 |
| `loose-Release-fresh` | 130.562 | 144.162 | 0.905 | 0.902–0.907 | 0.925 | 69,937 |
| `loose-ReleasePair-warm` | 28.340 | 34.947 | 0.811 | 0.808–0.814 | 0.811 | 7,416 |
| `loose-ReleasePair-fresh` | 124.495 | 143.134 | 0.869 | 0.866–0.882 | 0.884 | 68,753 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.841 | 0.840–0.863 | 0.895 | 0 |
| `packed-Diff-warm` | 1.189 | 6.136 | 0.194 | 0.193–0.201 | 0.192 | 1,952 |
| `packed-Release-fresh` | 86.952 | 111.439 | 0.776 | 0.773–0.786 | 0.791 | 30,153 |
| `packed-ReleasePair-fresh` | 75.355 | 111.044 | 0.678 | 0.677–0.679 | 0.690 | 29,041 |
| `wide-Find-warm` | 0.084 | 120.123 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.103 | 1.099 | 0.094 | 0.093–0.094 | 0.093 | 0 |
| `history-Diff-warm` | 122.418 | 298.995 | 0.409 | 0.403–0.413 | 0.400 | 1,328 |
| `wide-Find-fresh` | 185.018 | 197.387 | 0.939 | 0.914–0.944 | 0.929 | 183,069 |
| `history-Diff-fresh` | 382.046 | 420.047 | 0.909 | 0.907–0.912 | 0.897 | 224,758 |
| `Loose4MiB-Blob-warm` | 9,751.825 | 11,289.764 | 0.863 | 0.859–0.867 | 0.865 | 6,072 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.842 | 0.030 | 0.030–0.030 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.060 | 84.012 | 0.871 | 0.867–0.878 | 0.869 | 47,569 |
| `refs10-branch-Reference-warm` | 14.898 | 8.390 | 1.776 | 1.769–1.778 | 1.784 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.764 | 8.642 | 1.822 | 1.794–1.830 | 1.830 | 3,168 |
| `refs10-tag-Reference-warm` | 14.762 | 5.575 | 2.648 | 2.636–2.691 | 2.642 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.642 | 5.828 | 2.687 | 2.678–2.690 | 2.676 | 3,072 |
| `refs10-full-branch-Reference-warm` | 10.271 | 2.861 | 3.592 | 3.571–3.688 | 3.610 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.127 | 3.070 | 3.630 | 3.598–3.664 | 3.673 | 2,000 |
| `refs10-full-tag-Reference-warm` | 10.267 | 2.866 | 3.585 | 3.567–3.605 | 3.608 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.078 | 3.093 | 3.587 | 3.568–3.610 | 3.623 | 1,960 |
| `refs10-override-Reference-warm` | 20.950 | 10.462 | 2.002 | 1.985–2.023 | 2.017 | 2,976 |
| `refs10-override-Resolve-warm` | 21.732 | 10.643 | 2.042 | 2.031–2.055 | 2.081 | 3,592 |
| `refs10-miss-Reference-warm` | 14.872 | 13.786 | 1.078 | 1.069–1.085 | 1.093 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.831 | 0.830–0.833 | 0.815 | 0 |
| `refs10-Endpoints-warm` | 29.797 | 14.469 | 2.063 | 2.053–2.112 | 2.070 | 5,160 |
| `refs10-EndpointPair-warm` | 18.683 | 14.471 | 1.293 | 1.288–1.301 | 1.299 | 4,048 |
| `refs10000-branch-Resolve-warm` | 48.321 | 8.972 | 5.382 | 5.369–5.437 | 5.542 | 3,168 |
| `refs10000-tag-Reference-warm` | 46.897 | 5.875 | 7.981 | 7.861–8.003 | 7.935 | 2,488 |
| `refs10000-tag-Resolve-warm` | 47.720 | 6.104 | 7.817 | 7.780–7.861 | 7.829 | 3,072 |
| `refs10000-full-branch-Reference-warm` | 42.312 | 2.962 | 14.300 | 14.255–14.458 | 14.210 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 43.170 | 3.173 | 13.658 | 13.502–13.990 | 13.578 | 2,000 |
| `refs10000-full-tag-Reference-warm` | 42.182 | 2.970 | 14.204 | 14.188–14.380 | 13.903 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 43.159 | 3.196 | 13.493 | 13.411–13.546 | 13.344 | 1,960 |
| `refs10000-override-Reference-warm` | 53.040 | 10.827 | 4.902 | 4.892–4.958 | 4.866 | 2,976 |
| `refs10000-override-Resolve-warm` | 54.274 | 10.911 | 4.956 | 4.865–5.038 | 4.893 | 3,592 |
| `refs10000-miss-Reference-warm` | 46.877 | 14.368 | 3.261 | 3.241–3.278 | 3.215 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.821 | 0.819–0.826 | 0.848 | 0 |
| `refs10000-Endpoints-warm` | 92.289 | 15.069 | 6.121 | 5.998–6.180 | 6.119 | 5,160 |
| `refs10000-EndpointPair-warm` | 50.465 | 15.165 | 3.326 | 3.231–3.374 | 3.360 | 4,048 |
| `linear10000-History-fresh` | 13,827.960 | 24,133.200 | 0.573 | 0.556–0.609 | 0.545 | 14,031,810 |
| `linear10000-100-History-fresh` | 708.635 | 23,138.440 | 0.031 | 0.031–0.031 | 0.033 | 1,478,547 |
| `linear10000-Range-fresh` | 2,740.107 | 322.512 | 8.491 | 8.457–8.534 | 8.666 | 1,516,895 |
| `packs1-RawSeries-warm` | 1,427.622 | 558.717 | 2.555 | 2.485–2.560 | 2.555 | 235,523 |
| `packs1-Missing-warm` | 10.235 | 9.982 | 1.026 | 1.011–1.037 | 1.033 | 1,936 |
| `packs8-RawSeries-warm` | 1,425.886 | 573.591 | 2.485 | 2.460–2.494 | 2.479 | 235,523 |
| `packs8-Missing-warm` | 25.902 | 15.433 | 1.678 | 1.671–1.689 | 1.696 | 1,936 |
| `text64k-RawSeries-warm` | 55.264 | 122.580 | 0.451 | 0.442–0.452 | 0.450 | 67,626 |
| `entropy64k-RawSeries-warm` | 173.930 | 254.068 | 0.684 | 0.671–0.686 | 0.684 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,654.288 | 8,471.136 | 0.786 | 0.782–0.795 | 0.672 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,759.611 | 8,419.171 | 0.802 | 0.799–0.804 | 0.803 | 6,760 |
| `ofs1-RawSeries-warm` | 12.770 | 5.543 | 2.298 | 2.286–2.310 | 2.281 | 5,728 |
| `ofs1-Blob-fresh` | 45.857 | 72.130 | 0.635 | 0.619–0.638 | 0.636 | 24,897 |
| `ofs8-RawSeries-warm` | 12.644 | 5.574 | 2.267 | 2.197–2.276 | 2.280 | 5,728 |
| `ofs8-Blob-fresh` | 65.100 | 75.022 | 0.868 | 0.866–0.875 | 0.868 | 29,657 |
| `mixed32-RawSeries-warm` | 12.696 | 5.808 | 2.187 | 2.183–2.191 | 2.185 | 5,728 |
| `tree10000-first-Find-fresh` | 1,294.500 | 1,479.460 | 0.874 | 0.871–0.878 | 0.906 | 863,344 |
| `tree10000-middle-Find-fresh` | 1,293.193 | 1,484.554 | 0.872 | 0.868–0.878 | 0.912 | 863,345 |
| `tree10000-MissingPath-warm` | 0.336 | 1,388.060 | <0.001 | <0.001 | <0.001 | 128 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.9–27.1 ns with Lokad.Git
and 29.8–30.9 ns with libgit2 across the two full runs. Two further runs
measured 24.8–26.1 ns and 29.8–32.7 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 27.8 and 28.4 µs with Lokad.Git and 28.5 and 28.8 µs with
libgit2. Two additional processes measured ratios of 0.991 and 0.982.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.508 and 0.485 at level 1, 0.530 and 0.531 at default
compression without delta search and 0.531 and 0.528 with delta search.

A missing name among ten references gave ratios of 1.078 and 1.093.
Two extra runs put it at 1.072 and 1.079. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 14.002 and 15.004 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 8.583 and 8.649 times libgit2's time on the linear graph
and 8.846 and 8.878 times on the merge graph. For the 100,000-commit
merge graph the ratios were 79.367 and 82.845.

The same runs measured 0.569 and 0.559 for the full topological
walk on the merge graph. The first 100 commits in time order
gave ratios of 0.030 and 0.027.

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
copy delivered 745 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.7 and 13.7 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 2.913 and 2.259.
Additional runs measured 2.927 and 2.253 for the spill and 0.384 and 0.348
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
| First report, 1 | 3,012.7 | 230.7 | 13.127 | 12.980–15.469 | 12.666 | 1,377,120 |
| Later updates, 7 | 177.0 | 185.3 | 0.940 | 0.920–0.992 | 0.952 | 51,841 |
| Unchanged tips, 56 | 90.6 | 108.1 | 0.839 | 0.821–0.847 | 0.835 | 20,264 |
| All updates including first, 8 | 533.7 | 190.7 | 2.844 | 2.740–3.186 | 2.757 | 217,501 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
12.5–13.3 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.949 and 0.943 on the default seed.
The held-out seed (731204) measured 0.956, 0.926, 0.930 and 0.948.

Twelve further repeats per seed put the first report at 2.88–3.08 ms
with Lokad.Git, or 12.3–13.4 times libgit2's time. Ratios were
0.924–0.987 for later updates and 0.825–0.849 for unchanged tips.

With default runtime settings and the held-out seed, .NET 11 took 10.2 ms
for the first request and averaged 227 µs across the seven later updates.
.NET 10 took 10.4 ms and 230 µs. Each runtime ran this sequence once.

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
| Start process and read a file | 160.641 | 160.631 | 37,664 |
| Confirm an ancestor | 2.559 | 2.595 | 3,366,688 |
| Rule out an unrelated root | 2.466 | 2.481 | 3,367,480 |
| Find both merge bases | 2.544 | 2.530 | 3,690,456 |
| Walk the symmetric difference | 2.606 | 2.590 | 4,092,424 |
| Read the first commit | 0.088 | 0.089 | 127,856 |
| Walk in time order | 2.492 | 2.466 | 3,447,240 |
| Walk in topological order | 2.562 | 2.551 | 3,771,384 |
| Walk to a shallow boundary | 1.350 | 1.355 | 1,891,136 |
| Stop at the first recursive file | 0.184 | 0.186 | 250,888 |
| Find the last shared file across 128 roots | 0.642 | 0.645 | 618,832 |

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
| Lightweight | Increasing, fresh | 1,920.5 | 1,930.4 | 1,541,000 |
| Lightweight | Increasing, warm | 1,382.1 | 1,376.1 | 972,248 |
| Lightweight | Skewed, fresh | 1,427.3 | 1,426.7 | 1,540,888 |
| Lightweight | Skewed, warm | 1,140.9 | 1,140.3 | 971,712 |
| Lightweight and two annotations | Increasing, fresh | 1,435.9 | 1,431.4 | 1,547,936 |
| Lightweight and two annotations | Increasing, warm | 1,131.8 | 1,143.4 | 972,600 |
| Lightweight and two annotations | Skewed, fresh | 1,440.8 | 1,435.4 | 1,547,792 |
| Lightweight and two annotations | Skewed, warm | 1,132.0 | 1,143.7 | 972,064 |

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
| SHA-1 | 1,000 | 0.59 | 0.56 | 329,040 | 0.56 | 0.56 | 328,984 |
| SHA-1 | 10,000 | 3.33 | 3.22 | 1,518,648 | 3.24 | 3.21 | 1,518,592 |
| SHA-1 | 20,000 | 6.60 | 6.31 | 2,844,560 | 6.37 | 6.23 | 2,844,504 |
| SHA-1 | 25,000 | 7.42 | 6.56 | 2,822,264 | 6.83 | 6.69 | 2,821,984 |
| SHA-1 | 100,000 | 29.45 | 28.41 | 10,696,968 | 28.34 | 27.06 | 10,696,912 |
| SHA-256 | 1,000 | 1.05 | 1.04 | 370,944 | 1.01 | 0.93 | 370,888 |
| SHA-256 | 10,000 | 8.53 | 8.41 | 1,884,552 | 8.25 | 8.24 | 1,884,496 |
| SHA-256 | 20,000 | 16.57 | 16.28 | 3,570,464 | 16.39 | 15.92 | 3,570,408 |
| SHA-256 | 25,000 | 19.61 | 19.42 | 3,777,664 | 19.07 | 19.98 | 3,777,608 |
| SHA-256 | 100,000 | 82.09 | 80.70 | 14,501,768 | 82.23 | 78.65 | 14,501,712 |

With default runtime settings, the SHA-1 range over 100,000 commits
ran faster late in a process. Over eight processes per runtime, the
first 41 timed requests had medians of 86.9–117.0 ms on .NET 10 and
83.4–85.8 ms on .NET 11. The last 60 had medians of 23.5–24.4 ms and
23.1–25.4 ms respectively. Each process ran 165 timed requests after
three warmups. Four longer runs of 521 requests per runtime put the
last 200 at 22.9–24.1 ms on .NET 10 and 23.4–24.1 ms on .NET 11.
The table above uses controlled settings with tiered compilation
disabled.

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 153.72 | 154.76 | 130,023,080 |
| SHA-256 | 161.10 | 168.14 | 138,862,744 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 164.73 and
166.29 ms over 13 full walks each. The first allocated 138,862,744 bytes per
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
| SHA-1 | Newest first | 3.28 | 3.23 | 1,518,648 | 2.94 | 2.89 | 1,518,592 |
| SHA-1 | Grouped by type | 3.53 | 2.79 | 1,518,648 | 3.21 | 3.17 | 1,518,592 |
| SHA-1 | Even and odd halves | 3.18 | 3.41 | 1,518,720 | 3.08 | 3.03 | 1,518,664 |
| SHA-1 | Shuffled | 3.32 | 3.03 | 1,518,720 | 3.12 | 3.09 | 1,518,664 |
| SHA-1 | Long fork | 2.98 | 2.83 | 1,516,832 | 2.86 | 2.82 | 1,516,776 |
| SHA-1 | Long fork in two packs | 3.48 | 3.34 | 2,339,896 | 3.38 | 3.32 | 2,339,800 |
| SHA-256 | Newest first | 8.59 | 8.45 | 1,884,552 | 7.78 | 8.91 | 1,884,496 |
| SHA-256 | Grouped by type | 8.08 | 7.92 | 1,884,552 | 7.76 | 7.75 | 1,884,496 |
| SHA-256 | Even and odd halves | 8.38 | 8.21 | 1,884,624 | 8.26 | 8.00 | 1,884,568 |
| SHA-256 | Shuffled | 8.55 | 8.45 | 1,884,624 | 8.48 | 8.23 | 1,884,568 |
| SHA-256 | Long fork | 8.09 | 7.92 | 1,882,496 | 8.29 | 7.73 | 1,882,440 |
| SHA-256 | Long fork in two packs | 8.72 | 8.54 | 2,706,208 | 8.36 | 8.30 | 2,706,112 |

For a two-parent merge, the reader checks the parents in the order
listed in the commit. It visits the sibling before following a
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
Two independent repeats gave ratios of 8.450 and 8.107 for fixed
blocks, 21.671 and 21.576 for dynamic blocks and 24.698 and 24.456
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 2.88 | 2.81 | 1,518,648 |
| .NET 10 | SHA-1 | Dynamic | 10.48 | 10.08 | 1,518,648 |
| .NET 11 | SHA-1 | Fixed | 2.79 | 2.84 | 1,518,592 |
| .NET 11 | SHA-1 | Dynamic | 10.38 | 10.03 | 1,518,592 |
| .NET 10 | SHA-256 | Fixed | 7.77 | 8.23 | 1,884,552 |
| .NET 10 | SHA-256 | Dynamic | 16.87 | 16.51 | 1,884,776 |
| .NET 11 | SHA-256 | Fixed | 7.63 | 7.65 | 1,884,496 |
| .NET 11 | SHA-256 | Dynamic | 16.44 | 16.22 | 1,884,944 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
2.74 and 2.72 ms for fixed blocks, 10.05 and 9.98 ms for dynamic blocks.

With default runtime settings, the cost changes as the JIT optimizes
the code. The reader asks the JIT to optimize the two Huffman table
builders on first use. A single range can rebuild the tables thousands
of times. We ran four processes per runtime and pack, each with three
warmups and 321 fresh SHA-1 requests. These are the ranges of process
medians in milliseconds per request for Git's default compression.

| Runtime | Delta search | First 41 requests | Next 220 | Last 60 |
| --- | --- | ---: | ---: | ---: |
| .NET 10 | Off | 15.61–16.62 | 15.48–15.95 | 9.86–10.01 |
| .NET 11 | Off | 14.23–15.29 | 14.06–14.90 | 9.78–10.28 |
| .NET 10 | On | 19.56–19.95 | 18.02–19.30 | 12.84–13.21 |
| .NET 11 | On | 18.26–18.54 | 17.90–18.06 | 12.67–13.39 |

Run order also matters with default runtime settings. In a separate
sequence we timed 151 requests per pack, first at level 1, then at
default compression without deltas and finally with delta search.
Here are the timings for that last pack across processes, in ms per
fresh range.

| Runtime | Processes | First 60 median | Last 60 median | Mean of all 151 |
| --- | ---: | ---: | ---: | ---: |
| .NET 10 | 6 | 13.87–20.40 | 13.64–14.20 | 14.57–17.67 |
| .NET 11 | 2 | 19.15–20.79 | 13.80–13.84 | 18.13–18.49 |

Both layouts verify older ancestry before returning the range. On AVX2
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

For a range returning 100 commits, the readers can do different amounts
of work. On the 100,000-commit merge graph, Lokad.Git checked 99,900
excluded commits before returning the visible 100. Libgit2 read six
excluded commits. Its revision walker can stop when only excluded
commits remain and the date checks pass. Lokad.Git also detects missing
or corrupt parents deep in the excluded history.

In the two full runs, Lokad.Git took 254 and 267 ns per verified
commit on this graph. We divided the whole request time by 100,000.
That includes opening the repository and returning the results.

Separate local checks counted distinct IDs in the managed traversal
and in a libgit2 1.9.7 object database callback. The callback recorded
read requests and let the normal backend serve them. At 1,000, 10,000,
25,000 and 100,000 commits, libgit2 requested 106 distinct commits on
the merge graph and 107 on the linear graph. Each reader returned the
same 100 IDs in the same order as Git. The timed runs used neither
counter.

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
| SHA-1 | Fresh | 12,901.51 | 12,887.43 | 5,168,232 |
| SHA-1 | Identical | 2.96 | 2.89 | 552 |
| SHA-1 | Alternating | 20.93 | 20.84 | 76,176 |
| SHA-256 | Fresh | 18,684.90 | 18,555.12 | 5,591,072 |
| SHA-256 | Identical | 2.75 | 2.76 | 552 |
| SHA-256 | Alternating | 21.02 | 21.50 | 76,176 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.83 and 2.88 µs
for identical queries, 20.79 and 21.10 µs for alternating endpoints and
13.04 and 12.89 ms for fresh queries.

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
| libgit2, first parents | 22.34 | 22.62 | 11,128,976 |
| libgit2, all parents | 66.96 | 66.18 | 29,633,248 |
| libgit2, range of 243 commits | 45.68 | 45.56 | 6,130,392 |
| libgit2, 15,631 files | 20.24 | 19.90 | 13,881,656 |
| libgit2, 4,096 shuffled paths | 25.23 | 24.13 | 4,448,600 |
| libgit2, four blobs | 4.51 | 4.51 | 1,817,656 |
| GitHub Explore, first parents | 16.83 | 16.86 | 8,310,464 |
| GitHub Explore, all parents | 50.70 | 52.45 | 23,546,976 |
| GitHub Explore, range of 321 commits | 34.97 | 35.07 | 4,041,928 |
| GitHub Explore, 2,254 files | 6.04 | 5.97 | 4,417,912 |
| GitHub Explore, 2,254 shuffled paths | 3.56 | 3.47 | 1,544,448 |
| GitHub Explore, four blobs | 1.44 | 1.43 | 655,928 |

Across four additional runs of 11 requests on GitHub Explore,
first-parent medians ranged from 16.86 to 17.06 ms and all-parent
medians from 51.00 to 54.77 ms. Two runs of 29 requests gave
16.66 and 18.32 ms for first parents and 53.96 and 52.45 ms for all parents.
Those longer runs measured 35.12 and 35.35 ms for the 321-commit range
and 45.26 and 45.57 ms for the 243-commit range on libgit2.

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
ranges, the full history with merges, its topological order, the
100-commit limit and the first-parent walks. Two further processes
repeated 21 cases, including those near the limit or with wide spreads.
All 21 stayed on the same side of the limit in both repeats.
Each release seed ran four times alongside the reader comparisons
and twelve more times separately.

Five load samples before and after each paired run showed at most
0.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.11% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 8.500 and 8.451 for fixed blocks, 21.896 and 21.803
for dynamic blocks without delta search and 24.721 and 24.891 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
