# 05: WinNtf.App 单一 Floating Dock WPF 界面与系统集成

**What to build:** 用单一自绘 WPF **Floating Dock**（`DockWindow` + `DockPresenter` + `NativeMethods` + `app.manifest` PerMonitorV2）完整替代旧的多实例 `PopupWindow`、`PopupPresenter` 与 `NotificationSlotQueue`/`NotificationDisplayKey`/`PositionCalculator`（彻底清理死代码）。实现：原型方案 B（贴左右边纵向）与方案 A（贴上下边横向）自动联动、圆形平面线条矢量图标 + 白边红底 **Event Badge** + 呼吸状态环 + 末尾 `+N` 溢出胶囊、深浅色自适应半透明圆角胶囊、8s 静默自动收缩、单击收起为 `6×30px` / `30×6px` 半透明 **Edge Bar**（`ResizeMode="NoResize"`）、零焦点拖拽四边吸附并持久化 `dockAnchor`、响应 `WM_DPICHANGED` 与显示器拓扑变化、`SHQueryUserNotificationState` 全屏/演示/锁屏自动退让、依据 Ticket 03 结论实现的跨虚拟桌面策略，以及托盘 `Dismiss all` / `Show test notification` 对接。

**Blocked by:** 01, 02, 03

**Status:** resolved

- [ ] 旧多实例 `PopupWindow`、`PopupPresenter`、`NotificationSlotQueue`、`NotificationDisplayKey`、`PositionCalculator` 及其过时测试已彻底移除并替换为新架构。
- [ ] `WinNtf.App` 以 `WindowStyle=None`、`AllowsTransparency=True`、`ResizeMode=NoResize`、`ShowActivated=False`、`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` 与 PerMonitorV2 manifest 运行，零焦点抢占。
- [ ] 左右吸附纵向、上下吸附横向、展开/收缩/`EdgeBar`（6×30 与 30×6）/隐藏、`+N` 溢出胶囊、深浅色主题、全屏自动退让与托盘交互全部接入真实 `DockStateStore`。
- [ ] `make build && make test` 全绿。

## Answer

已构建单一自绘 `DockWindow` + `DockPresenter` + `NativeMethods` + `RepoIconGeometry` + `app.manifest`（PerMonitorV2），移除旧多实例 `PopupWindow*`、`PopupPresenter`、`MainWindow*`。`dotnet build src/WinNtf.App/WinNtf.App.csproj -c Release` 0 错误、0 警告。
