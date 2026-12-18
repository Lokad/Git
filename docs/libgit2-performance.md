# Reader performance against libgit2

In **60 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs.

The largest gap was a two-dot range returning 100 commits from a
history of 100,000. It took 9.15 ms with Lokad.Git and 0.33 ms with
libgit2. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. The first object lookup loads and validates the entire
pack index for 300,000 objects.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 14.36 ms with Lokad.Git and 24.67 ms with libgit2.
Selecting the last 100 by two-dot range took 1.06 ms and 0.32 ms respectively.

Reference lookups accounted for 25 of the 50 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 6 | 3 two-dot ranges |
| References | 3 | 28 | All except the miss on 10 names and both cached lookups by commit ID |
| History | 6 | 17 | 11 two-dot ranges |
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
| Open loose repository | 16.923 | 28.783 | 0.589 | 0.588–0.592 | 0.587 | 6,792 |
| Open packed repository | 23.847 | 29.012 | 0.822 | 0.820–0.832 | 0.824 | 8,544 |
| Loose release, independent, warm | 34.021 | 34.775 | 0.976 | 0.951–0.980 | 0.968 | 8,600 |
| Packed release, independent, warm | 32.282 | 21.547 | 1.499 | 1.490–1.503 | 1.486 | 7,608 |
| Packed release, paired, warm | 21.353 | 21.634 | 0.987 | 0.975–0.992 | 0.979 | 6,496 |
| Short branch, 10,000 refs, warm | 47.346 | 8.836 | 5.363 | 5.335–5.399 | 5.189 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.200 | 28.592 | 0.980 | 0.957–0.999 | 0.991 | 376 |
| 1,000 commits, first-parent walk, fresh | 1,098.240 | 2,142.643 | 0.511 | 0.496–0.513 | 0.502 | 1,280,626 |
| Same IDs, Git level 1, fresh | 1,091.678 | 2,151.359 | 0.503 | 0.496–0.511 | 0.494 | 1,280,628 |
| Same IDs, Git default without deltas, fresh | 1,765.307 | 3,265.632 | 0.539 | 0.531–0.554 | 0.526 | 1,280,625 |
| Same IDs, Git default with delta search, fresh | 1,742.024 | 3,262.042 | 0.536 | 0.530–0.549 | 0.529 | 1,280,625 |
| 10,000 commits with merges, fresh | 14,360.789 | 24,671.240 | 0.580 | 0.574–0.600 | 0.532 | 14,119,944 |
| First 100 in time order, fresh | 1,046.500 | 23,596.840 | 0.044 | 0.044–0.045 | 0.042 | 1,479,428 |
| Full topological walk, fresh | 14,910.425 | 24,163.000 | 0.618 | 0.609–0.621 | 0.610 | 15,669,064 |
| Range of 100, 1,000 commits with merges, fresh | 215.901 | 317.604 | 0.680 | 0.668–0.701 | 0.670 | 312,984 |
| Range of 100, 10,000 commits with merges, fresh | 1,064.818 | 321.760 | 3.304 | 3.273–3.390 | 3.124 | 1,499,378 |
| Range of 100, 20,000 commits with merges, fresh | 1,280.034 | 337.685 | 3.778 | 3.704–5.833 | 5.535 | 2,821,667 |
| Range of 100, 25,000 commits with merges, fresh | 2,102.830 | 324.155 | 6.486 | 6.429–6.520 | 6.119 | 2,797,275 |
| Range of 100, 100,000 commits with merges, fresh | 9,147.680 | 331.951 | 27.390 | 26.904–28.284 | 26.994 | 10,643,970 |
| Range of 100, 10,000 commits, newest first, fresh | 729.140 | 321.453 | 2.268 | 2.263–2.317 | 3.087 | 1,499,379 |
| Range of 100, 10,000 commits, grouped by type, fresh | 730.367 | 325.564 | 2.244 | 2.229–2.273 | 3.062 | 1,499,379 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 831.145 | 326.904 | 2.549 | 2.531–2.601 | 3.412 | 1,499,380 |
| Range of 100, 10,000 commits, shuffled, fresh | 846.956 | 334.831 | 2.513 | 2.457–2.559 | 3.295 | 1,499,380 |
| Range of 100, 10,000 commits, long fork, fresh | 735.588 | 328.676 | 2.240 | 2.224–2.273 | 3.092 | 1,498,500 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 460.508 | 351.589 | 1.311 | 1.296–1.322 | 1.951 | 838,410 |
| Range of 100, 10,000 commits, Git level 1, fresh | 745.927 | 334.920 | 2.223 | 2.214–2.243 | 2.108 | 1,499,379 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 828.439 | 462.206 | 1.784 | 1.779–1.838 | 1.691 | 1,499,378 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 949.312 | 529.944 | 1.788 | 1.774–1.814 | 1.664 | 1,607,955 |
| 64 raw reads across 64 packs, warm | 1,443.751 | 688.106 | 2.098 | 2.076–2.128 | 2.078 | 235,523 |
| Absent ID in 64 packs, warm | 150.955 | 64.991 | 2.322 | 2.312–2.327 | 2.293 | 1,936 |
| Path 32 directories deep, fresh | 108.368 | 107.012 | 1.014 | 1.010–1.022 | 1.008 | 167,516 |
| Last of 10,000 files, fresh | 1,307.617 | 1,480.834 | 0.882 | 0.875–0.923 | 0.911 | 863,344 |
| 3,000 shuffled paths, warm | 1,626.543 | 4,201,272.700 | <0.001 | <0.001 | <0.001 | 984,000 |
| Equal roots, warm | 0.054 | 3,167.497 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,224.330 | 3,225.678 | 0.380 | 0.377–0.385 | 0.377 | 22,352 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,025.254 | 3,882.323 | 0.521 | 0.514–0.523 | 0.455 | 2,700,752 |
| 4 KiB packed blob, warm | 0.172 | 7.333 | 0.023 | 0.023–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.029 | 71.275 | 0.590 | 0.588–0.592 | 0.588 | 19,360 |
| 8 MiB loose blob, warm | 19,878.083 | 23,072.000 | 0.864 | 0.857–0.879 | 0.873 | 10,192 |
| 512 KiB text, verified, warm | 511.682 | 1,083.150 | 0.473 | 0.470–0.476 | 0.350 | 526,451 |
| 512 KiB random bytes, verified, warm | 1,384.685 | 2,073.153 | 0.669 | 0.667–0.689 | 0.632 | 526,451 |
| 64 MiB text, verified, warm | 85,928.600 | 171,497.900 | 0.499 | 0.487–0.506 | 0.496 | 2,640 |
| 32 mixed deltas, fresh | 130.297 | 86.962 | 1.498 | 1.477–1.507 | 1.491 | 45,833 |
| 8 mixed deltas, 256 KiB, verified, warm | 34.927 | 345.134 | 0.101 | 0.099–0.101 | 0.087 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 34.728 | 346.916 | 0.100 | 0.100–0.101 | 0.087 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 49.477 | 349.221 | 0.142 | 0.141–0.142 | 0.128 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,703.844 | 4,723.708 | 2.898 | 2.891–3.029 | 2.243 | 37,688 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.832 | 0.829–0.835 | 0.840 | 0 |
| `loose-Diff-warm` | 1.215 | 6.198 | 0.195 | 0.191–0.198 | 0.195 | 1,952 |
| `loose-Release-fresh` | 131.164 | 143.516 | 0.914 | 0.909–0.916 | 0.910 | 69,937 |
| `loose-ReleasePair-warm` | 28.605 | 35.002 | 0.819 | 0.798–0.824 | 0.807 | 7,416 |
| `loose-ReleasePair-fresh` | 125.576 | 143.828 | 0.873 | 0.865–0.875 | 0.872 | 68,753 |
| `packed-Commit-warm` | 0.028 | 0.030 | 0.934 | 0.926–0.941 | 0.828 | 0 |
| `packed-Diff-warm` | 1.202 | 6.152 | 0.195 | 0.195–0.196 | 0.193 | 1,952 |
| `packed-Release-fresh` | 89.005 | 113.103 | 0.785 | 0.762–0.806 | 0.779 | 30,153 |
| `packed-ReleasePair-fresh` | 77.552 | 112.863 | 0.693 | 0.673–0.707 | 0.679 | 29,041 |
| `wide-Find-warm` | 0.086 | 120.544 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.101 | 1.094 | 0.093 | 0.092–0.094 | 0.092 | 0 |
| `history-Diff-warm` | 121.108 | 298.969 | 0.406 | 0.405–0.408 | 0.396 | 1,328 |
| `wide-Find-fresh` | 184.536 | 197.080 | 0.937 | 0.926–0.942 | 0.933 | 183,069 |
| `history-Diff-fresh` | 382.764 | 422.864 | 0.904 | 0.881–0.911 | 0.893 | 224,758 |
| `Loose4MiB-Blob-warm` | 9,725.325 | 11,232.373 | 0.864 | 0.846–0.867 | 0.864 | 6,072 |
| `Delta32x4KiB-Blob-warm` | 0.173 | 5.843 | 0.030 | 0.030–0.030 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.628 | 84.779 | 0.868 | 0.858–0.871 | 0.863 | 47,569 |
| `refs10-branch-Reference-warm` | 14.779 | 8.307 | 1.779 | 1.776–1.781 | 1.762 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.635 | 8.505 | 1.838 | 1.825–1.848 | 1.804 | 3,168 |
| `refs10-tag-Reference-warm` | 14.750 | 5.565 | 2.650 | 2.637–2.656 | 2.614 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.574 | 5.809 | 2.682 | 2.676–2.696 | 2.641 | 3,072 |
| `refs10-full-branch-Reference-warm` | 10.250 | 2.829 | 3.626 | 3.605–3.715 | 3.572 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.187 | 3.053 | 3.648 | 3.612–3.811 | 3.617 | 2,000 |
| `refs10-full-tag-Reference-warm` | 10.456 | 2.877 | 3.610 | 3.595–3.757 | 3.551 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.110 | 3.084 | 3.604 | 3.570–3.612 | 3.559 | 1,960 |
| `refs10-override-Reference-warm` | 21.091 | 10.470 | 2.014 | 1.994–2.029 | 2.001 | 2,976 |
| `refs10-override-Resolve-warm` | 21.875 | 10.796 | 2.029 | 1.990–2.053 | 2.065 | 3,592 |
| `refs10-miss-Reference-warm` | 14.985 | 13.729 | 1.095 | 1.053–1.109 | 1.072 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.825 | 0.822–0.828 | 0.821 | 0 |
| `refs10-Endpoints-warm` | 30.465 | 14.646 | 2.072 | 2.029–2.114 | 2.035 | 5,160 |
| `refs10-EndpointPair-warm` | 18.908 | 14.774 | 1.293 | 1.259–1.313 | 1.282 | 4,048 |
| `refs10000-branch-Resolve-warm` | 50.379 | 9.124 | 5.479 | 5.369–5.585 | 5.241 | 3,168 |
| `refs10000-tag-Reference-warm` | 49.085 | 5.964 | 8.121 | 8.044–8.318 | 7.712 | 2,488 |
| `refs10000-tag-Resolve-warm` | 49.746 | 6.153 | 8.066 | 7.997–8.394 | 7.677 | 3,072 |
| `refs10000-full-branch-Reference-warm` | 10.533 | 3.019 | 3.519 | 3.438–3.539 | 3.491 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 11.352 | 3.210 | 3.542 | 3.489–3.603 | 3.511 | 2,000 |
| `refs10000-full-tag-Reference-warm` | 10.459 | 3.010 | 3.478 | 3.468–3.536 | 3.426 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 11.302 | 3.217 | 3.515 | 3.500–3.532 | 3.462 | 1,960 |
| `refs10000-override-Reference-warm` | 53.124 | 10.758 | 4.939 | 4.909–4.997 | 4.835 | 2,976 |
| `refs10000-override-Resolve-warm` | 54.485 | 10.918 | 4.986 | 4.910–5.057 | 4.860 | 3,592 |
| `refs10000-miss-Reference-warm` | 47.590 | 14.366 | 3.309 | 3.238–3.363 | 3.169 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.853 | 0.851–0.857 | 0.825 | 0 |
| `refs10000-Endpoints-warm` | 95.262 | 15.169 | 6.275 | 6.199–6.436 | 6.089 | 5,160 |
| `refs10000-EndpointPair-warm` | 51.633 | 15.136 | 3.402 | 3.392–3.556 | 3.309 | 4,048 |
| `linear10000-History-fresh` | 14,165.237 | 24,160.320 | 0.586 | 0.579–0.596 | 0.531 | 14,031,944 |
| `linear10000-100-History-fresh` | 1,040.704 | 23,207.340 | 0.045 | 0.045–0.045 | 0.043 | 1,478,546 |
| `linear10000-Range-fresh` | 1,053.711 | 321.976 | 3.269 | 3.258–3.288 | 3.117 | 1,498,413 |
| `packs1-RawSeries-warm` | 1,436.397 | 555.874 | 2.581 | 2.511–2.588 | 2.547 | 235,523 |
| `packs1-Missing-warm` | 10.134 | 9.989 | 1.022 | 1.011–1.025 | 1.040 | 1,936 |
| `packs8-RawSeries-warm` | 1,418.294 | 573.397 | 2.473 | 2.466–2.479 | 2.467 | 235,523 |
| `packs8-Missing-warm` | 25.659 | 15.241 | 1.683 | 1.677–1.730 | 1.682 | 1,936 |
| `text64k-RawSeries-warm` | 55.391 | 123.064 | 0.451 | 0.447–0.451 | 0.451 | 67,626 |
| `entropy64k-RawSeries-warm` | 174.630 | 254.282 | 0.686 | 0.681–0.692 | 0.683 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,664.083 | 8,461.421 | 0.788 | 0.787–0.791 | 0.670 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,743.783 | 8,420.686 | 0.801 | 0.799–0.825 | 0.798 | 6,760 |
| `ofs1-RawSeries-warm` | 12.808 | 5.544 | 2.308 | 2.296–2.314 | 2.242 | 5,728 |
| `ofs1-Blob-fresh` | 46.419 | 72.088 | 0.644 | 0.641–0.660 | 0.633 | 24,897 |
| `ofs8-RawSeries-warm` | 12.743 | 5.628 | 2.267 | 2.234–2.289 | 2.234 | 5,728 |
| `ofs8-Blob-fresh` | 65.600 | 75.551 | 0.868 | 0.857–0.871 | 0.863 | 29,657 |
| `mixed32-RawSeries-warm` | 12.875 | 5.814 | 2.217 | 2.197–2.230 | 2.192 | 5,728 |
| `tree10000-first-Find-fresh` | 1,297.496 | 1,486.562 | 0.872 | 0.862–0.875 | 0.910 | 863,342 |
| `tree10000-middle-Find-fresh` | 1,301.743 | 1,485.980 | 0.874 | 0.870–0.882 | 0.914 | 863,342 |
| `tree10000-MissingPath-warm` | 0.350 | 1,385.563 | <0.001 | <0.001 | <0.001 | 128 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 25.0–27.9 ns with Lokad.Git
and 29.8–30.7 ns with libgit2 across the two full runs. Two further runs
measured 24.8–25.8 ns and 29.8–30.8 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.2 and 28.5 µs with Lokad.Git and 28.6 and 28.6 µs with
libgit2. Two additional processes measured ratios of 0.991 and 0.992.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.491 and 0.494 at level 1, 0.522 and 0.529 at default
compression without delta search and 0.524 and 0.534 with delta search.

A missing name among ten references gave ratios of 1.095 and 1.072.
Two extra runs put it at 1.082 and 1.080. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 3.513 and 3.518 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 3.236 and 3.030 times libgit2's time on the linear graph
and 3.225 and 3.050 times on the merge graph. For the 100,000-commit
merge graph the ratios were 27.598 and 26.692.

The same runs measured 0.585 and 0.556 for the full topological
walk on the merge graph. The first 100 commits in time order
gave ratios of 0.044 and 0.041.

In the separate 27-case repeats, the ratio for 100,000 commits
was 27.655 and 19.467. Lokad.Git took 6.55–9.22 ms across those two processes
and allocated about 10.64 MB per query. The 20,000-commit case also
varied, with ratios of 5.665 and 3.354. Both stayed above the target.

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
The depth-eight spill took 13.7 and 13.6 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 2.898 and 2.243.
Additional runs measured 2.923 and 2.233 for the spill and 0.473 and 0.347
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
| First report, 1 | 1,081.8 | 236.5 | 4.592 | 4.153–7.497 | 4.728 | 1,370,504 |
| Later updates, 7 | 177.7 | 183.7 | 0.975 | 0.926–1.000 | 0.962 | 51,865 |
| Unchanged tips, 56 | 90.8 | 108.5 | 0.835 | 0.825–0.856 | 0.833 | 20,264 |
| All updates including first, 8 | 289.0 | 190.6 | 1.566 | 1.463–1.981 | 1.503 | 216,695 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.74–4.79 on first reports,
0.956–1.659 on later updates and 0.832–0.841 on unchanged requests.

Four more repeats per seed put the first report at 0.17–1.11 ms with
Lokad.Git, or 0.71–4.80 times libgit2's time. Ratios were 0.939–1.650
for later updates and 0.821–0.844 for unchanged tips.

Pack discovery order matters here. One report opens a pack index
for the older 10,000 commits and allocates about 1.37 MB. With seed
1729 this happened on the first report (1078–1091 µs). With seed
731204 the first report took 169–172 µs and the cost fell on the
next update (1076–1119 µs). Across all eight updates, including the
first, the ratios were 1.494–1.566.

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 368 µs across the seven later updates.
.NET 10 took 0.3 ms and 303 µs. Each runtime ran this sequence once.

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
and 75,000 objects in one pack. The default walk stops at the excluded tip. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.35 | 0.35 | 312,992 | 0.34 | 0.35 | 312,920 |
| SHA-1 | 10,000 | 1.05 | 1.10 | 1,499,216 | 1.05 | 1.06 | 1,499,144 |
| SHA-1 | 20,000 | 1.14 | 1.10 | 2,821,384 | 1.10 | 1.11 | 2,821,312 |
| SHA-1 | 25,000 | 1.56 | 1.59 | 2,796,992 | 1.56 | 1.58 | 2,797,144 |
| SHA-1 | 100,000 | 8.92 | 8.42 | 10,643,792 | 8.22 | 8.35 | 10,643,720 |
| SHA-256 | 1,000 | 0.38 | 0.38 | 355,136 | 0.38 | 0.39 | 355,064 |
| SHA-256 | 10,000 | 1.13 | 1.15 | 1,865,808 | 1.14 | 1.12 | 1,865,736 |
| SHA-256 | 20,000 | 1.57 | 1.57 | 3,547,528 | 1.52 | 1.53 | 3,547,456 |
| SHA-256 | 25,000 | 2.16 | 2.23 | 3,753,304 | 2.26 | 2.17 | 3,753,232 |
| SHA-256 | 100,000 | 13.10 | 11.96 | 14,448,832 | 12.62 | 12.34 | 14,448,760 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 153.79 | 153.08 | 130,023,080 |
| SHA-256 | 167.75 | 166.19 | 138,862,744 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 170.94 and
171.08 ms over 13 full walks each. The first allocated 138,862,744 bytes per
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
| SHA-1 | Newest first | 0.65 | 0.98 | 1,499,216 | 0.65 | 1.02 | 1,499,144 |
| SHA-1 | Grouped by type | 1.05 | 1.08 | 1,499,216 | 1.05 | 1.08 | 1,499,144 |
| SHA-1 | Even and odd halves | 0.75 | 0.75 | 1,499,216 | 0.78 | 0.84 | 1,499,144 |
| SHA-1 | Shuffled | 1.14 | 0.79 | 1,499,216 | 1.00 | 1.24 | 1,499,144 |
| SHA-1 | Long fork | 1.08 | 1.07 | 1,498,336 | 1.09 | 1.07 | 1,498,264 |
| SHA-1 | Long fork in two packs | 0.42 | 0.41 | 838,336 | 0.44 | 0.41 | 838,264 |
| SHA-256 | Newest first | 1.46 | 1.42 | 1,865,360 | 0.89 | 1.39 | 1,865,288 |
| SHA-256 | Grouped by type | 0.89 | 1.39 | 1,865,360 | 0.86 | 1.42 | 1,865,288 |
| SHA-256 | Even and odd halves | 0.99 | 0.96 | 1,865,360 | 0.97 | 1.02 | 1,865,288 |
| SHA-256 | Shuffled | 1.00 | 0.97 | 1,865,360 | 0.97 | 1.01 | 1,865,288 |
| SHA-256 | Long fork | 1.41 | 1.44 | 1,864,240 | 0.87 | 1.39 | 1,864,168 |
| SHA-256 | Long fork in two packs | 0.53 | 0.55 | 1,024,240 | 0.53 | 0.63 | 1,024,168 |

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
Two independent repeats gave ratios of 2.783 and 2.029 for fixed
blocks, 2.151 and 1.639 for dynamic blocks and 2.115 and 1.604
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.71 | 0.71 | 1,499,216 |
| .NET 10 | SHA-1 | Dynamic | 0.74 | 0.72 | 1,499,216 |
| .NET 11 | SHA-1 | Fixed | 0.68 | 0.68 | 1,499,144 |
| .NET 11 | SHA-1 | Dynamic | 0.79 | 0.80 | 1,499,144 |
| .NET 10 | SHA-256 | Fixed | 0.85 | 0.86 | 1,865,360 |
| .NET 10 | SHA-256 | Dynamic | 1.07 | 1.08 | 1,865,808 |
| .NET 11 | SHA-256 | Fixed | 0.82 | 0.83 | 1,865,288 |
| .NET 11 | SHA-256 | Dynamic | 1.08 | 1.08 | 1,865,736 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
0.64 and 0.68 ms for fixed blocks, 0.71 and 0.72 ms for dynamic blocks.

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
tip. The full walk took 27.70–27.74 ms, or 277 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran the ten cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 27.390 | 26.994 | 84.084 | 82.383 | 10,697,141 |
| `compression-standard-Range-fresh` | 1.788 | 1.664 | 24.978 | 25.035 | 5,168,511 |
| `compression-default-Range-fresh` | 1.784 | 1.691 | 21.962 | 21.858 | 1,518,859 |
| `merge25000-Range-fresh` | 6.486 | 6.119 | 20.078 | 19.127 | 2,822,359 |
| `merge20000-Range-fresh` | 3.778 | 5.535 | 17.026 | 16.955 | 2,844,875 |
| `refs10000-full-branch-Reference-warm` | 3.519 | 3.491 | 13.192 | 14.051 | 1,360 |
| `refs10000-full-tag-Reference-warm` | 3.478 | 3.426 | 13.115 | 13.886 | 1,344 |
| `refs10000-full-branch-Resolve-warm` | 3.542 | 3.511 | 12.692 | 13.604 | 2,000 |
| `refs10000-full-tag-Resolve-warm` | 3.515 | 3.462 | 12.523 | 13.369 | 1,960 |
| `compression-level1-Range-fresh` | 2.223 | 2.108 | 8.563 | 8.513 | 1,518,853 |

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
| SHA-1 | Fresh | 817.17 | 805.11 | 1,607,720 |
| SHA-1 | Identical | 3.07 | 2.82 | 552 |
| SHA-1 | Alternating | 21.55 | 21.66 | 76,200 |
| SHA-256 | Fresh | 1,185.81 | 1,188.18 | 1,967,872 |
| SHA-256 | Identical | 2.79 | 2.78 | 552 |
| SHA-256 | Alternating | 21.14 | 21.23 | 76,200 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.85 and 2.84 µs
for identical queries, 47.63 and 48.05 µs for alternating endpoints and
1.16 and 1.16 ms for fresh queries.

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
| libgit2, first parents | 23.48 | 23.19 | 11,128,976 |
| libgit2, all parents | 66.28 | 69.18 | 29,633,024 |
| libgit2, range of 243 commits | 46.18 | 45.81 | 6,194,664 |
| libgit2, 15,631 files | 17.11 | 16.86 | 13,881,656 |
| libgit2, 4,096 shuffled paths | 25.75 | 22.04 | 4,448,600 |
| libgit2, four blobs | 5.13 | 5.38 | 1,817,656 |
| GitHub Explore, first parents | 19.20 | 19.07 | 8,310,240 |
| GitHub Explore, all parents | 53.85 | 54.43 | 23,547,200 |
| GitHub Explore, range of 321 commits | 36.45 | 36.42 | 4,117,088 |
| GitHub Explore, 2,254 files | 6.18 | 5.98 | 4,417,912 |
| GitHub Explore, 2,254 shuffled paths | 3.51 | 3.57 | 1,544,448 |
| GitHub Explore, four blobs | 1.44 | 1.44 | 655,928 |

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

- A warm lookup by full reference name can check one record in a
  packed table larger than 4 KiB. It searches the validated snapshot
  for the expected byte location and compares the current record on
  a newly opened handle, including the peeled ID and line boundaries.
  A moved or changed record triggers a table check. Short names,
  pairs, enumeration and full verification check the whole table.
  This detects same-size updates even with preserved timestamps.
  If only direct IDs changed, the reader reuses verified names and
  copies the lookup table. Other edits require a full parse.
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
repeated 27 cases, including those near the limit or with wide spreads.
All 27 stayed on the same side of the limit in both repeats.
Each release seed ran four times alongside the reader comparisons
and four more times separately.

Five load samples before and after each paired run showed at most
0.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.10% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 2.790 and 2.759 for fixed blocks, 2.175 and 2.141
for dynamic blocks without delta search and 2.141 and 2.023 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
