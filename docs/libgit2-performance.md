# Reader performance against libgit2

In **59 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. One of those cases, the warm first-parent
walk, exceeded the limit in a separate repeat.

The largest gap was a two-dot range
returning 100 commits from a history of 100,000. It took 32.60 ms with
Lokad.Git and 0.33 ms with libgit2. Lokad.Git checked all 100,000
commits on the first request. Libgit2 requested
[106 distinct commits](#cost-of-checking-ancestry).

On a fresh repository with 10,000 commits and regular merges, walking
the full history took 14.5 ms with Lokad.Git and 24.7 ms with libgit2.
Selecting the last 100 by a two-dot range took 3.40 ms with Lokad.Git
and 0.32 ms with libgit2.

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
| Open loose repository | 16.946 | 29.319 | 0.581 | 0.559–0.583 | 0.588 | 6,792 |
| Open packed repository | 23.768 | 29.189 | 0.814 | 0.813–0.816 | 0.818 | 8,544 |
| Loose release, independent, warm | 33.659 | 34.954 | 0.963 | 0.960–0.968 | 0.965 | 8,600 |
| Packed release, independent, warm | 32.133 | 21.667 | 1.484 | 1.451–1.487 | 1.480 | 7,608 |
| Packed release, paired, warm | 21.067 | 21.598 | 0.976 | 0.973–0.977 | 0.973 | 6,496 |
| Short branch, 10,000 refs, warm | 45.914 | 8.790 | 5.225 | 5.205–5.271 | 5.082 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.035 | 28.535 | 0.983 | 0.964–0.986 | 0.975 | 376 |
| 1,000 commits, first-parent walk, fresh | 1,116.206 | 2,134.273 | 0.524 | 0.521–0.536 | 0.519 | 1,280,626 |
| Same IDs, Git level 1, fresh | 1,100.709 | 2,138.950 | 0.515 | 0.508–0.528 | 0.507 | 1,280,625 |
| Same IDs, Git default without deltas, fresh | 1,844.061 | 3,259.178 | 0.568 | 0.558–0.576 | 0.567 | 1,280,626 |
| Same IDs, Git default with delta search, fresh | 1,851.438 | 3,268.159 | 0.566 | 0.562–0.570 | 0.564 | 1,280,627 |
| 10,000 commits with merges, fresh | 14,518.550 | 24,677.320 | 0.587 | 0.582–0.598 | 0.567 | 14,119,944 |
| First 100 in time order, fresh | 715.958 | 23,566.620 | 0.030 | 0.030–0.031 | 0.029 | 1,479,426 |
| Full topological walk, fresh | 14,199.300 | 24,145.100 | 0.590 | 0.577–0.593 | 0.599 | 15,669,064 |
| Range of 100, 1,000 commits with merges, fresh | 470.729 | 317.783 | 1.481 | 1.469–1.486 | 1.455 | 329,049 |
| Range of 100, 10,000 commits with merges, fresh | 3,397.647 | 322.842 | 10.522 | 10.453–10.591 | 10.404 | 1,518,822 |
| Range of 100, 20,000 commits with merges, fresh | 7,035.424 | 335.948 | 20.899 | 20.670–21.487 | 19.712 | 2,844,744 |
| Range of 100, 25,000 commits with merges, fresh | 7,454.733 | 324.293 | 22.927 | 22.708–24.127 | 22.534 | 2,822,249 |
| Range of 100, 100,000 commits with merges, fresh | 32,595.450 | 331.030 | 98.582 | 97.560–100.486 | 96.539 | 10,697,192 |
| Range of 100, 10,000 commits, newest first, fresh | 3,376.754 | 321.880 | 10.478 | 10.422–10.529 | 10.348 | 1,518,827 |
| Range of 100, 10,000 commits, grouped by type, fresh | 3,326.206 | 324.572 | 10.239 | 10.143–10.446 | 10.057 | 1,518,822 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 3,514.206 | 324.355 | 10.832 | 10.777–10.910 | 10.515 | 1,518,904 |
| Range of 100, 10,000 commits, shuffled, fresh | 3,478.603 | 331.249 | 10.433 | 10.182–10.607 | 10.012 | 1,518,835 |
| Range of 100, 10,000 commits, long fork, fresh | 3,391.103 | 327.244 | 10.345 | 10.318–10.588 | 10.174 | 1,516,941 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 4,006.517 | 351.316 | 11.424 | 11.356–11.470 | 11.208 | 2,340,080 |
| Range of 100, 10,000 commits, Git level 1, fresh | 3,360.944 | 334.218 | 10.024 | 9.920–10.200 | 10.235 | 1,518,832 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 11,262.370 | 463.373 | 24.320 | 24.126–24.486 | 24.458 | 1,518,827 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 14,381.050 | 533.081 | 27.005 | 26.843–27.289 | 26.827 | 5,168,456 |
| 64 raw reads across 64 packs, warm | 1,442.914 | 688.910 | 2.093 | 2.063–2.099 | 2.120 | 235,523 |
| Absent ID in 64 packs, warm | 152.015 | 64.936 | 2.340 | 2.326–2.350 | 2.328 | 1,936 |
| Path 32 directories deep, fresh | 109.145 | 107.044 | 1.020 | 1.016–1.036 | 0.993 | 167,516 |
| Last of 10,000 files, fresh | 1,283.078 | 1,473.448 | 0.871 | 0.870–0.873 | 0.912 | 863,341 |
| 3,000 shuffled paths, warm | 1,598.031 | 4,160,132.600 | <0.001 | <0.001 | <0.001 | 984,000 |
| Equal roots, warm | 0.050 | 3,168.150 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,217.141 | 3,195.816 | 0.381 | 0.380–0.382 | 0.382 | 22,352 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,013.900 | 3,866.148 | 0.520 | 0.518–0.528 | 0.481 | 2,700,752 |
| 4 KiB packed blob, warm | 0.174 | 7.223 | 0.024 | 0.024–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 41.942 | 71.358 | 0.587 | 0.583–0.594 | 0.591 | 19,360 |
| 8 MiB loose blob, warm | 19,715.383 | 22,728.840 | 0.862 | 0.861–0.871 | 0.872 | 10,192 |
| 512 KiB text, verified, warm | 451.237 | 1,081.271 | 0.417 | 0.416–0.424 | 0.353 | 526,451 |
| 512 KiB random bytes, verified, warm | 1,346.813 | 2,069.100 | 0.651 | 0.649–0.654 | 0.633 | 526,452 |
| 64 MiB text, verified, warm | 86,056.500 | 171,601.600 | 0.500 | 0.493–0.505 | 0.506 | 2,640 |
| 32 mixed deltas, fresh | 129.990 | 85.943 | 1.515 | 1.507–1.526 | 1.496 | 45,834 |
| 8 mixed deltas, 256 KiB, verified, warm | 34.773 | 344.673 | 0.101 | 0.100–0.101 | 0.088 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.834 | 346.446 | 0.100 | 0.100–0.101 | 0.088 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 49.498 | 348.853 | 0.142 | 0.142–0.142 | 0.131 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,626.456 | 4,690.716 | 2.907 | 2.897–2.919 | 2.239 | 37,688 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.831 | 0.830–0.838 | 0.839 | 0 |
| `loose-Diff-warm` | 1.189 | 6.186 | 0.192 | 0.192–0.193 | 0.194 | 1,952 |
| `loose-Release-fresh` | 130.084 | 143.726 | 0.904 | 0.894–0.909 | 0.923 | 69,937 |
| `loose-ReleasePair-warm` | 28.188 | 35.018 | 0.804 | 0.795–0.809 | 0.807 | 7,416 |
| `loose-ReleasePair-fresh` | 124.233 | 143.811 | 0.865 | 0.862–0.873 | 0.885 | 68,753 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.819 | 0.818–0.833 | 0.826 | 0 |
| `packed-Diff-warm` | 1.197 | 6.172 | 0.194 | 0.193–0.195 | 0.192 | 1,952 |
| `packed-Release-fresh` | 86.816 | 111.824 | 0.774 | 0.753–0.779 | 0.786 | 30,153 |
| `packed-ReleasePair-fresh` | 76.050 | 112.297 | 0.676 | 0.674–0.681 | 0.686 | 29,041 |
| `wide-Find-warm` | 0.086 | 120.531 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.103 | 1.100 | 0.094 | 0.093–0.095 | 0.092 | 0 |
| `history-Diff-warm` | 121.119 | 298.514 | 0.406 | 0.404–0.414 | 0.403 | 1,328 |
| `wide-Find-fresh` | 186.434 | 198.525 | 0.939 | 0.936–0.944 | 0.921 | 183,069 |
| `history-Diff-fresh` | 383.520 | 422.479 | 0.909 | 0.890–0.913 | 0.895 | 224,758 |
| `Loose4MiB-Blob-warm` | 9,730.792 | 11,230.582 | 0.867 | 0.859–0.879 | 0.868 | 6,072 |
| `Delta32x4KiB-Blob-warm` | 0.175 | 5.848 | 0.030 | 0.027–0.031 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.096 | 83.742 | 0.873 | 0.869–0.883 | 0.863 | 47,569 |
| `refs10-branch-Reference-warm` | 14.734 | 8.404 | 1.751 | 1.747–1.767 | 1.770 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.601 | 8.612 | 1.812 | 1.802–1.827 | 1.823 | 3,168 |
| `refs10-tag-Reference-warm` | 14.652 | 5.616 | 2.606 | 2.590–2.612 | 2.624 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.501 | 5.842 | 2.657 | 2.648–2.671 | 2.677 | 3,072 |
| `refs10-full-branch-Reference-warm` | 10.214 | 2.868 | 3.562 | 3.479–3.571 | 3.620 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.060 | 3.083 | 3.588 | 3.577–3.594 | 3.636 | 2,000 |
| `refs10-full-tag-Reference-warm` | 10.336 | 2.873 | 3.601 | 3.591–3.618 | 3.569 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.042 | 3.088 | 3.576 | 3.568–3.583 | 3.585 | 1,960 |
| `refs10-override-Reference-warm` | 20.886 | 10.449 | 1.998 | 1.996–2.006 | 1.999 | 2,976 |
| `refs10-override-Resolve-warm` | 21.724 | 10.658 | 2.039 | 2.035–2.041 | 2.053 | 3,592 |
| `refs10-miss-Reference-warm` | 14.712 | 13.765 | 1.069 | 1.068–1.074 | 1.091 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.841 | 0.839–0.846 | 0.872 | 0 |
| `refs10-Endpoints-warm` | 29.588 | 14.470 | 2.041 | 2.034–2.051 | 2.052 | 5,160 |
| `refs10-EndpointPair-warm` | 18.592 | 14.521 | 1.281 | 1.245–1.286 | 1.295 | 4,048 |
| `refs10000-branch-Resolve-warm` | 49.148 | 9.107 | 5.370 | 5.352–5.546 | 5.024 | 3,168 |
| `refs10000-tag-Reference-warm` | 47.135 | 5.962 | 7.905 | 7.815–7.931 | 7.537 | 2,488 |
| `refs10000-tag-Resolve-warm` | 47.905 | 6.116 | 7.835 | 7.781–7.855 | 7.460 | 3,072 |
| `refs10000-full-branch-Reference-warm` | 41.971 | 2.984 | 14.072 | 14.039–14.213 | 13.250 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 43.235 | 3.200 | 13.527 | 13.450–13.725 | 12.630 | 2,000 |
| `refs10000-full-tag-Reference-warm` | 41.833 | 3.016 | 13.872 | 13.844–13.960 | 13.100 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 43.363 | 3.245 | 13.344 | 13.296–13.709 | 12.525 | 1,960 |
| `refs10000-override-Reference-warm` | 52.489 | 10.768 | 4.875 | 4.856–4.891 | 4.660 | 2,976 |
| `refs10000-override-Resolve-warm` | 53.916 | 10.969 | 4.905 | 4.892–5.064 | 4.708 | 3,592 |
| `refs10000-miss-Reference-warm` | 46.583 | 14.475 | 3.220 | 3.174–3.232 | 3.065 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.827 | 0.826–0.831 | 0.844 | 0 |
| `refs10000-Endpoints-warm` | 94.089 | 15.147 | 6.217 | 6.194–6.304 | 5.874 | 5,160 |
| `refs10000-EndpointPair-warm` | 50.951 | 15.177 | 3.363 | 3.352–3.416 | 3.200 | 4,048 |
| `linear10000-History-fresh` | 14,470.025 | 24,157.460 | 0.602 | 0.587–0.617 | 0.583 | 14,031,776 |
| `linear10000-100-History-fresh` | 712.906 | 23,194.120 | 0.031 | 0.031–0.031 | 0.029 | 1,478,548 |
| `linear10000-Range-fresh` | 3,311.153 | 322.164 | 10.307 | 10.244–10.374 | 10.102 | 1,516,886 |
| `packs1-RawSeries-warm` | 1,423.829 | 556.188 | 2.559 | 2.554–2.597 | 2.564 | 235,523 |
| `packs1-Missing-warm` | 10.268 | 10.069 | 1.023 | 1.003–1.079 | 1.031 | 1,936 |
| `packs8-RawSeries-warm` | 1,422.149 | 574.740 | 2.476 | 2.462–2.483 | 2.478 | 235,523 |
| `packs8-Missing-warm` | 25.623 | 15.269 | 1.677 | 1.645–1.681 | 1.671 | 1,936 |
| `text64k-RawSeries-warm` | 55.307 | 122.443 | 0.451 | 0.450–0.452 | 0.454 | 67,626 |
| `entropy64k-RawSeries-warm` | 173.836 | 253.800 | 0.685 | 0.677–0.695 | 0.684 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,670.906 | 8,489.800 | 0.786 | 0.782–0.787 | 0.667 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,759.989 | 8,408.664 | 0.805 | 0.803–0.807 | 0.796 | 6,760 |
| `ofs1-RawSeries-warm` | 12.773 | 5.548 | 2.302 | 2.296–2.314 | 2.274 | 5,728 |
| `ofs1-Blob-fresh` | 46.136 | 71.980 | 0.640 | 0.638–0.642 | 0.639 | 24,897 |
| `ofs8-RawSeries-warm` | 12.639 | 5.575 | 2.270 | 2.250–2.294 | 2.265 | 5,728 |
| `ofs8-Blob-fresh` | 65.609 | 75.579 | 0.868 | 0.865–0.876 | 0.867 | 29,657 |
| `mixed32-RawSeries-warm` | 12.733 | 5.790 | 2.201 | 2.197–2.244 | 2.177 | 5,728 |
| `tree10000-first-Find-fresh` | 1,285.212 | 1,475.222 | 0.871 | 0.839–0.875 | 0.911 | 863,340 |
| `tree10000-middle-Find-fresh` | 1,283.167 | 1,473.373 | 0.871 | 0.866–0.873 | 0.908 | 863,340 |
| `tree10000-MissingPath-warm` | 0.335 | 1,381.953 | <0.001 | <0.001 | <0.001 | 128 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–26.2 ns with Lokad.Git
and 29.9–30.5 ns with libgit2 across the two full runs. Two further runs
measured 24.7–26.0 ns and 29.8–30.4 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.0 and 27.9 µs with Lokad.Git and 28.5 and 28.6 µs with
libgit2. Two additional processes measured ratios of 0.978 and 1.306.
Four runs of that walk alone gave ratios of 0.988, 1.003, 0.992 and 1.008.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.527 and 0.511 at level 1, 0.573 and 0.563 at default
compression without delta search and 0.574 and 0.573 with delta search.

A missing name among ten references gave ratios of 1.069 and 1.091.
Two extra runs put it at 1.087 and 1.074. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 14.989 and 13.741 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 10.345 and 9.501 times libgit2's time on the linear graph
and 10.805 and 9.854 times on the merge graph. For the 100,000-commit
merge graph the ratios were 98.603 and 94.735.

The same runs measured 0.711 and 0.577 for the full topological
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
copy delivered 744 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.6 and 13.6 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 2.907 and 2.239.
Additional runs measured 2.896 and 2.247 for the spill and 0.403 and 0.350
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
| First report, 1 | 3,795.3 | 233.2 | 16.246 | 15.091–17.682 | 15.635 | 1,377,120 |
| Later updates, 7 | 179.4 | 185.6 | 0.976 | 0.931–0.998 | 0.945 | 51,841 |
| Unchanged tips, 56 | 91.4 | 108.1 | 0.847 | 0.833–0.861 | 0.833 | 20,264 |
| All updates including first, 8 | 630.8 | 191.2 | 3.383 | 3.095–3.500 | 3.254 | 217,501 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
15.6–16.9 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.965 and 0.950 on the default seed.
The held-out seed (731204) measured 0.957, 0.944, 0.956 and 0.943.

Twelve further repeats per seed put the first report at 3.74–3.97 ms
with Lokad.Git, or 15.4–17.5 times libgit2's time. Ratios were
0.924–0.977 for later updates and 0.829–0.849 for unchanged tips.

With default runtime settings and the held-out seed, .NET 11 took 14.1 ms
for the first request and averaged 233 µs across the seven later updates.
.NET 10 took 14.8 ms and 236 µs. Each runtime ran this sequence once.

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
| SHA-1 | 65,534 | 1.827 | 1.825 | 2,894,104 |
| SHA-1 | 65,535 | 1.042 | 1.050 | 2,894,152 |
| SHA-1 | 65,536 | 1.200 | 1.205 | 2,196,720 |
| SHA-256 | 65,534 | 1.736 | 1.752 | 3,681,528 |
| SHA-256 | 65,535 | 1.535 | 1.550 | 3,681,360 |
| SHA-256 | 65,536 | 1.647 | 1.643 | 2,983,944 |

Four further runs of 101 requests per size put the 65,536-object
medians at 1.180–1.202 ms for SHA-1 and 1.640–1.715 ms for SHA-256.
At 65,535 objects the SHA-256 median varied with the run length.
It was 2.517–2.540 ms across the longer runs. That difference also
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
| Start process and read a file | 159.057 | 160.303 | 43,856 |
| Confirm an ancestor | 2.627 | 2.632 | 3,366,688 |
| Rule out an unrelated root | 2.562 | 2.553 | 3,367,480 |
| Find both merge bases | 2.643 | 2.575 | 3,690,456 |
| Walk the symmetric difference | 2.648 | 2.632 | 4,092,424 |
| Read the first commit | 0.090 | 0.089 | 127,856 |
| Walk in time order | 2.561 | 2.564 | 3,447,240 |
| Walk in topological order | 2.589 | 2.586 | 3,771,384 |
| Walk to a shallow boundary | 1.384 | 1.399 | 1,891,136 |
| Stop at the first recursive file | 0.185 | 0.185 | 250,888 |
| Find the last shared file across 128 roots | 0.646 | 0.645 | 618,832 |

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
| Lightweight | Increasing, fresh | 1,960.3 | 1,955.2 | 1,541,000 |
| Lightweight | Increasing, warm | 1,445.1 | 1,402.6 | 972,248 |
| Lightweight | Skewed, fresh | 1,447.2 | 1,453.8 | 1,540,888 |
| Lightweight | Skewed, warm | 1,165.3 | 1,169.5 | 971,712 |
| Lightweight and two annotations | Increasing, fresh | 1,472.0 | 1,455.4 | 1,547,936 |
| Lightweight and two annotations | Increasing, warm | 1,148.5 | 1,158.9 | 972,600 |
| Lightweight and two annotations | Skewed, fresh | 1,418.7 | 1,451.5 | 1,547,792 |
| Lightweight and two annotations | Skewed, warm | 1,140.3 | 1,144.8 | 972,064 |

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
| SHA-1 | 1,000 | 0.63 | 0.62 | 329,040 | 0.59 | 0.60 | 328,984 |
| SHA-1 | 10,000 | 3.86 | 3.84 | 1,518,648 | 3.53 | 3.56 | 1,518,592 |
| SHA-1 | 20,000 | 7.75 | 8.07 | 2,844,560 | 7.10 | 7.08 | 2,844,504 |
| SHA-1 | 25,000 | 8.59 | 8.33 | 2,822,264 | 7.63 | 7.65 | 2,822,208 |
| SHA-1 | 100,000 | 32.96 | 32.67 | 10,696,968 | 29.83 | 31.35 | 10,696,912 |
| SHA-256 | 1,000 | 1.11 | 1.13 | 370,944 | 0.98 | 1.06 | 370,888 |
| SHA-256 | 10,000 | 9.13 | 9.19 | 1,884,552 | 8.84 | 8.88 | 1,884,496 |
| SHA-256 | 20,000 | 17.69 | 17.84 | 3,570,464 | 17.18 | 17.30 | 3,570,408 |
| SHA-256 | 25,000 | 20.67 | 20.88 | 3,777,664 | 20.22 | 21.45 | 3,777,608 |
| SHA-256 | 100,000 | 84.10 | 86.41 | 14,501,768 | 83.98 | 85.56 | 14,501,712 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 160.91 | 161.58 | 130,023,080 |
| SHA-256 | 168.96 | 164.61 | 138,862,744 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 177.46 and
172.60 ms over 13 full walks each. The first allocated 138,862,744 bytes per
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
| SHA-1 | Newest first | 3.67 | 3.56 | 1,518,648 | 3.33 | 3.38 | 1,518,592 |
| SHA-1 | Grouped by type | 3.91 | 3.45 | 1,518,648 | 3.54 | 3.59 | 1,518,592 |
| SHA-1 | Even and odd halves | 3.72 | 3.89 | 1,518,720 | 3.33 | 3.39 | 1,518,664 |
| SHA-1 | Shuffled | 3.64 | 3.53 | 1,518,720 | 3.34 | 3.38 | 1,518,664 |
| SHA-1 | Long fork | 3.50 | 3.85 | 1,516,832 | 3.13 | 3.18 | 1,516,776 |
| SHA-1 | Long fork in two packs | 4.06 | 3.99 | 2,339,896 | 3.93 | 3.77 | 2,339,800 |
| SHA-256 | Newest first | 8.63 | 8.71 | 1,884,552 | 8.37 | 8.65 | 1,884,496 |
| SHA-256 | Grouped by type | 9.20 | 8.71 | 1,884,552 | 8.37 | 8.39 | 1,884,496 |
| SHA-256 | Even and odd halves | 8.80 | 8.81 | 1,884,624 | 8.52 | 8.49 | 1,884,568 |
| SHA-256 | Shuffled | 9.14 | 9.28 | 1,884,624 | 8.86 | 8.88 | 1,884,568 |
| SHA-256 | Long fork | 9.33 | 9.09 | 1,882,496 | 8.75 | 8.75 | 1,882,440 |
| SHA-256 | Long fork in two packs | 9.24 | 9.28 | 2,706,208 | 8.91 | 8.90 | 2,706,112 |

For a two-parent merge, the reader checks the parents in the order
listed in the commit. It visits the sibling before following a
single-parent chain. This can keep short branches in the same 16 KiB
window while long branches still run depth first. When a request
crosses a nearby edge, the reader puts seven eighths of the remaining
space in the direction of travel. A distant jump can use a second
16 KiB window on the same handle. For distant jumps the reader normally
fetches just the entry if it fits. On packs up to 4 MiB, it switches
to a buffer for the whole pack after 32 consecutive distant window
refills plus one per 32 KiB of pack. A nearby refill resets the count.
The buffers return to the pool when the traversal changes packs or ends.

The table counts `pread64` calls and bytes returned for pack files in
one separate local Linux trace per SHA-1 request on .NET 11. The counts exclude
index files, fixture setup and the Git checks. They describe the bytes
returned by the OS. Physical disk traffic can differ. Each history has 10,000
commits unless stated otherwise.

| Layout | Pack reads | Bytes read |
| --- | ---: | ---: |
| Oldest first | 200 | 3,228,369 |
| Oldest first, 100,000 commits | 1,931 | 31,589,160 |
| Newest first | 198 | 3,202,428 |
| Grouped by type | 149 | 2,408,480 |
| Even and odd halves | 274 | 4,347,104 |
| Shuffled | 120 | 2,784,371 |
| Long fork | 194 | 3,121,599 |
| Long fork in two packs | 199 | 3,146,258 |
| Git repack with delta search | 476 | 4,361,731 |

Above 4 MiB a shuffled walk can still need one read per commit.
The first two rows straddle that cutoff. Each pair uses the same
objects and returns the same 100 IDs in Git order.

| SHA-1 commits | Pack bytes | Oldest first reads | Shuffled reads | Oldest first ms | Shuffled ms | Shuffled allocated B |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 15,200 | 4,164,005 | 300 | 257 | 6.06 | 6.81 | 2,207,584 |
| 15,400 | 4,219,271 | 304 | 15,348 | 6.14 | 9.89 | 2,239,376 |
| 25,000 | 6,869,712 | 488 | 24,951 | 9.19 | 16.78 | 2,822,344 |
| 100,000 | 27,577,627 | 1,931 | 99,947 | 39.32 | 80.74 | 10,697,544 |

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
Two independent repeats gave ratios of 9.954 and 9.725 for fixed
blocks, 24.279 and 23.765 for dynamic blocks and 27.142 and 26.857
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 3.62 | 3.52 | 1,518,648 |
| .NET 10 | SHA-1 | Dynamic | 11.45 | 11.41 | 1,518,648 |
| .NET 11 | SHA-1 | Fixed | 3.27 | 3.28 | 1,518,592 |
| .NET 11 | SHA-1 | Dynamic | 11.19 | 11.24 | 1,518,592 |
| .NET 10 | SHA-256 | Fixed | 8.53 | 8.51 | 1,884,552 |
| .NET 10 | SHA-256 | Dynamic | 17.90 | 17.75 | 1,884,776 |
| .NET 11 | SHA-256 | Fixed | 8.10 | 8.65 | 1,884,496 |
| .NET 11 | SHA-256 | Dynamic | 17.26 | 17.75 | 1,884,944 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
3.31 and 3.39 ms for fixed blocks, 11.42 and 11.53 ms for dynamic blocks.

Both layouts verify older ancestry before returning the range. On AVX2
processors the reader checks up to 16 SHA-1 commits at a time on the
calling thread. One long message extends the work for every commit
in its batch. To limit that cost, the reader groups payloads by size
(up to 300 bytes, 301–492, 493–1,003 and 1,004–2,283). It checks larger
commits individually.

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
codes up to six bits. It reads up to eight code lengths from one load.
When vector instructions are available, the reader groups symbols
by code length, checking 64 lengths at a time. Each extra lookup bit
doubles the table. Copying the existing entries into the upper half
keeps shorter codes valid for either value of that bit. Other encodings
go through the framework zlib reader.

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
prefix table. On local Linux the first range allocated 10.81 MB on
.NET 10 and 10.79 MB on .NET 11. Opening a fresh reader for the next
request allocated 10.70 MB on each. Shuffling that pack brought the
first request to 11.07 MB on .NET 11.

On the shuffled 10,000-commit pack, the first range rented a 4 MiB
buffer. On .NET 11 the first and third requests allocated 6.09 and
1.52 MB for SHA-1, and 6.39 and 1.88 MB for SHA-256. Peak process
working sets were 58.2 and 60.4 MiB respectively. With commits packed
oldest first, the peaks were 53.6 and 53.7 MiB. These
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

In the two full runs, Lokad.Git took about 326 ns per verified
commit on this graph. We divided the whole request time by 100,000.
That includes opening the repository and returning the results.

Separate local checks counted distinct IDs in the managed traversal
and in a libgit2 1.9.7 object database callback. The callback recorded
read requests and let the normal backend serve them. At 1,000, 10,000,
25,000 and 100,000 commits, libgit2 requested 106 distinct commits on
the merge graph and 107 on the linear graph. Each reader returned the
same 100 IDs in the same order as Git. The timed runs used neither
counter.

Verifying commit hashes accounted for 32% of sampled ancestry time
on the 100,000-commit graph. With Git's default compression and delta
search disabled, decompression took 71% of ancestry time, including
17% spent building Huffman tables.

| SHA-1 history | Requests | Commit hash checks | Decompression | Parent ID lookup | Header parsing | Pack buffer refills |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 100,000 commits, oldest first | 90 | 32% | 14% | 11% | 10% | 7% |
| 10,000 commits, shuffled | 440 | 37% | 14% | 9% | 9% | 3% |
| 10,000 commits, Git default compression | 310 | 13% | 71% | 2% | 4% | <1% |

These are shares of sampled thread time inside `CheckTwoDotRange` in
separate local Linux profiles with `dotnet-trace` on .NET 11. The
profiles include validation and warmup calls in addition to the listed
requests. Hash checks include preparing and flushing batches and checking
individual payloads. Parent lookup covers the primary pack's ancestry
index. The columns omit setup, including opening the index, and other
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
| SHA-1 | Fresh | 14,280.50 | 14,783.79 | 5,168,232 |
| SHA-1 | Identical | 2.88 | 2.94 | 552 |
| SHA-1 | Alternating | 21.18 | 21.50 | 76,176 |
| SHA-256 | Fresh | 19,681.59 | 19,661.42 | 5,591,072 |
| SHA-256 | Identical | 2.69 | 2.77 | 552 |
| SHA-256 | Alternating | 20.96 | 21.15 | 76,176 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.86 and 2.88 µs
for identical queries, 21.39 and 20.91 µs for alternating endpoints and
14.28 and 14.17 ms for fresh queries.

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
| libgit2, first parents | 23.47 | 23.34 | 11,128,976 |
| libgit2, all parents | 69.91 | 70.70 | 29,633,248 |
| libgit2, range of 243 commits | 48.89 | 49.18 | 6,130,392 |
| libgit2, 15,631 files | 19.47 | 20.87 | 13,881,656 |
| libgit2, 4,096 shuffled paths | 23.04 | 24.03 | 4,448,600 |
| libgit2, four blobs | 4.50 | 4.65 | 1,817,656 |
| GitHub Explore, first parents | 17.55 | 20.09 | 8,310,464 |
| GitHub Explore, all parents | 53.55 | 56.19 | 23,546,976 |
| GitHub Explore, range of 321 commits | 37.54 | 37.85 | 4,041,928 |
| GitHub Explore, 2,254 files | 6.00 | 6.17 | 4,417,912 |
| GitHub Explore, 2,254 shuffled paths | 3.57 | 3.53 | 1,544,448 |
| GitHub Explore, four blobs | 1.43 | 1.43 | 655,928 |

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
repeated 19 cases, including those near the limit or with wide spreads.
The warm first-parent walk was the only case to cross the limit.
Four more processes timed that walk alone.
Each release seed ran four times alongside the reader comparisons
and twelve more times separately.

Five load samples before and after each paired run showed at most
0.50% busy CPU time. During those comparisons the other three vCPUs
were at most 0.16% busy, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 10.246 and 9.359 for fixed blocks, 24.636 and 23.846
for dynamic blocks without delta search and 27.299 and 26.760 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
