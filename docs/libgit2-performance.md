# Reader performance against libgit2

In **119 of 196 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. Two cases exceeded the limit in just one run.

All 15 short ranges ran faster than libgit2. The largest gap was
looking up a fully qualified tag with a 242-byte suffix and 64
nested directories among 10,000 packed references. With all parents
present the lookup took 24.335 and 24.467 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30 ms and libgit2 took 0.33–0.34 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 13.96 ms with Lokad.Git and 24.59 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.33 ms respectively.

Reference operations accounted for 74 of the 77 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 28 | 28 | None |
| Git repacks | 6 | 6 | None |
| References | 40 | 114 | 9 fresh operations. Warm cases include 38 full names, 17 short tags, 4 short branches, 4 loose overrides and 2 independent endpoint lookups. |
| History | 17 | 17 | None |
| Storage | 6 | 6 | None |
| Trees | 8 | 8 | None |
| Blobs | 14 | 17 | Repeated raw reads of the three 4 KiB chains |

Each case carries the same weight. The 114 reference cases include
40 stress cases that vary tag name length and directory depth.
Of the other 156 cases, 107 met the limit in both runs. The moving
release report is measured separately.

## Paired measurements

Times are in **µs per operation**. A sequence of 3,000 paths or 64 raw
reads counts as one operation. Managed allocations are bytes on the
calling thread, excluding the reusable destination. Fresh includes
opening the repository. Reopening the same directory can reuse validated
reference bytes. The eight `rotate3` cases alternate among three
repositories. Remote names have one dominant ID, three IDs cycling
by line (`cycle`) or by group of four (`cluster`), or varying name
lengths with the ID changing on every line (`mixed`).
Warm reuses an open reader. The filesystem page cache stayed warm.

Each reader performed three warmup batches and 11 timed batches per case.
The order within each pair alternated. The second process reversed case
order. We checked the full output, including every item in each sequence.

Times, allocations and ratios are independent medians. **Ratio** is
Lokad.Git time divided by libgit2 time within a pair. **Middle nine**
excludes the highest and lowest paired ratios. **Repeat** gives the
second run’s median ratio. The target is 1.10 or lower in each run.

| Operation | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Open loose repository | 17.168 | 29.147 | 0.589 | 0.584–0.613 | 0.588 | 6,688 |
| Open packed repository | 23.861 | 28.741 | 0.829 | 0.827–0.832 | 0.829 | 8,600 |
| Loose release, independent, warm | 31.850 | 35.953 | 0.885 | 0.876–0.892 | 0.895 | 3,472 |
| Packed release, independent, warm | 22.233 | 21.665 | 1.023 | 0.994–1.071 | 1.018 | 2,464 |
| Packed release, paired, warm | 15.647 | 21.612 | 0.724 | 0.721–0.726 | 0.726 | 2,464 |
| Short branch, 10,000 refs, warm | 9.574 | 8.697 | 1.101 | 1.092–1.111 | 1.094 | 0 |
| 1,000 commits, first-parent walk, warm | 28.311 | 28.583 | 0.997 | 0.977–1.016 | 0.994 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,078.341 | 2,172.458 | 0.497 | 0.492–0.503 | 0.499 | 1,280,617 |
| Same IDs, Git level 1, fresh | 1,074.885 | 2,159.980 | 0.497 | 0.496–0.507 | 0.494 | 1,280,616 |
| Same IDs, Git default without deltas, fresh | 1,729.076 | 3,272.214 | 0.528 | 0.516–0.532 | 0.526 | 1,280,616 |
| Same IDs, Git default with delta search, fresh | 1,727.654 | 3,282.835 | 0.527 | 0.521–0.532 | 0.520 | 1,280,616 |
| 10,000 commits with merges, fresh | 13,955.620 | 24,589.400 | 0.567 | 0.536–0.587 | 0.527 | 14,119,781 |
| First 100 in time order, fresh | 724.120 | 24,492.860 | 0.029 | 0.029–0.030 | 0.029 | 1,479,375 |
| Full topological walk, fresh | 15,563.812 | 25,055.940 | 0.634 | 0.605–0.651 | 0.577 | 15,668,916 |
| Range of 100, 1,000 commits with merges, fresh | 161.986 | 316.803 | 0.511 | 0.506–0.513 | 0.510 | 178,706 |
| Range of 100, 10,000 commits with merges, fresh | 184.311 | 333.945 | 0.553 | 0.547–0.555 | 0.552 | 176,930 |
| Range of 100, 20,000 commits with merges, fresh | 253.280 | 334.792 | 0.757 | 0.748–0.770 | 0.754 | 179,098 |
| Range of 100, 25,000 commits with merges, fresh | 260.084 | 323.823 | 0.793 | 0.783–0.810 | 0.787 | 180,010 |
| Range of 100, 100,000 commits with merges, fresh | 303.123 | 335.147 | 0.902 | 0.876–0.943 | 0.919 | 179,682 |
| Range of 100, 10,000 commits, newest first, fresh | 181.842 | 326.818 | 0.562 | 0.554–0.584 | 0.555 | 176,930 |
| Range of 100, 10,000 commits, grouped by type, fresh | 179.787 | 323.326 | 0.556 | 0.551–0.561 | 0.552 | 176,930 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 260.331 | 325.096 | 0.799 | 0.791–0.814 | 0.791 | 176,930 |
| Range of 100, 10,000 commits, shuffled, fresh | 261.019 | 333.535 | 0.782 | 0.772–0.798 | 0.783 | 176,930 |
| Range of 100, 10,000 commits, long fork, fresh | 178.228 | 326.191 | 0.547 | 0.544–0.554 | 0.544 | 176,050 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 170.006 | 347.617 | 0.487 | 0.475–0.493 | 0.481 | 176,050 |
| Range of 100, 10,000 commits, Git level 1, fresh | 180.686 | 333.324 | 0.542 | 0.537–0.547 | 0.541 | 176,930 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 250.642 | 458.825 | 0.547 | 0.544–0.581 | 0.540 | 176,930 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 374.675 | 530.488 | 0.708 | 0.696–0.717 | 0.695 | 326,388 |
| 64 raw reads across 64 packs, warm | 606.345 | 688.337 | 0.881 | 0.872–0.899 | 0.893 | 170,082 |
| Absent ID in 64 packs, warm | 58.314 | 64.682 | 0.906 | 0.869–0.911 | 0.903 | 1,960 |
| Path 32 directories deep, fresh | 108.489 | 105.287 | 1.030 | 1.026–1.037 | 1.015 | 167,508 |
| Last of 10,000 files, fresh | 1,268.982 | 1,485.499 | 0.858 | 0.845–0.882 | 0.914 | 863,308 |
| 3,000 shuffled paths, warm | 1,630.288 | 4,187,883.700 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.051 | 3,171.763 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,198.843 | 3,196.340 | 0.375 | 0.371–0.376 | 0.381 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,106.208 | 3,872.069 | 0.544 | 0.538–0.546 | 0.462 | 2,700,760 |
| 4 KiB packed blob, warm | 0.174 | 7.268 | 0.024 | 0.024–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.607 | 71.672 | 0.594 | 0.584–0.598 | 0.599 | 19,352 |
| 8 MiB loose blob, warm | 19,790.483 | 22,624.060 | 0.875 | 0.865–0.877 | 0.873 | 10,200 |
| 512 KiB text, verified, warm | 510.024 | 1,081.914 | 0.471 | 0.469–0.473 | 0.347 | 525,114 |
| 512 KiB random bytes, verified, warm | 1,436.999 | 2,127.329 | 0.671 | 0.658–0.696 | 0.629 | 525,116 |
| 64 MiB text, verified, warm | 86,808.600 | 171,862.900 | 0.496 | 0.485–0.509 | 0.498 | 1,304 |
| 32 mixed deltas, fresh | 70.556 | 86.555 | 0.816 | 0.809–0.834 | 0.780 | 38,249 |
| 8 mixed deltas, 256 KiB, verified, warm | 30.148 | 345.355 | 0.087 | 0.086–0.088 | 0.073 | 262,459 |
| 50 mixed deltas, 256 KiB text, verified, warm | 30.210 | 347.719 | 0.087 | 0.082–0.087 | 0.073 | 262,467 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 44.868 | 349.912 | 0.128 | 0.128–0.130 | 0.115 | 262,459 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,544.609 | 4,760.172 | 0.534 | 0.514–0.542 | 0.532 | 1,168 |

<details>
<summary>All 149 remaining paired measurements</summary>

Use these case names with `--suite all --filter` in the
[paired runner](../benchmarks/libgit2/README.md#select-and-check-cases).
`Reference` returns the direct ID. `Resolve` follows a tag to its commit.
`Endpoints` uses independent calls and `EndpointPair` shares a snapshot.
`RawSeries` across packs copies 64 objects. In the blob and delta cases
it verifies and copies one object.

| Case | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `loose-Commit-warm` | 0.026 | 0.030 | 0.858 | 0.853–0.866 | 0.828 | 0 |
| `loose-Diff-warm` | 1.184 | 6.131 | 0.193 | 0.188–0.194 | 0.192 | 1,960 |
| `loose-Release-fresh` | 130.576 | 143.437 | 0.902 | 0.862–0.918 | 0.912 | 69,513 |
| `loose-ReleasePair-warm` | 26.043 | 34.857 | 0.747 | 0.743–0.751 | 0.743 | 3,152 |
| `loose-ReleasePair-fresh` | 123.815 | 142.971 | 0.866 | 0.865–0.874 | 0.876 | 69,153 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.829 | 0.810–0.836 | 0.830 | 0 |
| `packed-Diff-warm` | 1.203 | 6.213 | 0.194 | 0.190–0.195 | 0.192 | 1,960 |
| `packed-Release-fresh` | 87.047 | 111.225 | 0.782 | 0.772–0.786 | 0.779 | 30,249 |
| `packed-ReleasePair-fresh` | 76.288 | 111.019 | 0.688 | 0.684–0.689 | 0.688 | 29,961 |
| `wide-Find-warm` | 0.085 | 120.797 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.101 | 1.098 | 0.092 | 0.092–0.094 | 0.092 | 0 |
| `history-Diff-warm` | 119.683 | 298.567 | 0.401 | 0.392–0.402 | 0.397 | 1,336 |
| `wide-Find-fresh` | 185.629 | 197.107 | 0.944 | 0.938–0.946 | 0.927 | 183,061 |
| `history-Diff-fresh` | 380.896 | 420.538 | 0.905 | 0.860–0.909 | 0.901 | 224,798 |
| `Loose4MiB-Blob-warm` | 9,754.142 | 11,240.764 | 0.869 | 0.860–0.880 | 0.864 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.174 | 5.852 | 0.030 | 0.030–0.030 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 67.379 | 83.670 | 0.805 | 0.801–0.808 | 0.770 | 37,801 |
| `refs10-branch-Reference-warm` | 9.573 | 8.348 | 1.148 | 1.139–1.180 | 1.133 | 0 |
| `refs10-branch-Resolve-warm` | 9.592 | 8.563 | 1.120 | 1.118–1.167 | 1.110 | 0 |
| `refs10-tag-Reference-warm` | 9.528 | 5.574 | 1.713 | 1.708–1.725 | 1.698 | 0 |
| `refs10-tag-Resolve-warm` | 9.572 | 5.782 | 1.654 | 1.650–1.660 | 1.639 | 0 |
| `refs10-full-branch-Reference-warm` | 5.895 | 2.854 | 2.072 | 2.042–2.180 | 2.030 | 0 |
| `refs10-full-branch-Resolve-warm` | 5.912 | 3.069 | 1.930 | 1.903–1.943 | 1.900 | 0 |
| `refs10-full-tag-Reference-warm` | 5.785 | 2.850 | 2.034 | 2.027–2.100 | 2.013 | 0 |
| `refs10-full-tag-Resolve-warm` | 5.833 | 3.070 | 1.898 | 1.892–1.908 | 1.873 | 0 |
| `refs10-override-Reference-warm` | 15.741 | 10.396 | 1.513 | 1.505–1.517 | 1.496 | 56 |
| `refs10-override-Resolve-warm` | 15.716 | 10.571 | 1.487 | 1.485–1.489 | 1.479 | 56 |
| `refs10-miss-Reference-warm` | 9.511 | 13.626 | 0.698 | 0.694–0.704 | 0.693 | 0 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.821 | 0.793–0.840 | 0.884 | 0 |
| `refs10-Endpoints-warm` | 19.226 | 14.333 | 1.340 | 1.338–1.349 | 1.335 | 0 |
| `refs10-EndpointPair-warm` | 12.924 | 14.325 | 0.901 | 0.899–0.905 | 0.898 | 0 |
| `refs10000-branch-Resolve-warm` | 9.706 | 9.037 | 1.072 | 1.052–1.104 | 1.068 | 0 |
| `refs10000-tag-Reference-warm` | 9.506 | 5.878 | 1.621 | 1.601–1.628 | 1.641 | 0 |
| `refs10000-tag-Resolve-warm` | 9.565 | 6.125 | 1.565 | 1.556–1.583 | 1.572 | 0 |
| `refs10000-full-branch-Reference-warm` | 5.810 | 2.938 | 1.979 | 1.965–2.006 | 1.963 | 0 |
| `refs10000-full-branch-Resolve-warm` | 5.848 | 3.195 | 1.826 | 1.761–1.843 | 1.847 | 0 |
| `refs10000-full-tag-Reference-warm` | 5.790 | 3.003 | 1.922 | 1.882–1.975 | 1.911 | 0 |
| `refs10000-full-tag-Resolve-warm` | 5.848 | 3.240 | 1.805 | 1.801–1.826 | 1.792 | 0 |
| `refs10000-override-Reference-warm` | 16.091 | 10.807 | 1.466 | 1.446–1.492 | 1.464 | 56 |
| `refs10000-override-Resolve-warm` | 16.446 | 11.290 | 1.450 | 1.447–1.522 | 1.445 | 56 |
| `refs10000-miss-Reference-warm` | 9.834 | 14.820 | 0.665 | 0.660–0.670 | 0.663 | 0 |
| `refs10000-Commit-warm` | 0.026 | 0.030 | 0.840 | 0.830–0.859 | 0.830 | 0 |
| `refs10000-Endpoints-warm` | 19.416 | 15.053 | 1.291 | 1.289–1.327 | 1.273 | 0 |
| `refs10000-EndpointPair-warm` | 13.180 | 15.394 | 0.864 | 0.845–0.875 | 0.857 | 0 |
| `refs10000-pruned-branch-Reference-warm` | 7.430 | 8.589 | 0.868 | 0.862–0.875 | 0.866 | 0 |
| `refs10000-pruned-tag-Reference-warm` | 7.449 | 5.790 | 1.291 | 1.260–1.311 | 1.289 | 0 |
| `refs10000-pruned-full-branch-Reference-warm` | 4.731 | 2.882 | 1.643 | 1.638–1.652 | 1.628 | 0 |
| `refs10000-pruned-full-tag-Reference-warm` | 4.742 | 2.932 | 1.614 | 1.595–1.634 | 1.612 | 0 |
| `refs10000-no-heads-branch-Reference-warm` | 8.495 | 8.670 | 0.976 | 0.957–0.985 | 0.978 | 0 |
| `refs10000-no-heads-tag-Reference-warm` | 8.487 | 5.806 | 1.460 | 1.455–1.546 | 1.448 | 0 |
| `refs10000-no-heads-full-branch-Reference-warm` | 4.774 | 2.876 | 1.662 | 1.655–1.669 | 1.629 | 0 |
| `refs10000-no-heads-full-tag-Reference-warm` | 5.810 | 2.994 | 1.947 | 1.907–1.982 | 1.927 | 0 |
| `refs10000-no-tags-branch-Reference-warm` | 8.619 | 8.706 | 0.988 | 0.984–1.012 | 0.985 | 0 |
| `refs10000-no-tags-tag-Reference-warm` | 8.570 | 5.812 | 1.476 | 1.468–1.484 | 1.475 | 0 |
| `refs10000-no-tags-full-branch-Reference-warm` | 5.792 | 2.984 | 1.940 | 1.934–1.954 | 1.964 | 0 |
| `refs10000-no-tags-full-tag-Reference-warm` | 4.768 | 2.947 | 1.620 | 1.604–1.625 | 1.638 | 0 |
| `refs10000-restored-branch-Reference-warm` | 9.566 | 8.689 | 1.101 | 1.099–1.108 | 1.088 | 0 |
| `refs10000-restored-tag-Reference-warm` | 9.597 | 5.855 | 1.640 | 1.627–1.642 | 1.620 | 0 |
| `refs10000-restored-full-branch-Reference-warm` | 5.819 | 2.968 | 1.958 | 1.953–1.984 | 1.940 | 0 |
| `refs10000-restored-full-tag-Reference-warm` | 5.790 | 2.966 | 1.954 | 1.949–1.961 | 1.927 | 0 |
| `refs10000-nested-present-full-branch-Reference-warm` | 7.051 | 3.046 | 2.315 | 2.306–2.360 | 2.286 | 0 |
| `refs10000-nested-present-branch-Reference-warm` | 11.773 | 11.551 | 1.019 | 1.010–1.024 | 1.023 | 0 |
| `refs10000-nested-present-full-tag-Reference-warm` | 8.352 | 3.233 | 2.564 | 2.472–2.653 | 2.551 | 0 |
| `refs10000-nested-present-tag-Reference-warm` | 13.010 | 8.866 | 1.465 | 1.441–1.485 | 1.467 | 0 |
| `refs10000-nested-present-full-remote-Reference-warm` | 6.915 | 3.043 | 2.271 | 2.267–2.279 | 2.262 | 0 |
| `refs10000-nested-present-remote-Reference-warm` | 11.850 | 14.614 | 0.812 | 0.807–0.824 | 0.813 | 0 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 5.826 | 2.958 | 1.972 | 1.964–1.979 | 1.962 | 0 |
| `refs10000-nested-missing-branch-Reference-warm` | 9.665 | 11.532 | 0.836 | 0.830–0.858 | 0.835 | 0 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 5.885 | 3.138 | 1.903 | 1.856–1.941 | 1.907 | 0 |
| `refs10000-nested-missing-tag-Reference-warm` | 9.562 | 8.786 | 1.090 | 1.087–1.099 | 1.099 | 0 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 4.769 | 2.949 | 1.618 | 1.610–1.636 | 1.620 | 0 |
| `refs10000-nested-missing-remote-Reference-warm` | 9.581 | 14.424 | 0.664 | 0.661–0.691 | 0.666 | 0 |
| `refs10000-depth-present-32-full-tag-Reference-warm` | 65.159 | 5.082 | 12.815 | 12.765–13.096 | 12.682 | 0 |
| `refs10000-depth-present-32-tag-Reference-warm` | 68.630 | 11.880 | 5.821 | 5.692–5.913 | 5.828 | 0 |
| `refs10000-depth-present-16-full-tag-Reference-warm` | 29.794 | 4.195 | 7.154 | 6.954–7.302 | 7.103 | 0 |
| `refs10000-depth-present-16-tag-Reference-warm` | 34.060 | 10.509 | 3.235 | 3.215–3.318 | 3.250 | 0 |
| `refs10000-depth-present-9-full-tag-Reference-warm` | 17.655 | 3.736 | 4.707 | 4.628–4.784 | 4.755 | 0 |
| `refs10000-depth-present-9-tag-Reference-warm` | 22.707 | 10.125 | 2.221 | 2.187–2.264 | 2.265 | 0 |
| `refs10000-depth-present-8-full-tag-Reference-warm` | 16.351 | 3.695 | 4.403 | 4.366–4.590 | 4.358 | 0 |
| `refs10000-depth-present-8-tag-Reference-warm` | 21.150 | 10.034 | 2.110 | 2.104–2.154 | 2.124 | 0 |
| `refs10000-depth-present-2-full-tag-Reference-warm` | 8.144 | 3.424 | 2.431 | 2.375–2.478 | 2.428 | 0 |
| `refs10000-depth-present-2-tag-Reference-warm` | 13.108 | 9.537 | 1.376 | 1.371–1.399 | 1.394 | 0 |
| `refs10000-depth-missing-32-full-tag-Reference-warm` | 5.857 | 3.580 | 1.631 | 1.625–1.697 | 1.608 | 0 |
| `refs10000-depth-missing-32-tag-Reference-warm` | 9.617 | 10.379 | 0.926 | 0.921–0.944 | 0.924 | 0 |
| `refs10000-depth-missing-16-full-tag-Reference-warm` | 5.836 | 3.341 | 1.747 | 1.727–1.755 | 1.712 | 0 |
| `refs10000-depth-missing-16-tag-Reference-warm` | 9.718 | 9.869 | 0.981 | 0.978–0.986 | 0.988 | 0 |
| `refs10000-depth-missing-9-full-tag-Reference-warm` | 5.863 | 3.293 | 1.783 | 1.766–1.787 | 1.756 | 0 |
| `refs10000-depth-missing-9-tag-Reference-warm` | 9.782 | 9.770 | 1.007 | 0.968–1.038 | 1.002 | 0 |
| `refs10000-depth-missing-8-full-tag-Reference-warm` | 5.903 | 3.320 | 1.777 | 1.773–1.797 | 1.742 | 0 |
| `refs10000-depth-missing-8-tag-Reference-warm` | 9.682 | 9.694 | 0.999 | 0.995–1.005 | 0.992 | 0 |
| `refs10000-depth-missing-2-full-tag-Reference-warm` | 5.876 | 3.252 | 1.804 | 1.775–1.817 | 1.780 | 0 |
| `refs10000-depth-missing-2-tag-Reference-warm` | 9.722 | 9.560 | 1.018 | 1.013–1.025 | 1.026 | 0 |
| `refs10000-long-present-64-full-tag-Reference-warm` | 188.259 | 7.704 | 24.335 | 24.033–24.621 | 24.467 | 0 |
| `refs10000-long-present-64-tag-Reference-warm` | 191.546 | 16.702 | 11.474 | 11.381–11.548 | 11.628 | 0 |
| `refs10000-long-present-48-full-tag-Reference-warm` | 121.762 | 6.702 | 18.097 | 18.047–18.480 | 18.343 | 0 |
| `refs10000-long-present-48-tag-Reference-warm` | 128.337 | 15.496 | 8.228 | 8.187–8.442 | 8.544 | 0 |
| `refs10000-long-present-32-full-tag-Reference-warm` | 72.207 | 5.719 | 12.576 | 12.532–12.713 | 12.706 | 0 |
| `refs10000-long-present-32-tag-Reference-warm` | 77.973 | 13.976 | 5.553 | 5.334–5.644 | 5.618 | 0 |
| `refs10000-long-missing-64-full-tag-Reference-warm` | 6.040 | 4.597 | 1.315 | 1.288–1.353 | 1.302 | 0 |
| `refs10000-long-missing-64-tag-Reference-warm` | 10.594 | 13.794 | 0.754 | 0.744–0.774 | 0.760 | 0 |
| `refs10000-long-missing-48-full-tag-Reference-warm` | 6.141 | 4.611 | 1.344 | 1.320–1.432 | 1.339 | 0 |
| `refs10000-long-missing-48-tag-Reference-warm` | 10.434 | 13.988 | 0.776 | 0.750–0.782 | 0.792 | 0 |
| `refs10000-long-missing-32-full-tag-Reference-warm` | 6.114 | 4.334 | 1.415 | 1.395–1.464 | 1.435 | 0 |
| `refs10000-long-missing-32-tag-Reference-warm` | 10.496 | 12.593 | 0.821 | 0.781–0.853 | 0.834 | 0 |
| `refs10-Open-fresh` | 25.397 | 28.662 | 0.886 | 0.881–0.887 | 0.877 | 12,384 |
| `refs10-full-tag-Reference-fresh` | 35.776 | 47.070 | 0.760 | 0.756–0.777 | 0.752 | 13,360 |
| `refs10000-Open-fresh` | 55.483 | 28.656 | 1.937 | 1.902–1.965 | 1.895 | 6,744 |
| `refs10000-rotate3-Open-fresh` | 91.342 | 29.296 | 3.122 | 3.029–3.154 | 3.127 | 7,530 |
| `refs10000-rotate3-full-tag-Reference-fresh` | 67.432 | 70.294 | 0.960 | 0.954–0.975 | 0.926 | 8,667 |
| `refs10000-rotate3-cycle-Open-fresh` | 96.948 | 29.254 | 3.307 | 3.282–3.452 | 3.359 | 6,792 |
| `refs10000-rotate3-cycle-full-tag-Reference-fresh` | 67.680 | 70.129 | 0.963 | 0.960–0.977 | 0.934 | 8,682 |
| `refs10000-rotate3-cluster-Open-fresh` | 76.332 | 29.320 | 2.600 | 1.924–3.012 | 2.985 | 7,450 |
| `refs10000-rotate3-cluster-full-tag-Reference-fresh` | 67.101 | 70.135 | 0.957 | 0.954–0.965 | 0.942 | 8,668 |
| `refs10000-rotate3-mixed-Open-fresh` | 131.496 | 28.994 | 4.517 | 4.503–4.546 | 4.579 | 6,792 |
| `refs10000-rotate3-mixed-full-tag-Reference-fresh` | 68.459 | 69.909 | 0.978 | 0.961–0.989 | 0.939 | 8,684 |
| `refs10000-branch-Reference-fresh` | 73.373 | 82.971 | 0.885 | 0.880–0.893 | 0.831 | 10,496 |
| `refs10000-tag-Reference-fresh` | 74.312 | 72.514 | 1.015 | 0.982–1.022 | 0.974 | 10,456 |
| `refs10000-full-branch-Reference-fresh` | 66.682 | 64.643 | 1.038 | 1.029–1.051 | 1.003 | 8,264 |
| `refs10000-full-tag-Reference-fresh` | 66.824 | 69.436 | 0.961 | 0.954–0.972 | 0.914 | 8,248 |
| `refs10000-override-Reference-fresh` | 78.785 | 77.290 | 1.018 | 1.016–1.020 | 0.979 | 10,656 |
| `refs10000-miss-Reference-fresh` | 75.408 | 92.394 | 0.815 | 0.802–0.825 | 0.780 | 10,424 |
| `refs10000-EndpointPair-fresh` | 111.970 | 130.841 | 0.854 | 0.847–0.857 | 0.805 | 22,296 |
| `refs10000-long-present-64-full-tag-Reference-fresh` | 249.891 | 74.390 | 3.361 | 3.345–3.421 | 3.239 | 9,200 |
| `refs10000-long-present-64-tag-Reference-fresh` | 265.194 | 84.033 | 3.156 | 3.101–3.211 | 3.059 | 19,008 |
| `refs10000-long-missing-64-full-tag-Reference-fresh` | 69.755 | 71.480 | 0.979 | 0.967–0.997 | 0.912 | 9,968 |
| `refs10000-long-missing-64-tag-Reference-fresh` | 79.560 | 80.623 | 0.985 | 0.965–0.990 | 0.926 | 18,400 |
| `refs10000-long-partial2-64-full-tag-Reference-fresh` | 71.555 | 71.225 | 1.004 | 1.000–1.007 | 0.959 | 9,577 |
| `refs10000-long-partial2-64-tag-Reference-fresh` | 81.884 | 80.794 | 1.014 | 1.013–1.028 | 0.986 | 18,185 |
| `refs10000-long-partial63-64-full-tag-Reference-fresh` | 244.660 | 73.945 | 3.275 | 3.254–3.341 | 3.128 | 9,816 |
| `refs10000-long-partial63-64-tag-Reference-fresh` | 251.721 | 83.344 | 3.022 | 3.007–3.030 | 2.908 | 18,424 |
| `linear10000-History-fresh` | 14,360.470 | 24,538.640 | 0.584 | 0.567–0.606 | 0.542 | 14,031,691 |
| `linear10000-100-History-fresh` | 691.548 | 23,155.620 | 0.030 | 0.030–0.030 | 0.029 | 1,478,495 |
| `linear10000-Range-fresh` | 182.348 | 326.012 | 0.558 | 0.552–0.570 | 0.548 | 175,962 |
| `packs1-RawSeries-warm` | 593.182 | 565.916 | 1.054 | 1.041–1.090 | 1.039 | 150,018 |
| `packs1-Missing-warm` | 10.175 | 9.996 | 1.015 | 1.010–1.045 | 1.006 | 1,960 |
| `packs8-RawSeries-warm` | 587.206 | 573.403 | 1.025 | 1.013–1.035 | 1.012 | 150,018 |
| `packs8-Missing-warm` | 15.059 | 15.193 | 0.992 | 0.991–1.000 | 0.994 | 1,960 |
| `text64k-RawSeries-warm` | 50.892 | 122.873 | 0.415 | 0.413–0.419 | 0.411 | 66,290 |
| `entropy64k-RawSeries-warm` | 169.674 | 256.990 | 0.661 | 0.652–0.669 | 0.662 | 66,290 |
| `looseEntropy2m-RawSeries-warm` | 6,703.811 | 8,491.471 | 0.790 | 0.780–0.801 | 0.785 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,849.669 | 8,478.657 | 0.802 | 0.798–0.815 | 0.801 | 5,424 |
| `ofs1-RawSeries-warm` | 7.725 | 5.712 | 1.343 | 1.304–1.361 | 1.330 | 4,320 |
| `ofs1-Blob-fresh` | 47.216 | 72.755 | 0.649 | 0.614–0.654 | 0.639 | 24,889 |
| `ofs8-RawSeries-warm` | 7.425 | 5.589 | 1.330 | 1.318–1.363 | 1.341 | 4,320 |
| `ofs8-Blob-fresh` | 66.632 | 75.953 | 0.880 | 0.874–0.916 | 0.863 | 29,649 |
| `mixed32-RawSeries-warm` | 7.634 | 5.810 | 1.309 | 1.304–1.334 | 1.289 | 4,320 |
| `tree10000-first-Find-fresh` | 1,274.015 | 1,487.148 | 0.854 | 0.845–0.864 | 0.910 | 863,308 |
| `tree10000-middle-Find-fresh` | 1,264.765 | 1,479.135 | 0.857 | 0.851–0.875 | 0.912 | 863,308 |
| `tree10000-MissingPath-warm` | 0.337 | 1,389.651 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–26.4 ns with Lokad.Git
and 29.8–30.5 ns with libgit2 across the two full runs. Two further runs
measured 24.8–26.1 ns and 29.9–30.5 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.3 and 28.5 µs with Lokad.Git and 28.6 and 28.6 µs with
libgit2. Two additional processes measured ratios of 0.997 and 0.985.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.505 and 0.499 at level 1, 0.537 and 0.533 at default
compression without delta search and 0.536 and 0.539 with delta search.

A missing name among ten references gave ratios of 0.698 and 0.693.
Two extra runs put it at 0.704 and 0.696. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 1.979 and 1.976 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.555 and 0.554 times libgit2's time on the linear graph
and 0.555 and 0.557 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.902 and 0.912.

In the separate 101-case repeats, the ratios for 100,000 commits
were 0.917 and 0.911. Lokad.Git took 0.30 ms across those two processes.
The 20,000-commit case gave ratios of 0.763 and 0.756.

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
The fresh 4 KiB chain of 32 mixed deltas took 70.6 and 68.6 µs
against 86.6 and 86.9 µs for libgit2.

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
copy delivered 737 MiB/s with Lokad.Git and 372 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.5 and 2.5 ms with Lokad.Git and
4.8 and 4.7 ms with libgit2. The paired median ratios were 0.534 and 0.532.
Separate runs measured 0.416 and 0.415 for the spill and 0.448 and 0.342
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
| First report, 1 | 173.2 | 227.0 | 0.765 | 0.729–0.851 | 0.755 | 46,424 |
| Later updates, 7 | 174.8 | 183.4 | 0.956 | 0.908–0.988 | 0.950 | 45,152 |
| Unchanged tips, 56 | 68.5 | 110.0 | 0.624 | 0.613–0.636 | 0.627 | 12,079 |
| All updates including first, 8 | 175.8 | 188.6 | 0.933 | 0.888–0.953 | 0.916 | 45,311 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.74–0.76 on first reports,
0.933–0.956 on later updates and 0.618–0.632 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.73–0.77 times libgit2's time. Ratios were 0.930–0.954
for later updates and 0.618–0.628 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 172–183 µs with seed 1729 and 170–176 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.904–0.933.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.22 | 7.67 | 0.682 | 1,038,920 |
| 731204 | 5.25 | 7.68 | 0.682 | 1,038,912 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 214 µs across the seven later updates.
.NET 10 took 0.2 ms and 218 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 38.4 | 39.4 | 248 |
| Same lookup after replacing one ID | 297.4 | 302.9 | 1,033,544 |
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
| Start process and read a file | 180.829 | 179.599 | 51,280 |
| Confirm an ancestor | 2.629 | 2.546 | 3,366,728 |
| Rule out an unrelated root | 2.532 | 2.458 | 3,367,520 |
| Find both merge bases | 2.597 | 2.555 | 3,690,448 |
| Walk the symmetric difference | 2.620 | 2.621 | 4,092,472 |
| Read the first commit | 0.088 | 0.088 | 127,872 |
| Walk in time order | 2.478 | 2.476 | 3,447,256 |
| Walk in topological order | 2.556 | 2.551 | 3,771,376 |
| Walk to a shallow boundary | 1.366 | 1.363 | 1,891,152 |
| Stop at the first recursive file | 0.186 | 0.192 | 250,888 |
| Find the last shared file across 128 roots | 0.655 | 0.643 | 619,840 |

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
| Lightweight | Increasing, fresh | 1,787.8 | 1,779.1 | 1,320,944 |
| Lightweight | Increasing, warm | 1,152.3 | 1,161.8 | 1,008,576 |
| Lightweight | Skewed, fresh | 1,303.4 | 1,297.9 | 1,320,832 |
| Lightweight | Skewed, warm | 1,168.8 | 1,157.9 | 1,008,000 |
| Lightweight and two annotations | Increasing, fresh | 1,354.9 | 1,320.3 | 1,327,336 |
| Lightweight and two annotations | Increasing, warm | 1,172.9 | 1,170.3 | 1,008,928 |
| Lightweight and two annotations | Skewed, fresh | 1,326.0 | 1,304.3 | 1,327,192 |
| Lightweight and two annotations | Skewed, warm | 1,199.6 | 1,164.5 | 1,008,352 |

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
| SHA-1 | 1,000 | 0.24 | 0.25 | 178,704 | 0.24 | 0.26 | 178,648 |
| SHA-1 | 10,000 | 0.18 | 0.18 | 176,928 | 0.18 | 0.18 | 176,872 |
| SHA-1 | 20,000 | 0.33 | 0.34 | 179,096 | 0.32 | 0.32 | 179,040 |
| SHA-1 | 25,000 | 0.28 | 0.26 | 180,008 | 0.25 | 0.25 | 179,952 |
| SHA-1 | 100,000 | 0.30 | 0.30 | 179,680 | 0.31 | 0.30 | 179,624 |
| SHA-256 | 1,000 | 0.25 | 0.27 | 184,584 | 0.26 | 0.27 | 184,528 |
| SHA-256 | 10,000 | 0.20 | 0.19 | 182,808 | 0.20 | 0.20 | 182,752 |
| SHA-256 | 20,000 | 0.27 | 0.27 | 184,976 | 0.25 | 0.27 | 184,920 |
| SHA-256 | 25,000 | 0.27 | 0.28 | 185,888 | 0.33 | 0.35 | 185,832 |
| SHA-256 | 100,000 | 0.36 | 0.37 | 185,560 | 0.35 | 0.35 | 185,504 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 160.24 | 161.10 | 130,023,096 |
| SHA-256 | 179.11 | 173.58 | 138,862,760 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 161.41 and
166.96 ms over 13 full walks each. The first allocated 138,862,760 bytes per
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
| SHA-1 | Newest first | 0.18 | 0.19 | 176,928 | 0.18 | 0.18 | 176,872 |
| SHA-1 | Grouped by type | 0.18 | 0.18 | 176,928 | 0.18 | 0.18 | 176,872 |
| SHA-1 | Even and odd halves | 0.27 | 0.27 | 176,928 | 0.26 | 0.25 | 176,872 |
| SHA-1 | Shuffled | 0.27 | 0.26 | 176,928 | 0.25 | 0.26 | 176,872 |
| SHA-1 | Long fork | 0.19 | 0.19 | 176,048 | 0.18 | 0.18 | 175,992 |
| SHA-1 | Long fork in two packs | 0.18 | 0.19 | 176,048 | 0.17 | 0.17 | 175,992 |
| SHA-256 | Newest first | 0.27 | 0.29 | 182,808 | 0.27 | 0.28 | 182,752 |
| SHA-256 | Grouped by type | 0.19 | 0.21 | 182,808 | 0.19 | 0.20 | 182,752 |
| SHA-256 | Even and odd halves | 0.27 | 0.29 | 182,808 | 0.28 | 0.28 | 182,752 |
| SHA-256 | Shuffled | 0.27 | 0.28 | 182,808 | 0.28 | 0.27 | 182,752 |
| SHA-256 | Long fork | 0.20 | 0.21 | 181,688 | 0.19 | 0.20 | 181,632 |
| SHA-256 | Long fork in two packs | 0.19 | 0.21 | 181,688 | 0.18 | 0.19 | 181,632 |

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
Two independent repeats gave ratios of 0.550 and 0.545 for fixed
blocks, 0.554 and 0.547 for dynamic blocks and 0.702 and 0.699
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.26 | 0.26 | 176,928 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.27 | 176,928 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.28 | 176,872 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.25 | 176,872 |
| .NET 10 | SHA-256 | Fixed | 0.30 | 0.27 | 182,808 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,808 |
| .NET 11 | SHA-256 | Fixed | 0.28 | 0.29 | 182,752 |
| .NET 11 | SHA-256 | Dynamic | 0.27 | 0.27 | 182,752 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
0.19 and 0.19 ms for fixed blocks, 0.25 and 0.26 ms for dynamic blocks.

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
tip. The full walk took 26.21–27.11 ms, or 262–271 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 95 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `refs10000-Open-fresh` | 1.937 | 1.895 | 88.467 | 79.918 | 5,359,171 |
| `refs10000-rotate3-Open-fresh` | 3.122 | 3.127 | 86.501 | 78.528 | 5,359,173 |
| `merge100000-Range-fresh` | 0.902 | 0.919 | 81.571 | 78.162 | 10,697,269 |
| `refs10000-full-branch-Reference-fresh` | 1.038 | 1.003 | 42.415 | 36.320 | 5,360,162 |
| `refs10000-long-partial63-64-full-tag-Reference-fresh` | 3.275 | 3.128 | 39.521 | 34.778 | 5,391,709 |
| `refs10000-long-present-64-full-tag-Reference-fresh` | 3.361 | 3.239 | 39.349 | 33.644 | 5,391,448 |
| `refs10000-full-tag-Reference-fresh` | 0.961 | 0.914 | 38.778 | 33.446 | 5,360,145 |
| `refs10000-long-partial2-64-full-tag-Reference-fresh` | 1.004 | 0.959 | 38.236 | 32.608 | 5,365,622 |
| `refs10000-long-missing-64-full-tag-Reference-fresh` | 0.979 | 0.912 | 38.082 | 32.683 | 5,365,066 |
| `refs10000-tag-Reference-fresh` | 1.015 | 0.974 | 37.323 | 32.310 | 5,362,225 |
| `refs10000-rotate3-full-tag-Reference-fresh` | 0.960 | 0.926 | 36.560 | 32.909 | 5,360,148 |
| `refs10000-long-present-64-tag-Reference-fresh` | 3.156 | 3.059 | 35.173 | 31.121 | 5,401,153 |
| `refs10000-long-partial63-64-tag-Reference-fresh` | 3.022 | 2.908 | 34.901 | 30.901 | 5,400,047 |
| `refs10000-override-Reference-fresh` | 1.018 | 0.979 | 34.939 | 30.161 | 5,362,589 |
| `refs10000-long-missing-64-tag-Reference-fresh` | 0.985 | 0.926 | 34.249 | 29.430 | 5,373,370 |
| `refs10000-long-partial2-64-tag-Reference-fresh` | 1.014 | 0.986 | 34.086 | 29.052 | 5,373,969 |
| `refs10000-branch-Reference-fresh` | 0.885 | 0.831 | 31.893 | 28.367 | 5,362,267 |
| `refs10000-long-present-64-full-tag-Reference-warm` | 24.335 | 24.467 | 29.686 | 29.171 | 248 |
| `refs10000-miss-Reference-fresh` | 0.815 | 0.780 | 30.499 | 26.054 | 5,362,321 |
| `compression-standard-Range-fresh` | 0.708 | 0.695 | 25.093 | 24.874 | 5,168,639 |
| `refs10000-long-present-48-full-tag-Reference-warm` | 18.097 | 18.343 | 23.895 | 23.554 | 248 |
| `compression-default-Range-fresh` | 0.547 | 0.540 | 22.070 | 21.613 | 1,518,987 |
| `refs10000-EndpointPair-fresh` | 0.854 | 0.805 | 21.739 | 18.539 | 5,373,954 |
| `refs10000-depth-present-32-full-tag-Reference-warm` | 12.815 | 12.682 | 19.965 | 19.540 | 248 |
| `refs10000-long-present-32-full-tag-Reference-warm` | 12.576 | 12.706 | 19.087 | 18.878 | 248 |
| `merge25000-Range-fresh` | 0.793 | 0.787 | 19.738 | 18.033 | 2,822,491 |
| `merge20000-Range-fresh` | 0.757 | 0.754 | 17.453 | 16.117 | 2,845,018 |
| `refs10000-depth-present-16-full-tag-Reference-warm` | 7.154 | 7.103 | 15.961 | 15.841 | 248 |
| `refs10000-depth-present-9-full-tag-Reference-warm` | 4.707 | 4.755 | 14.468 | 14.298 | 248 |
| `refs10000-nested-present-full-branch-Reference-warm` | 2.315 | 2.286 | 14.138 | 14.127 | 248 |
| `refs10000-depth-present-8-full-tag-Reference-warm` | 4.403 | 4.358 | 14.195 | 14.048 | 248 |
| `refs10000-full-branch-Reference-warm` | 1.979 | 1.963 | 14.274 | 13.856 | 248 |
| `refs10000-no-tags-full-branch-Reference-warm` | 1.940 | 1.964 | 14.019 | 14.020 | 248 |
| `refs10000-nested-missing-full-branch-Reference-warm` | 1.972 | 1.962 | 14.051 | 13.909 | 248 |
| `refs10000-full-tag-Reference-warm` | 1.922 | 1.911 | 13.974 | 13.967 | 248 |
| `refs10000-restored-full-branch-Reference-warm` | 1.958 | 1.940 | 14.096 | 13.841 | 248 |
| `refs10000-no-heads-full-branch-Reference-warm` | 1.662 | 1.629 | 13.994 | 13.937 | 248 |
| `refs10000-nested-present-full-remote-Reference-warm` | 2.271 | 2.262 | 14.096 | 13.768 | 248 |
| `refs10000-no-heads-full-tag-Reference-warm` | 1.947 | 1.927 | 13.945 | 13.916 | 248 |
| `refs10000-restored-full-tag-Reference-warm` | 1.954 | 1.927 | 13.973 | 13.796 | 248 |
| `refs10000-no-tags-full-tag-Reference-warm` | 1.620 | 1.638 | 13.788 | 13.775 | 248 |
| `refs10000-nested-present-full-tag-Reference-warm` | 2.564 | 2.551 | 13.803 | 13.733 | 248 |
| `refs10000-long-present-64-tag-Reference-warm` | 11.474 | 11.628 | 13.739 | 13.703 | 248 |
| `refs10000-nested-missing-full-remote-Reference-warm` | 1.618 | 1.620 | 13.723 | 13.557 | 248 |
| `refs10000-nested-missing-full-tag-Reference-warm` | 1.903 | 1.907 | 13.611 | 13.432 | 248 |
| `refs10000-full-branch-Resolve-warm` | 1.826 | 1.847 | 13.327 | 13.094 | 248 |
| `refs10000-depth-present-2-full-tag-Reference-warm` | 2.431 | 2.428 | 13.071 | 13.093 | 248 |
| `refs10000-full-tag-Resolve-warm` | 1.805 | 1.792 | 13.031 | 12.957 | 248 |
| `refs10000-depth-missing-2-full-tag-Reference-warm` | 1.804 | 1.780 | 12.781 | 12.694 | 248 |
| `refs10000-depth-missing-9-full-tag-Reference-warm` | 1.783 | 1.756 | 12.677 | 12.470 | 248 |
| `refs10000-depth-missing-8-full-tag-Reference-warm` | 1.777 | 1.742 | 12.438 | 12.416 | 248 |
| `refs10000-depth-missing-16-full-tag-Reference-warm` | 1.747 | 1.712 | 12.455 | 12.285 | 248 |
| `refs10000-depth-missing-32-full-tag-Reference-warm` | 1.631 | 1.608 | 11.658 | 11.541 | 248 |
| `refs10000-long-present-48-tag-Reference-warm` | 8.228 | 8.544 | 10.782 | 10.732 | 248 |
| `refs10000-long-missing-32-full-tag-Reference-warm` | 1.415 | 1.435 | 9.828 | 10.116 | 248 |
| `refs10000-long-missing-48-full-tag-Reference-warm` | 1.344 | 1.339 | 9.208 | 9.148 | 248 |
| `refs10000-long-missing-64-full-tag-Reference-warm` | 1.315 | 1.302 | 9.191 | 9.084 | 248 |
| `refs10000-depth-present-32-tag-Reference-warm` | 5.821 | 5.828 | 8.875 | 8.731 | 248 |
| `compression-level1-Range-fresh` | 0.542 | 0.541 | 8.577 | 8.197 | 1,518,981 |
| `refs10000-long-present-32-tag-Reference-warm` | 5.553 | 5.618 | 8.279 | 8.214 | 248 |
| `refs10000-restored-tag-Reference-warm` | 1.640 | 1.620 | 7.765 | 7.736 | 248 |
| `refs10000-tag-Reference-warm` | 1.621 | 1.641 | 7.802 | 7.680 | 248 |
| `refs10000-no-tags-tag-Reference-warm` | 1.476 | 1.475 | 7.677 | 7.643 | 248 |
| `refs10000-tag-Resolve-warm` | 1.565 | 1.572 | 7.665 | 7.495 | 248 |
| `refs10000-no-heads-tag-Reference-warm` | 1.460 | 1.448 | 7.555 | 7.588 | 248 |
| `refs10000-depth-present-16-tag-Reference-warm` | 3.235 | 3.250 | 6.612 | 6.584 | 248 |
| `refs10000-Endpoints-warm` | 1.291 | 1.273 | 6.084 | 6.051 | 496 |
| `refs10000-depth-present-9-tag-Reference-warm` | 2.221 | 2.265 | 5.837 | 5.782 | 248 |
| `refs10000-depth-present-8-tag-Reference-warm` | 2.110 | 2.124 | 5.743 | 5.636 | 248 |
| `refs10000-nested-present-tag-Reference-warm` | 1.465 | 1.467 | 5.545 | 5.489 | 248 |
| `refs10000-branch-Reference-warm` | 1.101 | 1.094 | 5.262 | 5.234 | 248 |
| `refs10000-restored-branch-Reference-warm` | 1.101 | 1.088 | 5.186 | 5.160 | 248 |
| `refs10000-depth-present-2-tag-Reference-warm` | 1.376 | 1.394 | 5.143 | 5.107 | 248 |
| `refs10000-nested-missing-tag-Reference-warm` | 1.090 | 1.099 | 5.144 | 5.091 | 248 |
| `refs10000-no-tags-branch-Reference-warm` | 0.988 | 0.985 | 5.151 | 5.082 | 248 |
| `refs10000-no-heads-branch-Reference-warm` | 0.976 | 0.978 | 5.093 | 5.089 | 248 |
| `refs10000-branch-Resolve-warm` | 1.072 | 1.068 | 5.052 | 5.125 | 248 |
| `refs10000-override-Reference-warm` | 1.466 | 1.464 | 4.822 | 4.771 | 432 |
| `refs10000-override-Resolve-warm` | 1.450 | 1.445 | 4.810 | 4.771 | 432 |
| `refs10000-depth-missing-2-tag-Reference-warm` | 1.018 | 1.026 | 4.754 | 4.791 | 248 |
| `refs10000-depth-missing-8-tag-Reference-warm` | 0.999 | 0.992 | 4.708 | 4.779 | 248 |
| `refs10000-depth-missing-9-tag-Reference-warm` | 1.007 | 1.002 | 4.713 | 4.673 | 248 |
| `refs10000-depth-missing-16-tag-Reference-warm` | 0.981 | 0.988 | 4.576 | 4.614 | 248 |
| `refs10000-depth-missing-32-tag-Reference-warm` | 0.926 | 0.924 | 4.455 | 4.374 | 248 |
| `refs10000-nested-present-branch-Reference-warm` | 1.019 | 1.023 | 4.106 | 4.092 | 248 |
| `refs10000-nested-missing-branch-Reference-warm` | 0.836 | 0.835 | 3.941 | 3.893 | 248 |
| `refs10000-long-missing-32-tag-Reference-warm` | 0.821 | 0.834 | 3.734 | 3.792 | 248 |
| `refs10000-long-missing-48-tag-Reference-warm` | 0.776 | 0.792 | 3.518 | 3.533 | 248 |
| `refs10000-long-missing-64-tag-Reference-warm` | 0.754 | 0.760 | 3.462 | 3.441 | 248 |
| `refs10000-nested-present-remote-Reference-warm` | 0.812 | 0.813 | 3.314 | 3.249 | 248 |
| `refs10000-EndpointPair-warm` | 0.864 | 0.857 | 3.221 | 3.261 | 248 |
| `refs10000-miss-Reference-warm` | 0.665 | 0.663 | 3.163 | 3.179 | 248 |
| `refs10000-nested-missing-remote-Reference-warm` | 0.664 | 0.666 | 3.148 | 3.124 | 248 |
| `refs10-Open-fresh` | 0.886 | 0.877 | 0.874 | 0.874 | 12,384 |
| `refs10-full-tag-Reference-fresh` | 0.760 | 0.752 | 0.751 | 0.749 | 13,360 |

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
packs took 11.155 and 11.711 ms with individual indexes and
10.668 and 10.685 ms with a multi-pack-index. Batch times include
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
| SHA-1 | Fresh | 404.75 | 374.31 | 326,328 |
| SHA-1 | Identical | 3.08 | 2.83 | 560 |
| SHA-1 | Alternating | 23.70 | 21.89 | 76,240 |
| SHA-256 | Fresh | 385.75 | 407.94 | 321,080 |
| SHA-256 | Identical | 2.78 | 2.96 | 560 |
| SHA-256 | Alternating | 22.27 | 23.04 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.81 and 2.81 µs
for identical queries, 22.01 and 21.93 µs for alternating endpoints and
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
| Short | Independent | Sorted | Stable | 33.0 | 33.3 | 39.3 | 31.6 | 496 |
| Short | Independent | No header | Stable | 73.8 | 81.8 | 86.3 | 73.9 | 496 |
| Short | Independent | Sorted | Changed | 36.0 | 43.3 | 51.4 | 37.1 | 496 |
| Short | Independent | No header | Changed | 350.9 | 1,006.9 | 1,151.1 | 349.6 | 1,033,776 |
| Short | Pair | Sorted | Stable | 18.9 | 19.2 | 25.5 | 19.4 | 248 |
| Short | Pair | No header | Stable | 43.0 | 50.1 | 53.4 | 40.0 | 248 |
| Short | Pair | Sorted | Changed | 24.0 | 29.1 | 37.1 | 25.4 | 648 |
| Short | Pair | No header | Changed | 310.7 | 887.2 | 1,080.5 | 312.5 | 1,033,528 |
| Full | Independent | Sorted | Stable | 19.5 | 19.7 | 25.1 | 21.0 | 496 |
| Full | Independent | No header | Stable | 20.1 | 20.4 | 25.9 | 20.8 | 496 |
| Full | Independent | Sorted | Changed | 24.2 | 28.3 | 33.5 | 25.3 | 896 |
| Full | Independent | No header | Changed | 25.1 | 31.0 | 37.4 | 25.5 | 496 |
| Full | Pair | Sorted | Stable | 13.6 | 13.7 | 19.0 | 14.3 | 248 |
| Full | Pair | No header | Stable | 13.6 | 13.8 | 20.0 | 14.2 | 248 |
| Full | Pair | Sorted | Changed | 18.7 | 23.5 | 31.5 | 19.1 | 648 |
| Full | Pair | No header | Changed | 18.7 | 23.0 | 31.4 | 19.4 | 248 |

Neither SHA-1 run recorded a generation 2 collection during changed
short-name pairs on sorted tables. With SHA-256 the stable pair
took 19.1 and 19.1 µs at the median and allocated 248 B. The changed
pair took 24.9 and 24.7 µs and allocated 648 B at the median.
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
| SHA-1 | 64 | First | 1.161 | 1.158 | 196,696 |
| SHA-1 | 64 | Second | 0.983 | 0.986 | 434,424 |
| SHA-1 | 64 | Repeated | 0.588 | 0.598 | 150,016 |
| SHA-1 | 1,024 | First | 17.137 | 17.831 | 2,887,032 |
| SHA-1 | 1,024 | Second | 15.428 | 15.508 | 3,093,424 |
| SHA-1 | 1,024 | Repeated | 14.472 | 14.686 | 2,400,256 |
| SHA-256 | 64 | First | 1.148 | 1.200 | 202,792 |
| SHA-256 | 64 | Second | 1.000 | 1.032 | 390,608 |
| SHA-256 | 64 | Repeated | 0.669 | 0.680 | 150,016 |
| SHA-256 | 1,024 | First | 17.365 | 18.127 | 2,987,400 |
| SHA-256 | 1,024 | Second | 15.661 | 16.237 | 3,010,080 |
| SHA-256 | 1,024 | Repeated | 14.617 | 16.118 | 2,400,256 |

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
| SHA-1 | First byte | First | 6,538.7 | 6,432.3 | 567,120 |
| SHA-1 | First byte | Second | 6,536.3 | 6,536.1 | 1,103,504 |
| SHA-1 | First byte | Repeated | 115.7 | 117.7 | 262,440 |
| SHA-1 | Middle byte | First | 3,802.2 | 4,088.6 | 567,656 |
| SHA-1 | Middle byte | Second | 3,778.9 | 4,047.5 | 1,104,064 |
| SHA-1 | Middle byte | Repeated | 38.4 | 38.6 | 262,440 |
| SHA-1 | Last byte | First | 1,133.3 | 1,123.4 | 567,256 |
| SHA-1 | Last byte | Second | 1,115.5 | 1,095.0 | 1,103,416 |
| SHA-1 | Last byte | Repeated | 36.1 | 33.9 | 262,440 |
| SHA-1 | Variable text | First | 6,400.1 | 6,049.6 | 568,960 |
| SHA-1 | Variable text | Second | 6,143.9 | 6,011.6 | 857,056 |
| SHA-1 | Variable text | Repeated | 106.6 | 100.4 | 262,448 |
| SHA-1 | 2 MiB spill | First | 13,755.6 | 13,766.3 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 15,143.5 | 15,394.5 | 459,976 |
| SHA-1 | 2 MiB spill | Repeated | 2,570.9 | 2,535.8 | 1,168 |
| SHA-256 | First byte | First | 6,809.3 | 7,076.5 | 568,040 |
| SHA-256 | First byte | Second | 6,810.3 | 7,142.8 | 1,103,896 |
| SHA-256 | First byte | Repeated | 115.4 | 119.0 | 262,440 |
| SHA-256 | Middle byte | First | 3,973.8 | 4,085.1 | 568,576 |
| SHA-256 | Middle byte | Second | 4,043.8 | 4,119.6 | 1,104,456 |
| SHA-256 | Middle byte | Repeated | 36.0 | 38.7 | 262,440 |
| SHA-256 | Last byte | First | 1,158.8 | 1,214.5 | 568,176 |
| SHA-256 | Last byte | Second | 1,134.8 | 1,184.5 | 1,103,808 |
| SHA-256 | Last byte | Repeated | 34.0 | 37.1 | 262,440 |
| SHA-256 | Variable text | First | 6,408.5 | 6,663.9 | 569,880 |
| SHA-256 | Variable text | Second | 6,456.1 | 6,619.1 | 857,456 |
| SHA-256 | Variable text | Repeated | 102.3 | 105.9 | 262,448 |
| SHA-256 | 2 MiB spill | First | 14,248.9 | 14,870.2 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,566.0 | 15,847.5 | 460,120 |
| SHA-256 | 2 MiB spill | Repeated | 2,680.7 | 2,738.3 | 1,168 |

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
| libgit2, first parents | 22.57 | 23.02 | 11,128,968 |
| libgit2, all parents | 67.26 | 68.38 | 29,633,264 |
| libgit2, range of 243 commits | 46.12 | 46.13 | 6,197,144 |
| libgit2, 15,631 files | 17.38 | 16.73 | 13,881,672 |
| libgit2, 4,096 shuffled paths | 23.87 | 21.92 | 4,481,368 |
| libgit2, four blobs | 5.09 | 4.65 | 1,812,344 |
| GitHub Explore, first parents | 19.07 | 17.04 | 8,310,232 |
| GitHub Explore, all parents | 54.31 | 52.18 | 23,546,768 |
| GitHub Explore, range of 321 commits | 35.96 | 35.89 | 4,119,696 |
| GitHub Explore, 2,254 files | 6.17 | 5.99 | 4,417,480 |
| GitHub Explore, 2,254 shuffled paths | 3.49 | 3.47 | 1,562,480 |
| GitHub Explore, four blobs | 1.21 | 1.41 | 650,648 |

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
  The scanner checks runs of equal-length ASCII names that share
  a prefix covering the namespace. It checks each line break and
  compares the last eight bytes in byte order. On supported hardware
  a 128-bit vector checks all eight characters together. Repeated IDs
  can reuse validation when every byte matches the last checked ID.
  A 256-bit vector can check simple names up to 40 bytes and locate
  the newline in one pass. If successive names have different lengths
  and share the first 13 bytes, the scanner can check up to 43 bytes
  and compare the first differing byte in the same pass. The newline
  sorts before every allowed name character. Longer names and
  processors without these instructions use separate checks.
  The scanner also checks common dotted names in the byte buffer.
  Other names use the general parser.
  The default reader keeps weak references to two recent tables
  and up to 16 published large tables. A lookup or comparison
  makes a large buffer immutable. The reader fills vacant slots
  before choosing a slot by path hash. When the path and object
  format match, it compares every byte on a newly opened handle
  before sharing the validated bytes. A reader allocates its own
  lookup state on the first read of a large table and remembers up to
  32 lookup results, including misses. Enumeration builds the full
  dictionary. Full verification builds it at open and checks the
  complete table again on reuse.

  When opening several repositories without reading their references,
  the reader can reuse an unclaimed buffer of the same size from the
  older of the two recent entries. This applies to tables of at
  least 85,000 bytes. The reader overwrites and validates the entire
  buffer. Published bytes stay immutable.
  A delayed first lookup may need to reload a reclaimed table.
  To limit rescans for batched reads, the reader tracks an estimate
  of recent first reads and skips up to 64 recycling attempts.

  Reopening a repository with 10,000 names took 1.937 and 1.895 times the
  native time. Two repeats gave 1.920 and 1.816. The first process measured
  6,744 B per open. A collection can reclaim a table that
  no open reader retains.

  Cycling through three repositories exceeds the two slots for
  unclaimed buffers. Reading a tag also allows reuse of the
  published table while it remains alive. Each repository has
  10,000 names and different remote IDs.
  With one dominant remote ID, opens took 3.122 and 3.127 times native and allocated
  7,530 B per open in the first process. Opening and reading
  a qualified tag in rotation took 0.960 and 0.926 times native.
  The median allocation including the tag lookup was
  8,667 B per operation in the first process.
  In the 101-case repeats, opens took 3.223 and 3.086 times native.
  The tag lookup including open took 0.990 and 0.916 times native.
  In eight separate processes running just 14 cases, rotation took
  2.247–3.184 times native (65.6–95.9 µs) for open alone and
  0.960–1.023 times native (68.0–70.7 µs) with the tag lookup.
  With IDs cycling by line, opens took 3.307 and 3.359 times native.
  Groups of four took 2.600 and 2.985. Varying name lengths as well as IDs
  took 4.517 and 4.579 times native. With a qualified tag the latter
  took 0.978 and 0.939 times native in the full runs and
  0.984–1.016 times native (67.6–70.2 µs) in the 14-case runs.
  For open plus tag, the two full runs and the two pairs of
  selected runs gave 0.915–0.990 times native with one dominant ID,
  0.906–0.982 for IDs cycling by line, 0.902–1.011 in groups of four
  and 0.900–0.984 for uneven names.
  Filesystem pages were warm throughout.

  Case order matters here. An earlier tag lookup can leave
  published tables available for open alone. Without a lookup,
  rotation may need a new validation at every open. Batch size
  affects how often a collection falls inside a batch.
  For the dominant ID layout, median bytes per open ranged from
  6,792–7,932 B across the eight processes. Six .NET 11
  processes each measured eleven batches at two fixed lengths.
  Batches of 1,023 and 1,155 rotating opens averaged 7,459 and 7,501 B
  per open respectively. Every measured batch with a collection
  allocated at least one table. Batches without collections reused
  the buffers. With batches of 1,263 opens, the averages were 7,512 B
  for the dominant ID and 7,602 B for IDs cycling by line or in
  groups of four. Uneven names averaged 7,620 B in batches of
  840 opens.

  A separate .NET 11 SHA-1 check rotated through 10,000-name
  repositories with uneven names. Each operation opened a new
  reader. The held columns kept one extra reader per directory
  alive after looking up its tag. The other columns released each
  reader immediately. Every entry reports time and managed allocation
  per operation. Values are medians of six process averages, each
  covering nine batches of 69 operations. Three assemblies shared
  each process and its garbage collector. When readers were released
  after the lookup, the median operation at seven or more repositories
  allocated a whole table. A weak reference alone cannot keep its
  target alive through a collection.

  | Repositories | Open | Open, held | Open and tag | Open and tag, held |
  | ---: | ---: | ---: | ---: | ---: |
  | 3 | 139.3 µs / 25,272 B | 60.1 µs / 6,744 B | 85.3 µs / 48,905 B | 69.9 µs / 8,248 B |
  | 7 | 138.5 µs / 25,272 B | 57.4 µs / 6,744 B | 372.3 µs / 773,373 B | 71.9 µs / 8,248 B |
  | 9 | 138.3 µs / 25,272 B | 58.7 µs / 6,744 B | 374.0 µs / 773,373 B | 73.3 µs / 8,248 B |
  | 16 | 139.1 µs / 25,272 B | 69.7 µs / 6,744 B | 374.2 µs / 773,373 B | 91.9 µs / 8,248 B |
  | 17 | 137.9 µs / 25,270 B | 72.6 µs / 6,744 B | 376.6 µs / 773,373 B | 96.1 µs / 19,952 B |
  | 23 | 144.6 µs / 25,272 B | 103.9 µs / 6,758 B | 381.5 µs / 773,373 B | 170.8 µs / 408,652 B |

  Opening and reading a qualified branch took 1.038 and 1.003 times
  the native time. The fresh 64-level tag cases include 0, 2, 63 and 64
  existing directories under `refs/tags`. Only the loose paths differ.
  With 64 directories present the full name took
  3.361 and 3.239 times native and the short name
  3.156 and 3.059 times native. Median allocations including open
  were 9,200 and 19,008 B respectively in the first process.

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
  The probe keeps a weak reference to the prefix array. On a fresh
  lookup it copies only strings matching complete directory names
  in the current path. Each reader owns its array. A match selects
  the link check for that component, even if the directory has
  since disappeared. A collection can discard the strings.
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
  a nested full name allocated 1,664–2,360 B after opening the
  repository. The next two calls used 496 B and 248 B respectively.
  For a nested short name the corresponding figures were
  4,584–5,432 B, 896 B and 248 B. The first call includes 368 B
  for per-reader lookup state. It also prepares spellings and
  paths before checking for overrides.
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
  allocated 14,048 B for a full name and 18,560 B for
  a short name. With the first nested directory absent, it allocated
  2,296 B and 6,208 B respectively. The second call
  allocated 496 B for a full name or 896 B for a short name. The
  third call allocated 248 B in both cases.

  The 12 warm `refs10000-long-*` cases use 242-byte suffixes at 32, 48
  and 64 levels. With all parents present, a full tag at depth 64
  took 66 link checks and three metadata queries. A short tag took
  68 and six. All 12 cases allocated zero managed bytes per settled
  lookup in the two full runs. The deepest full name took
  24.335 and 24.467 times the native time with parents present, or
  1.315 and 1.302 times with the first nested directory absent.

  The temporary directory affects these results. In a separate VM
  check with a 45-character `TMPDIR`, both names at depth 64 allocated
  1,936 B per lookup with all parents present. With a 165-character
  `TMPDIR` they allocated 17,040 B. Extending the path by one
  directory gave ratios of 25.326 and 24.474 for the full tag.
  Adding the same 120 characters across ten directories gave 25.282
  and 25.656. Both spellings allocated zero bytes when the first
  nested directory was absent.

  A local .NET 11 check on a 274-character path with all 64
  directories present measured 32,384 B for the first full-name
  lookup and 40,400 B for the first short-name lookup. Each
  lookup set up its reader’s snapshot. The short-name run
  reopened the same table with its bytes already available.
  The next two calls used 496 B and 248 B for a full name or
  896 B and 248 B for a short name. In a separate Linux check on
  both runtimes, the median retained size of the tag parent cache
  stayed below 32 KiB per spelling. This measured only the parent
  cache by keeping 64 copies alive across a collection and taking
  the median of three trials. The check included paths as long as
  384 characters.

  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 15.5 and 15.9 µs for SHA-1
  and 15.6 and 15.8 µs for SHA-256.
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
| SHA-1 | 1 | 3,402,872 | 0.047 | 0.048 | 248 |
| SHA-1 | 8 | 27,252,320 | 0.393 | 0.407 | 1,984 |
| SHA-1 | 32 | 109,021,856 | 2.737 | 2.713 | 7,936 |
| SHA-256 | 1 | 3,647,248 | 0.057 | 0.060 | 248 |
| SHA-256 | 8 | 29,173,792 | 0.492 | 0.509 | 1,984 |
| SHA-256 | 32 | 116,707,744 | 4.293 | 4.425 | 7,936 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 359,824 reads/s, about 3.5 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 102,108 | 104,427 | 9.1 | 15.3 | 16.6 | 2,344 |
| Shared | Disjoint | 2 | 171,123 | 167,163 | 10.3 | 16.8 | 20.9 | 2,344 |
| Shared | Disjoint | 4 | 359,824 | 344,502 | 10.2 | 11.6 | 17.4 | 2,344 |
| Shared | Same | 1 | 99,886 | 98,080 | 8.7 | 14.5 | 17.9 | 2,344 |
| Shared | Same | 2 | 189,549 | 184,845 | 10.3 | 11.1 | 15.6 | 2,344 |
| Shared | Same | 4 | 345,055 | 347,246 | 10.9 | 12.9 | 16.6 | 2,952 |
| Per worker | Disjoint | 1 | 77,533 | 77,591 | 9.2 | 17.0 | 23.9 | 2,344 |
| Per worker | Disjoint | 2 | 196,115 | 189,913 | 9.8 | 10.9 | 16.9 | 2,344 |
| Per worker | Disjoint | 4 | 377,679 | 352,026 | 9.4 | 11.4 | 16.7 | 2,344 |
| Per worker | Same | 1 | 108,359 | 110,188 | 9.0 | 9.4 | 14.6 | 2,344 |
| Per worker | Same | 2 | 195,835 | 185,774 | 9.9 | 10.9 | 15.4 | 2,344 |
| Per worker | Same | 4 | 359,638 | 362,409 | 10.3 | 12.1 | 16.2 | 2,344 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 36.5 | 40.6 | 50.3 | 248 | 52 / 52 |
| Verify a raw commit during repack | 9.6 | 10.8 | 21.1 | 536 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,089.2 | 1,103.5 | 5,424 | 75.0 |
| Depth eight | 2,904.9 | 2,927.4 | 1,168 | 97.7 |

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

On 16–21 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 196 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked 26 fresh reference
cases, 32 warm depth cases, 12 nested lookups, four lookups after
restoring directories and six two-dot ranges. Two further processes repeated 101 cases,
including those near the limit or with wide spreads.
`refs10000-branch-Reference-warm` measured 1.10101 and 1.09412 in the full
runs and 1.08966 and 1.08613 in the repeats.
`refs10000-restored-branch-Reference-warm` measured 1.10109 and 1.08771 in the full
runs and 1.10385 and 1.08761 in the repeats.
Both are borderline.
The other 99 classifications agreed.

Eight additional processes checked 14 cases. The short branch met
the limit in 4/8 (1.08165–1.11656)
and the same branch after restoring the directories in 4/8 (1.06564–1.11816).
The nested short tag with missing parents met it in 4/8 (1.08860–1.10619)
and the 1,000-commit walk in 8/8 (0.97510–1.00540). Each fraction gives
the share of runs within the limit, followed by the ratio range.

The release tables use four runs per seed alongside the reader
comparisons and four more runs per seed separately.

Five load samples before and after each paired run showed at most
1.50% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.08% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering six ranges used the same prepared
packs. Their ratios were 0.543 and 0.541 for fixed blocks, 0.552 and 0.550
for dynamic blocks without delta search and 0.700 and 0.696 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
