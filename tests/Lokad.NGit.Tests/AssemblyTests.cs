using System.Reflection;
using System.Runtime.Versioning;

namespace Lokad.NGit.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void LoadsLibraryForTheTestTargetFramework()
    {
        var library = Assembly.Load("Lokad.NGit");
        var target = typeof(AssemblyTests).Assembly.GetCustomAttribute<TargetFrameworkAttribute>();
        Assert.NotNull(target);
        Assert.Equal(target.FrameworkName, library.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
    }
}
