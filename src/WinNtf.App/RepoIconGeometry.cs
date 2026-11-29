using System.Windows.Media;
using WinNtf.Core;

namespace WinNtf.App;

/// <summary>
/// Flat-line 24x24 stroke geometries for the twelve built-in repo icons.
/// Stroke style: no fill, round caps and joins — matches prototypes/notification-dock.html.
/// </summary>
public static class RepoIconGeometry
{
    private static readonly Dictionary<RepoIconKind, Geometry> Cache = new()
    {
        [RepoIconKind.Bell] = Frozen("M7 16H5l2-3V9a5 5 0 0 1 10 0v4l2 3h-2M7 16h10M10 19a2 2 0 0 0 4 0"),
        [RepoIconKind.Link] = Frozen("M9 7H7a5 5 0 0 0 0 10h2M15 7h2a5 5 0 0 1 0 10h-2M8 12h8"),
        [RepoIconKind.Code] = Frozen("m8 6-5 6 5 6m8-12 5 6-5 6m-3-14-2 16"),
        [RepoIconKind.Terminal] = Frozen("M4 6h16v12H4zM8 10l2 2-2 2M13 14h4"),
        [RepoIconKind.Box] = Frozen("M12 3 4 7v10l8 4 8-4V7zM4 7l8 4 8-4M12 11v10"),
        [RepoIconKind.Cpu] = Frozen("M6 6h12v12H6zM9 9h6v6H9zM9 3v3M15 3v3M9 18v3M15 18v3M3 9h3M3 15h3M18 9h3M18 15h3"),
        [RepoIconKind.Layers] = Frozen("m12 3 9 5-9 5-9-5zM3 12l9 5 9-5M3 16l9 5 9-5"),
        [RepoIconKind.Compass] = Frozen("M4 12a8 8 0 1 0 16 0a8 8 0 1 0-16 0M15 9l-2 4-4 2 2-4z"),
        [RepoIconKind.GitBranch] = Frozen("M6 3v12M15 6a3 3 0 1 0 6 0a3 3 0 1 0-6 0M3 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0M18 9a9 9 0 0 1-9 9"),
        [RepoIconKind.Spark] = Frozen("m12 2 2.4 7.6L22 12l-7.6 2.4L12 22l-2.4-7.6L2 12l7.6-2.4z"),
        [RepoIconKind.Database] = Frozen("M12 3c4.4 0 8 1.3 8 3s-3.6 3-8 3-8-1.3-8-3 3.6-3 8-3M4 6v6c0 1.7 3.6 3 8 3s8-1.3 8-3V6M4 12v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6"),
        [RepoIconKind.Folder] = Frozen("M4 7h6l2 2h8v11H4zM4 7V4h6l2 3")
    };

    public static Geometry For(RepoIconKind kind) =>
        Cache.TryGetValue(kind, out var geometry) ? geometry : Cache[RepoIconKind.Bell];

    private static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
