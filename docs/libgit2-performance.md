# Reader performance against libgit2

In **96 of 138 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs.

All 15 short ranges ran faster than libgit2. The largest gap was a
lookup of `refs/tags/release/2026/v1` among 10,000 packed references
with all loose parent directories present. It took
2.543 and 2.499 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30 ms and libgit2 took 0.33 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 14.19 ms with Lokad.Git and 24.55 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.32 ms respectively.

Reference lookups accounted for 39 of the 42 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 28 | 28 | None |
| Git repacks | 6 | 6 | None |
| References | 17 | 56 | All 22 full-name cases, 9 short tag cases, 2 short branch cases, 4 loose overrides and 2 independent endpoint lookups. |
| History | 17 | 17 | None |
| Storage | 6 | 6 | None |
| Trees | 8 | 8 | None |
| Blobs | 14 | 17 | Repeated raw reads of the three 4 KiB chains |

Each case carries the same weight. The 56 reference cases include
lookups, resolution and endpoint reads. The overall success rate
depends on this mix. The moving release report is measured separately.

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
| Open loose repository | 17.094 | 28.875 | 0.593 | 0.591–0.605 | 0.585 | 6,784 |
| Open packed repository | 23.872 | 28.905 | 0.826 | 0.824–0.829 | 0.825 | 8,568 |
| Loose release, independent, warm | 31.518 | 34.917 | 0.901 | 0.899–0.904 | 0.891 | 3,472 |
| Packed release, independent, warm | 22.177 | 21.697 | 1.023 | 1.016–1.033 | 1.024 | 2,464 |
| Packed release, paired, warm | 15.512 | 21.492 | 0.722 | 0.720–0.726 | 0.722 | 2,464 |
| Short branch, 10,000 refs, warm | 9.517 | 8.665 | 1.097 | 1.096–1.104 | 1.083 | 0 |
| 1,000 commits, first-parent walk, warm | 28.193 | 28.569 | 0.981 | 0.974–1.018 | 0.986 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,061.379 | 2,132.761 | 0.498 | 0.495–0.501 | 0.498 | 1,280,715 |
| Same IDs, Git level 1, fresh | 1,056.921 | 2,135.280 | 0.494 | 0.487–0.497 | 0.492 | 1,280,715 |
| Same IDs, Git default without deltas, fresh | 1,725.880 | 3,245.324 | 0.530 | 0.528–0.540 | 0.531 | 1,280,712 |
| Same IDs, Git default with delta search, fresh | 1,715.460 | 3,241.851 | 0.531 | 0.525–0.532 | 0.534 | 1,280,712 |
| 10,000 commits with merges, fresh | 14,185.578 | 24,553.960 | 0.578 | 0.569–0.611 | 0.575 | 14,119,832 |
| First 100 in time order, fresh | 678.419 | 23,599.760 | 0.029 | 0.028–0.029 | 0.039 | 1,479,473 |
| Full topological walk, fresh | 14,891.163 | 24,236.340 | 0.614 | 0.592–0.622 | 0.565 | 15,669,012 |
| Range of 100, 1,000 commits with merges, fresh | 162.806 | 317.189 | 0.513 | 0.511–0.516 | 0.513 | 178,802 |
| Range of 100, 10,000 commits with merges, fresh | 178.599 | 321.937 | 0.555 | 0.550–0.556 | 0.549 | 177,026 |
| Range of 100, 20,000 commits with merges, fresh | 255.690 | 335.015 | 0.764 | 0.756–0.800 | 0.755 | 179,194 |
| Range of 100, 25,000 commits with merges, fresh | 255.498 | 322.556 | 0.794 | 0.778–0.809 | 0.787 | 180,106 |
| Range of 100, 100,000 commits with merges, fresh | 300.076 | 329.727 | 0.913 | 0.906–0.928 | 0.899 | 179,778 |
| Range of 100, 10,000 commits, newest first, fresh | 178.876 | 320.318 | 0.559 | 0.554–0.566 | 0.558 | 177,026 |
| Range of 100, 10,000 commits, grouped by type, fresh | 178.114 | 323.232 | 0.551 | 0.545–0.552 | 0.550 | 177,026 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 257.722 | 322.748 | 0.800 | 0.795–0.806 | 0.788 | 177,026 |
| Range of 100, 10,000 commits, shuffled, fresh | 261.213 | 330.627 | 0.789 | 0.771–0.797 | 0.773 | 177,026 |
| Range of 100, 10,000 commits, long fork, fresh | 178.633 | 325.935 | 0.547 | 0.542–0.552 | 0.545 | 176,146 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 169.814 | 351.967 | 0.482 | 0.479–0.484 | 0.483 | 176,146 |
| Range of 100, 10,000 commits, Git level 1, fresh | 181.064 | 332.116 | 0.545 | 0.539–0.560 | 0.544 | 177,026 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 252.992 | 459.951 | 0.549 | 0.547–0.553 | 0.544 | 177,026 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 372.411 | 529.943 | 0.704 | 0.699–0.712 | 0.693 | 326,484 |
| 64 raw reads across 64 packs, warm | 606.707 | 688.590 | 0.882 | 0.879–0.885 | 0.895 | 169,474 |
| Absent ID in 64 packs, warm | 58.775 | 65.195 | 0.901 | 0.896–0.910 | 0.903 | 1,960 |
| Path 32 directories deep, fresh | 107.841 | 105.063 | 1.027 | 0.990–1.046 | 1.021 | 167,604 |
| Last of 10,000 files, fresh | 1,256.925 | 1,479.075 | 0.849 | 0.828–0.854 | 0.914 | 863,404 |
| 3,000 shuffled paths, warm | 1,608.045 | 4,164,411.900 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.050 | 3,166.771 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,210.543 | 3,181.405 | 0.380 | 0.380–0.381 | 0.383 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,009.056 | 3,858.810 | 0.520 | 0.512–0.522 | 0.456 | 2,700,760 |
| 4 KiB packed blob, warm | 0.172 | 7.236 | 0.024 | 0.024–0.024 | 0.027 | 4,184 |
| 4 KiB packed blob, fresh | 42.548 | 71.384 | 0.595 | 0.592–0.623 | 0.599 | 19,448 |
| 8 MiB loose blob, warm | 19,817.117 | 22,680.340 | 0.875 | 0.859–0.883 | 0.874 | 10,200 |
| 512 KiB text, verified, warm | 444.881 | 1,082.841 | 0.411 | 0.409–0.414 | 0.345 | 525,114 |
| 512 KiB random bytes, verified, warm | 1,377.838 | 2,069.791 | 0.665 | 0.653–0.669 | 0.629 | 525,115 |
| 64 MiB text, verified, warm | 86,269.900 | 170,936.000 | 0.504 | 0.501–0.507 | 0.501 | 1,304 |
| 32 mixed deltas, fresh | 71.216 | 85.754 | 0.829 | 0.811–0.833 | 0.785 | 38,345 |
| 8 mixed deltas, 256 KiB, verified, warm | 30.124 | 345.037 | 0.087 | 0.087–0.087 | 0.074 | 262,459 |
| 50 mixed deltas, 256 KiB text, verified, warm | 29.837 | 345.455 | 0.086 | 0.086–0.087 | 0.073 | 262,467 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 44.924 | 348.650 | 0.129 | 0.128–0.129 | 0.115 | 262,459 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,521.715 | 4,681.958 | 0.538 | 0.538–0.552 | 0.414 | 1,168 |

<details>
<summary>All 67 remaining paired measurements</summary>

Use these case names with `--suite all --filter` in the
[paired runner](../benchmarks/libgit2/README.md#select-and-check-cases).
`Reference` returns the direct ID. `Resolve` follows a tag to its commit.
`Endpoints` uses independent calls and `EndpointPair` shares a snapshot.
`RawSeries` across packs copies 64 objects. In the blob and delta cases
it verifies and copies one object.

| Case | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `loose-Commit-warm` | 0.025 | 0.030 | 0.836 | 0.835–0.839 | 0.820 | 0 |
| `loose-Diff-warm` | 1.181 | 6.082 | 0.194 | 0.193–0.195 | 0.189 | 1,960 |
| `loose-Release-fresh` | 130.508 | 144.047 | 0.906 | 0.903–0.910 | 0.908 | 69,609 |
| `loose-ReleasePair-warm` | 26.037 | 34.856 | 0.748 | 0.745–0.750 | 0.746 | 3,152 |
| `loose-ReleasePair-fresh` | 125.183 | 145.681 | 0.859 | 0.856–0.865 | 0.871 | 69,249 |
| `packed-Commit-warm` | 0.027 | 0.030 | 0.904 | 0.902–0.912 | 0.835 | 0 |
| `packed-Diff-warm` | 1.182 | 6.106 | 0.194 | 0.193–0.196 | 0.190 | 1,960 |
| `packed-Release-fresh` | 86.906 | 110.485 | 0.787 | 0.779–0.788 | 0.778 | 30,217 |
| `packed-ReleasePair-fresh` | 76.049 | 110.278 | 0.690 | 0.688–0.692 | 0.680 | 29,929 |
| `wide-Find-warm` | 0.087 | 120.158 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.102 | 1.098 | 0.093 | 0.092–0.093 | 0.093 | 0 |
| `history-Diff-warm` | 120.930 | 298.321 | 0.405 | 0.405–0.406 | 0.400 | 1,336 |
| `wide-Find-fresh` | 184.231 | 195.879 | 0.942 | 0.936–0.943 | 0.927 | 183,157 |
| `history-Diff-fresh` | 381.607 | 419.339 | 0.910 | 0.903–0.913 | 0.897 | 224,894 |
| `Loose4MiB-Blob-warm` | 9,724.075 | 11,219.382 | 0.867 | 0.863–0.876 | 0.861 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.173 | 5.826 | 0.030 | 0.030–0.030 | 0.033 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 68.325 | 83.743 | 0.816 | 0.812–0.822 | 0.777 | 37,897 |
| `refs10-branch-Reference-warm` | 9.480 | 8.289 | 1.143 | 1.136–1.145 | 1.138 | 0 |
| `refs10-branch-Resolve-warm` | 9.496 | 8.507 | 1.116 | 1.106–1.118 | 1.108 | 0 |
| `refs10-tag-Reference-warm` | 9.448 | 5.543 | 1.705 | 1.700–1.709 | 1.702 | 0 |
| `refs10-tag-Resolve-warm` | 9.476 | 5.749 | 1.648 | 1.644–1.649 | 1.645 | 0 |
| `refs10-full-branch-Reference-warm` | 5.816 | 2.826 | 2.059 | 2.048–2.081 | 2.025 | 0 |
| `refs10-full-branch-Resolve-warm` | 5.881 | 3.038 | 1.937 | 1.927–1.938 | 1.908 | 0 |
| `refs10-full-tag-Reference-warm` | 5.878 | 2.842 | 2.069 | 2.064–2.078 | 2.026 | 0 |
| `refs10-full-tag-Resolve-warm` | 5.987 | 3.127 | 1.915 | 1.900–1.919 | 1.904 | 0 |
| `refs10-override-Reference-warm` | 15.877 | 10.528 | 1.509 | 1.497–1.522 | 1.495 | 56 |
| `refs10-override-Resolve-warm` | 15.796 | 10.609 | 1.488 | 1.480–1.514 | 1.477 | 56 |
| `refs10-miss-Reference-warm` | 9.491 | 13.678 | 0.694 | 0.693–0.696 | 0.689 | 0 |
| `refs10-Commit-warm` | 0.028 | 0.030 | 0.942 | 0.942–0.943 | 0.833 | 0 |
| `refs10-Endpoints-warm` | 19.321 | 14.461 | 1.336 | 1.310–1.338 | 1.337 | 0 |
| `refs10-EndpointPair-warm` | 13.108 | 14.602 | 0.897 | 0.895–0.898 | 0.896 | 0 |
| `refs10000-branch-Resolve-warm` | 9.581 | 8.917 | 1.079 | 1.070–1.126 | 1.067 | 0 |
| `refs10000-tag-Reference-warm` | 9.594 | 5.857 | 1.637 | 1.635–1.647 | 1.619 | 0 |
| `refs10000-tag-Resolve-warm` | 9.612 | 6.083 | 1.582 | 1.579–1.588 | 1.572 | 0 |
| `refs10000-full-branch-Reference-warm` | 5.867 | 2.952 | 1.989 | 1.985–2.058 | 1.941 | 0 |
| `refs10000-full-branch-Resolve-warm` | 5.853 | 3.146 | 1.861 | 1.856–1.877 | 1.834 | 0 |
| `refs10000-full-tag-Reference-warm` | 5.820 | 2.971 | 1.960 | 1.951–1.966 | 1.929 | 0 |
| `refs10000-full-tag-Resolve-warm` | 5.861 | 3.220 | 1.823 | 1.814–1.845 | 1.809 | 0 |
| `refs10000-override-Reference-warm` | 15.704 | 10.718 | 1.467 | 1.465–1.477 | 1.454 | 56 |
| `refs10000-override-Resolve-warm` | 15.708 | 10.882 | 1.444 | 1.409–1.448 | 1.436 | 56 |
| `refs10000-miss-Reference-warm` | 9.457 | 14.313 | 0.661 | 0.659–0.664 | 0.658 | 0 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.834 | 0.829–0.838 | 0.835 | 0 |
| `refs10000-Endpoints-warm` | 19.286 | 15.149 | 1.277 | 1.270–1.330 | 1.280 | 0 |
| `refs10000-EndpointPair-warm` | 12.898 | 15.072 | 0.858 | 0.855–0.876 | 0.868 | 0 |
| `refs10000-pruned-branch-Reference-warm` | 7.413 | 8.538 | 0.869 | 0.868–0.901 | 0.857 | 0 |
| `refs10000-pruned-tag-Reference-warm` | 7.416 | 5.771 | 1.285 | 1.280–1.291 | 1.261 | 0 |
| `refs10000-pruned-full-branch-Reference-warm` | 4.717 | 2.873 | 1.641 | 1.641–1.647 | 1.634 | 0 |
| `refs10000-pruned-full-tag-Reference-warm` | 4.729 | 2.895 | 1.634 | 1.628–1.639 | 1.613 | 0 |
| `refs10000-no-heads-branch-Reference-warm` | 8.480 | 8.611 | 0.986 | 0.982–0.989 | 0.968 | 0 |
| `refs10000-no-heads-tag-Reference-warm` | 8.458 | 5.805 | 1.458 | 1.445–1.465 | 1.432 | 0 |
| `refs10000-no-heads-full-branch-Reference-warm` | 4.727 | 2.862 | 1.653 | 1.650–1.669 | 1.630 | 0 |
| `refs10000-no-heads-full-tag-Reference-warm` | 5.802 | 2.982 | 1.944 | 1.937–1.964 | 1.926 | 0 |
| `refs10000-no-tags-branch-Reference-warm` | 8.647 | 8.749 | 0.988 | 0.974–0.998 | 0.974 | 0 |
| `refs10000-no-tags-tag-Reference-warm` | 8.675 | 5.825 | 1.491 | 1.486–1.502 | 1.461 | 0 |
| `refs10000-no-tags-full-branch-Reference-warm` | 5.818 | 2.963 | 1.964 | 1.960–1.969 | 1.941 | 0 |
| `refs10000-no-tags-full-tag-Reference-warm` | 4.756 | 2.917 | 1.631 | 1.628–1.639 | 1.610 | 0 |
| `refs10000-restored-branch-Reference-warm` | 9.554 | 8.684 | 1.100 | 1.088–1.117 | 1.081 | 0 |
| `refs10000-restored-tag-Reference-warm` | 9.500 | 5.814 | 1.634 | 1.632–1.718 | 1.603 | 0 |
| `refs10000-restored-full-branch-Reference-warm` | 5.759 | 2.932 | 1.965 | 1.961–1.970 | 1.943 | 0 |
| `refs10000-restored-full-tag-Reference-warm` | 5.800 | 2.951 | 1.965 | 1.964–1.974 | 1.917 | 0 |
| `refs10000-nested-present-full-branch-Reference-warm` | 6.921 | 3.041 | 2.278 | 2.273–2.295 | 2.245 | 0 |
| `refs10000-nested-present-branch-Reference-warm` | 11.724 | 11.600 | 1.011 | 1.010–1.015 | 0.994 | 0 |
| `refs10000-nested-present-full-tag-Reference-warm` | 8.035 | 3.152 | 2.543 | 2.536–2.615 | 2.499 | 0 |
| `refs10000-nested-present-tag-Reference-warm` | 12.874 | 8.942 | 1.442 | 1.430–1.448 | 1.436 | 0 |
| `refs10000-nested-present-full-remote-Reference-warm` | 6.884 | 3.055 | 2.252 | 2.248–2.259 | 2.235 | 0 |
| `refs10000-nested-present-remote-Reference-warm` | 11.640 | 14.515 | 0.802 | 0.781–0.807 | 0.793 | 0 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 5.776 | 2.950 | 1.960 | 1.956–1.971 | 1.929 | 0 |
| `refs10000-nested-missing-branch-Reference-warm` | 9.422 | 11.486 | 0.821 | 0.819–0.826 | 0.815 | 0 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 5.744 | 3.032 | 1.895 | 1.893–1.908 | 1.872 | 0 |
| `refs10000-nested-missing-tag-Reference-warm` | 9.430 | 8.755 | 1.076 | 1.068–1.083 | 1.069 | 0 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 4.737 | 2.927 | 1.618 | 1.609–1.631 | 1.598 | 0 |
| `refs10000-nested-missing-remote-Reference-warm` | 9.454 | 14.474 | 0.653 | 0.652–0.658 | 0.661 | 0 |
| `linear10000-History-fresh` | 14,211.243 | 24,126.400 | 0.592 | 0.552–0.664 | 0.547 | 14,031,800 |
| `linear10000-100-History-fresh` | 703.930 | 23,219.180 | 0.030 | 0.030–0.031 | 0.040 | 1,478,564 |
| `linear10000-Range-fresh` | 177.009 | 322.344 | 0.550 | 0.543–0.551 | 0.549 | 176,058 |
| `packs1-RawSeries-warm` | 578.942 | 556.103 | 1.041 | 1.017–1.044 | 1.041 | 150,018 |
| `packs1-Missing-warm` | 10.065 | 9.974 | 1.008 | 1.006–1.011 | 1.016 | 1,960 |
| `packs8-RawSeries-warm` | 580.814 | 574.107 | 1.012 | 1.011–1.021 | 1.002 | 150,018 |
| `packs8-Missing-warm` | 15.157 | 15.214 | 0.996 | 0.994–0.999 | 0.995 | 1,960 |
| `text64k-RawSeries-warm` | 50.246 | 122.545 | 0.410 | 0.410–0.412 | 0.411 | 66,290 |
| `entropy64k-RawSeries-warm` | 168.707 | 254.098 | 0.665 | 0.663–0.693 | 0.664 | 66,290 |
| `looseEntropy2m-RawSeries-warm` | 6,657.028 | 8,454.543 | 0.788 | 0.776–0.790 | 0.673 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,729.244 | 8,397.750 | 0.801 | 0.801–0.802 | 0.802 | 5,424 |
| `ofs1-RawSeries-warm` | 7.429 | 5.537 | 1.342 | 1.340–1.369 | 1.354 | 4,320 |
| `ofs1-Blob-fresh` | 46.721 | 72.840 | 0.642 | 0.640–0.646 | 0.638 | 24,985 |
| `ofs8-RawSeries-warm` | 7.520 | 5.574 | 1.349 | 1.348–1.356 | 1.358 | 4,320 |
| `ofs8-Blob-fresh` | 65.988 | 75.593 | 0.874 | 0.871–0.878 | 0.867 | 29,745 |
| `mixed32-RawSeries-warm` | 7.444 | 5.809 | 1.281 | 1.275–1.284 | 1.291 | 4,320 |
| `tree10000-first-Find-fresh` | 1,255.288 | 1,477.059 | 0.850 | 0.845–0.861 | 0.913 | 863,404 |
| `tree10000-middle-Find-fresh` | 1,258.014 | 1,479.504 | 0.851 | 0.847–0.856 | 0.913 | 863,404 |
| `tree10000-MissingPath-warm` | 0.335 | 1,387.553 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–28.1 ns with Lokad.Git
and 29.8–30.3 ns with libgit2 across the two full runs. Two further runs
measured 24.8–25.8 ns and 29.8–30.4 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.2 and 28.1 µs with Lokad.Git and 28.6 and 28.5 µs with
libgit2. Two additional processes measured ratios of 1.315 and 0.992.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.495 and 0.499 at level 1, 0.533 and 0.530 at default
compression without delta search and 0.536 and 0.526 with delta search.

A missing name among ten references gave ratios of 0.694 and 0.689.
Two extra runs put it at 0.695 and 0.710. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 1.983 and 1.973 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.551 and 0.552 times libgit2's time on the linear graph
and 0.559 and 0.555 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.901 and 0.914.

In the separate 52-case repeats, the ratios for 100,000 commits
were 0.909 and 0.912. Lokad.Git took 0.30 ms across those two processes.
The 20,000-commit case gave ratios of 0.714 and 0.757.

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
The fresh 4 KiB chain of 32 mixed deltas took 71.2 and 68.0 µs
against 85.8 and 86.5 µs for libgit2.

Lokad.Git can retain one chain spanning up to 1 MiB under the same validated
index. It compares all current encoded bytes before reusing a result.
If the chain spans a pack of at most 4 KiB, the default reader retains
the header and trailer as well. On a hit it reopens the pack, checks
every byte and probes for EOF before copying the verified payload.
A short read, extra byte or mismatch triggers normal pack validation.
The separate 1 MiB payload budget can hold a compressed copy for a
spill up to 8 MiB. Each such read hashes the restored object again.
See [first, second and repeated reads](#edit-position-in-a-delta-chain)
for the cost of populating this cache. The native reader uses
`git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 742 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.5 and 2.5 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 0.538 and 0.414.
Additional runs measured 0.538 and 0.412 for the spill and 0.346 and 0.344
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
| First report, 1 | 172.0 | 229.4 | 0.738 | 0.699–0.788 | 0.749 | 46,416 |
| Later updates, 7 | 175.9 | 184.8 | 0.948 | 0.907–0.993 | 0.942 | 45,144 |
| Unchanged tips, 56 | 69.2 | 109.7 | 0.629 | 0.613–0.643 | 0.627 | 12,071 |
| All updates including first, 8 | 175.3 | 191.5 | 0.918 | 0.882–0.945 | 0.917 | 45,303 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.74–0.77 on first reports,
0.933–0.948 on later updates and 0.617–0.629 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.74–0.78 times libgit2's time. Ratios were 0.932–0.955
for later updates and 0.622–0.632 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 172–174 µs with seed 1729 and 172–177 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.901–0.925.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.22 | 7.62 | 0.685 | 1,038,408 |
| 731204 | 5.24 | 7.68 | 0.688 | 1,038,400 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 214 µs across the seven later updates.
.NET 10 took 0.3 ms and 241 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 38.2 | 36.2 | 248 |
| Same lookup after replacing one ID | 299.5 | 305.1 | 1,033,520 |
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
| Start process and read a file | 174.997 | 174.777 | 43,872 |
| Confirm an ancestor | 2.544 | 2.576 | 3,366,824 |
| Rule out an unrelated root | 2.472 | 2.486 | 3,367,616 |
| Find both merge bases | 2.560 | 2.568 | 3,690,544 |
| Walk the symmetric difference | 2.623 | 2.632 | 4,092,568 |
| Read the first commit | 0.089 | 0.099 | 127,968 |
| Walk in time order | 2.513 | 2.496 | 3,447,352 |
| Walk in topological order | 2.627 | 2.575 | 3,771,472 |
| Walk to a shallow boundary | 1.382 | 1.372 | 1,891,248 |
| Stop at the first recursive file | 0.181 | 0.187 | 250,984 |
| Find the last shared file across 128 roots | 0.651 | 0.647 | 619,936 |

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
| Lightweight | Increasing, fresh | 1,922.2 | 2,069.1 | 1,577,872 |
| Lightweight | Increasing, warm | 1,406.0 | 1,504.4 | 1,008,568 |
| Lightweight | Skewed, fresh | 1,497.9 | 1,530.3 | 1,577,760 |
| Lightweight | Skewed, warm | 1,173.7 | 1,213.3 | 1,007,992 |
| Lightweight and two annotations | Increasing, fresh | 1,418.5 | 1,529.3 | 1,584,968 |
| Lightweight and two annotations | Increasing, warm | 1,108.1 | 1,193.4 | 1,008,920 |
| Lightweight and two annotations | Skewed, fresh | 1,415.9 | 1,467.6 | 1,584,824 |
| Lightweight and two annotations | Skewed, warm | 1,104.9 | 1,146.6 | 1,008,344 |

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
| SHA-1 | 20,000 | 0.33 | 0.36 | 179,192 | 0.33 | 0.33 | 179,136 |
| SHA-1 | 25,000 | 0.26 | 0.27 | 180,104 | 0.25 | 0.25 | 180,048 |
| SHA-1 | 100,000 | 0.30 | 0.31 | 179,776 | 0.30 | 0.30 | 179,720 |
| SHA-256 | 1,000 | 0.25 | 0.26 | 184,680 | 0.25 | 0.25 | 184,624 |
| SHA-256 | 10,000 | 0.19 | 0.20 | 182,904 | 0.19 | 0.19 | 182,848 |
| SHA-256 | 20,000 | 0.27 | 0.26 | 185,072 | 0.26 | 0.25 | 185,016 |
| SHA-256 | 25,000 | 0.29 | 0.27 | 185,984 | 0.36 | 0.33 | 185,928 |
| SHA-256 | 100,000 | 0.36 | 0.36 | 185,656 | 0.35 | 0.35 | 185,600 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 160.82 | 164.17 | 130,023,192 |
| SHA-256 | 166.52 | 173.04 | 138,862,856 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 164.11 and
170.11 ms over 13 full walks each. The first allocated 138,862,856 bytes per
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
| SHA-1 | Newest first | 0.18 | 0.18 | 177,024 | 0.18 | 0.19 | 176,968 |
| SHA-1 | Grouped by type | 0.18 | 0.18 | 177,024 | 0.18 | 0.18 | 176,968 |
| SHA-1 | Even and odd halves | 0.26 | 0.26 | 177,024 | 0.26 | 0.26 | 176,968 |
| SHA-1 | Shuffled | 0.26 | 0.26 | 177,024 | 0.26 | 0.25 | 176,968 |
| SHA-1 | Long fork | 0.18 | 0.18 | 176,144 | 0.18 | 0.18 | 176,088 |
| SHA-1 | Long fork in two packs | 0.18 | 0.18 | 176,144 | 0.17 | 0.17 | 176,088 |
| SHA-256 | Newest first | 0.27 | 0.27 | 182,904 | 0.27 | 0.27 | 182,848 |
| SHA-256 | Grouped by type | 0.21 | 0.20 | 182,904 | 0.19 | 0.20 | 182,848 |
| SHA-256 | Even and odd halves | 0.27 | 0.28 | 182,904 | 0.27 | 0.28 | 182,848 |
| SHA-256 | Shuffled | 0.27 | 0.28 | 182,904 | 0.27 | 0.27 | 182,848 |
| SHA-256 | Long fork | 0.20 | 0.20 | 181,784 | 0.19 | 0.19 | 181,728 |
| SHA-256 | Long fork in two packs | 0.19 | 0.19 | 181,784 | 0.18 | 0.18 | 181,728 |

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
Two independent repeats gave ratios of 0.551 and 0.543 for fixed
blocks, 0.550 and 0.552 for dynamic blocks and 0.705 and 0.707
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.27 | 0.26 | 177,024 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.26 | 177,024 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,968 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.25 | 176,968 |
| .NET 10 | SHA-256 | Fixed | 0.28 | 0.27 | 182,904 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,904 |
| .NET 11 | SHA-256 | Fixed | 0.27 | 0.27 | 182,848 |
| .NET 11 | SHA-256 | Dynamic | 0.28 | 0.27 | 182,848 |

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
tip. The full walk took 26.79–26.99 ms, or 268–270 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 43 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 0.913 | 0.899 | 79.812 | 80.353 | 10,697,261 |
| `compression-standard-Range-fresh` | 0.704 | 0.693 | 24.836 | 24.647 | 5,168,631 |
| `compression-default-Range-fresh` | 0.549 | 0.544 | 22.096 | 21.751 | 1,518,979 |
| `merge25000-Range-fresh` | 0.794 | 0.787 | 19.095 | 18.545 | 2,822,479 |
| `merge20000-Range-fresh` | 0.764 | 0.755 | 16.882 | 16.613 | 2,844,995 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 1.960 | 1.929 | 13.660 | 14.771 | 248 |
| `refs10000-restored-full-branch-Reference-warm` | 1.965 | 1.943 | 13.585 | 14.781 | 248 |
| `refs10000-no-heads-full-branch-Reference-warm` | 1.653 | 1.630 | 13.540 | 14.800 | 248 |
| `refs10000-nested-present-full-tag-Reference-warm` | 2.543 | 2.499 | 13.162 | 15.135 | 248 |
| `refs10000-nested-present-full-branch-Reference-warm` | 2.278 | 2.245 | 13.402 | 14.876 | 248 |
| `refs10000-restored-full-tag-Reference-warm` | 1.965 | 1.917 | 13.468 | 14.603 | 248 |
| `refs10000-no-heads-full-tag-Reference-warm` | 1.944 | 1.926 | 13.506 | 14.504 | 248 |
| `refs10000-no-tags-full-branch-Reference-warm` | 1.964 | 1.941 | 13.195 | 14.744 | 248 |
| `refs10000-full-branch-Reference-warm` | 1.989 | 1.941 | 13.132 | 14.798 | 248 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 1.618 | 1.598 | 13.451 | 14.396 | 248 |
| `refs10000-full-tag-Reference-warm` | 1.960 | 1.929 | 12.988 | 14.673 | 248 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 1.895 | 1.872 | 13.250 | 14.402 | 248 |
| `refs10000-nested-present-full-remote-Reference-warm` | 2.252 | 2.235 | 13.140 | 14.449 | 248 |
| `refs10000-no-tags-full-tag-Reference-warm` | 1.631 | 1.610 | 12.967 | 14.518 | 248 |
| `refs10000-full-branch-Resolve-warm` | 1.861 | 1.834 | 12.083 | 13.734 | 248 |
| `refs10000-full-tag-Resolve-warm` | 1.823 | 1.809 | 12.079 | 13.516 | 248 |
| `compression-level1-Range-fresh` | 0.545 | 0.544 | 8.404 | 8.552 | 1,518,969 |
| `refs10000-tag-Reference-warm` | 1.637 | 1.619 | 7.309 | 8.338 | 248 |
| `refs10000-restored-tag-Reference-warm` | 1.634 | 1.603 | 7.511 | 8.102 | 248 |
| `refs10000-no-heads-tag-Reference-warm` | 1.458 | 1.432 | 7.378 | 7.955 | 248 |
| `refs10000-no-tags-tag-Reference-warm` | 1.491 | 1.461 | 7.224 | 8.027 | 248 |
| `refs10000-tag-Resolve-warm` | 1.582 | 1.572 | 7.125 | 7.798 | 248 |
| `refs10000-Endpoints-warm` | 1.277 | 1.280 | 5.728 | 6.120 | 496 |
| `refs10000-nested-present-tag-Reference-warm` | 1.442 | 1.436 | 5.231 | 5.934 | 248 |
| `refs10000-restored-branch-Reference-warm` | 1.100 | 1.081 | 5.078 | 5.437 | 248 |
| `refs10000-no-heads-branch-Reference-warm` | 0.986 | 0.968 | 4.960 | 5.340 | 248 |
| `refs10000-no-tags-branch-Reference-warm` | 0.988 | 0.974 | 4.891 | 5.371 | 248 |
| `refs10000-nested-missing-tag-Reference-warm` | 1.076 | 1.069 | 5.004 | 5.214 | 248 |
| `refs10000-branch-Reference-warm` | 1.097 | 1.083 | 4.922 | 5.227 | 248 |
| `refs10000-branch-Resolve-warm` | 1.079 | 1.067 | 4.771 | 5.304 | 248 |
| `refs10000-override-Reference-warm` | 1.467 | 1.454 | 4.505 | 4.851 | 432 |
| `refs10000-override-Resolve-warm` | 1.444 | 1.436 | 4.499 | 4.777 | 432 |
| `refs10000-nested-present-branch-Reference-warm` | 1.011 | 0.994 | 3.834 | 4.375 | 248 |
| `refs10000-nested-missing-branch-Reference-warm` | 0.821 | 0.815 | 3.848 | 4.140 | 248 |
| `refs10000-EndpointPair-warm` | 0.858 | 0.868 | 3.050 | 3.367 | 248 |
| `refs10000-nested-present-remote-Reference-warm` | 0.802 | 0.793 | 3.091 | 3.294 | 248 |
| `refs10000-nested-missing-remote-Reference-warm` | 0.653 | 0.661 | 3.056 | 3.197 | 248 |
| `refs10000-miss-Reference-warm` | 0.661 | 0.658 | 3.020 | 3.221 | 248 |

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
packs took 12.040 and 10.053 ms with individual indexes and
10.935 and 10.934 ms with a multi-pack-index. Batch times include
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
| SHA-1 | Fresh | 372.62 | 374.80 | 326,424 |
| SHA-1 | Identical | 2.87 | 2.85 | 560 |
| SHA-1 | Alternating | 21.91 | 21.66 | 76,240 |
| SHA-256 | Fresh | 389.53 | 387.43 | 321,176 |
| SHA-256 | Identical | 2.86 | 2.79 | 560 |
| SHA-256 | Alternating | 21.85 | 21.66 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.79 and 2.90 µs
for identical queries, 21.87 and 22.32 µs for alternating endpoints and
0.37 and 0.40 ms for fresh queries.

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
| Short | Independent | Sorted | Stable | 30.9 | 31.2 | 37.2 | 30.7 | 496 |
| Short | Independent | No header | Stable | 75.6 | 83.2 | 87.2 | 73.4 | 496 |
| Short | Independent | Sorted | Changed | 36.4 | 44.0 | 53.4 | 36.2 | 496 |
| Short | Independent | No header | Changed | 343.7 | 899.1 | 1,110.1 | 344.3 | 1,033,752 |
| Short | Pair | Sorted | Stable | 19.4 | 19.6 | 25.3 | 19.2 | 248 |
| Short | Pair | No header | Stable | 39.8 | 44.5 | 49.3 | 39.8 | 248 |
| Short | Pair | Sorted | Changed | 24.2 | 29.8 | 40.2 | 24.9 | 648 |
| Short | Pair | No header | Changed | 309.0 | 879.5 | 1,068.3 | 307.2 | 1,033,504 |
| Full | Independent | Sorted | Stable | 19.4 | 22.0 | 25.2 | 21.5 | 496 |
| Full | Independent | No header | Stable | 20.1 | 20.4 | 25.7 | 20.1 | 496 |
| Full | Independent | Sorted | Changed | 24.1 | 28.6 | 35.1 | 24.7 | 896 |
| Full | Independent | No header | Changed | 24.9 | 31.2 | 37.7 | 24.6 | 496 |
| Full | Pair | Sorted | Stable | 13.6 | 13.8 | 19.1 | 13.8 | 248 |
| Full | Pair | No header | Stable | 14.7 | 15.0 | 21.4 | 14.0 | 248 |
| Full | Pair | Sorted | Changed | 18.7 | 23.0 | 27.2 | 18.8 | 648 |
| Full | Pair | No header | Changed | 18.9 | 22.4 | 29.5 | 18.7 | 248 |

Neither SHA-1 run recorded a generation 2 collection during changed
short-name pairs on sorted tables. With SHA-256 the stable pair
took 19.8 and 19.9 µs at the median and allocated 248 B. The changed
pair took 25.2 and 24.8 µs and allocated 248 B at the median.
On sorted tables, changed pairs with either name form
averaged 448 B per request in both runs for both hash formats.
Almost half of requests allocated 248 B and almost half allocated
648 B. One request can shift the median between these values.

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
| SHA-1 | 64 | First | 1.152 | 1.156 | 196,696 |
| SHA-1 | 64 | Second | 0.989 | 0.977 | 434,424 |
| SHA-1 | 64 | Repeated | 0.593 | 0.587 | 150,016 |
| SHA-1 | 1,024 | First | 17.366 | 17.260 | 2,887,032 |
| SHA-1 | 1,024 | Second | 15.532 | 15.556 | 3,093,424 |
| SHA-1 | 1,024 | Repeated | 14.569 | 14.604 | 2,400,256 |
| SHA-256 | 64 | First | 1.150 | 1.159 | 202,792 |
| SHA-256 | 64 | Second | 0.983 | 1.012 | 390,608 |
| SHA-256 | 64 | Repeated | 0.651 | 0.654 | 150,016 |
| SHA-256 | 1,024 | First | 17.336 | 17.363 | 2,987,400 |
| SHA-256 | 1,024 | Second | 15.821 | 15.548 | 3,010,080 |
| SHA-256 | 1,024 | Repeated | 14.666 | 14.706 | 2,400,256 |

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
| SHA-1 | First byte | First | 6,428.6 | 6,423.1 | 567,120 |
| SHA-1 | First byte | Second | 6,505.2 | 6,499.1 | 1,103,504 |
| SHA-1 | First byte | Repeated | 115.7 | 114.0 | 262,440 |
| SHA-1 | Middle byte | First | 3,803.8 | 3,799.9 | 567,656 |
| SHA-1 | Middle byte | Second | 3,780.8 | 3,759.2 | 1,104,064 |
| SHA-1 | Middle byte | Repeated | 36.1 | 38.0 | 262,440 |
| SHA-1 | Last byte | First | 1,126.2 | 1,125.7 | 567,256 |
| SHA-1 | Last byte | Second | 1,098.8 | 1,094.8 | 1,103,416 |
| SHA-1 | Last byte | Repeated | 36.5 | 34.4 | 262,440 |
| SHA-1 | Variable text | First | 6,046.2 | 6,042.1 | 568,960 |
| SHA-1 | Variable text | Second | 6,008.7 | 6,004.2 | 857,056 |
| SHA-1 | Variable text | Repeated | 99.2 | 99.9 | 262,448 |
| SHA-1 | 2 MiB spill | First | 14,259.1 | 13,744.3 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 16,105.2 | 15,161.1 | 459,976 |
| SHA-1 | 2 MiB spill | Repeated | 2,535.5 | 2,527.4 | 1,168 |
| SHA-256 | First byte | First | 6,741.9 | 6,884.3 | 568,040 |
| SHA-256 | First byte | Second | 6,965.1 | 6,859.8 | 1,103,896 |
| SHA-256 | First byte | Repeated | 115.8 | 122.2 | 262,440 |
| SHA-256 | Middle byte | First | 3,972.5 | 3,980.0 | 568,576 |
| SHA-256 | Middle byte | Second | 3,950.5 | 4,027.5 | 1,104,456 |
| SHA-256 | Middle byte | Repeated | 35.7 | 36.4 | 262,440 |
| SHA-256 | Last byte | First | 1,161.4 | 1,166.5 | 568,176 |
| SHA-256 | Last byte | Second | 1,136.0 | 1,138.4 | 1,103,808 |
| SHA-256 | Last byte | Repeated | 33.8 | 35.0 | 262,440 |
| SHA-256 | Variable text | First | 6,366.8 | 6,367.2 | 569,880 |
| SHA-256 | Variable text | Second | 6,320.1 | 6,810.2 | 857,456 |
| SHA-256 | Variable text | Repeated | 99.2 | 99.7 | 262,448 |
| SHA-256 | 2 MiB spill | First | 15,129.3 | 14,150.6 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,518.0 | 15,502.0 | 460,120 |
| SHA-256 | 2 MiB spill | Repeated | 2,651.3 | 2,582.6 | 1,168 |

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
| libgit2, first parents | 23.65 | 22.87 | 11,129,064 |
| libgit2, all parents | 66.58 | 66.48 | 29,633,360 |
| libgit2, range of 243 commits | 46.21 | 45.53 | 6,197,240 |
| libgit2, 15,631 files | 19.04 | 16.38 | 13,881,768 |
| libgit2, 4,096 shuffled paths | 24.03 | 21.89 | 4,481,368 |
| libgit2, four blobs | 4.47 | 4.51 | 1,812,344 |
| GitHub Explore, first parents | 16.84 | 19.16 | 8,310,552 |
| GitHub Explore, all parents | 51.15 | 51.77 | 23,547,088 |
| GitHub Explore, range of 321 commits | 35.97 | 35.49 | 4,120,240 |
| GitHub Explore, 2,254 files | 6.06 | 6.16 | 4,418,024 |
| GitHub Explore, 2,254 shuffled paths | 3.50 | 3.73 | 1,562,480 |
| GitHub Explore, four blobs | 1.41 | 1.42 | 650,648 |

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
  The reader keeps paths for two names. Repeating either simple name
  creates reusable parent directory objects, even when the requests
  alternate. In a local .NET 11 check of both hash formats, the second
  pass over a branch and a tag allocated 1,392 B with full names and
  1,792 B with short names. Settled passes allocated nothing. Every
  lookup checks for links and refreshes loose file metadata. For short
  loose files, the reader confirms EOF and compares the trimmed bytes
  before reusing a decoded ASCII string.
  When the loose file is absent, a repeated full name can reuse
  the packed hit or miss while the same table stamp is valid.
  Private refs and symbolic targets use the general lookup path.
  A repeated short name still checks every loose location and follows
  symbolic references. If the cached match or miss is valid, the reader
  skips building candidates for the absent spellings.
  For one direct override, the reader can reuse the parsed reference
  when the spelling, trimmed bytes and packed stamp match. It still
  opens and reads the file each time.
  An expired stamp or a new table requires a fresh ambiguity check.
  Repeated direct overrides allocated 56 B per query on the VM.
  Settled packed branch and tag lookups allocated no managed memory
  for either the direct ID or commit resolution. A verified peel can
  answer repeat queries for the same tag ID until the reader consumes
  or replaces the commit bytes.
  For a settled packed branch, local traces showed two
  link checks and three metadata queries per full name on both
  runtimes. A short name required three link checks and six metadata
  queries on the same fixtures, including checks for ambiguity.
  The four `refs10000-pruned-*` cases have no loose overrides and
  no `refs/heads` or `refs/tags` directories. A fresh check of a missing
  parent lets the reader skip its children for that lookup. With both
  directories absent, each lookup still checked `refs` for links.
  Full names needed three further metadata queries and short names
  six. These settled lookups allocated no managed memory.
  In `refs10000-no-heads-*` and `refs10000-no-tags-*`, only the named
  directory is absent. Both readers look up the short name `v1`
  before timing. Lokad.Git selects the probe for each directory
  independently, checking the remaining namespace for links even
  after the first short lookup found its sibling missing. A settled
  short name needed two link checks and six metadata queries on
  both runtimes. Full names needed three metadata queries plus two
  link checks for a present parent or one for an absent parent.
  In `refs10000-restored-*`, both readers first check `v1` with
  both namespaces absent. On the same readers, look up packed
  branches and tags after recreating both directories. Once a
  directory reappears, the reader resumes link checks. On both
  runtimes the full names needed two link checks and three metadata
  queries, the short names three and six respectively.
  The first check after an active directory disappears can throw
  an internal file lookup exception. In a separate Linux test with
  a settled table, removing `refs/tags` cost 456–464 B on the next
  full tag lookup. Removing `refs/remotes` cost 528–536 B on the
  next short tag lookup. The second lookup allocated nothing on
  either runtime or hash format.
  The `refs10000-nested-*` cases use a packed branch, tag and remote
  branch with either all parent directories present or the nested
  directories missing. Full and short names can retain up to eight
  additional directory paths per root. The reader checks every ancestor on
  each hit, stopping at the first missing directory. Longer names
  use an uncached walk for the loose reference. On Linux, settled
  full names with all parents present took four link checks for
  the nested tag or three for the branch and remote, plus three
  metadata queries. With missing directories, the reader made two
  link checks for the tag and branch or one for the remote, plus
  three metadata queries. Both runtimes and hash formats showed
  the same counts. For a short name with all directories present,
  the tag took six link checks and the branch and remote took five,
  each with six metadata queries. With the nested directories
  missing, all three took three link checks and six metadata queries.
  In a separate local Linux check on .NET 11, the first lookup of
  a nested full name allocated 1,648–2,040 B after opening the
  repository. The next two calls used 496 B and 248 B respectively.
  For a nested short name the corresponding figures were
  4,120–5,904 B, 896 B and 248 B. The first call prepares the
  possible spellings and paths before checking for overrides.
  Once the table settled, both hash formats used zero managed bytes
  per lookup. These figures exclude repository open and depend on
  the path length.
  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 15.6 and 15.4 µs for SHA-1
  and 15.6 and 15.5 µs for SHA-256.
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
| SHA-1 | 1 | 3,402,840 | 0.048 | 0.048 | 248 |
| SHA-1 | 8 | 27,252,064 | 0.401 | 0.396 | 1,984 |
| SHA-1 | 32 | 109,020,832 | 2.806 | 3.102 | 7,936 |
| SHA-256 | 1 | 3,647,216 | 0.059 | 0.059 | 248 |
| SHA-256 | 8 | 29,173,536 | 0.497 | 0.524 | 1,984 |
| SHA-256 | 32 | 116,706,720 | 4.097 | 4.246 | 7,936 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 339,409 reads/s, about 3.2 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 104,894 | 107,299 | 9.0 | 15.0 | 15.7 | 2,344 |
| Shared | Disjoint | 2 | 193,000 | 194,721 | 9.0 | 14.9 | 17.7 | 2,344 |
| Shared | Disjoint | 4 | 339,409 | 342,536 | 10.3 | 12.0 | 20.0 | 2,344 |
| Shared | Same | 1 | 98,034 | 102,760 | 9.0 | 14.8 | 16.6 | 2,344 |
| Shared | Same | 2 | 221,743 | 219,794 | 8.8 | 9.1 | 13.4 | 2,344 |
| Shared | Same | 4 | 340,469 | 330,628 | 10.7 | 12.4 | 19.5 | 2,952 |
| Per worker | Disjoint | 1 | 81,013 | 80,453 | 8.9 | 16.0 | 22.1 | 2,344 |
| Per worker | Disjoint | 2 | 188,116 | 215,697 | 9.4 | 15.7 | 26.0 | 2,344 |
| Per worker | Disjoint | 4 | 384,191 | 322,797 | 9.5 | 10.8 | 16.7 | 2,344 |
| Per worker | Same | 1 | 111,498 | 112,143 | 8.7 | 9.0 | 14.3 | 2,344 |
| Per worker | Same | 2 | 200,124 | 221,252 | 9.7 | 10.3 | 15.2 | 2,344 |
| Per worker | Same | 4 | 354,299 | 361,745 | 10.3 | 11.7 | 16.9 | 2,344 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 35.8 | 40.2 | 75.9 | 248 | 52 / 52 |
| Verify a raw commit during repack | 9.4 | 10.3 | 20.0 | 536 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,113.4 | 1,107.2 | 5,424 | 74.9 |
| Depth eight | 2,892.9 | 2,953.4 | 1,168 | 97.7 |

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

On 16–19 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 138 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked 12 nested lookups,
four lookups after restoring directories and six two-dot ranges.
Two further processes
repeated 52 cases, including those near the limit or with wide spreads.
`history-Walk-warm` measured 0.98142 and 0.98574 in the full
runs and 1.31475 and 0.99212 in the repeats.
`refs10000-branch-Reference-warm` measured 1.09702 and 1.08306 in the full
runs and 1.09259 and 1.10911 in the repeats.
`refs10000-restored-branch-Reference-warm` measured 1.09987 and 1.08056 in the full
runs and 1.10400 and 1.10743 in the repeats.
The two branch lookups are borderline.
The other 49 classifications agreed.
In further processes the 1,000-commit walk met the limit in all
eight runs (0.977–0.991). The short branch lookup met it in six of
16 runs (1.077–1.116) with the directories present throughout and
eight of 18 (1.081–1.117) after restoration. The nested short tag
with missing parents met it in 16 of 18 runs (1.074–1.102).
The release tables use four runs per seed alongside the reader
comparisons and four more runs per seed separately.

Five load samples before and after each paired run showed at most
0.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.43% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering six ranges used the same prepared
packs. Their ratios were 0.540 and 0.538 for fixed blocks, 0.555 and 0.549
for dynamic blocks without delta search and 0.704 and 0.706 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
