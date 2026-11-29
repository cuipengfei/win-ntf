namespace WinNtf.Core;

public sealed record RepoVisual(
    RepoIconKind Icon,
    RepoPalette Palette,
    string? ColorOverride = null,
    string? IconNameOverride = null);
