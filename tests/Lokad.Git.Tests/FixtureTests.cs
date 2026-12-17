using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class FixtureTests
{
    // Pin both tips so a change anywhere in the history is explicit.
    [Theory]
    [InlineData(false, "6ec0e7edc2d7041a92267450f290cf9b34c1914b", "01125d24d2bd6e4840d5ca76a6a262d29b0d975d")]
    [InlineData(true, "0da9dfbf5c6934357c4e711489c96c400c7f737eccd46fe1043679c8bfbb9f4d",
        "046f5f7af734071bd7481092a3a9c4151bb794d383b9ab2a2a997ea77852f2c2")]
    public void RepackRemovesLooseCopiesOfThePinnedGraph(bool sha256, string tip, string tag)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        Assert.Equal(tip, fixture.TipId);
        Assert.Equal(tag, fixture.TagId);

        var objects = Path.Combine(fixture.DirectoryPath, "objects");
        var loose = fixture.Objects.Select(o => Path.Combine(objects, o.Id[..2], o.Id[2..])).ToList();
        Assert.All(loose, path => Assert.True(File.Exists(path)));
        fixture.Repack();
        Assert.All(loose, path => Assert.False(File.Exists(path)));
        var pack = Assert.Single(Directory.GetFiles(Path.Combine(objects, "pack"), "*.pack"));
        Assert.True(File.Exists(Path.ChangeExtension(pack, ".idx")));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitAcceptsBothLayoutsAndReportsExpectedModes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        await VerifyAsync();
        fixture.Repack();
        await VerifyAsync();

        async Task VerifyAsync()
        {
            await GitCli.RunAsync(fixture.DirectoryPath, "fsck", "--strict");
            var tree = await GitCli.RunAsync(fixture.DirectoryPath, "ls-tree", "-rz",
                "--format=%(objectmode) %(objecttype)%x09%(path)", "main");
            Assert.Equal(
                "100644 blob\tdata.bin\0" +
                "100644 blob\tdocs/read me.txt\0" +
                "120000 blob\tlink\0" +
                "160000 commit\tmodule\0" +
                "100755 blob\trun.sh\0",
                Encoding.UTF8.GetString(tree));

            var refs = await GitCli.RunAsync(fixture.DirectoryPath, "show-ref", "--dereference");
            Assert.Equal($"{fixture.TipId} refs/heads/main\n{fixture.FirstCommitId} refs/tags/light\n" +
                         $"{fixture.TagId} refs/tags/v1\n{fixture.TaggedCommitId} refs/tags/v1^{{}}\n",
                         Encoding.ASCII.GetString(refs));
        }
    }
}
