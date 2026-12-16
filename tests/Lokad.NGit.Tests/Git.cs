namespace Lokad.NGit.Tests;

// Only these opt-in interoperability tests need an installed Git.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class GitTheoryAttribute : TheoryAttribute
{
    public GitTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("LOKAD_NGIT_TEST_GIT") != "1")
            Skip = "Set LOKAD_NGIT_TEST_GIT=1 to compare against Git.";
    }
}
