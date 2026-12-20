# Reader performance against libgit2

In **103 of 188 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. Two cases exceeded the limit in just one run.

All 15 short ranges ran faster than libgit2. The largest gap was
looking up a fully qualified tag with a 242-byte suffix and 64
nested directories among 10,000 packed references. With all parents
present the lookup took 24.392 and 24.201 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30–0.31 ms and libgit2 took 0.33 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 13.53 ms with Lokad.Git and 24.67 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.32 ms respectively.

Reference operations accounted for 82 of the 85 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 28 | 28 | None |
| Git repacks | 6 | 6 | None |
| References | 24 | 106 | 16 fresh operations. Warm cases include 38 full names, 18 short tags, 4 short branches, 4 loose overrides and 2 independent endpoint lookups. |
| History | 17 | 17 | None |
| Storage | 6 | 6 | None |
| Trees | 8 | 8 | None |
| Blobs | 14 | 17 | Repeated raw reads of the three 4 KiB chains |

Each case carries the same weight. The 106 reference cases include
40 stress cases that vary tag name length and directory depth.
Of the other 148 cases, 95 met the limit in both runs. The moving
release report is measured separately.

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
| Open loose repository | 17.140 | 28.913 | 0.592 | 0.588–0.596 | 0.586 | 6,680 |
| Open packed repository | 24.078 | 28.845 | 0.840 | 0.825–0.845 | 0.827 | 8,584 |
| Loose release, independent, warm | 31.955 | 35.780 | 0.891 | 0.889–0.897 | 0.899 | 3,472 |
| Packed release, independent, warm | 22.431 | 21.613 | 1.038 | 1.029–1.070 | 1.024 | 2,464 |
| Packed release, paired, warm | 15.772 | 21.504 | 0.733 | 0.730–0.769 | 0.727 | 2,464 |
| Short branch, 10,000 refs, warm | 9.779 | 8.794 | 1.112 | 1.110–1.155 | 1.098 | 0 |
| 1,000 commits, first-parent walk, warm | 27.972 | 28.628 | 0.976 | 0.971–0.981 | 0.995 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,088.066 | 2,150.250 | 0.506 | 0.502–0.517 | 0.507 | 1,280,612 |
| Same IDs, Git level 1, fresh | 1,077.178 | 2,145.143 | 0.497 | 0.490–0.509 | 0.497 | 1,280,612 |
| Same IDs, Git default without deltas, fresh | 1,727.439 | 3,246.854 | 0.532 | 0.511–0.535 | 0.533 | 1,280,608 |
| Same IDs, Git default with delta search, fresh | 1,721.859 | 3,267.330 | 0.527 | 0.518–0.533 | 0.533 | 1,280,608 |
| 10,000 commits with merges, fresh | 13,532.975 | 24,671.580 | 0.542 | 0.534–0.554 | 0.547 | 14,119,784 |
| First 100 in time order, fresh | 684.740 | 23,642.160 | 0.029 | 0.029–0.029 | 0.028 | 1,479,368 |
| Full topological walk, fresh | 14,877.812 | 24,339.420 | 0.610 | 0.602–0.631 | 0.590 | 15,668,908 |
| Range of 100, 1,000 commits with merges, fresh | 163.464 | 318.241 | 0.512 | 0.504–0.515 | 0.507 | 178,698 |
| Range of 100, 10,000 commits with merges, fresh | 180.819 | 323.421 | 0.559 | 0.549–0.564 | 0.558 | 176,922 |
| Range of 100, 20,000 commits with merges, fresh | 254.125 | 334.488 | 0.760 | 0.754–0.779 | 0.753 | 179,090 |
| Range of 100, 25,000 commits with merges, fresh | 260.074 | 325.160 | 0.799 | 0.796–0.802 | 0.794 | 180,002 |
| Range of 100, 100,000 commits with merges, fresh | 306.095 | 330.928 | 0.922 | 0.909–0.929 | 0.907 | 179,674 |
| Range of 100, 10,000 commits, newest first, fresh | 180.525 | 323.426 | 0.556 | 0.552–0.560 | 0.558 | 176,922 |
| Range of 100, 10,000 commits, grouped by type, fresh | 180.987 | 325.539 | 0.558 | 0.552–0.567 | 0.548 | 176,922 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 262.160 | 325.495 | 0.804 | 0.800–0.810 | 0.804 | 176,922 |
| Range of 100, 10,000 commits, shuffled, fresh | 261.767 | 332.547 | 0.787 | 0.766–0.791 | 0.777 | 176,923 |
| Range of 100, 10,000 commits, long fork, fresh | 177.926 | 328.599 | 0.544 | 0.537–0.553 | 0.542 | 176,042 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 169.429 | 351.904 | 0.480 | 0.473–0.487 | 0.484 | 176,042 |
| Range of 100, 10,000 commits, Git level 1, fresh | 181.437 | 334.205 | 0.543 | 0.542–0.548 | 0.541 | 176,922 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 253.113 | 459.221 | 0.553 | 0.549–0.557 | 0.552 | 176,922 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 375.707 | 531.637 | 0.707 | 0.698–0.724 | 0.697 | 326,380 |
| 64 raw reads across 64 packs, warm | 612.656 | 687.045 | 0.892 | 0.882–0.895 | 0.886 | 170,082 |
| Absent ID in 64 packs, warm | 58.634 | 65.478 | 0.895 | 0.891–0.901 | 0.927 | 1,960 |
| Path 32 directories deep, fresh | 111.916 | 107.628 | 1.043 | 1.034–1.087 | 0.997 | 167,501 |
| Last of 10,000 files, fresh | 1,262.982 | 1,480.831 | 0.853 | 0.849–0.863 | 0.914 | 863,299 |
| 3,000 shuffled paths, warm | 1,585.167 | 4,173,895.000 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.050 | 3,198.813 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,209.926 | 3,193.074 | 0.379 | 0.377–0.380 | 0.405 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,013.775 | 3,860.123 | 0.522 | 0.518–0.523 | 0.471 | 2,700,760 |
| 4 KiB packed blob, warm | 0.175 | 7.237 | 0.024 | 0.024–0.025 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.643 | 70.612 | 0.604 | 0.593–0.604 | 0.602 | 19,344 |
| 8 MiB loose blob, warm | 19,767.500 | 22,651.540 | 0.873 | 0.863–0.882 | 0.873 | 10,200 |
| 512 KiB text, verified, warm | 477.049 | 1,081.964 | 0.441 | 0.437–0.447 | 0.345 | 525,115 |
| 512 KiB random bytes, verified, warm | 1,379.838 | 2,071.290 | 0.666 | 0.665–0.668 | 0.631 | 525,115 |
| 64 MiB text, verified, warm | 86,137.200 | 171,446.700 | 0.503 | 0.499–0.508 | 0.504 | 1,304 |
| 32 mixed deltas, fresh | 71.812 | 85.926 | 0.836 | 0.829–0.840 | 0.810 | 38,241 |
| 8 mixed deltas, 256 KiB, verified, warm | 30.191 | 345.503 | 0.087 | 0.087–0.089 | 0.074 | 262,459 |
| 50 mixed deltas, 256 KiB text, verified, warm | 30.334 | 346.686 | 0.087 | 0.087–0.088 | 0.074 | 262,467 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 45.271 | 349.314 | 0.130 | 0.129–0.130 | 0.118 | 262,459 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,527.121 | 4,689.400 | 0.539 | 0.537–0.558 | 0.534 | 1,168 |

<details>
<summary>All 141 remaining paired measurements</summary>

Use these case names with `--suite all --filter` in the
[paired runner](../benchmarks/libgit2/README.md#select-and-check-cases).
`Reference` returns the direct ID. `Resolve` follows a tag to its commit.
`Endpoints` uses independent calls and `EndpointPair` shares a snapshot.
`RawSeries` across packs copies 64 objects. In the blob and delta cases
it verifies and copies one object.

| Case | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `loose-Commit-warm` | 0.026 | 0.030 | 0.860 | 0.831–0.868 | 0.850 | 0 |
| `loose-Diff-warm` | 1.187 | 6.195 | 0.192 | 0.191–0.196 | 0.192 | 1,960 |
| `loose-Release-fresh` | 132.085 | 143.965 | 0.916 | 0.898–0.920 | 0.912 | 69,505 |
| `loose-ReleasePair-warm` | 26.197 | 34.701 | 0.754 | 0.752–0.758 | 0.748 | 3,152 |
| `loose-ReleasePair-fresh` | 125.315 | 143.082 | 0.875 | 0.851–0.879 | 0.873 | 69,145 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.841 | 0.817–0.844 | 0.896 | 0 |
| `packed-Diff-warm` | 1.185 | 6.128 | 0.193 | 0.189–0.194 | 0.190 | 1,960 |
| `packed-Release-fresh` | 88.001 | 111.491 | 0.790 | 0.783–0.792 | 0.781 | 30,233 |
| `packed-ReleasePair-fresh` | 76.602 | 111.010 | 0.691 | 0.688–0.694 | 0.687 | 29,945 |
| `wide-Find-warm` | 0.085 | 120.260 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.101 | 1.102 | 0.092 | 0.091–0.092 | 0.098 | 0 |
| `history-Diff-warm` | 121.253 | 299.575 | 0.405 | 0.403–0.406 | 0.397 | 1,336 |
| `wide-Find-fresh` | 189.299 | 199.363 | 0.951 | 0.925–0.992 | 0.924 | 183,053 |
| `history-Diff-fresh` | 388.603 | 423.012 | 0.919 | 0.916–0.942 | 0.897 | 224,790 |
| `Loose4MiB-Blob-warm` | 9,701.833 | 11,230.391 | 0.864 | 0.861–0.867 | 0.863 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.841 | 0.030 | 0.030–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 68.833 | 83.646 | 0.823 | 0.822–0.827 | 0.806 | 37,793 |
| `refs10-branch-Reference-warm` | 9.568 | 8.303 | 1.153 | 1.137–1.158 | 1.151 | 0 |
| `refs10-branch-Resolve-warm` | 9.629 | 8.508 | 1.132 | 1.128–1.140 | 1.129 | 0 |
| `refs10-tag-Reference-warm` | 9.617 | 5.559 | 1.728 | 1.726–1.734 | 1.719 | 0 |
| `refs10-tag-Resolve-warm` | 9.641 | 5.788 | 1.666 | 1.661–1.668 | 1.654 | 0 |
| `refs10-full-branch-Reference-warm` | 5.860 | 2.855 | 2.053 | 2.050–2.075 | 2.065 | 0 |
| `refs10-full-branch-Resolve-warm` | 5.934 | 3.057 | 1.941 | 1.913–1.944 | 1.936 | 0 |
| `refs10-full-tag-Reference-warm` | 5.884 | 2.835 | 2.075 | 2.073–2.146 | 2.055 | 0 |
| `refs10-full-tag-Resolve-warm` | 5.904 | 3.059 | 1.928 | 1.925–1.933 | 1.912 | 0 |
| `refs10-override-Reference-warm` | 15.855 | 10.384 | 1.527 | 1.524–1.603 | 1.506 | 56 |
| `refs10-override-Resolve-warm` | 15.867 | 10.571 | 1.501 | 1.494–1.528 | 1.484 | 56 |
| `refs10-miss-Reference-warm` | 9.664 | 13.542 | 0.713 | 0.713–0.718 | 0.702 | 0 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.837 | 0.836–0.851 | 0.832 | 0 |
| `refs10-Endpoints-warm` | 19.576 | 14.348 | 1.365 | 1.363–1.379 | 1.354 | 0 |
| `refs10-EndpointPair-warm` | 13.226 | 14.348 | 0.922 | 0.901–0.950 | 0.920 | 0 |
| `refs10000-branch-Resolve-warm` | 9.773 | 9.022 | 1.083 | 1.062–1.094 | 1.077 | 0 |
| `refs10000-tag-Reference-warm` | 9.769 | 5.898 | 1.657 | 1.653–1.668 | 1.631 | 0 |
| `refs10000-tag-Resolve-warm` | 9.816 | 6.133 | 1.600 | 1.584–1.614 | 1.579 | 0 |
| `refs10000-full-branch-Reference-warm` | 5.864 | 2.953 | 1.994 | 1.979–2.007 | 1.997 | 0 |
| `refs10000-full-branch-Resolve-warm` | 5.887 | 3.162 | 1.864 | 1.859–1.870 | 1.865 | 0 |
| `refs10000-full-tag-Reference-warm` | 5.839 | 2.991 | 1.951 | 1.949–1.992 | 1.977 | 0 |
| `refs10000-full-tag-Resolve-warm` | 5.885 | 3.203 | 1.838 | 1.835–1.850 | 1.831 | 0 |
| `refs10000-override-Reference-warm` | 15.966 | 10.849 | 1.473 | 1.466–1.480 | 1.476 | 56 |
| `refs10000-override-Resolve-warm` | 15.849 | 10.929 | 1.450 | 1.445–1.458 | 1.454 | 56 |
| `refs10000-miss-Reference-warm` | 9.705 | 14.492 | 0.670 | 0.668–0.672 | 0.667 | 0 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.852 | 0.847–0.853 | 0.832 | 0 |
| `refs10000-Endpoints-warm` | 19.681 | 15.173 | 1.297 | 1.293–1.370 | 1.288 | 0 |
| `refs10000-EndpointPair-warm` | 13.110 | 15.173 | 0.863 | 0.862–0.868 | 0.862 | 0 |
| `refs10000-pruned-branch-Reference-warm` | 7.537 | 8.587 | 0.878 | 0.875–0.886 | 0.872 | 0 |
| `refs10000-pruned-tag-Reference-warm` | 7.554 | 5.778 | 1.307 | 1.306–1.315 | 1.297 | 0 |
| `refs10000-pruned-full-branch-Reference-warm` | 4.798 | 2.908 | 1.650 | 1.648–1.658 | 1.670 | 0 |
| `refs10000-pruned-full-tag-Reference-warm` | 4.787 | 2.933 | 1.633 | 1.631–1.673 | 1.645 | 0 |
| `refs10000-no-heads-branch-Reference-warm` | 8.598 | 8.690 | 0.990 | 0.984–1.012 | 0.987 | 0 |
| `refs10000-no-heads-tag-Reference-warm` | 8.621 | 5.858 | 1.474 | 1.469–1.478 | 1.465 | 0 |
| `refs10000-no-heads-full-branch-Reference-warm` | 4.794 | 2.901 | 1.650 | 1.633–1.704 | 1.664 | 0 |
| `refs10000-no-heads-full-tag-Reference-warm` | 5.861 | 2.992 | 1.959 | 1.951–1.973 | 1.970 | 0 |
| `refs10000-no-tags-branch-Reference-warm` | 8.637 | 8.691 | 0.993 | 0.971–0.999 | 0.985 | 0 |
| `refs10000-no-tags-tag-Reference-warm` | 8.591 | 5.764 | 1.491 | 1.490–1.499 | 1.474 | 0 |
| `refs10000-no-tags-full-branch-Reference-warm` | 5.920 | 2.958 | 2.002 | 1.972–2.036 | 1.983 | 0 |
| `refs10000-no-tags-full-tag-Reference-warm` | 4.794 | 2.929 | 1.637 | 1.630–1.710 | 1.662 | 0 |
| `refs10000-restored-branch-Reference-warm` | 9.671 | 8.690 | 1.114 | 1.113–1.166 | 1.113 | 0 |
| `refs10000-restored-tag-Reference-warm` | 9.698 | 5.841 | 1.659 | 1.656–1.710 | 1.650 | 0 |
| `refs10000-restored-full-branch-Reference-warm` | 5.887 | 2.953 | 1.994 | 1.992–2.010 | 1.986 | 0 |
| `refs10000-restored-full-tag-Reference-warm` | 5.887 | 2.988 | 1.971 | 1.969–1.978 | 1.978 | 0 |
| `refs10000-nested-present-full-branch-Reference-warm` | 6.940 | 3.024 | 2.296 | 2.279–2.300 | 2.267 | 0 |
| `refs10000-nested-present-branch-Reference-warm` | 11.875 | 11.605 | 1.024 | 1.022–1.030 | 1.013 | 0 |
| `refs10000-nested-present-full-tag-Reference-warm` | 8.099 | 3.175 | 2.550 | 2.546–2.591 | 2.553 | 0 |
| `refs10000-nested-present-tag-Reference-warm` | 13.119 | 8.931 | 1.469 | 1.466–1.504 | 1.456 | 0 |
| `refs10000-nested-present-full-remote-Reference-warm` | 6.959 | 3.081 | 2.259 | 2.255–2.269 | 2.285 | 0 |
| `refs10000-nested-present-remote-Reference-warm` | 11.885 | 14.675 | 0.810 | 0.807–0.813 | 0.822 | 0 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 5.864 | 2.955 | 1.985 | 1.981–1.989 | 1.970 | 0 |
| `refs10000-nested-missing-branch-Reference-warm` | 9.742 | 11.520 | 0.844 | 0.841–0.882 | 0.831 | 0 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 5.834 | 3.044 | 1.917 | 1.906–1.927 | 1.924 | 0 |
| `refs10000-nested-missing-tag-Reference-warm` | 9.646 | 8.750 | 1.103 | 1.089–1.108 | 1.097 | 0 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 4.789 | 2.930 | 1.635 | 1.627–1.723 | 1.639 | 0 |
| `refs10000-nested-missing-remote-Reference-warm` | 9.658 | 14.443 | 0.670 | 0.668–0.671 | 0.674 | 0 |
| `refs10000-depth-present-32-full-tag-Reference-warm` | 65.234 | 5.042 | 12.931 | 12.895–12.985 | 12.751 | 0 |
| `refs10000-depth-present-32-tag-Reference-warm` | 68.257 | 11.733 | 5.822 | 5.801–6.037 | 5.851 | 0 |
| `refs10000-depth-present-16-full-tag-Reference-warm` | 29.250 | 4.083 | 7.172 | 7.153–7.228 | 7.135 | 0 |
| `refs10000-depth-present-16-tag-Reference-warm` | 34.161 | 10.529 | 3.243 | 3.238–3.255 | 3.248 | 0 |
| `refs10000-depth-present-9-full-tag-Reference-warm` | 17.676 | 3.709 | 4.763 | 4.747–4.883 | 4.757 | 0 |
| `refs10000-depth-present-9-tag-Reference-warm` | 22.634 | 10.025 | 2.258 | 2.255–2.269 | 2.242 | 0 |
| `refs10000-depth-present-8-full-tag-Reference-warm` | 16.145 | 3.704 | 4.358 | 4.355–4.371 | 4.419 | 0 |
| `refs10000-depth-present-8-tag-Reference-warm` | 21.248 | 10.017 | 2.116 | 2.113–2.134 | 2.120 | 0 |
| `refs10000-depth-present-2-full-tag-Reference-warm` | 8.188 | 3.338 | 2.454 | 2.448–2.462 | 2.462 | 0 |
| `refs10000-depth-present-2-tag-Reference-warm` | 13.183 | 9.528 | 1.383 | 1.381–1.387 | 1.385 | 0 |
| `refs10000-depth-missing-32-full-tag-Reference-warm` | 5.834 | 3.551 | 1.645 | 1.640–1.683 | 1.641 | 0 |
| `refs10000-depth-missing-32-tag-Reference-warm` | 9.635 | 10.319 | 0.935 | 0.933–0.942 | 0.938 | 0 |
| `refs10000-depth-missing-16-full-tag-Reference-warm` | 5.849 | 3.356 | 1.744 | 1.715–1.748 | 1.750 | 0 |
| `refs10000-depth-missing-16-tag-Reference-warm` | 9.690 | 9.840 | 0.985 | 0.984–0.992 | 0.992 | 0 |
| `refs10000-depth-missing-9-full-tag-Reference-warm` | 5.879 | 3.312 | 1.775 | 1.755–1.784 | 1.799 | 0 |
| `refs10000-depth-missing-9-tag-Reference-warm` | 9.783 | 9.649 | 1.014 | 1.011–1.020 | 0.997 | 0 |
| `refs10000-depth-missing-8-full-tag-Reference-warm` | 5.911 | 3.324 | 1.775 | 1.771–1.794 | 1.785 | 0 |
| `refs10000-depth-missing-8-tag-Reference-warm` | 9.764 | 9.607 | 1.016 | 1.011–1.066 | 1.011 | 0 |
| `refs10000-depth-missing-2-full-tag-Reference-warm` | 5.863 | 3.243 | 1.810 | 1.806–1.812 | 1.827 | 0 |
| `refs10000-depth-missing-2-tag-Reference-warm` | 9.736 | 9.381 | 1.038 | 1.034–1.043 | 1.034 | 0 |
| `refs10000-long-present-64-full-tag-Reference-warm` | 186.655 | 7.651 | 24.392 | 23.931–24.510 | 24.201 | 0 |
| `refs10000-long-present-64-tag-Reference-warm` | 192.788 | 16.557 | 11.608 | 11.175–11.702 | 11.432 | 0 |
| `refs10000-long-present-48-full-tag-Reference-warm` | 120.207 | 6.621 | 18.159 | 18.112–18.210 | 18.155 | 0 |
| `refs10000-long-present-48-tag-Reference-warm` | 125.970 | 15.116 | 8.333 | 8.277–8.359 | 8.342 | 0 |
| `refs10000-long-present-32-full-tag-Reference-warm` | 71.708 | 5.679 | 12.625 | 12.597–13.053 | 12.677 | 0 |
| `refs10000-long-present-32-tag-Reference-warm` | 77.144 | 13.788 | 5.591 | 5.491–5.616 | 5.595 | 0 |
| `refs10000-long-missing-64-full-tag-Reference-warm` | 6.178 | 4.691 | 1.320 | 1.297–1.345 | 1.324 | 0 |
| `refs10000-long-missing-64-tag-Reference-warm` | 10.511 | 13.686 | 0.768 | 0.741–0.775 | 0.762 | 0 |
| `refs10000-long-missing-48-full-tag-Reference-warm` | 6.154 | 4.598 | 1.345 | 1.333–1.414 | 1.354 | 0 |
| `refs10000-long-missing-48-tag-Reference-warm` | 10.500 | 13.171 | 0.797 | 0.795–0.801 | 0.801 | 0 |
| `refs10000-long-missing-32-full-tag-Reference-warm` | 6.115 | 4.324 | 1.427 | 1.409–1.504 | 1.448 | 0 |
| `refs10000-long-missing-32-tag-Reference-warm` | 10.370 | 12.464 | 0.832 | 0.793–0.857 | 0.835 | 0 |
| `refs10-Open-fresh` | 25.444 | 28.828 | 0.883 | 0.880–0.885 | 0.885 | 12,368 |
| `refs10-full-tag-Reference-fresh` | 35.862 | 47.701 | 0.751 | 0.749–0.758 | 0.752 | 13,344 |
| `refs10000-Open-fresh` | 218.646 | 28.794 | 7.565 | 7.496–7.626 | 7.648 | 757,181 |
| `refs10000-branch-Reference-fresh` | 237.882 | 83.601 | 2.848 | 2.831–2.864 | 2.864 | 760,565 |
| `refs10000-tag-Reference-fresh` | 238.500 | 73.353 | 3.245 | 3.190–3.309 | 3.248 | 760,525 |
| `refs10000-full-branch-Reference-fresh` | 230.837 | 64.249 | 3.602 | 3.577–3.750 | 3.619 | 758,333 |
| `refs10000-full-tag-Reference-fresh` | 228.917 | 69.922 | 3.273 | 3.239–3.284 | 3.311 | 758,317 |
| `refs10000-override-Reference-fresh` | 241.282 | 77.850 | 3.100 | 3.059–3.114 | 3.134 | 760,725 |
| `refs10000-miss-Reference-fresh` | 235.491 | 88.774 | 2.655 | 2.649–2.662 | 2.667 | 760,493 |
| `refs10000-EndpointPair-fresh` | 275.320 | 128.474 | 2.142 | 2.109–2.151 | 2.188 | 772,410 |
| `refs10000-long-present-64-full-tag-Reference-fresh` | 451.823 | 74.770 | 6.064 | 5.913–6.093 | 6.198 | 793,844 |
| `refs10000-long-present-64-tag-Reference-fresh` | 478.118 | 84.131 | 5.681 | 5.644–5.694 | 5.614 | 803,477 |
| `refs10000-long-missing-64-full-tag-Reference-fresh` | 235.092 | 71.943 | 3.292 | 3.228–3.314 | 3.276 | 760,677 |
| `refs10000-long-missing-64-tag-Reference-fresh` | 244.821 | 81.209 | 3.018 | 3.000–3.035 | 3.017 | 769,109 |
| `refs10000-long-partial2-64-full-tag-Reference-fresh` | 238.750 | 71.435 | 3.336 | 3.308–3.352 | 3.323 | 761,485 |
| `refs10000-long-partial2-64-tag-Reference-fresh` | 250.226 | 80.847 | 3.094 | 3.078–3.104 | 3.078 | 769,917 |
| `refs10000-long-partial63-64-full-tag-Reference-fresh` | 450.859 | 74.885 | 6.014 | 5.972–6.045 | 6.076 | 793,812 |
| `refs10000-long-partial63-64-tag-Reference-fresh` | 473.945 | 84.186 | 5.624 | 5.597–5.689 | 5.595 | 802,245 |
| `linear10000-History-fresh` | 14,301.425 | 24,363.960 | 0.586 | 0.557–0.596 | 0.534 | 14,031,728 |
| `linear10000-100-History-fresh` | 685.818 | 23,154.500 | 0.030 | 0.028–0.030 | 0.029 | 1,478,489 |
| `linear10000-Range-fresh` | 179.893 | 322.415 | 0.559 | 0.554–0.562 | 0.553 | 175,954 |
| `packs1-RawSeries-warm` | 586.347 | 555.271 | 1.057 | 1.053–1.069 | 1.051 | 150,018 |
| `packs1-Missing-warm` | 10.063 | 9.984 | 1.008 | 1.002–1.015 | 1.019 | 1,960 |
| `packs8-RawSeries-warm` | 584.956 | 572.450 | 1.020 | 1.019–1.027 | 1.024 | 150,018 |
| `packs8-Missing-warm` | 15.134 | 15.279 | 0.991 | 0.986–1.002 | 1.007 | 1,960 |
| `text64k-RawSeries-warm` | 50.314 | 122.673 | 0.410 | 0.409–0.411 | 0.410 | 66,290 |
| `entropy64k-RawSeries-warm` | 168.740 | 253.889 | 0.664 | 0.663–0.666 | 0.664 | 66,290 |
| `looseEntropy2m-RawSeries-warm` | 6,675.872 | 8,466.521 | 0.788 | 0.757–0.790 | 0.789 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,737.211 | 8,428.521 | 0.801 | 0.789–0.818 | 0.799 | 5,424 |
| `ofs1-RawSeries-warm` | 7.495 | 5.571 | 1.346 | 1.343–1.354 | 1.341 | 4,320 |
| `ofs1-Blob-fresh` | 46.902 | 72.574 | 0.646 | 0.645–0.650 | 0.641 | 24,881 |
| `ofs8-RawSeries-warm` | 7.592 | 5.583 | 1.358 | 1.334–1.365 | 1.336 | 4,320 |
| `ofs8-Blob-fresh` | 66.220 | 75.778 | 0.874 | 0.867–0.878 | 0.868 | 29,641 |
| `mixed32-RawSeries-warm` | 7.544 | 5.785 | 1.303 | 1.302–1.306 | 1.289 | 4,320 |
| `tree10000-first-Find-fresh` | 1,263.787 | 1,479.227 | 0.854 | 0.850–0.873 | 0.909 | 863,300 |
| `tree10000-middle-Find-fresh` | 1,267.085 | 1,480.349 | 0.853 | 0.849–0.866 | 0.914 | 863,300 |
| `tree10000-MissingPath-warm` | 0.341 | 1,389.948 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–26.7 ns with Lokad.Git
and 29.8–30.3 ns with libgit2 across the two full runs. Two further runs
measured 24.8–26.2 ns and 29.8–30.3 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.0 and 28.5 µs with Lokad.Git and 28.6 and 28.6 µs with
libgit2. Two additional processes measured ratios of 0.999 and 0.993.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.509 and 0.502 at level 1, 0.536 and 0.535 at default
compression without delta search and 0.533 and 0.533 with delta search.

A missing name among ten references gave ratios of 0.713 and 0.702.
Two extra runs put it at 0.700 and 0.694. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 1.969 and 1.957 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.559 and 0.558 times libgit2's time on the linear graph
and 0.557 and 0.555 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.907 and 0.919.

In the separate 93-case repeats, the ratios for 100,000 commits
were 0.917 and 0.927. Lokad.Git took 0.30–0.31 ms across those two processes.
The 20,000-commit case gave ratios of 0.763 and 0.764.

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
The fresh 4 KiB chain of 32 mixed deltas took 71.8 and 70.7 µs
against 85.9 and 87.3 µs for libgit2.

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
copy delivered 743 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.5 and 2.5 ms with Lokad.Git and
4.7 and 4.7 ms with libgit2. The paired median ratios were 0.539 and 0.534.
Separate runs measured 0.412 and 0.416 for the spill and 0.451 and 0.343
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
| First report, 1 | 174.2 | 228.2 | 0.762 | 0.720–0.798 | 0.757 | 46,424 |
| Later updates, 7 | 174.6 | 184.8 | 0.952 | 0.896–0.977 | 0.934 | 45,152 |
| Unchanged tips, 56 | 68.0 | 108.7 | 0.626 | 0.613–0.636 | 0.632 | 12,079 |
| All updates including first, 8 | 174.9 | 190.1 | 0.920 | 0.877–0.943 | 0.908 | 45,311 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.73–0.76 on first reports,
0.920–0.952 on later updates and 0.624–0.632 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.72–0.79 times libgit2's time. Ratios were 0.926–0.949
for later updates and 0.619–0.636 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 173–174 µs with seed 1729 and 172–174 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.895–0.920.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.25 | 7.65 | 0.687 | 1,038,920 |
| 731204 | 5.24 | 7.73 | 0.684 | 1,038,912 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 212 µs across the seven later updates.
.NET 10 took 0.2 ms and 220 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 36.3 | 37.3 | 248 |
| Same lookup after replacing one ID | 294.4 | 299.0 | 1,033,536 |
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
| Start process and read a file | 175.291 | 175.473 | 43,888 |
| Confirm an ancestor | 2.577 | 2.508 | 3,366,720 |
| Rule out an unrelated root | 2.458 | 2.440 | 3,367,512 |
| Find both merge bases | 2.539 | 2.530 | 3,690,440 |
| Walk the symmetric difference | 2.612 | 2.588 | 4,092,464 |
| Read the first commit | 0.091 | 0.087 | 127,864 |
| Walk in time order | 2.493 | 2.436 | 3,447,248 |
| Walk in topological order | 2.569 | 2.570 | 3,771,368 |
| Walk to a shallow boundary | 1.358 | 1.355 | 1,891,144 |
| Stop at the first recursive file | 0.186 | 0.192 | 250,880 |
| Find the last shared file across 128 roots | 0.649 | 0.642 | 619,832 |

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
| Lightweight | Increasing, fresh | 1,849.0 | 1,830.8 | 1,382,960 |
| Lightweight | Increasing, warm | 1,146.2 | 1,131.5 | 1,008,576 |
| Lightweight | Skewed, fresh | 1,312.3 | 1,295.9 | 1,382,848 |
| Lightweight | Skewed, warm | 1,346.5 | 1,322.7 | 1,008,000 |
| Lightweight and two annotations | Increasing, fresh | 1,332.7 | 1,315.5 | 1,389,592 |
| Lightweight and two annotations | Increasing, warm | 1,165.7 | 1,141.0 | 1,008,928 |
| Lightweight and two annotations | Skewed, fresh | 1,340.2 | 1,313.2 | 1,389,448 |
| Lightweight and two annotations | Skewed, warm | 1,188.7 | 1,157.4 | 1,008,352 |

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
| SHA-1 | 1,000 | 0.25 | 0.25 | 178,696 | 0.24 | 0.24 | 178,640 |
| SHA-1 | 10,000 | 0.18 | 0.18 | 176,920 | 0.19 | 0.18 | 176,864 |
| SHA-1 | 20,000 | 0.33 | 0.33 | 179,088 | 0.32 | 0.34 | 179,032 |
| SHA-1 | 25,000 | 0.26 | 0.25 | 180,000 | 0.25 | 0.27 | 179,944 |
| SHA-1 | 100,000 | 0.30 | 0.30 | 179,672 | 0.30 | 0.30 | 179,616 |
| SHA-256 | 1,000 | 0.26 | 0.26 | 184,576 | 0.26 | 0.25 | 184,520 |
| SHA-256 | 10,000 | 0.20 | 0.19 | 182,800 | 0.19 | 0.20 | 182,744 |
| SHA-256 | 20,000 | 0.26 | 0.28 | 184,968 | 0.26 | 0.26 | 184,912 |
| SHA-256 | 25,000 | 0.27 | 0.28 | 185,880 | 0.34 | 0.34 | 185,824 |
| SHA-256 | 100,000 | 0.35 | 0.38 | 185,552 | 0.35 | 0.36 | 185,496 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 158.38 | 156.15 | 130,023,088 |
| SHA-256 | 168.92 | 167.96 | 138,862,752 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 159.88 and
166.61 ms over 13 full walks each. The first allocated 138,862,752 bytes per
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
| SHA-1 | Newest first | 0.19 | 0.18 | 176,920 | 0.18 | 0.18 | 176,864 |
| SHA-1 | Grouped by type | 0.18 | 0.19 | 176,920 | 0.18 | 0.19 | 176,864 |
| SHA-1 | Even and odd halves | 0.26 | 0.26 | 176,920 | 0.26 | 0.26 | 176,864 |
| SHA-1 | Shuffled | 0.26 | 0.26 | 176,920 | 0.26 | 0.25 | 176,864 |
| SHA-1 | Long fork | 0.18 | 0.18 | 176,040 | 0.19 | 0.18 | 175,984 |
| SHA-1 | Long fork in two packs | 0.17 | 0.17 | 176,040 | 0.17 | 0.17 | 175,984 |
| SHA-256 | Newest first | 0.27 | 0.27 | 182,800 | 0.27 | 0.27 | 182,744 |
| SHA-256 | Grouped by type | 0.19 | 0.21 | 182,800 | 0.19 | 0.19 | 182,744 |
| SHA-256 | Even and odd halves | 0.27 | 0.27 | 182,800 | 0.27 | 0.27 | 182,744 |
| SHA-256 | Shuffled | 0.27 | 0.27 | 182,800 | 0.27 | 0.27 | 182,744 |
| SHA-256 | Long fork | 0.20 | 0.20 | 181,680 | 0.19 | 0.19 | 181,624 |
| SHA-256 | Long fork in two packs | 0.19 | 0.19 | 181,680 | 0.18 | 0.18 | 181,624 |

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
Two independent repeats gave ratios of 0.551 and 0.549 for fixed
blocks, 0.550 and 0.552 for dynamic blocks and 0.709 and 0.694
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.26 | 0.27 | 176,920 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.26 | 176,920 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,864 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.25 | 176,864 |
| .NET 10 | SHA-256 | Fixed | 0.27 | 0.28 | 182,800 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,800 |
| .NET 11 | SHA-256 | Fixed | 0.28 | 0.27 | 182,744 |
| .NET 11 | SHA-256 | Dynamic | 0.28 | 0.27 | 182,744 |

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
tip. The full walk took 26.03–26.79 ms, or 260–268 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 93 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `refs10000-Open-fresh` | 7.565 | 7.648 | 86.703 | 78.734 | 5,359,156 |
| `merge100000-Range-fresh` | 0.922 | 0.907 | 79.886 | 77.712 | 10,697,261 |
| `refs10000-full-branch-Reference-fresh` | 3.602 | 3.619 | 40.652 | 36.402 | 5,360,147 |
| `refs10000-long-present-64-full-tag-Reference-fresh` | 6.064 | 6.198 | 38.007 | 34.313 | 5,398,220 |
| `refs10000-long-partial63-64-full-tag-Reference-fresh` | 6.014 | 6.076 | 37.785 | 34.245 | 5,398,189 |
| `refs10000-full-tag-Reference-fresh` | 3.273 | 3.311 | 37.130 | 33.504 | 5,360,131 |
| `refs10000-long-missing-64-full-tag-Reference-fresh` | 3.292 | 3.276 | 36.427 | 32.804 | 5,365,051 |
| `refs10000-long-partial2-64-full-tag-Reference-fresh` | 3.336 | 3.323 | 36.213 | 32.799 | 5,365,858 |
| `refs10000-tag-Reference-fresh` | 3.245 | 3.248 | 35.996 | 32.471 | 5,362,210 |
| `refs10000-long-present-64-tag-Reference-fresh` | 5.681 | 5.614 | 33.880 | 30.996 | 5,407,725 |
| `refs10000-long-partial63-64-tag-Reference-fresh` | 5.624 | 5.595 | 33.937 | 30.628 | 5,406,492 |
| `refs10000-override-Reference-fresh` | 3.100 | 3.134 | 33.676 | 30.447 | 5,362,571 |
| `refs10000-long-partial2-64-tag-Reference-fresh` | 3.094 | 3.078 | 32.413 | 29.157 | 5,374,163 |
| `refs10000-long-missing-64-tag-Reference-fresh` | 3.018 | 3.017 | 32.209 | 29.142 | 5,373,356 |
| `refs10000-long-present-64-full-tag-Reference-warm` | 24.392 | 24.201 | 29.154 | 29.438 | 248 |
| `refs10000-branch-Reference-fresh` | 2.848 | 2.864 | 30.231 | 27.874 | 5,362,249 |
| `refs10000-miss-Reference-fresh` | 2.655 | 2.667 | 29.281 | 26.146 | 5,362,305 |
| `compression-standard-Range-fresh` | 0.707 | 0.697 | 25.889 | 24.841 | 5,168,631 |
| `refs10000-long-present-48-full-tag-Reference-warm` | 18.159 | 18.155 | 23.565 | 23.819 | 248 |
| `compression-default-Range-fresh` | 0.553 | 0.552 | 23.072 | 21.660 | 1,518,955 |
| `refs10000-depth-present-32-full-tag-Reference-warm` | 12.931 | 12.751 | 19.775 | 19.931 | 248 |
| `refs10000-EndpointPair-fresh` | 2.142 | 2.188 | 20.786 | 18.557 | 5,373,942 |
| `refs10000-long-present-32-full-tag-Reference-warm` | 12.625 | 12.677 | 19.029 | 19.199 | 248 |
| `merge25000-Range-fresh` | 0.799 | 0.794 | 19.592 | 17.785 | 2,822,479 |
| `merge20000-Range-fresh` | 0.760 | 0.753 | 17.813 | 15.967 | 2,844,995 |
| `refs10000-depth-present-16-full-tag-Reference-warm` | 7.172 | 7.135 | 15.981 | 16.045 | 248 |
| `refs10000-depth-present-9-full-tag-Reference-warm` | 4.763 | 4.757 | 14.397 | 14.574 | 248 |
| `refs10000-depth-present-8-full-tag-Reference-warm` | 4.358 | 4.419 | 14.195 | 14.140 | 248 |
| `refs10000-no-heads-full-branch-Reference-warm` | 1.650 | 1.664 | 14.055 | 14.079 | 248 |
| `refs10000-nested-present-full-branch-Reference-warm` | 2.296 | 2.267 | 13.918 | 14.211 | 248 |
| `refs10000-no-tags-full-branch-Reference-warm` | 2.002 | 1.983 | 14.065 | 14.061 | 248 |
| `refs10000-restored-full-branch-Reference-warm` | 1.994 | 1.986 | 14.008 | 14.038 | 248 |
| `refs10000-full-branch-Reference-warm` | 1.994 | 1.997 | 14.122 | 13.917 | 248 |
| `refs10000-full-tag-Reference-warm` | 1.951 | 1.977 | 14.104 | 13.913 | 248 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 1.985 | 1.970 | 13.801 | 14.111 | 248 |
| `refs10000-no-heads-full-tag-Reference-warm` | 1.959 | 1.970 | 13.877 | 13.940 | 248 |
| `refs10000-restored-full-tag-Reference-warm` | 1.971 | 1.978 | 13.812 | 13.990 | 248 |
| `refs10000-nested-present-full-remote-Reference-warm` | 2.259 | 2.285 | 13.779 | 14.017 | 248 |
| `refs10000-nested-present-full-tag-Reference-warm` | 2.550 | 2.553 | 13.869 | 13.887 | 248 |
| `refs10000-no-tags-full-tag-Reference-warm` | 1.637 | 1.662 | 13.868 | 13.809 | 248 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 1.635 | 1.639 | 13.545 | 13.922 | 248 |
| `refs10000-long-present-64-tag-Reference-warm` | 11.608 | 11.432 | 13.637 | 13.770 | 248 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 1.917 | 1.924 | 13.500 | 13.721 | 248 |
| `refs10000-depth-present-2-full-tag-Reference-warm` | 2.454 | 2.462 | 13.281 | 13.158 | 248 |
| `refs10000-full-branch-Resolve-warm` | 1.864 | 1.865 | 13.082 | 13.109 | 248 |
| `refs10000-full-tag-Resolve-warm` | 1.838 | 1.831 | 12.917 | 12.981 | 248 |
| `refs10000-depth-missing-2-full-tag-Reference-warm` | 1.810 | 1.827 | 12.986 | 12.769 | 248 |
| `refs10000-depth-missing-9-full-tag-Reference-warm` | 1.775 | 1.799 | 12.777 | 12.708 | 248 |
| `refs10000-depth-missing-8-full-tag-Reference-warm` | 1.775 | 1.785 | 12.686 | 12.514 | 248 |
| `refs10000-depth-missing-16-full-tag-Reference-warm` | 1.744 | 1.750 | 12.408 | 12.431 | 248 |
| `refs10000-depth-missing-32-full-tag-Reference-warm` | 1.645 | 1.641 | 11.845 | 11.777 | 248 |
| `refs10000-long-present-48-tag-Reference-warm` | 8.333 | 8.342 | 10.747 | 10.791 | 248 |
| `refs10000-long-missing-32-full-tag-Reference-warm` | 1.427 | 1.448 | 9.869 | 10.020 | 248 |
| `refs10000-long-missing-48-full-tag-Reference-warm` | 1.345 | 1.354 | 9.224 | 9.380 | 248 |
| `refs10000-long-missing-64-full-tag-Reference-warm` | 1.320 | 1.324 | 9.132 | 9.334 | 248 |
| `refs10000-depth-present-32-tag-Reference-warm` | 5.822 | 5.851 | 8.909 | 8.849 | 248 |
| `refs10000-long-present-32-tag-Reference-warm` | 5.591 | 5.595 | 8.230 | 8.382 | 248 |
| `compression-level1-Range-fresh` | 0.543 | 0.541 | 8.345 | 8.193 | 1,518,969 |
| `refs10000-restored-tag-Reference-warm` | 1.659 | 1.650 | 7.767 | 7.826 | 248 |
| `refs10000-tag-Reference-warm` | 1.657 | 1.631 | 7.767 | 7.706 | 248 |
| `refs10000-no-tags-tag-Reference-warm` | 1.491 | 1.474 | 7.725 | 7.724 | 248 |
| `refs10000-no-heads-tag-Reference-warm` | 1.474 | 1.465 | 7.591 | 7.622 | 248 |
| `refs10000-tag-Resolve-warm` | 1.600 | 1.579 | 7.412 | 7.560 | 248 |
| `refs10000-depth-present-16-tag-Reference-warm` | 3.243 | 3.248 | 6.682 | 6.709 | 248 |
| `refs10000-Endpoints-warm` | 1.297 | 1.288 | 6.070 | 6.033 | 496 |
| `refs10000-depth-present-9-tag-Reference-warm` | 2.258 | 2.242 | 5.805 | 5.840 | 248 |
| `refs10000-depth-present-8-tag-Reference-warm` | 2.116 | 2.120 | 5.719 | 5.686 | 248 |
| `refs10000-nested-present-tag-Reference-warm` | 1.469 | 1.456 | 5.474 | 5.493 | 248 |
| `refs10000-restored-branch-Reference-warm` | 1.114 | 1.113 | 5.167 | 5.252 | 248 |
| `refs10000-depth-present-2-tag-Reference-warm` | 1.383 | 1.385 | 5.192 | 5.218 | 248 |
| `refs10000-branch-Reference-warm` | 1.112 | 1.098 | 5.221 | 5.167 | 248 |
| `refs10000-nested-missing-tag-Reference-warm` | 1.103 | 1.097 | 5.127 | 5.220 | 248 |
| `refs10000-no-heads-branch-Reference-warm` | 0.990 | 0.987 | 5.118 | 5.138 | 248 |
| `refs10000-no-tags-branch-Reference-warm` | 0.993 | 0.985 | 5.115 | 5.114 | 248 |
| `refs10000-branch-Resolve-warm` | 1.083 | 1.077 | 5.079 | 5.077 | 248 |
| `refs10000-depth-missing-2-tag-Reference-warm` | 1.038 | 1.034 | 4.841 | 4.873 | 248 |
| `refs10000-override-Reference-warm` | 1.473 | 1.476 | 4.834 | 4.773 | 432 |
| `refs10000-override-Resolve-warm` | 1.450 | 1.454 | 4.758 | 4.761 | 432 |
| `refs10000-depth-missing-8-tag-Reference-warm` | 1.016 | 1.011 | 4.731 | 4.735 | 248 |
| `refs10000-depth-missing-9-tag-Reference-warm` | 1.014 | 0.997 | 4.738 | 4.683 | 248 |
| `refs10000-depth-missing-16-tag-Reference-warm` | 0.985 | 0.992 | 4.707 | 4.683 | 248 |
| `refs10000-depth-missing-32-tag-Reference-warm` | 0.935 | 0.938 | 4.405 | 4.409 | 248 |
| `refs10000-nested-present-branch-Reference-warm` | 1.024 | 1.013 | 4.119 | 4.136 | 248 |
| `refs10000-nested-missing-branch-Reference-warm` | 0.844 | 0.831 | 3.984 | 4.040 | 248 |
| `refs10000-long-missing-32-tag-Reference-warm` | 0.832 | 0.835 | 3.764 | 3.823 | 248 |
| `refs10000-long-missing-48-tag-Reference-warm` | 0.797 | 0.801 | 3.585 | 3.603 | 248 |
| `refs10000-long-missing-64-tag-Reference-warm` | 0.768 | 0.762 | 3.461 | 3.455 | 248 |
| `refs10000-nested-present-remote-Reference-warm` | 0.810 | 0.822 | 3.281 | 3.281 | 248 |
| `refs10000-EndpointPair-warm` | 0.863 | 0.862 | 3.238 | 3.184 | 248 |
| `refs10000-miss-Reference-warm` | 0.670 | 0.667 | 3.207 | 3.179 | 248 |
| `refs10000-nested-missing-remote-Reference-warm` | 0.670 | 0.674 | 3.112 | 3.175 | 248 |
| `refs10-Open-fresh` | 0.883 | 0.885 | 0.877 | 0.881 | 12,368 |
| `refs10-full-tag-Reference-fresh` | 0.751 | 0.752 | 0.751 | 0.756 | 13,344 |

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
packs took 12.287 and 11.811 ms with individual indexes and
10.364 and 10.602 ms with a multi-pack-index. Batch times include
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
| SHA-1 | Fresh | 374.31 | 397.06 | 326,320 |
| SHA-1 | Identical | 2.88 | 3.02 | 560 |
| SHA-1 | Alternating | 22.08 | 23.30 | 76,240 |
| SHA-256 | Fresh | 388.20 | 386.06 | 321,072 |
| SHA-256 | Identical | 2.88 | 2.83 | 560 |
| SHA-256 | Alternating | 21.70 | 23.27 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.80 and 2.79 µs
for identical queries, 22.10 and 21.72 µs for alternating endpoints and
0.38 and 0.37 ms for fresh queries.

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
| Short | Independent | Sorted | Stable | 30.6 | 30.9 | 36.3 | 31.0 | 496 |
| Short | Independent | No header | Stable | 76.7 | 84.3 | 87.6 | 75.2 | 496 |
| Short | Independent | Sorted | Changed | 35.4 | 41.6 | 47.6 | 37.1 | 496 |
| Short | Independent | No header | Changed | 352.7 | 1,030.2 | 1,101.0 | 351.1 | 1,033,768 |
| Short | Pair | Sorted | Stable | 19.2 | 19.5 | 25.7 | 20.7 | 248 |
| Short | Pair | No header | Stable | 40.0 | 44.7 | 49.2 | 40.2 | 248 |
| Short | Pair | Sorted | Changed | 24.0 | 29.5 | 38.0 | 25.3 | 648 |
| Short | Pair | No header | Changed | 310.8 | 958.9 | 1,089.2 | 314.8 | 1,033,520 |
| Full | Independent | Sorted | Stable | 19.3 | 19.6 | 25.0 | 20.4 | 496 |
| Full | Independent | No header | Stable | 20.2 | 20.5 | 25.9 | 20.4 | 496 |
| Full | Independent | Sorted | Changed | 24.1 | 29.6 | 37.0 | 24.5 | 496 |
| Full | Independent | No header | Changed | 24.7 | 31.8 | 37.4 | 25.2 | 496 |
| Full | Pair | Sorted | Stable | 13.6 | 13.7 | 19.1 | 13.8 | 248 |
| Full | Pair | No header | Stable | 13.7 | 13.8 | 17.6 | 13.9 | 248 |
| Full | Pair | Sorted | Changed | 18.2 | 20.7 | 26.9 | 18.8 | 648 |
| Full | Pair | No header | Changed | 18.5 | 23.7 | 29.0 | 18.9 | 248 |

Neither SHA-1 run recorded a generation 2 collection during changed
short-name pairs on sorted tables. With SHA-256 the stable pair
took 19.0 and 19.4 µs at the median and allocated 248 B. The changed
pair took 24.4 and 24.5 µs and allocated 472 B at the median.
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
| SHA-1 | 64 | First | 1.145 | 1.148 | 196,696 |
| SHA-1 | 64 | Second | 1.049 | 0.974 | 434,424 |
| SHA-1 | 64 | Repeated | 0.632 | 0.586 | 150,016 |
| SHA-1 | 1,024 | First | 17.128 | 17.171 | 2,887,032 |
| SHA-1 | 1,024 | Second | 15.419 | 15.604 | 3,093,424 |
| SHA-1 | 1,024 | Repeated | 14.457 | 14.449 | 2,400,256 |
| SHA-256 | 64 | First | 1.153 | 1.153 | 202,792 |
| SHA-256 | 64 | Second | 0.988 | 0.989 | 390,608 |
| SHA-256 | 64 | Repeated | 0.654 | 0.655 | 150,016 |
| SHA-256 | 1,024 | First | 18.042 | 17.325 | 2,987,400 |
| SHA-256 | 1,024 | Second | 15.624 | 15.561 | 3,010,080 |
| SHA-256 | 1,024 | Repeated | 14.750 | 14.669 | 2,400,256 |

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
| SHA-1 | First byte | First | 6,443.7 | 6,426.9 | 567,120 |
| SHA-1 | First byte | Second | 6,504.9 | 6,491.2 | 1,103,504 |
| SHA-1 | First byte | Repeated | 116.4 | 115.7 | 262,440 |
| SHA-1 | Middle byte | First | 3,798.4 | 3,801.0 | 567,656 |
| SHA-1 | Middle byte | Second | 3,769.2 | 3,764.3 | 1,104,064 |
| SHA-1 | Middle byte | Repeated | 37.9 | 36.6 | 262,440 |
| SHA-1 | Last byte | First | 1,124.4 | 1,128.9 | 567,256 |
| SHA-1 | Last byte | Second | 1,107.1 | 1,101.3 | 1,103,416 |
| SHA-1 | Last byte | Repeated | 35.3 | 35.0 | 262,440 |
| SHA-1 | Variable text | First | 6,074.3 | 6,039.2 | 568,960 |
| SHA-1 | Variable text | Second | 6,008.3 | 6,007.8 | 857,056 |
| SHA-1 | Variable text | Repeated | 100.0 | 100.5 | 262,448 |
| SHA-1 | 2 MiB spill | First | 13,738.6 | 13,728.5 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 15,115.1 | 15,093.9 | 459,976 |
| SHA-1 | 2 MiB spill | Repeated | 2,550.2 | 2,529.9 | 1,168 |
| SHA-256 | First byte | First | 6,740.7 | 6,769.5 | 568,040 |
| SHA-256 | First byte | Second | 6,809.3 | 6,822.6 | 1,103,896 |
| SHA-256 | First byte | Repeated | 115.1 | 117.1 | 262,440 |
| SHA-256 | Middle byte | First | 3,972.8 | 3,981.4 | 568,576 |
| SHA-256 | Middle byte | Second | 3,943.5 | 3,950.7 | 1,104,456 |
| SHA-256 | Middle byte | Repeated | 36.9 | 36.4 | 262,440 |
| SHA-256 | Last byte | First | 1,165.5 | 1,170.8 | 568,176 |
| SHA-256 | Last byte | Second | 1,137.8 | 1,143.6 | 1,103,808 |
| SHA-256 | Last byte | Repeated | 35.7 | 34.6 | 262,440 |
| SHA-256 | Variable text | First | 6,362.9 | 6,361.3 | 569,880 |
| SHA-256 | Variable text | Second | 6,316.0 | 6,617.2 | 857,456 |
| SHA-256 | Variable text | Repeated | 100.3 | 99.5 | 262,448 |
| SHA-256 | 2 MiB spill | First | 14,211.9 | 14,200.5 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,582.5 | 15,530.5 | 460,120 |
| SHA-256 | 2 MiB spill | Repeated | 2,582.9 | 2,592.8 | 1,168 |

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
| libgit2, first parents | 22.71 | 22.26 | 11,128,960 |
| libgit2, all parents | 66.22 | 66.83 | 29,633,256 |
| libgit2, range of 243 commits | 45.72 | 46.17 | 6,197,136 |
| libgit2, 15,631 files | 17.76 | 17.22 | 13,881,664 |
| libgit2, 4,096 shuffled paths | 23.96 | 24.08 | 4,481,368 |
| libgit2, four blobs | 5.10 | 5.10 | 1,812,344 |
| GitHub Explore, first parents | 17.32 | 16.91 | 8,310,448 |
| GitHub Explore, all parents | 51.00 | 51.31 | 23,546,984 |
| GitHub Explore, range of 321 commits | 35.51 | 35.53 | 4,120,136 |
| GitHub Explore, 2,254 files | 6.11 | 6.03 | 4,417,920 |
| GitHub Explore, 2,254 shuffled paths | 3.46 | 3.44 | 1,562,480 |
| GitHub Explore, four blobs | 1.41 | 1.41 | 650,648 |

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

- On a large sorted table, opening the repository validates names,
  IDs, ordering and peeled records and checks for replacement objects.
  The default reader can retain the validated bytes and decode names
  on demand. It remembers up to 32 lookup results, including misses.
  Enumeration builds the full dictionary. Full verification builds
  it at open and compares the complete table on reuse.

  Opening a repository with 10,000 names took 7.565 and 7.648 times the
  native time. Two repeats gave 7.598 and 7.102. Managed open time
  varied across processes despite a stable allocation of about 757 KB.
  In two separate runs of four reference cases, opening took
  404–407 µs. Adding three range cases gave 208 µs with the ranges
  first and 401 µs with the ranges last. Native open took 29 µs
  throughout. The full runs measure a mix of workloads.

  Opening and reading a qualified branch took 3.602 and 3.619 times
  the native time. The fresh 64-level tag cases include 0, 2, 63 and 64
  existing directories under `refs/tags`. Only the loose paths differ.

  On a packed table larger than 4 KiB, an exact hit by full name can
  check one record, including the peeled ID. A miss in the byte table
  requires checking the sorted header and adjacent names. For short names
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
  directories missing. The Linux reader keeps paths for two names.
  It builds each prefix only after confirming its parent exists.
  Each possible spelling gets a budget of 16,384 UTF-16 code units.
  Each directory costs its path length plus 128 units. When full
  directory objects would exceed the budget, the reader retains
  prefix strings and, if space permits, the last component of the
  first missing path. It borrows one metadata probe per walk and
  clears its path before returning it to the thread.
  On each lookup the reader checks every ancestor, including those
  beyond the budget, until it finds a missing directory. Settled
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
  a nested full name allocated 1,296–1,992 B after opening the
  repository. The next two calls used 496 B and 248 B respectively.
  For a nested short name the corresponding figures were
  4,216–5,064 B, 896 B and 248 B. The first call prepares the
  possible spellings and paths before checking for overrides.
  Once the table settled, both hash formats used zero managed bytes
  per lookup. These figures exclude repository open and depend on
  the path length.
  The 20 `refs10000-depth-*` cases keep the short tag at 66 ASCII
  bytes and vary the depth below `refs/tags` from 2 to 32. With
  all directories present, the deepest full name took 34 link checks
  and three metadata queries. The short name took 36 and six.
  With the first nested directory absent, those counts fell to two
  and three for full names, three and six for short names. These
  counts held on both runtimes and hash formats. All 20 settled
  cases allocated zero managed bytes per lookup on the VM. Once
  a path exceeds the budget, checks beyond the retained prefix can
  allocate on each call. In a separate local .NET 11 test of both
  hash formats, the first lookup at depth 32 with all parents present
  allocated 13,680–13,904 B for a full name and 18,192–18,416 B for
  a short name. With the first nested directory absent, it allocated
  1,928–2,152 B and 5,840–6,064 B respectively. The second call
  allocated 496 B for a full name or 896 B for a short name. The
  third call allocated 248 B in both cases.

  The 12 warm `refs10000-long-*` cases use 242-byte suffixes at 32, 48
  and 64 levels. With all parents present, a full tag at depth 64
  took 66 link checks and three metadata queries. A short tag took
  68 and six. All 12 cases allocated zero managed bytes per settled
  lookup in the two full runs. The deepest full name took
  24.392 and 24.201 times the native time with parents present, or
  1.320 and 1.324 times with the first nested directory absent.

  The temporary directory affects these results. In a separate VM
  check with a 45-character `TMPDIR`, both names at depth 64 allocated
  1,936 B per lookup with all parents present. With a 165-character
  `TMPDIR` they allocated 17,040 B. Extending the path by one
  directory gave ratios of 24.537 and 24.621 for the full tag.
  Adding the same 120 characters across ten directories gave 25.564
  and 25.649. Both spellings allocated zero bytes when the first
  nested directory was absent.

  A local .NET 11 check on a 274-character path with all 64
  directories present measured 32,016 B for the first full-name
  lookup and 40,032 B for the first short-name lookup.
  The next two calls used 496 B and 248 B for a full name or
  896 B and 248 B for a short name. In a separate Linux check on
  both runtimes, the median retained size of the tag parent cache
  stayed below 32 KiB per spelling. This measured only the parent
  cache by keeping 64 copies alive across a collection and taking
  the median of three trials. The check included paths as long as
  384 characters.

  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 15.9 and 15.5 µs for SHA-1
  and 16.0 and 15.5 µs for SHA-256.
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
| SHA-1 | 1 | 3,402,856 | 0.047 | 0.048 | 248 |
| SHA-1 | 8 | 27,252,192 | 0.394 | 0.392 | 1,984 |
| SHA-1 | 32 | 109,021,344 | 2.715 | 2.626 | 7,936 |
| SHA-256 | 1 | 3,647,232 | 0.058 | 0.060 | 248 |
| SHA-256 | 8 | 29,173,664 | 0.475 | 0.519 | 1,984 |
| SHA-256 | 32 | 116,707,232 | 4.277 | 4.341 | 7,936 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 347,017 reads/s, about 3.3 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 103,651 | 103,116 | 9.0 | 15.0 | 15.9 | 2,344 |
| Shared | Disjoint | 2 | 193,814 | 171,831 | 9.0 | 14.8 | 17.5 | 2,344 |
| Shared | Disjoint | 4 | 347,017 | 355,519 | 10.4 | 12.0 | 17.5 | 2,344 |
| Shared | Same | 1 | 102,685 | 100,999 | 8.6 | 14.1 | 15.6 | 2,344 |
| Shared | Same | 2 | 215,530 | 191,614 | 8.9 | 9.4 | 10.4 | 2,344 |
| Shared | Same | 4 | 351,967 | 351,343 | 10.7 | 11.8 | 16.8 | 2,952 |
| Per worker | Disjoint | 1 | 79,806 | 80,937 | 9.0 | 16.1 | 21.6 | 2,344 |
| Per worker | Disjoint | 2 | 213,811 | 202,969 | 9.0 | 9.5 | 15.6 | 2,344 |
| Per worker | Disjoint | 4 | 375,876 | 379,226 | 9.5 | 11.0 | 16.6 | 2,344 |
| Per worker | Same | 1 | 111,408 | 111,555 | 8.7 | 9.1 | 13.0 | 2,344 |
| Per worker | Same | 2 | 220,219 | 200,729 | 8.7 | 9.2 | 10.8 | 2,344 |
| Per worker | Same | 4 | 342,645 | 364,957 | 10.8 | 12.3 | 17.1 | 2,344 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 36.6 | 44.5 | 91.1 | 248 | 52 / 52 |
| Verify a raw commit during repack | 9.9 | 11.0 | 20.6 | 536 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,114.1 | 1,119.0 | 5,424 | 74.9 |
| Depth eight | 2,974.1 | 2,947.4 | 1,168 | 97.9 |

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

On 16–20 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 188 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked 18 fresh reference
cases, 32 warm depth cases, 12 nested lookups, four lookups after
restoring directories and six two-dot ranges. Two further processes repeated 93 cases,
including those near the limit or with wide spreads.
`refs10000-branch-Reference-warm` measured 1.11173 and 1.09822 in the full
runs and 1.08959 and 1.08856 in the repeats.
`refs10000-restored-branch-Reference-warm` measured 1.11440 and 1.11325 in the full
runs and 1.08410 and 1.09302 in the repeats.
`refs10000-nested-missing-tag-Reference-warm` measured 1.10320 and 1.09652 in the full
runs and 1.08925 and 1.09282 in the repeats.
Treat these cases as borderline.
The other 90 classifications agreed.

Eight additional processes checked 14 cases. The short branch met
the limit in 7/8 (1.07946–1.10163)
and the same branch after restoring the directories in 6/8 (1.08316–1.10962).
The nested short tag with missing parents met it in 7/8 (1.07352–1.10206)
and the 1,000-commit walk in 8/8 (0.97429–1.00511). Each fraction gives
the share of runs within the limit, followed by the ratio range.

The release tables use four runs per seed alongside the reader
comparisons and four more runs per seed separately.

Five load samples before and after each paired run showed at most
0.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.13% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering six ranges used the same prepared
packs. Their ratios were 0.551 and 0.544 for fixed blocks, 0.565 and 0.554
for dynamic blocks without delta search and 0.723 and 0.706 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
