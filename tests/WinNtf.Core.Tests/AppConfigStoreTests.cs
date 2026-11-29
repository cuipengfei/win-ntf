using WinNtf.Core;

namespace WinNtf.Core.Tests;

public static class AppConfigStoreTests
{
    public static void LoadOrCreateWritesDefaultConfig()
    {
        var path = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}", "config.json");
        var store = new AppConfigStore(path);

        var config = store.LoadOrCreate();

        TestAssert.Equal(9876, config.Port);
        TestAssert.Equal(10, config.MaxVisible);
        TestAssert.True(config.StartOnLogin);
        TestAssert.True(File.Exists(path));
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    public static void LoadOrCreateRejectsInvalidPort()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");
        File.WriteAllText(path, """
            {"port":70000,"startOnLogin":true,"defaultPosition":"TopRight","maxVisible":10}
            """);
        var store = new AppConfigStore(path);

        TestAssert.Throws<NotificationValidationException>(() => store.LoadOrCreate());
        Directory.Delete(directory, recursive: true);
    }

    public static void LoadOrCreateRejectsInvalidMaxVisible()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");
        File.WriteAllText(path, """
            {"port":9876,"startOnLogin":true,"defaultPosition":"TopRight","maxVisible":0}
            """);
        var store = new AppConfigStore(path);

        TestAssert.Throws<NotificationValidationException>(() => store.LoadOrCreate());
        Directory.Delete(directory, recursive: true);
    }

    public static void LoadOrCreateBackfillsNewTimingDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");
        File.WriteAllText(path, """
            {"port":9876,"startOnLogin":true,"defaultPosition":"TopRight","maxVisible":10}
            """);
        var store = new AppConfigStore(path);

        var config = store.LoadOrCreate();

        TestAssert.Equal(8, config.ShrinkSeconds);
        TestAssert.Equal(30, config.RetentionSeconds);
        TestAssert.Equal(120, config.StaleSessionSeconds);
        TestAssert.True(config.DockAnchor is null);
        TestAssert.True(config.RepoOverrides is null);
        Directory.Delete(directory, recursive: true);
    }

    public static void SaveRoundTripsNewFields()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");
        var store = new AppConfigStore(path);
        var config = new AppConfig(
            ShrinkSeconds: 5,
            RetentionSeconds: 15,
            StaleSessionSeconds: 60,
            DockAnchor: new DockAnchor("mon-1", DockEdge.Left, 0.25),
            RepoOverrides: new Dictionary<string, RepoVisualOverride> { ["win-ntf"] = new("Terminal", "#123456") });

        store.Save(config);
        var loaded = store.LoadOrCreate();

        TestAssert.Equal(5, loaded.ShrinkSeconds);
        TestAssert.Equal(15, loaded.RetentionSeconds);
        TestAssert.Equal(60, loaded.StaleSessionSeconds);
        TestAssert.Equal(config.DockAnchor, loaded.DockAnchor);
        TestAssert.Equal("Terminal", loaded.RepoOverrides!["win-ntf"].Icon);
        TestAssert.Equal("#123456", loaded.RepoOverrides!["win-ntf"].Color);
        Directory.Delete(directory, recursive: true);
    }

    public static void LoadOrCreateRejectsInvalidShrinkSeconds()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"win-ntf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");
        File.WriteAllText(path, """
            {"port":9876,"startOnLogin":true,"defaultPosition":"TopRight","maxVisible":10,"shrinkSeconds":0}
            """);
        var store = new AppConfigStore(path);

        TestAssert.Throws<NotificationValidationException>(() => store.LoadOrCreate());
        Directory.Delete(directory, recursive: true);
    }

    public static void ValidateRejectsAnchorOutOfRange()
    {
        TestAssert.Throws<NotificationValidationException>(() =>
            new AppConfig(DockAnchor: new DockAnchor("", DockEdge.Left, 0.5)).Validate());
        TestAssert.Throws<NotificationValidationException>(() =>
            new AppConfig(DockAnchor: new DockAnchor("mon", DockEdge.Left, 1.5)).Validate());
    }
}
