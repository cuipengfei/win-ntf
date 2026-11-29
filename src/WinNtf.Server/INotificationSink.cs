using WinNtf.Core;
using WinNtf.Core.Docking;

namespace WinNtf.Server;

public interface INotificationSink
{
    Task ShowAsync(NormalizedNotification notification, CancellationToken cancellationToken);
    Task ReportStateAsync(StateReportRequest state, CancellationToken cancellationToken);
}
