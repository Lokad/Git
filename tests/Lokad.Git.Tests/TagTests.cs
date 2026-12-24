using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class TagTests
{
    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergedTagsReachDifferentLayersBeyondAnUncoveredMerge(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        string root = fixture.DirectoryPath;
        await GitCli.RunAsync(root, "commit-graph", "write", "--reachable", "--split=replace");
        var side = Commit(fixture, 510);
        Tag(fixture, "side", side);
        var middle = Commit(fixture, 520, side);
        var covered = Commit(fixture, 530, middle, fixture.TipId);
        Tag(fixture, "covered", covered);
        await GitCli.RunAsync(root, "commit-graph", "write", "--reachable", "--split=no-merge");
        var graph = Assert.IsType<CommitGraph>(CommitGraph.Ancestors(root, ObjectId.Parse(covered), default));
        Assert.True(graph.Contains(ObjectId.Parse(fixture.FirstCommitId)));
        var tip = ObjectId.Parse(Commit(fixture, 550, Commit(fixture, 540, covered), fixture.TipId));
        string[] patterns = ["light", "side"];
        File.Delete(Path.Combine(root, "objects", middle[..2], middle[2..]));
        Assert.Equal(["light", "side"], Names(Repository.Open(root).EnumerateTags(patterns, tip)));

        var strict = Repository.Open(root, new() { FullVerification = true });
        Assert.Throws<GitObjectNotFoundException>(() => strict.EnumerateTags(patterns, tip).ToArray());
        var chain = Path.Combine(root, "objects", "info", "commit-graphs", "commit-graph-chain");
        var layers = File.ReadAllLines(chain);
        Assert.Equal(2, layers.Length);
        File.SetAttributes(chain, FileAttributes.Normal);
        File.WriteAllText(chain, $"{layers[1]}\n{layers[0]}\n");
        Assert.Null(CommitGraph.Ancestors(root, ObjectId.Parse(covered), default));
        Assert.Throws<GitObjectNotFoundException>(() => Repository.Open(root).EnumerateTags(patterns, tip).ToArray());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitGraphCoversOctopusParentsAndFallsBackForNewTipsAndBadChecksums(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        string root = fixture.DirectoryPath;
        var left = Commit(fixture, 410);
        var right = Commit(fixture, 420);
        var merge = Commit(fixture, 430, fixture.TipId, left, right);
        Tag(fixture, "merge", merge);
        Tag(fixture, "side-a", left);
        Tag(fixture, "side-b", right);
        Tag(fixture, "other", Commit(fixture, 440));
        await GitCli.RunAsync(root, "commit-graph", "write", "--reachable");
        var tip = ObjectId.Parse(merge);
        var graph = Assert.IsType<CommitGraph>(CommitGraph.Ancestors(root, tip, default));
        Assert.True(graph.Contains(ObjectId.Parse(right)));
        var repo = Repository.Open(root);
        string[] patterns = ["side-*", "other", "light"];
        Assert.Equal(["light", "side-a", "side-b"], Names(repo.EnumerateTags(patterns, tip)));
        var next = ObjectId.Parse(Commit(fixture, 450, merge));
        Assert.Null(CommitGraph.Ancestors(root, next, default));
        Assert.True(repo.IsAncestor(ObjectId.Parse(left), next));

        string path = Path.Combine(root, "objects", "info", "commit-graph");
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 1;
        File.Delete(path);
        File.WriteAllBytes(path, bytes);
        Assert.Null(CommitGraph.Ancestors(root, tip, default));
        Assert.Equal(["light", "side-a", "side-b"], Names(Repository.Open(root).EnumerateTags(patterns, tip)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmCommitResolutionStillChecksHexNamesAndTagTypes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var id = ObjectId.Parse(fixture.TaggedCommitId);
        Assert.Equal(id, repo.ResolveCommit("refs/tags/v1"));
        Assert.Equal(id, repo.ResolveCommit("v1^0"));
        Assert.Throws<OperationCanceledException>(() => repo.ResolveCommit("v1", new CancellationToken(true)));

        Tag(fixture, "wrong", Annotation(fixture, "wrong", fixture.TagId, 10, "commit"));
        Tag(fixture, "tree", Annotation(fixture, "tree", fixture.TaggedCommitId, 11, "tree"));
        Assert.Throws<InvalidDataException>(() => repo.ResolveCommit("wrong"));
        Assert.Throws<InvalidDataException>(() => repo.ResolveCommit("tree"));
        Assert.Equal(ObjectId.Parse(fixture.TagId), repo.Resolve("v1^{tag}"));

        var hex = fixture.TaggedCommitId.ToUpperInvariant();
        foreach (var name in new[] { hex[..12], hex })
        {
            Assert.Equal(id, repo.ResolveCommit(name));
            Tag(fixture, name, fixture.TipId);
            Assert.Throws<AmbiguousRevisionException>(() => repo.ResolveCommit(name));
            Assert.Equal(fixture.TipId, repo.ResolveCommit("refs/tags/" + name).ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVerifiedTagChainStillCountsTowardsTheDepthLimit(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var target = fixture.TagId;
        for (int i = 2; i <= 127; i++)
            target = Annotation(fixture, $"tag-{i}", target, i, "tag");
        Tag(fixture, "limit", target);
        Tag(fixture, "over", Annotation(fixture, "over", target, 128, "tag"));

        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("limit").ToString());
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("limit").ToString());
        Assert.Throws<InvalidDataException>(() => repo.ResolveCommit("over"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MergedFilterPeelsNestedTagsAndOmitsTreesAndUnreachableCommits(bool sha256, bool packed)
    {
        using var fixture = new ReaderFixture(sha256, packed);
        var repo = Repository.Open(fixture.DirectoryPath);
        var target = ObjectId.Parse(fixture.TaggedCommitId);
        Tag(fixture, "release/1", Annotation(fixture, "release/1", fixture.TagId, 500, "tag"));
        Tag(fixture, "release/2", fixture.TipId);
        Tag(fixture, "tree", fixture.TipTreeId);
        Assert.Equal(["light", "release/1", "release/2", "tree", "v1"], Names(repo.EnumerateTags()));
        Assert.Equal(["light", "release/1", "v1"], Names(repo.EnumerateTags(mergedInto: target)));
        Assert.Equal(["release/1", "v1"], Names(repo.EnumerateTags(["v?", "release/[1-9]"], target)));
        Assert.Equal("release/1", repo.DescribeTag(target));
    }

    [Fact]
    public void MergedFilterRechecksMovedTagsRewindsAndShallowBoundaries()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        var next = ObjectId.Parse(Commit(fixture, 400, fixture.TipId));
        Tag(fixture, "release", fixture.TaggedCommitId);
        Assert.Single(repo.EnumerateTags(["release"], tip));
        Assert.Single(repo.EnumerateTags(["release"], next));
        Assert.Empty(repo.EnumerateTags(["release"], ObjectId.Parse(fixture.FirstCommitId)));
        var other = Commit(fixture, 500);
        Tag(fixture, "release", other);
        Tag(fixture, "future", next.ToString());
        Assert.Empty(repo.EnumerateTags(["release", "future"], tip));
        Assert.Equal(["future"], Names(repo.EnumerateTags(["release", "future"], next)));
        var child = ObjectId.Parse(Commit(fixture, 550, next.ToString()));
        Assert.Equal(["future"], Names(repo.EnumerateTags(["release", "future"], child)));
        Assert.Empty(repo.EnumerateTags(["release"], next));
        var merge = ObjectId.Parse(Commit(fixture, 600, next.ToString(), other));
        Assert.Single(repo.EnumerateTags(["release"], merge));
        Assert.Empty(repo.EnumerateTags(["release"], next));
        Tag(fixture, "release", fixture.TaggedCommitId);
        Assert.Single(repo.EnumerateTags(["release"], next));
        Tag(fixture, "unmerged", other);
        Assert.Single(repo.EnumerateTags(["release", "unmerged"], next));
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), fixture.TipId + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.EnumerateTags(["release", "unmerged"], next).ToArray());
    }

    [Fact]
    public void MergedFilterRejectsANonCommitParent()
    {
        using var source = new ReaderFixture(false, false);
        var bad = source.Commit(source.TipTreeId, source.TagId, 1700000300, "invalid parent\n");
        var repo = Repository.Open(source.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => repo.EnumerateTags(mergedInto: ObjectId.Parse(bad)).ToList());
    }

    [Theory]
    [InlineData("release/*", "release/item-4")]
    [InlineData("release/i*e?-?", "release/item-4")]
    [InlineData("*[!x]em-4", "release/item-4")]
    [InlineData("*[[:digit:]]", "release/item-4,v1")]
    [InlineData("??", "v1,é")]
    [InlineData("?", "")]
    [InlineData("v\\1", "v1")]
    [InlineData("v[^2]", "v1")]
    [InlineData("V*", "")]
    [InlineData("release", "")]
    [InlineData("[", "")]
    public void TagGlobsMatchUtf8BytesIncludingSlashes(string pattern, string names)
    {
        using var fixture = new ReaderFixture(false, false);
        Tag(fixture, "release/item-4", fixture.TipId);
        Tag(fixture, "é", fixture.TipId);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(names, string.Join(",", Names(repo.EnumerateTags([pattern]))));
    }

    [Fact]
    public void Utf8OrderingAlsoBreaksTiesBetweenLightweightTagsOnTheSameCommit()
    {
        using var fixture = new ReaderFixture(false, false);
        Tag(fixture, "release/😀", fixture.TipId);
        Tag(fixture, "release/\ue000", fixture.TipId);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(["release/\ue000", "release/😀"], Names(repo.EnumerateTags(["release/*"])));
        Assert.Equal("release/\ue000", repo.DescribeTag(ObjectId.Parse(fixture.TipId)));
    }

    [Fact]
    public void DescribePrefersNewestAnnotationOnSameCommitAndSeesMovedTags()
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        Assert.Equal("v1", repo.DescribeTag(tip));
        Tag(fixture, "a-light", fixture.TipId);
        Assert.Equal("a-light", repo.DescribeTag(tip));
        Tag(fixture, "latest", Annotation(fixture, "latest", fixture.TipId, 600));
        Tag(fixture, "old", Annotation(fixture, "old", fixture.TipId, 400));
        Assert.Equal("latest", repo.DescribeTag(tip));
        Tag(fixture, "latest", Annotation(fixture, "latest", fixture.FirstCommitId, 700));
        Assert.Equal("old", repo.DescribeTag(tip));
        Tag(fixture, "v1", fixture.TipId);
        Assert.Equal(tip, Assert.Single(repo.EnumerateTags(["v1"])).Id);
        Assert.DoesNotContain("v1", Names(repo.EnumerateTags(mergedInto: ObjectId.Parse(fixture.TaggedCommitId))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SymbolicTagsFollowLooseAndPackedBranches(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        Tag(fixture, "alias", "ref: refs/heads/main");
        Tag(fixture, "nested", "ref: refs/tags/alias");
        var repo = Repository.Open(fixture.DirectoryPath);
        var branch = Path.Combine(fixture.DirectoryPath, "refs", "heads", "main");
        foreach (var id in new[] { fixture.TipId, fixture.FirstCommitId, fixture.TipId })
        {
            if (id == fixture.TipId) File.Delete(branch);
            else File.WriteAllText(branch, id + "\n");
            var aliases = repo.EnumerateTags(["alias", "nested"]).ToArray();
            Assert.Equal(["alias", "nested"], Names(aliases));
            Assert.All(aliases, tag => Assert.Equal(ObjectId.Parse(id), tag.Id));
        }
    }

    [Fact]
    public void FullVerificationChecksUnrelatedLooseBranchesDuringTagDiscovery()
    {
        using var fixture = new ReaderFixture(false, true);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs", "heads", "broken"), "invalid\n");
        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Equal(["light", "v1"], Names(repo.EnumerateTags()));
        Assert.Throws<InvalidDataException>(() => full.EnumerateTags().ToList());
        Assert.Throws<InvalidDataException>(() => repo.EnumerateReferences().ToList());
    }

    [Fact]
    public void TagDiscoveryRejectsLinkedTagDirectories()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        var tags = Path.Combine(fixture.DirectoryPath, "refs", "tags");
        Directory.Move(tags, tags + "-moved");
        Directory.CreateSymbolicLink(tags, tags + "-moved");
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<NotSupportedException>(() => repo.EnumerateTags().ToList());
    }

    [Fact]
    public void ExternalRenameCannotBeExpressedAsAShortDescription()
    {
        using var fixture = new ReaderFixture(false, false);
        Tag(fixture, "renamed", Annotation(fixture, "old-name", fixture.TipId, 500));
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<NotSupportedException>(() => repo.DescribeTag(ObjectId.Parse(fixture.TipId)));
    }

    [Fact]
    public void SingleTaggedTargetAfterMergeStillChecksShallowHistory()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        Tag(fixture, "light", fixture.TaggedCommitId);
        var peer = Commit(fixture, 350, fixture.FirstCommitId);
        var merge = ObjectId.Parse(Commit(fixture, 600, fixture.TipId, peer));
        Assert.Equal("v1", repo.DescribeTag(merge));
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), fixture.FirstCommitId + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.DescribeTag(merge));
    }

    [Fact]
    public void DescriptionCanBeAbsentOrIncomplete()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Null(repo.DescribeTag(ObjectId.Parse(Commit(fixture, 300))));
        var tip = ObjectId.Parse(fixture.TipId);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), fixture.TipId + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.DescribeTag(tip));
        Assert.Throws<ShallowHistoryException>(() => repo.EnumerateTags(mergedInto: tip).ToArray());
        Tag(fixture, "current", fixture.TipId);
        Assert.Equal("current", repo.DescribeTag(tip));
        Assert.Single(repo.EnumerateTags(["current"], tip));
    }

    [Fact]
    public void CancellationIsCheckedBetweenTags()
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        using var source = new CancellationTokenSource();
        using var tags = repo.EnumerateTags(cancellationToken: source.Token).GetEnumerator();
        Assert.True(tags.MoveNext());
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => tags.MoveNext());
        Assert.Throws<OperationCanceledException>(() => repo.DescribeTag(tip, source.Token));
        Assert.Throws<OperationCanceledException>(() => repo.EnumerateTags(null, tip, source.Token).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DescribeAtMergeUsesHistoryDifferenceInsteadOfMostRecentDate(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var merge = MergeWithTwoTaggedParents(fixture);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal("longer", repo.DescribeTag(merge));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DescribeHonorsClockSkewInTheDiscoveryWalk(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var common = Commit(fixture, 500, fixture.FirstCommitId);
        var left = Commit(fixture, 400, common);
        var right = Commit(fixture, 300, Commit(fixture, 200, common));
        Tag(fixture, "left", left);
        Tag(fixture, "right", right);
        var tip = Commit(fixture, 600, left, right);
        var expected = await GitCli.RunAsync(fixture.DirectoryPath, "describe", "--tags", "--abbrev=0", tip);
        Assert.Equal("left", Encoding.UTF8.GetString(expected).TrimEnd());
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal("left", repo.DescribeTag(ObjectId.Parse(tip)));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultDescribeCandidateLimitMatchesGit(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var parents = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            // The tenth candidate has the most ancestry, but Git stops counting
            // before that becomes apparent, on reaching an eleventh tagged commit.
            var parent = Commit(fixture, i == 0 ? 100 : 300 + i, fixture.FirstCommitId);
            parents.Add(parent);
            Tag(fixture, $"sibling-{i}", parent);
        }
        Tag(fixture, "longer", fixture.TipId);
        parents.Add(fixture.TipId);
        var tip = Commit(fixture, 500, parents.ToArray());
        var repo = Repository.Open(fixture.DirectoryPath);
        var expected = await GitCli.RunAsync(fixture.DirectoryPath, "describe", "--tags", "--abbrev=0", tip);
        var unlimited = await GitCli.RunAsync(fixture.DirectoryPath, "describe", "--tags", "--abbrev=0", "--candidates=20", tip);
        Assert.Equal("longer", Encoding.UTF8.GetString(unlimited).TrimEnd());
        Assert.NotEqual(expected, unlimited);
        Assert.Equal(Encoding.UTF8.GetString(expected).TrimEnd(), repo.DescribeTag(ObjectId.Parse(tip)));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TagSelectionMatchesGitAcrossRepackAndMovement(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var merge = MergeWithTwoTaggedParents(fixture);
        Tag(fixture, "release/item-4", fixture.TaggedCommitId);
        Tag(fixture, "tree", fixture.TipTreeId);
        Tag(fixture, "nested", Annotation(fixture, "nested", fixture.TagId, 700, "tag"));
        var repo = Repository.Open(fixture.DirectoryPath);
        await CheckSelection();
        await GitCli.RunAsync(fixture.DirectoryPath, "pack-refs", "--all");
        await GitCli.RunAsync(fixture.DirectoryPath, "update-ref", "refs/tags/longer", fixture.FirstCommitId);
        await CheckSelection();

        async Task CheckSelection()
        {
            var expected = await GitCli.RunAsync(fixture.DirectoryPath, "tag", "--list",
                "--merged", merge.ToString(), "*[[:digit:]]", "l*", "nested", "tree");
            var actual = Names(repo.EnumerateTags(["*[[:digit:]]", "l*", "nested", "tree"], merge));
            Assert.Equal(Encoding.UTF8.GetString(expected).Split('\n', StringSplitOptions.RemoveEmptyEntries), actual);
            foreach (var id in new[] { merge, ObjectId.Parse(fixture.TaggedCommitId), ObjectId.Parse(fixture.TipId) })
            {
                var described = await GitCli.RunAsync(fixture.DirectoryPath, "describe", "--tags", "--abbrev=0", id.ToString());
                Assert.Equal(Encoding.UTF8.GetString(described).TrimEnd(), repo.DescribeTag(id));
            }
        }
    }

    private static ObjectId MergeWithTwoTaggedParents(ReaderFixture fixture)
    {
        var shortBranch = Commit(fixture, 400, fixture.FirstCommitId);
        Tag(fixture, "recent", shortBranch);
        Tag(fixture, "longer", fixture.TipId);
        return ObjectId.Parse(Commit(fixture, 500, shortBranch, fixture.TipId));
    }

    private static IEnumerable<string> Names(IEnumerable<GitReference> refs) =>
        refs.Select(r => r.Name["refs/tags/".Length..]);

    private static void Tag(ReaderFixture fixture, string name, string id)
    {
        var path = Path.Combine(fixture.DirectoryPath, "refs", "tags", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, id + "\n");
    }

    private static string Annotation(ReaderFixture fixture, string name, string target, int time, string type = "commit")
    {
        var identity = FormattableString.Invariant($"Test <test@example.org> {1700000000 + time} +0000");
        var data = $"object {target}\ntype {type}\ntag {name}\ntagger {identity}\n\nAnnotation\n";
        return fixture.WriteLoose("tag", Encoding.UTF8.GetBytes(data));
    }

    private static string Commit(ReaderFixture fixture, int time, params string[] parents)
    {
        var parentLines = string.Concat(parents.Select(p => $"parent {p}\n"));
        var identity = FormattableString.Invariant($"Test <test@example.org> {1700000000 + time} +0000");
        var data = $"tree {fixture.TipTreeId}\n{parentLines}author {identity}\ncommitter {identity}\n\nMerge test\n";
        return fixture.WriteLoose("commit", Encoding.UTF8.GetBytes(data));
    }
}
