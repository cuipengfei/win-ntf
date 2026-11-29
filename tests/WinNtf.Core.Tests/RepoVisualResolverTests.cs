using WinNtf.Core;

namespace WinNtf.Core.Tests;

public static class RepoVisualResolverTests
{
    public static void ComputeHashMatchesFnvSpec()
    {
        // FNV-1a 32-bit reference value for the input "a".
        TestAssert.Equal(3826002220u, RepoVisualResolver.ComputeHash("a"));
    }

    public static void ResolveMapsIconByHashModulo()
    {
        var resolver = new RepoVisualResolver(new AppConfig());

        // 3826002220 % 12 = 4 -> Box in the documented icon order.
        TestAssert.Equal(RepoIconKind.Box, resolver.Resolve("a").Icon);
    }

    public static void ResolveIsDeterministicForSameKey()
    {
        var resolver = new RepoVisualResolver(new AppConfig());

        TestAssert.Equal(resolver.Resolve("win-ntf"), resolver.Resolve("win-ntf"));
        TestAssert.Equal(
            new RepoVisualResolver(new AppConfig()).Resolve("Win-Ntf".ToLowerInvariant()),
            resolver.Resolve("win-ntf"));
    }

    public static void OverrideAppliesIconAndColor()
    {
        var config = new AppConfig(RepoOverrides: new Dictionary<string, RepoVisualOverride>
        {
            ["win-ntf"] = new(Icon: "Terminal", Color: "#123456")
        });
        var visual = new RepoVisualResolver(config).Resolve("win-ntf");

        TestAssert.Equal("Terminal", visual.IconNameOverride);
        TestAssert.Equal("#123456", visual.ColorOverride);
    }

    public static void OverrideMatchesKeyCaseInsensitive()
    {
        var config = new AppConfig(RepoOverrides: new Dictionary<string, RepoVisualOverride>
        {
            ["WIN-NTF"] = new(Icon: "Cpu", Color: null)
        });
        var visual = new RepoVisualResolver(config).Resolve("win-ntf");

        TestAssert.Equal("Cpu", visual.IconNameOverride);
    }

    public static void OverrideRejectsInvalidIconAndColor()
    {
        var config = new AppConfig(RepoOverrides: new Dictionary<string, RepoVisualOverride>
        {
            ["win-ntf"] = new(Icon: "Nope", Color: "#12345")
        });
        var visual = new RepoVisualResolver(config).Resolve("win-ntf");

        TestAssert.Null(visual.IconNameOverride);
        TestAssert.Null(visual.ColorOverride);
    }
}
