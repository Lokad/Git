# Lokad.Git

Lokad.Git is a fully managed Git client for .NET 10 and .NET 11. Inspect
history, maintain a mirror, work with a checkout or transfer commits over
local paths, HTTPS and provider-backed SSH. The library uses only framework
APIs and requires no Git installation or NuGet dependencies.

## Try it locally

The library is unreleased. In a .NET 10 or 11 console project, reference
`src/Lokad.Git/Lokad.Git.csproj` from this checkout or use the
[local package](#packaging). Save this as `Program.cs` and run
`dotnet run -- /path/to/repository`. The example only reads the repository.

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

`Repository.Open` accepts a worktree, a subdirectory or a bare repository.
Use `EnumerateReferences(cancellationToken)` to list refs in Git byte order.
The [support matrix](#repository-support) covers repository formats, size
limits and unsupported operations.

## Inspect a release without a checkout

Open a bare clone or a working tree. Resolve each moving name once, then
use the commit IDs for all file and history queries.

```csharp
using Lokad.Git;

var repo = Repository.Open("/srv/project.git");
var (release, tip) = repo.ReadCommitPair("refs/tags/v1", "main");

Console.WriteLine($"{release.Id} {release.Subject}");
Console.WriteLine($"{tip.Id} {tip.Author.Name} {tip.Author.When:o}");
var path = new GitPath("docs/read me.txt");
using var file = repo.OpenFile(tip.Id, path);
Console.WriteLine($"File length in bytes = {file.Length}");

foreach (var change in repo.Compare(release.Id, tip.Id))
    Console.WriteLine($"{change.Kind} {change.Path}");
```

`ReadCommitPair` peels both revisions and reads their commit metadata. It
shares a single packed reference table for the two lookups. Loose refs can
change independently during a call. Each new call checks for ref changes.
`Resolve("v1")` returns the tag object's ID for an annotated tag.
`ResolveCommit("v1")` follows the tag chain. `FindReference("HEAD")`
reports an unborn branch with a null ID. `FindEntry` returns null for an
absent path. Keep the entry's blob ID to reuse file content across commits.
Paths use slash-separated raw bytes. `GitPath.ToString()`, commit subjects
and bodies use UTF-8 for display. Use `GitPath.Bytes`, `RawMessage` and
`EncodingName` when exact bytes or a different encoding matter.

Each local operation runs on one thread. To use multiple cores, run
[independent reads in parallel](docs/libgit2-performance.md#scaling-reads-across-cores)
on the same `Repository` instance.
Network transfers use asynchronous I/O.

By default, a short two-dot range in time order can stop at the excluded
commit when every path from the included tip reaches it. The reader
can look up just the required pack index entries and check the encoded
data against their CRCs. Reference lookups can check just the packed
records for the requested names, including peeled IDs and neighbors
that establish a missing name. Tag discovery can skip unrelated loose
refs. Damage outside the checked data can go unnoticed.

On Linux, frequent lookups can reuse a verified sorted table for up
to one second while its size, creation time and the modification times
of the file and its directory match. An in-place edit that preserves
these values can go unnoticed until expiry. Loose refs are checked
on every lookup.

To validate complete pack indexes, check the entire excluded ancestry
on a fresh walk and compare every packed-ref byte before reusing a
table, open with
`Repository.Open(path, new RepositoryOptions { FullVerification = true })`.
Both modes verify the objects they read.

`Repository` holds no open handles between operations. A history, tag or
tree traversal can hold a pack open until its enumerator is disposed.
While that pack is open, the traversal can reuse small, verified commit
delta bases within an estimated 1 MiB budget. A two-dot range uses up
to two 16 KiB read windows. Each can grow to 128 KiB for sequential
reads or hold a whole pack of up to 4 MiB for scattered reads.
Short ranges can also rent up to 4 MiB to read pack index columns
together. The walk returns the buffers when it closes the pack.
The repository caches up to 256 MiB of pack indexes, favoring indexes
reused for exact lookups. After an eviction it can remember up to 64
object locations. Each hint is checked against the current files.
Commits, encoded trees (including lookup offsets) and small blobs
(up to 64 KiB) each have a 4 MiB cache.
During topological sorting, a walk can also hold up to 12 MiB of
decoded commits by estimated size, in addition to the graph.
Annotated tags and resolved paths each have a 1 MiB cache. Path lookups
use the root tree ID and exact path bytes. A repository can also retain
one peeled commit up to 64 KiB awaiting decoding and one checksummed
pack up to 64 KiB with its index up to 256 KiB. It can retain the parsed
packed refs for one table of up to 131,072 entries. The table limit is
8 MiB plus 24 bytes per entry for SHA-256 IDs (11 MiB maximum). Two
full names can use exact hits on a single handle. Short names and
missing names need a table marked and verified as sorted for targeted
checks. Enumeration always checks the whole packed table.
Reftable readers use the same retention limits per stack and check
`tables.list` on each lookup. They reuse the unchanged prefix of an
immutable stack after an append. The reader also keeps one fully
traversed range of up to 1,024 commit IDs, reusable only
without shallow boundaries. A later range can skip the older history if
every path from both endpoints reaches a previously verified tip.
Snapshots can outlive their storage files.
`ReadObject` checks the current stored bytes, preferring a known pack.
A 1 MiB cache holds repeated whole blobs up to 8 KiB and their encoded
bytes. One verified delta chain can retain up to 1 MiB of pack data and
1 MiB of payload. For a spill up to 8 MiB, the payload must fit that
budget after compression. Each reuse compares all current encoded bytes
and returns a private copy. Spills are also hashed again.
On AVX2 processors, a chain of at least 12 small SHA-1 blob deltas can
use a 128 KiB pooled buffer to verify up to 16 versions at a time
on the calling thread.

Misses still scan for new packs. For up to one second on Linux, a scan
can skip index metadata checks for known misses if the pack name matches
its checksum and the directory timestamp is unchanged. An in-place
index edit can go unnoticed until expiry. Full verification checks
index metadata every time and looks for loose objects first.
Reopen after external changes to the configuration or storage format.

Dispose every `GitObject` and every stream returned by
`OpenFile` or `OpenBlob`. Each stream is a seekable snapshot verified before
return. A cache miss requires a full read even when seeking to a range.
Objects over 1 MiB use temporary files deleted on disposal. A delta may
need space for both the base and result. Pass a cancellation token to
interrupt long reads.

## Create a repository

`Repository.Init(path)` creates a working repository on an unborn `main`
branch using SHA-1 and file-based refs. Set `Bare`, `InitialBranch`, `Format`
and `ReferenceStorage` with `RepositoryInitOptions`. Choose
`GitReferenceStorage.Reftable` to store refs and reflogs together.
`Repository.Open` detects the format. Clones use file-based refs.
The metadata directory must be absent or empty.
Existing working files stay in place. Initialization uses no templates,
hooks or user configuration.

`WriteObject` takes a kind and a raw payload, either a span or a stream
with a declared length. It returns the full ID. Supply an expected ID to
reject a mismatch. The writer verifies the compressed temporary file and
checks the structure of trees, commits and tags before publishing. It
leaves the input stream open. This low-level operation neither updates refs
nor checks that referenced objects exist.

## Clone a repository

`Repository.Clone(source, destination)` creates an independent working
tree with origin tracking. Use a local path or `file://` URL and an absent
or empty destination. Pass a branch as the third argument to select it,
or a tag or full commit ID to detach HEAD. `Repository.CloneBare` records
the origin URL and keeps branches under `refs/heads/` without a fetch
refspec. Both copy verified reachable objects without hard links or
alternates. Cancellation stops before publishing the clone.

`CloneAsync` and `CloneBareAsync` also accept HTTPS and SSH URLs with
the same [transfer options as fetch](#fetch-from-a-remote).

Checkout preserves the index version, keeps gitlinks as empty directories and
honors built-in `text`, `binary` and `eol` attributes. It requires safe UTF-8
paths. Windows clones store symlink targets as regular files. Linux clones
create symlinks with relative targets confined to the tree. External
filters, attribute macros, ident and working-tree encodings are unsupported.
If a file requires an unsupported conversion, a working clone fails before
publication. Use `CloneBare` to inspect the stored bytes without checkout.

`repo.Checkout(revision, actor)` switches to a local branch or detaches
at a tag or commit. It carries compatible edits and raises
`GitCheckoutConflictException` for conflicting paths.
`repo.HardReset(commitId, actor, expectedOrigin)` moves the current branch
or detached HEAD and replaces tracked files. Both operations protect
untracked collisions. Clean those separately. Index versions 2–4 are
readable. Split, sparse, extended and assume-unchanged entries are unsupported.

`repo.Clean()` previews untracked files. Set `Directories` to descend into
untracked directories, `IncludeIgnored` to include ignored paths and
`Delete` to remove the selected paths. Deletion in a clone requires
`ExpectedOrigin` to match its current effective origin URL. Nested
repositories and gitlinks stay in place. If a project tracks a bare repository
as data, status and diff can inspect its indexed files when the enclosing
index also tracks its `HEAD`. Staging and worktree writes still refuse
to enter that repository. A `GitWorktreeException` lists paths already
changed if a write fails or cancellation interrupts it.
Keep other processes from editing the worktree until the operation ends.
Files change individually before index and ref publication.

## Stage and commit

This example expects an existing commit, changes under `docs/` and unused
branch and tag names. Pass the worktree directory as the first argument.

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

`Status()` compares HEAD, the index and working files. `CompareStaged()`
and `CompareUnstaged()` return path changes separately. Unstaged IDs
describe file content that may exist only on disk. `ReadIndex()` includes
conflict stages. Use `Stage(path)` for a file or directory or `StageAll()`
for the whole worktree. Staging skips ignored additions unless forced.
It checks file bytes even if size and timestamp match the index.

Lokad.Git creates a v2 index by default. Set `index.version` to 2, 3 or 4
before the first write to choose the format. Lokad.Git writes the selected
version even when Git would encode ordinary v3 entries as v2. Subsequent
writes preserve the current index version, including Git's v4 path
compression. Extended entry flags and assume-unchanged entries are unsupported.

`Move` carries local edits. `Remove` and `Restore` require the expected
origin when deleting or replacing a file in a clone. Use `cached: true`
with `Remove` or `staged: true` with `Restore` to change only the index.
`SoftReset` moves HEAD and `MixedReset` also replaces the index.
Both preserve working files and save the old tip in `ORIG_HEAD`.

Set `GitCommitOptions.IncludeTracked` to include unstaged edits and
deletions or `Amend` to replace the tip. Supply both identities and the
exact message bytes, including any final newline. `WriteCommit` accepts
a tree ID and ordered parents and leaves refs unchanged. `RenameBranch`
moves local settings and the reflog. `DeleteBranch` protects active and
unmerged branches. `CreateTag` creates a lightweight tag. `PeelTag`
follows annotations and `DeleteTag` checks the expected direct object ID.

## Fetch from a remote

`repo.Fetch("origin", actor)` uses the effective local path or `file://`
URL and configured fetch mappings. It follows new reachable tags, verifies
incoming objects and publishes a pack before updating refs and `FETCH_HEAD`.
The result reports ref changes, new objects and compressed pack bytes.
An interrupted fetch can leave a verified pack. Fetch leaves the working
tree and index alone.

For a bare mirror, set `GitFetchOptions.RefSpecs` to `["+*:*"]` and
`Prune` to `true`. Explicit mappings replace configured ones as with Git's
`--refmap=`. For a dedicated namespace use, for example,
`["+refs/heads/*:refs/builds/*"]`, `Tags = GitFetchTags.None` and
`WriteFetchHead = false`. Pruning stays within mapped destinations.

For a depth-one checkout, request the complete commit ID. A missing
commit or an object of the wrong kind raises `GitFetchRejectedException`.
Use the successful result for checkout so a failed request cannot select
an earlier `FETCH_HEAD`.

```csharp
var result = repo.Fetch("origin", actor, new() { ExactCommit = id, Depth = 1 });
repo.Checkout(result.FetchHead!.Value.ToString(), actor);
```

Set `Deepen` to extend shallow history by a number of generations, or
`Unshallow` to retrieve the remaining ancestors from a complete source.

`FetchAsync` also supports smart HTTPS and SSH servers advertising Git
protocol v2. Pass an application-owned `IGitSshTransport` through
`GitTransferOptions.SshTransport` for SSH. The provider verifies the host,
authenticates and opens the requested service. Lokad.Git owns each session,
drains stderr separately and checks the exit status before publishing.
HTTPS uses the platform trust store, disables redirects and accepts an
optional `IGitCredentialProvider` for Basic authentication. Keep credentials
out of URLs. No external commands or credential helpers are run.
The [SSH.NET example](examples/SshNet/README.md) shows a pinned host and
an explicit identity file with a separate loopback verification command.

The receiver checks the pack checksum, reconstructs offset and reference
deltas, verifies object IDs and traverses requested history in quarantine.
Limits per transfer are 8 GiB of incoming pack bytes, 16 GiB of expanded
scratch data and one million objects. Published packs contain whole objects.

## Push a branch and tag

With the branch, tag and actor from [stage and commit](#stage-and-commit), publish both
updates to a configured local `origin` in one transaction.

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

`Push` accepts a configured local path or file URL. `PushAsync` also
supports smart HTTPS and SSH with the same transfer providers as fetch.
It uses the remote's effective `PushUrls`. Select a `DestinationIndex`
when several are configured. Network pushes require receive-pack status
reports and, when requested, atomic support.

An ordinary branch update must fast-forward. Use `Lease: new(expectedId)`
to allow replacement only at a known tip, `Lease: new(null)` to require
absence or `Force: true` to skip the fast-forward check. A null target
requests deletion. Check each outcome. If a reply is lost, the update
can be `Unknown`. Call `ReadPushReferencesAsync` on the same destination
before deciding whether to retry. Local pushes protect checked-out
branches and never execute server hooks.

## Integrate changes

`Merge(target, actor)` fast-forwards when possible. Choose
`GitMergeMode.FastForwardOnly` to reject divergence or
`GitMergeMode.NoFastForward` to record a merge commit. `CherryPick`
and `Revert` take a one-based mainline parent for merge commits.
`Rebase` replays non-merge commits in topological order and skips
empty results. `PullAsync(actor, mode)` fetches the configured upstream
and applies `FastForwardOnly`, `Merge` or `Rebase`.

Start with a clean index and tracked files. Integration protects untracked
files and saves the original tip in `ORIG_HEAD`. If the result reports
`Conflicts`, inspect `Conflicts` and `ReadIndex()`, resolve the files,
stage them and call `ContinueIntegration(actor)`. The original branch
stays at its old tip throughout conflict resolution, including a stopped
rebase. `AbortIntegration(expectedOrigin)` discards tracked resolutions
and restores the checkout. Use the same library to continue or abort.
The merge uses built-in text comparisons and rename detection. Complex
overlapping renames can exceed the available index stages.

## Consolidate packs

`Repack()` writes and verifies a single pack before retiring redundant
packs and loose copies. It keeps unreachable objects by default. To
discard them, exclude concurrent writers and call
`Repack(pruneUnreachable: true)`. Pruning checks refs, reflogs,
shallow boundaries, worktree heads, indexes and recovery records.
It refuses an active integration or commit graph. Consolidation
requires `extensions.preciousObjects` to be off and ordinary packs without a multi-pack-index, keep markers,
promisor metadata or cruft timestamps.

## Publish refs

Each `GitReferenceUpdate` names a full ref or `HEAD` and supplies its
expected and replacement values. A null expected value requires absence.
A null replacement deletes the ref. A symbolic value names its immediate
target, so replacing `HEAD` directly can detach it.

```csharp
var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.UtcNow);
var previous = repo.FindReference("refs/heads/release");
repo.UpdateReferences([
    new("refs/heads/release", previous?.Value, new(tip.Id)),
    new("refs/tags/build", null, new(tip.Id))
], actor, "publish build");
```

The batch takes Git locks, checks all expected values and verifies the
objects reachable from new targets. Reflogs follow `core.logAllRefUpdates`.
`GitLockException` signals a busy lock and `GitReferenceConflictException`
signals a failed precondition. Cancellation stops at the first publication.
Each file changes by rename. A reftable batch within one stack becomes
visible in one rename of `tables.list`. Readers can observe intermediate
states across files or across the shared and private worktree stacks.
An interrupted process can leave locks behind. If a rename fails, the writer
attempts to restore the previous files and reports any rollback failures.

## Inspect tracking and remotes

`SetConfigValues("user", null, "name", ["Ada"])` replaces the local
values of one key. Pass an empty list to remove the key. Each edit holds
`config.lock`, preserves unrelated entries and refreshes this instance's
configuration snapshot. Included files, user and worktree settings remain
untouched. Changes to storage, layout and include directives are unsupported.

`FindUpstream()` looks up the current branch, including an unborn branch.
Pass a short branch name to inspect another branch. A detached HEAD or
absent tracking configuration gives null. `TrackingRef` names the first
local destination for the first merge source, or is null without a mapping.
A pruned destination keeps its name and has a null `Id`. Use
`ResolveCommit("@{upstream}")` or `ReadCommitPair("main@{u}", "main")`
when the upstream must exist.

`FindRemote("origin")` returns null for an unknown remote. `EnumerateRemotes()`
lists configured remotes. `StoredUrls` preserves every configured URL, including
empty values that clear earlier entries. `FetchUrls[0]` gives Git's default
fetch URL. Each fetch URL uses the longest matching `insteadOf` prefix once.
With no URL configured, Git uses the remote name as the input. Lookup is
local and uses only the configuration scopes selected at open. Treat URLs
as sensitive. Expanded URLs are limited to 4,194,304 characters per remote.

`AddRemote("origin", url)` maps branches to `refs/remotes/origin/*`.
`SetRemoteUrls` replaces the URL list while preserving push URLs and fetch
refspecs. `RemoveRemoteConfiguration` removes local remote and branch
tracking settings and keeps fetched refs and objects. These operations
require the remote's settings to reside in the local config.

## Compare files and detect moves

`Compare` streams changes in Git path order. Pass `null` as the first commit
to compare a root commit with an empty tree. The default reports moves as
deletions and additions. For rename detection, select a mode explicitly.

```csharp
var options = new GitCompareOptions
{
    Renames = GitRenameDetection.Similarity,
    SimilarityThreshold = 70
};
foreach (var change in repo.Compare(release.Id, tip.Id, options))
    if (change.Kind == GitChangeKind.Renamed)
        Console.WriteLine($"{change.Before!.Value.Path} -> {change.Path} ({change.Similarity}%)");
```

`Exact` pairs compatible entries with identical IDs without opening blobs.
`Similarity` also scores edited regular files by shared bytes in line
fragments of up to 64 bytes. The default threshold is 50%. Both modes
buffer changes and report moves at the destination path. Each side
retains its own raw path, mode and ID. Exceeding the memory, candidate
pair or blob read budget throws `GitRenameLimitException` before the
first result.

For identical sources, the reader prefers a matching basename and then
the first available source in path order. For example, moving identical
`a` and `b` to `folder/b` and `folder/c` pairs `b` with `folder/b`,
as Git does. LibGit2Sharp 0.31.0 paired `a` with `folder/b` on this fixture.
All three returned the same destination order. Similarity scores and
pairings can differ when several edited files compete.

`Diff(oldId, newId, options)` uses the same path and rename selection as
`Compare` and reads the content to produce text hunks. `DiffStaged()` and
`DiffUnstaged()` compare resolved index entries with HEAD and disk.
Each line retains its original bytes, including any newline. Added lines
flag trailing whitespace, spaces before indentation tabs and blank lines
at EOF. Use `GitDiffStat.Summarize(patches)` for totals across files.
The built-in comparison treats a NUL in the first 8,000 bytes as binary.
It ignores external diff drivers and uses no text conversion for stored blobs.
Limits are 64 MiB and one million lines per input, with a 4,096-edit search
limit after matching the common prefix and suffix. Pure additions and
deletions need no search.

## Repository support

| Area | Available | Boundaries |
| --- | --- | --- |
| Storage | SHA-1 and SHA-256, loose objects, v2 pack indexes, offset and reference deltas | Individual indexes with reverse maps must fit the 256 MiB cache. Chains are limited to 4,096 entries. Reads check index checksums, pack headers and trailers, zlib streams and object hashes for the requested chain. They do not audit unrelated pack entries. |
| Discovery | Bare and working repositories, gitfiles, linked worktrees, common directories, UTF-8 config and multivalued settings | Configuration is read at open. User config and unconditional includes require explicit `RepositoryOptions`. Enable includes only for trusted input. Conditional includes are unsupported. Config is limited to 4 MiB. |
| Authoring | Index versions 2–4, status, staging, commits, amendments, branches, tags and resets | Worktree operations require safe UTF-8 paths, a full index and built-in conversions. Index writes invalidate stat data. No hooks or recursive submodule updates. |
| Signatures | Raw object reads preserve signature bytes | Signing and verification are unsupported. Configured commit, tag and push signing policies, including conditional push signing, and required merge verification block the affected operations. |
| References | Loose and packed refs, reftable v1 and v2, symbolic and detached HEAD, linked worktree logs | Packed refs, shallow metadata and each reftable file are limited to 32 MiB each. Each stack is limited to 64 MiB on disk, one million records and 128 MiB of expanded keys and logs. The writer indexes multi-block ref and log sections. Each record and each section index must fit a block smaller than 16 MiB. |
| Revisions | Branch and remote names, lightweight and annotated tags, unique hex prefixes of at least four digits, `^`, `~`, `^{}` and typed peeling | Alternates, promisor remotes, replacement objects and grafts are unsupported. |
| History | Bounded first-parent walks, full ancestry in time or topological order, ancestor tests, merge bases, two-dot and symmetric ranges, tag globs, merged tags and nearest tag | A fresh two-dot range in time order tracks reachable IDs. Topological and symmetric queries retain graph edges. Description considers ten candidates. Renamed annotations requiring a long description are unsupported. |
| Trees | Point lookup, recursive file enumeration, executable bits, symlinks, gitlinks, raw blobs, text hunks, diffstat and optional rename detection | Symlinks and submodules are never followed. Copy detection is unsupported. Limits are 64 MiB per metadata object or text read, 128 MiB of active tree data, 1,024 directory levels and 1 MiB per path. |
| Transfers | Local paths, file URLs, smart HTTPS and provider-backed SSH | Fetch requires protocol v2. Push sends whole objects and requires complete source history. Network tests use isolated loopback services. |
| Platform | Both targets run in the Windows and Linux CI matrix | Development measurements use Linux x64. |

Missing revisions raise `KeyNotFoundException`. A missing named object raises
`GitObjectNotFoundException`. Ambiguous references and prefixes raise
`AmbiguousRevisionException`. Walks can yield visible commits before raising
`ShallowHistoryException` when the query needs unavailable ancestry.
Unsupported formats raise `NotSupportedException`. Corrupt objects and
malformed metadata raise `InvalidDataException`.

## Build and test

Install the .NET 11 SDK specified in `global.json` and the .NET 10 SDK.
Run these commands from the repository root.

```sh
dotnet restore Lokad.Git.slnx --locked-mode
dotnet build Lokad.Git.slnx -c Release --no-restore
dotnet test Lokad.Git.slnx -c Release --no-build
```

The ordinary xUnit suite uses disposable, deterministic repositories on
both runtimes. To also compare against an independently installed Git
with SHA-256, reftable and `git refs verify` support, set
`LOKAD_GIT_TEST_GIT=1` for the test command. The manual CI workflow
offers the same option through `git_interop` on Windows and Linux.
Git runs in isolated temporary repositories without user configuration.
Network tests use loopback only.

A separate read-only check on Linux used GitHub's public LibGit2Sharp
repository over HTTPS. Both runtimes fetched an exact SHA-1 commit at
depth one, deepened and unshallowed it, then verified an independent
bare clone with `git fsck --strict`. Refreshing the unchanged mirror
received no pack. Hosted authentication, SSH and pushes remain unverified.

## Benchmarks

The .NET 11 BenchmarkDotNet harness validates results outside timed regions.
It measures hashing, opening a repository, reading a commit, comparing and
inspecting releases, streaming blobs and resolving a chain of 32 deltas.
The generated history has 1,000 commits, a directory with 1,000 files,
a path 32 directories deep and a one-file change. The history benchmarks
measure both warm queries and queries that include a fresh repository open.
The OS filesystem cache is left intact.

```sh
dotnet run -c Release --project benchmarks/Lokad.Git.Benchmarks -- --smoke
dotnet run -c Release --project benchmarks/Lokad.Git.Benchmarks -- --filter '*'
```

Use `--filter '*HistoryBenchmarks*' --job short` for a quick local sample
of the larger fixture. The harness reports elapsed time and managed bytes
per operation. Benchmark reports and generated projects are ignored.

The [scenario runner](benchmarks/Lokad.Git.Workloads/README.md) tests .NET
10 and 11 with moving refs, merge histories, storage boundaries and
concurrent readers. Its default inputs are disposable and deterministic.

See the [reader comparison with libgit2](docs/libgit2-performance.md) for
paired Linux timings, allocations and remaining gaps. The
[benchmark instructions](benchmarks/libgit2/README.md) explain how to
run the optional comparison against the native C API.

## Packaging

```sh
dotnet pack src/Lokad.Git/Lokad.Git.csproj -c Release --no-build --no-restore
pwsh -File tools/VerifyPackage.ps1
```

Only the library packs. The package and portable symbols go to
`artifacts/nuget/<version>/`. Verification checks both archives, then
restores the local package into a clean consumer. On both runtimes it
matches the portable PDB to the DLL selected by NuGet, checks for embedded
source and exercises local read, write and transfer workflows. CI uploads
both archives for review. Tagging and publication to NuGet are separate
release steps.
