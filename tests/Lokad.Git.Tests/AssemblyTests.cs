using System.Reflection;
using System.Runtime.Versioning;

namespace Lokad.Git.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void LoadsLibraryForTheTestTargetFramework()
    {
        var library = Assembly.Load("Lokad.Git");
        var target = typeof(AssemblyTests).Assembly.GetCustomAttribute<TargetFrameworkAttribute>();
        Assert.NotNull(target);
        Assert.Equal(target.FrameworkName, library.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
    }
}
