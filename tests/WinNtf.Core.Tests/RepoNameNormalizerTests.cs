using WinNtf.Core;

namespace WinNtf.Core.Tests;

public static class RepoNameNormalizerTests
{
    public static void NormalizePrefersRepoOverTitle()
    {
        TestAssert.Equal("repo-a", RepoNameNormalizer.NormalizeDisplayName(" repo-a ", "some title"));
    }

    public static void NormalizeStripsEmojiAndAgentPrefixes()
    {
        TestAssert.Equal("Win-Ntf", RepoNameNormalizer.NormalizeDisplayName("\U0001F916 omp: Win-Ntf", null));
        TestAssert.Equal("demo", RepoNameNormalizer.NormalizeDisplayName("CC: demo", null));
        TestAssert.Equal("deploy done", RepoNameNormalizer.NormalizeDisplayName(null, "\U0001F916 cx: deploy done"));
        TestAssert.Equal("oc demo", RepoNameNormalizer.NormalizeDisplayName("\U0001F4E6 oc: oc demo", null));
    }

    public static void NormalizeFallsBackToWinNtf()
    {
        TestAssert.Equal("win-ntf", RepoNameNormalizer.NormalizeDisplayName("   ", null));
        TestAssert.Equal("win-ntf", RepoNameNormalizer.NormalizeDisplayName(null, "omp:"));
        TestAssert.Equal("win-ntf", RepoNameNormalizer.NormalizeDisplayName(null, null));
    }

    public static void NormalizeKeyLowercases()
    {
        TestAssert.Equal("win-ntf", RepoNameNormalizer.NormalizeKey("Win-Ntf"));
    }
}
