namespace WinNtf.Core;

public sealed class RepoVisualResolver
{
    public const uint FnvOffsetBasis = 2166136261;
    public const uint FnvPrime = 16777619;

    private static readonly RepoIconKind[] Icons =
    [
        RepoIconKind.Bell,
        RepoIconKind.Link,
        RepoIconKind.Code,
        RepoIconKind.Terminal,
        RepoIconKind.Box,
        RepoIconKind.Cpu,
        RepoIconKind.Layers,
        RepoIconKind.Compass,
        RepoIconKind.GitBranch,
        RepoIconKind.Spark,
        RepoIconKind.Database,
        RepoIconKind.Folder
    ];

    private static readonly RepoPalette[] Palettes =
    [
        new(0, "#E8F0FE", "#1A73E8", "#1B2A4A", "#8AB4F8"),
        new(1, "#E6F4EA", "#188038", "#12291A", "#81C995"),
        new(2, "#FCE8E6", "#D93025", "#3A1A17", "#F28B82"),
        new(3, "#FEF7E0", "#B06000", "#3B2E14", "#FDD663"),
        new(4, "#F3E8FD", "#8430CE", "#2D1B45", "#C58AF9"),
        new(5, "#E4F7FB", "#00838F", "#12343B", "#7FDDE3"),
        new(6, "#FDE8F1", "#C2185B", "#3A1B2C", "#F48FB1"),
        new(7, "#E8EAED", "#3C4043", "#202124", "#9AA0A6")
    ];

    private readonly Dictionary<string, RepoVisualOverride> _overrides;

    public RepoVisualResolver(AppConfig config)
    {
        _overrides = config.RepoOverrides is { } overrides
            ? new Dictionary<string, RepoVisualOverride>(overrides, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, RepoVisualOverride>(StringComparer.OrdinalIgnoreCase);
    }

    public RepoVisual Resolve(string repoKey)
    {
        var hash = ComputeHash(repoKey);
        var icon = Icons[hash % (uint)Icons.Length];
        var palette = Palettes[(hash >> 4) % (uint)Palettes.Length];

        RepoVisualOverride? item = null;
        if (!string.IsNullOrWhiteSpace(repoKey))
        {
            _overrides.TryGetValue(repoKey, out item);
        }

        return new RepoVisual(
            icon,
            palette,
            IsHexColor(item?.Color) ? item!.Color : null,
            Enum.TryParse<RepoIconKind>(item?.Icon, ignoreCase: true, out var iconOverride) ? item!.Icon : null);
    }

    public static uint ComputeHash(string key)
    {
        unchecked
        {
            var hash = FnvOffsetBasis;
            foreach (var c in key)
            {
                hash ^= c;
                hash *= FnvPrime;
            }

            return hash;
        }
    }

    private static bool IsHexColor(string? color) =>
        !string.IsNullOrWhiteSpace(color)
        && System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$");
}
