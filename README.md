# Lokad.Git

Lokad.Git is a fully managed Git client for .NET 10 and 11. Read history
without a checkout, edit a working tree, maintain a mirror or transfer
commits over local paths, HTTPS or SSH. The library uses only framework
APIs. It needs no Git installation or NuGet dependencies. SSH requires
an application-provided transport.

**Unreleased.** Reference `src/Lokad.Git/Lokad.Git.csproj` from a console
project or [build a local package](#packaging). See the
[support matrix](#repository-support) for formats and limits.

## Try it locally

Save this as `Program.cs` and run `dotnet run -- /path/to/repository`.
The example only reads the repository. You can pass a working tree, a
subdirectory or a bare repository.

```csharp
using Lokad.Git;

var repo = Repository.Open(args[0]);
if (repo.FindReference("HEAD")?.Id is { } id)
{
    var tip = repo.ReadCommit(id);
    Console.WriteLine($"{tip.Id} {tip.Subject}");
}
else
{
    Console.WriteLine("HEAD has no commit.");
}
```

Local operations run on one thread.
You can run [independent reads in parallel](https://github.com/Lokad/Git/blob/master/docs/libgit2-performance.md#scaling-reads-across-cores)
on the same `Repository`. Network transfers use asynchronous I/O.

## Inspect a release without a checkout

This example expects an annotated tag `v1`, a branch `main` and a file
`docs/read me.txt` at the branch tip. Resolve moving names once, then
use the commit IDs for the rest of the report.

```csharp
using Lokad.Git;

var repo = Repository.Open("/srv/project.git");
var (release, tip) = repo.ReadCommitPair("refs/tags/v1", "main");

Console.WriteLine($"{release.Id} {release.Subject}");
Console.WriteLine($"{tip.Id} {tip.Author.Name} {tip.Author.When:o}");
var path = new GitPath("docs/read me.txt");
using var file = repo.OpenFile(tip.Id, path);
using var reader = new StreamReader(file, detectEncodingFromByteOrderMarks: true);
Console.WriteLine(reader.ReadLine());

foreach (var change in repo.Compare(release.Id, tip.Id))
    Console.WriteLine($"{change.Kind} {change.Path}");
```

`ReadCommitPair` peels tags and shares one packed reference table for
both lookups. Loose refs can change independently. `Resolve("v1")` returns
the tag object ID and `ResolveCommit("v1")` returns the commit ID.

| Task | API |
| --- | --- |
| List refs in Git byte order | `EnumerateReferences()` |
| List release tags reachable from the tip | `EnumerateTags(["v*"], mergedInto: tip.Id)` |
| Walk all commits reachable from the tip | `WalkHistory(tip.Id)` |
| List commits reachable from the tip but absent from the release | `WalkRange(release.Id, tip.Id)` |
| Follow the first parent | `WalkFirstParent(tip.Id, limit)` |
| Check for a file | `FindEntry(tip.Id, path)` returns null if absent |
| Read a known blob | `OpenBlob(id)` returns a seekable stream |

Paths use slash-separated raw bytes. Display text uses UTF-8.
`Subject` joins lines of the first paragraph with a space, retaining
continuation indentation like Git’s `%s`. libgit2 can collapse that
indentation. Use `GitPath.Bytes`, `RawMessage` and `EncodingName` for
exact data. The file reader above detects a BOM and defaults to UTF-8.

Dispose `GitObject` instances, streams and traversal enumerators. A stream
is a verified snapshot and can outlive its source file. Even a partial
read can require decoding the whole object. Objects over 1 MiB use temporary
files until disposal. A delta may need space for both base and result.

### Verification and freshness

Reuse a `Repository` for repeated reports and working-copy refreshes.
It can reuse verified trees, short ranges and index metadata. Resolve
moving refs again for each report.

`ReadObject` checks the requested ID. By default, comparisons between
commits trust packed tree IDs and entry ordering. Delta reconstruction
can skip hashing intermediate versions. `FullVerification` checks tree
ordering and IDs and hashes every version in the chain.

By default, short ranges may skip excluded history. Lookups may inspect
only relevant pack index entries and packed refs. Short first-parent
walks, known-file reads and one-off comparisons can follow offsets
directly in a pack and verify requested IDs. Sustained comparisons
reuse a full index. Large entries and deep delta chains can also require
the full reader. A fetch can check membership using object IDs and offsets
without checking the whole index checksum or building the reverse index.
Ordinary reads check pack headers, offsets and the association between
a pack and its index. Use `FullVerification` to check the index checksum
and name ordering. Damage outside ordinary reads can go unnoticed. On Linux,
packed ref lookups and known pack misses can reuse unchanged metadata
for up to one second. In-place edits that preserve that metadata can go
unnoticed until expiry. Loose refs are checked on each lookup.

Ancestry queries, merged tags and two-dot exclusions can use Git's
commit graph, including split chains up to 64 MiB total. Merged-tag
queries walk newer commits to the graph on each parent path. A graph
can hide missing historical objects. Shallow repositories, invalid graphs,
`core.commitGraph=false`, `FullVerification` and ref update decisions use
commit objects.

Like Git, default lookups follow directory links under `refs/`, which can
lead outside the repository. Enable full verification to reject those
links. Both modes reject links at the ref file itself. Ref enumeration
and updates check the entire path in both modes.

Use `Repository.Open(path, new RepositoryOptions { FullVerification = true })`
to check complete pack indexes, the excluded ancestry on a fresh two-dot
walk and every packed-ref byte before reuse. This also checks loose copies
first and index metadata on every scan. Neither mode audits every stored
object. Reopen after external changes to configuration or storage format.

## Create or clone a repository

`Repository.Init(path)` creates a working repository on an unborn `main`
branch with SHA-1 and file-based refs. Set `Bare`, `InitialBranch`, `Format`
or `ReferenceStorage` in `RepositoryInitOptions` to change those defaults.
The metadata directory must be absent or empty. Existing working files stay
in place.

`Repository.Clone(source, destination)` creates an independent working
tree from a local path or `file://` URL. `CloneAsync` also accepts HTTPS
and SSH with the same [transfer options as fetch](#fetch-from-a-remote).
The destination must be absent or empty. Both methods copy verified objects
without hard links or alternates. Initial direct refs are packed.
A complete local pack can be copied when every object is selected.

Full network clones check the pack, ref targets and annotated tag chains.
Missing objects deeper in history can go unnoticed. To check the entire
selected history before publication, pass
`transfer: new GitTransferOptions { VerifyCloneConnectivity = true }`.
Local and shallow clones always check connectivity to their boundaries.

- For an exact build, pass an `ObjectId` to `Clone` or `CloneAsync`, for
  example `Repository.Clone(source, destination, ObjectId.Parse(fullId))`.
  HEAD detaches at that commit even if a branch or tag has the same name.
  An annotated tag ID is rejected.
- String revisions try a branch, then a tag, then a full object ID.
  Use `revision: "refs/heads/main"` or `revision: "refs/tags/v1"` to
  select a name explicitly. A branch attaches HEAD. A tag detaches it.
- Use `Repository.Clone(source, destination, bare: true)` to skip checkout.
  A bare clone records the origin URL and keeps branches under `refs/heads/`
  without a fetch refspec. A working clone sets up origin tracking.

Checkout honors built-in `text`, `binary` and `eol` attributes. External
filters, attribute macros, ident and working-tree encodings can prevent
checkout. Use a bare clone to read the stored bytes in that case. Gitlinks
become empty directories. Windows clones store symlink targets as regular
files. Linux clones allow relative links confined to the tree.

## Stage and commit

Pass a working tree with an existing commit and changes under `docs/`.
The branch `release` and tag `v2` must be unused.

```csharp
using Lokad.Git;

var repo = Repository.Open(args[0]);
var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.UtcNow);
repo.CreateBranch("release", repo.ResolveCommit("HEAD"), actor);
repo.Checkout("release", actor);
repo.StagePattern("docs/**/*.md");
var commit = repo.Commit(actor, actor, "Update release notes\n"u8);
repo.CreateAnnotatedTag("v2", commit, actor, "Release 2\n"u8);
```

`Status()` compares HEAD, the index and disk. `CompareStaged()` lists
staged changes. `CompareUnstaged()` and `DiffUnstaged()` compare resolved
index entries with disk, excluding staged-only changes and untracked
files. Unstaged IDs may exist only on disk. For a clean-tree check,
also check `ReadIndex()` for stages other than `GitIndexStage.Resolved`
and propagate read errors.

Pass `ignoreCrAtEol: true` to either unstaged API to ignore CR before LF
in text up to 64 MiB. Binary and mode changes remain visible. Adding
or removing the final newline always counts as a change. Git's
`diff --ignore-cr-at-eol` can hide it on a nonempty last line.

- `Stage(path)` stages a file or directory. `StageAll()` covers the whole
  worktree. Staging checks file bytes even when metadata matches
  the index and skips ignored additions unless forced. Staging and
  cleanup use UTF-8 rules from `.gitignore` and `.git/info/exclude`,
  including negation, bracket expressions and recursive `**` patterns.
  External exclude files are unsupported.
- Set `GitCommitOptions.IncludeTracked` to include unstaged edits and
  deletions, or `Amend` to replace the tip. Commit messages use the exact
  supplied bytes, including any final newline.
- `RenameBranch` moves local settings and the reflog. `DeleteBranch`
  protects active and unmerged branches. `CreateTag` writes a lightweight
  tag. `DeleteTag` checks the expected direct object ID.
- `WriteObject` accepts a span or a stream with a declared length and
  leaves the stream open. Supply an expected ID to reject a mismatch.
  `WriteCommit` takes a tree ID and ordered parents. These low-level writes
  leave refs unchanged. `WriteObject` does not check that referenced objects exist.

### Protect local changes

`Checkout(revision, actor)` switches branches or detaches HEAD. It carries
compatible edits and raises `GitWorktreeConflictException` on conflicts.
Checkout and hard reset refuse to overwrite untracked files. Hard reset
leaves matching files in place.

`Status()` and unstaged diffs compare files after line-ending normalization.
Git's porcelain status can report a line-ending edit even when both diffs
are empty. Checkout, merge and `Remove` check the expected working bytes
before replacing or deleting a file and can refuse that edit.

Status, unstaged diff and hard reset read tracked files even when size, mode
and modification time match. .NET lacks a portable Unix change-time
check, so clean scans can cost more than Git on large working copies.

Hard reset applies current checkout rules even after an attribute-only
commit. For status and unstaged diffs, matching index metadata lets
small files without CRLF compare directly against their blob IDs.
`RepositoryOptions.VerifyWorktreeContent` bypasses this shortcut.
`FullVerification` includes that option.

By default, checkout and reset close the index, file refs and reflogs before
renaming them. A power loss can lose recent changes. Set `core.fsync` to
`index,reference` to flush the index and file refs to disk before renaming.
`FullVerification` controls integrity checks independently of disk flushing.

| Operation | Effect | Required in a clone |
| --- | --- | --- |
| `SoftReset` | Move HEAD and save the old tip in `ORIG_HEAD` | |
| `MixedReset` | Also replace the index, preserving working files | |
| `HardReset` | Reset HEAD and the index, restoring tracked files as needed | `expectedOrigin` |
| `Restore(path)` | Replace the working file from the index | `expectedOrigin` |
| `Restore(path, staged: true)` | Replace the index path or subtree from HEAD | |
| `Remove(path)` | Remove the index entry and working file | `expectedOrigin` |
| `Remove(path, cached: true)` | Remove from the index only | |
| `AbortIntegration` | Discard the in-progress integration | `expectedOrigin` |
| `Clean()` | Preview untracked files | |
| `Clean(new() { Delete = true, ExpectedOrigin = url })` | Delete selected untracked paths | `ExpectedOrigin` |

`Open` searches parent directories. Before deleting or resetting, check
the worktree root and type, and supply the expected effective origin
from trusted input. This example only previews cleanup.

```csharp
var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
var expected = args[1];
var repo = Repository.Open(root);
if (repo.IsBare || repo.WorkingDirectory != root || expected.Length == 0 ||
    repo.FindRemote("origin")?.FetchUrls is not [var url] || url != expected)
    throw new InvalidOperationException("Unexpected worktree or origin.");
foreach (var path in repo.Clean(new() { Directories = true }))
    Console.WriteLine(path);
```

Propagate configuration read and parse errors separately from a mismatch.
The destructive calls recheck the effective URL. If a directory replaces
a tracked file, `HardReset` reports its path in `GitWorktreeConflictException.Path`.
`Clean` protects that directory even with `Directories` and `IncludeIgnored`.
Move it outside the worktree before retrying, or abandon a disposable copy
and clone into a fresh directory. Nested repositories and gitlinks stay
protected.

Status and diff can inspect a tracked bare repository if the enclosing
index tracks its `HEAD`. Staging and worktree writes refuse to enter it.

Keep other writers out of the worktree until the operation ends.
Checkout and hard reset check for conflicts before updating files.
They read each regular replacement blob before removing the old file,
then write the new file directly. If a write fails or is cancelled,
inspect `GitWorktreeException.ChangedPaths`. The last path can be
missing or partially written. Index and ref publication follows the writes.

## Fetch from a remote

`repo.Fetch("origin", actor)` uses the configured local path or `file://` URL
and fetch mappings. It leaves the index and working files alone. The
default `GitFetchTags.Auto` follows missing tags on fetched objects.
With full history it also follows tags on objects already present locally,
even after a branch rewind. Explicit exclusions still apply. Use `All` for
unrelated tags or `None` for only the explicitly mapped refs.
The result reports ref changes, new objects and compressed pack bytes.
A verified pack may remain after interruption.

For a depth-one checkout, use the result of the exact request. This avoids
checking out a stale `FETCH_HEAD` after a failed transfer. Here `id` is a
full commit ID, `repo` is a working repository and `actor` is a `GitIdentity`.
`CheckoutDetached` bypasses branches and tags named after the ID.

```csharp
var result = repo.Fetch("origin", actor, new() { ExactCommit = id, Depth = 1 });
if (result.FetchHead != id) throw new InvalidDataException("Unexpected fetch result.");
repo.CheckoutDetached(id, actor);
```

Use `Deepen` to extend shallow history or `Unshallow` to fetch the
remaining ancestors. For a dedicated bare mirror, set
`GitFetchOptions.RefSpecs` to `["+refs/*:refs/*"]`, `Prune` to `true`
and `Tags` to `GitFetchTags.All` to mirror every advertised ref under `refs/`.
Explicit mappings replace configured ones. `FETCH_HEAD` lists merge candidates
first, using the requested sources or the current branch's upstream. An
untracked wildcard fetch can have no candidates even when `FetchHead` has
a value. Pruning stays within mapped destinations. To isolate one namespace, use `["+refs/heads/*:refs/builds/*"]`,
`Tags = GitFetchTags.None` and `WriteFetchHead = false`.

### Network transfers

`CloneAsync`, `FetchAsync` and `PushAsync` accept `GitTransferOptions`.
Network clones and fetches require Git protocol v2.

- HTTPS uses platform trust, disables redirects and accepts an
  `IGitCredentialProvider` for Basic authentication. Scope credentials
  to the effective repository URI and account. Use an injected secret or
  an OS credential store. The provider receives one lookup after a Basic
  challenge, a store on success and an erase only on a rejected retry
  (401). A 403 leaves credentials intact. Keep secrets out of URLs and
  logs. The library runs no credential helpers.
- Set `SshTransport` to an application-owned `IGitSshTransport`. The provider
  verifies the host, authenticates and opens the requested service.
  Restricted servers may require setting `GIT_PROTOCOL=version=2` on
  the SSH channel while keeping the service command unchanged.
  Lokad.Git owns each session and checks its exit status. See the
  [pinned SSH.NET example](https://github.com/Lokad/Git/blob/master/examples/SshNet/README.md).

Incoming network packs are checked in quarantine before publication.
Self-contained packs retain their deltas. Thin packs are stored as
whole objects so they remain readable without their external bases.
Limits per transfer are 8 GiB of pack data, 16 GiB of expanded scratch
data and one million objects.

## Push a branch and tag

After the [commit example](#stage-and-commit), publish both refs to a
configured `origin` in one transaction. Check every returned status.

```csharp
var updates = new GitPushUpdate[]
{
    new("refs/heads/release", repo.ResolveCommit("release")),
    new("refs/tags/v2", repo.Resolve("refs/tags/v2"))
};
var result = await repo.PushAsync("origin", updates, actor, new() { Atomic = true });
foreach (var update in result.Updates)
    Console.WriteLine($"{update.Name} {update.Status} {update.Reason}");
```

`Push` accepts local paths and file URLs through the configured remote.
Choose `DestinationIndex` when `PushUrls` contains several entries.
By default, local push stops at objects present on a non-shallow receiver.
Use `FullVerification` to check shared history on both sides.
Network pushes require status reports and, when requested, atomic support.
The sender skips blobs named by the remote's advertised snapshots and
walks older shared commits without reading their trees. `FullVerification`
also checks those shared trees and blobs locally.

Branches normally fast-forward. Use `Lease: new(expectedId)` to replace
a known tip, `Lease: new(null)` to require absence or `Force: true` to
skip the fast-forward check. A null target requests deletion. If a lost
reply leaves status `Unknown`, call `ReadPushReferencesAsync` on the same
destination before retrying. Local pushes protect checked-out branches
and run no server hooks.

## Integrate changes

Start with a clean index and tracked files. `Merge(target, actor)`
fast-forwards when possible. Choose `GitMergeMode.FastForwardOnly` to
reject divergence or `NoFastForward` to record a merge commit.
`CherryPick` and `Revert` need a one-based mainline parent for merges.
`Rebase` replays non-merge commits in topological order and skips empty
results. If every change is skipped on divergent branches, HEAD moves
to the upstream tip and the status is `RebasedWithoutCommits`.
`PullAsync(actor, mode)` fetches the configured upstream and
applies `FastForwardOnly`, `Merge` or `Rebase`.

Merge and rebase can stop at a visible fork in linear history, even in a
shallow clone. Divergent histories with `FullVerification` and explicit
`MergeBases` queries require complete ancestry.

Content merges use built-in `text`, `binary` and `union` drivers. Text
merges align changes around infrequent lines and refine overlapping edits.
Union keeps both versions of conflicting regions in order. Review the
result, especially for repeated lines where Git can choose a different
alignment.
`-merge` and the `binary` attribute leave competing edits for resolution.
Custom drivers are never executed. Selecting one for a content merge
raises `NotSupportedException` before updating the index or HEAD.

On conflict, the original branch stays at its old tip. Inspect the result’s
`Conflicts` and `ReadIndex()`, resolve the files, stage them and call
`ContinueIntegration(actor)`. To discard tracked resolutions and restore
the checkout, use `AbortIntegration(expectedOrigin)`. Continue or abort
with Lokad.Git. Complex overlapping renames can exceed the available
index stages.

## Publish refs

Each `GitReferenceUpdate` specifies a full name or `HEAD`, an expected
value and a replacement. A null expected value requires absence. A null
replacement deletes the ref. A symbolic value names its immediate target.
Replacing `HEAD` directly can detach it.

With `repo` and `tip` from the [release example](#inspect-a-release-without-a-checkout),
update a branch and create a tag only if both preconditions hold.

```csharp
var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.UtcNow);
var previous = repo.FindReference("refs/heads/release");
repo.UpdateReferences([
    new("refs/heads/release", previous?.Value, new(tip.Id)),
    new("refs/tags/build", null, new(tip.Id))
], actor, "publish build");
```

The batch locks refs, checks expected values and verifies the new targets,
following annotated tags. By default, a branch update can succeed even
when an older revision is incomplete. `Commit` also verifies the new tree
and its files.

By default, fetch verifies incoming objects and stops at objects already
present on the receiver. A poll can succeed despite damage or missing
objects deeper in local history, even after reopening or repacking.
Shallow operations and exact requests can require a longer walk.
For local shallow and exact fetches, a verified blob on the receiver can
satisfy a tree entry even if the source copy is missing. The fetch can
reuse compressed entries across source packs. It writes loose objects
and deltas whose bases fall outside the selected pack entries in full.

With `FullVerification`, fetch walks selected history even on an unchanged
poll. Ref updates check every reachable object under lock, including
historical blobs, up to shallow boundaries.

`GitLockException` means a lock is busy. `GitReferenceConflictException`
means a precondition failed. Cancellation stops at the first publication.
One reftable stack changes atomically. Readers can observe intermediate
states across files or stacks. Failed renames trigger a rollback attempt.
Process interruption can leave locks behind.

## Inspect tracking and remotes

- `FindUpstream()` returns null for detached HEAD or absent tracking.
  An unmapped upstream has a null `TrackingRef`. A pruned one keeps the
  name and has a null `Id`. Use `ResolveCommit("@{upstream}")` to require
  an existing target.
- By default the library reads repository configuration only. To load
  user settings first, set `RepositoryOptions.GlobalConfigPath`. Enable
  `FollowConfigIncludes` only for trusted files. Conditional includes
  are unsupported and fail when following includes.
- `FindRemote("origin")` returns null for an unknown remote. `StoredUrls`
  keeps resets and original values. `FetchUrls[0]` is the default after
  applying the longest matching `insteadOf` prefix once. Treat URLs as
  sensitive. Expanded URLs are limited to 4,194,304 characters per remote.
- `AddRemote("origin", url)` maps branches to `refs/remotes/origin/*`.
  `SetRemoteUrls` preserves push URLs and fetch refspecs.
  `RemoveRemoteConfiguration` removes local tracking settings and retains
  fetched refs and objects. These edits require local remote settings.
- `SetConfigValues("user", null, "name", ["Ada"])` replaces a local key.
  Pass an empty list to remove it. Edits hold `config.lock` and refresh
  this instance. Storage, layout and include directives cannot be edited.

## Compare files and detect moves

`Compare` streams changes in Git path order. Pass `null` as the first ID
to compare against an empty tree. Moves appear as deletions and additions
unless you request rename detection.
Use `release` and `tip` from the [release example](#inspect-a-release-without-a-checkout).

```csharp
var options = new GitCompareOptions
{
    Renames = GitRenameDetection.Similarity,
    SimilarityThreshold = 50
};
GitChange[] changes;
try
{
    changes = repo.Compare(release.Id, tip.Id, options).ToArray();
}
catch (GitRenameLimitException)
{
    // Retry only if separate deletions and additions are acceptable.
    changes = repo.Compare(release.Id, tip.Id).ToArray();
}
foreach (var change in changes)
    Console.WriteLine($"{change.Kind} {change.Before?.Path} -> {change.After?.Path}");
```

`Exact` pairs compatible entries with identical IDs. `Similarity` also
scores edited regular files by shared bytes in line fragments of up to
64 bytes. The default threshold is 50%. Both modes buffer changes and
report moves at the destination path.

- For a set of affected paths, use plain `Compare`. For a directed move,
  inspect `Before?.Path` and `After?.Path`. A filter on `Path` alone misses
  moves out of a directory. Choose the direction before taking the first match.
- At 50%, growing a file from 10 to 22 equal-length lines can give an
  add/delete pair in Git and Lokad.Git and a move in libgit2. When two
  sources share 80% and 90% of a destination, Git can prefer a matching
  basename at 80%. Lokad.Git and libgit2 can pick the other source.
- Similarity defaults to 100,000 candidate pairs and 2,000 blob reads.
  Exceeding either limit or the memory budget throws `GitRenameLimitException`
  before the first result. Propagate it when move identities matter.

`Diff` uses the same path and rename selection and produces text hunks.
`DiffStaged` and `DiffUnstaged` compare the index with HEAD and disk.
Lines retain their original bytes and newlines. Added lines flag whitespace
issues. Use `GitDiffStat.Summarize(patches)` for totals. A NUL in the
first 8,000 bytes marks binary content. External diff drivers are ignored.

## Consolidate packs

`Repack()` verifies the new pack before retiring redundant files and keeps
unreachable objects by default. To discard them, exclude concurrent writers
and call `Repack(pruneUnreachable: true)`. Pruning checks refs, reflogs,
shallow boundaries, worktree heads, indexes and recovery records. It
refuses active integrations and commit graphs. Consolidation requires
`extensions.preciousObjects` to be off and ordinary packs without a
multi-pack-index, keep markers, promisor metadata or cruft timestamps.

## Repository support

| Operation | Support and limits |
| --- | --- |
| Open a repository | Bare and working repositories, gitfiles, linked worktrees and common directories. |
| Read configuration | UTF-8, up to 4 MiB. User config and unconditional includes require explicit `RepositoryOptions`. Enable includes only for trusted input. Conditional includes are unsupported. |
| Read objects | SHA-1 and SHA-256, loose objects, v2 pack indexes and both delta encodings. Each index with its reverse map must fit 256 MiB. Delta chains allow 4,096 entries. No alternates, promisor remotes, replacement objects or grafts. |
| Resolve refs | Loose and packed refs, reftable v1 and v2, symbolic and detached HEAD. Packed refs, shallow metadata and individual reftable files each allow 32 MiB. |
| Read reftable stacks | Up to 64 MiB on disk, one million records and 128 MiB of expanded keys and logs per stack. Records and section indexes must fit blocks smaller than 16 MiB. |
| Resolve revisions | Branches, remotes, tags, unique hex prefixes of at least four digits, `^`, `~`, `^{}` and typed peeling. Tag description considers ten candidates. Renamed annotations requiring a long description are unsupported. |
| Walk history | Time and topological order, two-dot and symmetric ranges, merge bases and ancestor queries. |
| Enumerate and compare trees | Raw paths up to 1 MiB, executable bits, symlinks and gitlinks. Up to 1,024 open tree levels including the root and 128 MiB of active tree data. No link traversal, submodule recursion or copy detection. |
| Read metadata and text | Up to 64 MiB per object or text read. Text diffs allow one million lines per input and a 4,096-edit search after trimming common ends. Pure additions and deletions skip the search. |
| Write trees and scan working directories | Up to 512 nested directories below the root. Working trees require safe UTF-8 paths. Hooks never run. |
| Update the index | Full indexes v2–4. Select `index.version` before the first write. The default is v2. Writes preserve the version and reuse valid file metadata for unchanged entries. No split, sparse, extended or assume-unchanged entries. |
| Handle signatures | Raw objects preserve signatures. Signing and signature verification are unsupported. Configured signing policies and required merge verification block the affected operations. |
| Transfer objects | Local paths, file URLs, smart HTTPS and provider-backed SSH. Push sends whole objects. Push can stop at shared history. A shallow local receiver requires complete source history. Qualify authentication and push policies with your hosting service. |

Missing revisions raise `KeyNotFoundException`. Missing objects raise
`GitObjectNotFoundException`. Ambiguous names and prefixes raise
`AmbiguousRevisionException`. Walks may yield visible commits before
raising `ShallowHistoryException` for unavailable ancestry. Unsupported
formats raise `NotSupportedException`. Corruption raises `InvalidDataException`.

## Build and test

Install the .NET 11 SDK specified in `global.json` and the .NET 10 SDK.
From the repository root, run

```sh
dotnet restore Lokad.Git.slnx --locked-mode
dotnet build Lokad.Git.slnx -c Release --no-restore
dotnet test Lokad.Git.slnx -c Release --no-build
```

Tests use disposable repositories and loopback services. To compare with
an installed Git supporting SHA-256, reftable and `git refs verify`, set
`LOKAD_GIT_TEST_GIT=1` for the test command. Linux CI runs these checks
on every push and pull request. Select `git_interop` on a manual run to
include them on Windows too.

## Benchmarks

See [current timings and gaps](https://github.com/Lokad/Git/blob/master/docs/libgit2-performance.md). To reproduce
the measurements, follow the [managed workload guide](https://github.com/Lokad/Git/blob/master/benchmarks/Lokad.Git.Workloads/README.md)
or the [paired libgit2 instructions](https://github.com/Lokad/Git/blob/master/benchmarks/libgit2/README.md).

Validate the .NET 11 BenchmarkDotNet fixtures without timing them.

```sh
dotnet run -c Release --project benchmarks/Lokad.Git.Benchmarks -- --smoke
```

## Packaging

After the Release build, create and verify the library and symbols archives.

```sh
dotnet pack src/Lokad.Git/Lokad.Git.csproj -c Release --no-build --no-restore
pwsh -File tools/VerifyPackage.ps1
```

Only the library packs. Verification checks both archives under
`artifacts/nuget/<version>/`, matches portable symbols and embedded sources
to the DLLs and exercises a clean consumer on both runtimes. Publishing
is a separate step.
