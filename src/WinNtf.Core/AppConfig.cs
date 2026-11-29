using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinNtf.Core;

public sealed record AppConfig(
    int Port = 9876,
    bool StartOnLogin = true,
    NotificationPosition DefaultPosition = NotificationPosition.TopRight,
    int MaxVisible = 10,
    DockAnchor? DockAnchor = null,
    int ShrinkSeconds = 8,
    int RetentionSeconds = 30,
    int StaleSessionSeconds = 120,
    Dictionary<string, RepoVisualOverride>? RepoOverrides = null)
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public void Validate()
    {
        if (Port is < 1 or > 65535)
        {
            throw new NotificationValidationException("port must be between 1 and 65535");
        }

        if (MaxVisible < 1)
        {
            throw new NotificationValidationException("maxVisible must be at least 1");
        }

        if (ShrinkSeconds < 1)
        {
            throw new NotificationValidationException("shrinkSeconds must be at least 1");
        }

        if (RetentionSeconds < 1)
        {
            throw new NotificationValidationException("retentionSeconds must be at least 1");
        }

        if (StaleSessionSeconds < 1)
        {
            throw new NotificationValidationException("staleSessionSeconds must be at least 1");
        }

        if (DockAnchor is { } anchor)
        {
            if (string.IsNullOrWhiteSpace(anchor.MonitorId))
            {
                throw new NotificationValidationException("dockAnchor.monitorId is required");
            }

            if (anchor.EdgeOffsetRatio is < 0.0 or > 1.0)
            {
                throw new NotificationValidationException("dockAnchor.edgeOffsetRatio must be between 0.0 and 1.0");
            }
        }
    }
}
