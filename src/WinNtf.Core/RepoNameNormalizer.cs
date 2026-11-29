using System.Text.RegularExpressions;

namespace WinNtf.Core;

public static class RepoNameNormalizer
{
    public const string FallbackName = "win-ntf";

    private static readonly Regex AgentPrefix = new(
        @"^(?:oc|cc|cx|omp):\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string NormalizeDisplayName(string? repo, string? fallbackTitle)
    {
        var raw = string.IsNullOrWhiteSpace(repo) ? fallbackTitle : repo;
        var name = StripLeadingDecoration(raw ?? string.Empty);
        return name.Length == 0 ? FallbackName : name;
    }

    public static string NormalizeKey(string displayName) => displayName.ToLowerInvariant();

    // Emoji live in the supplementary plane where regex \uXXXX escapes cannot reach,
    // so leading decoration is cut by code point instead of a regex class.
    private static string StripLeadingDecoration(string value)
    {
        var name = value.Trim();
        while (name.Length > 0)
        {
            var cut = 0;
            while (cut < name.Length && IsDecorationAt(name, cut, out var width))
            {
                cut += width;
            }

            var stripped = AgentPrefix.Replace(name[cut..], string.Empty).Trim();
            if (stripped == name)
            {
                break;
            }

            name = stripped;
        }

        return name;
    }

    private static bool IsDecorationAt(string text, int index, out int width)
    {
        var c = text[index];
        width = 1;
        if (char.IsWhiteSpace(c) || c is '\u200D' or '\uFE0F' or '\u20E3'
            || (c >= '\u2600' && c <= '\u27BF')
            || (c >= '\u2B00' && c <= '\u2BFF'))
        {
            return true;
        }

        if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            width = 2;
            return char.ConvertToUtf32(text, index) is >= 0x1F000 and <= 0x1FAFF;
        }

        return false;
    }
}
