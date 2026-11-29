# WinNtf.App

WPF 桌面进程，依赖 `Core` + `Server`。唯一允许引用 WPF 的层。承载单一自绘 Floating Dock、托盘生命周期、单实例守卫、登录自启动。

## 在哪里找

| 任务 | 位置 |
|------|------|
| 启动编排（单实例→配置→server→tray） | [App.xaml.cs](src/WinNtf.App/App.xaml.cs) |
| Floating Dock 控制器（状态机驱动/计时/全屏退让/吸附持久化） | [DockPresenter.cs](src/WinNtf.App/DockPresenter.cs) |
| 自绘浮窗窗口（视觉/EdgeBar/零焦点拖拽/主题） | [DockWindow.xaml.cs](src/WinNtf.App/DockWindow.xaml.cs) · [DockWindow.xaml](src/WinNtf.App/DockWindow.xaml) |
| Win32 互操作（扩展样式/SetWindowPos/显示器/全屏态） | [NativeMethods.cs](src/WinNtf.App/NativeMethods.cs) |
| 12 种平面线条图标 Path 几何 | [RepoIconGeometry.cs](src/WinNtf.App/RepoIconGeometry.cs) |
| PerMonitorV2 清单 | [app.manifest](src/WinNtf.App/app.manifest) |
| 托盘菜单（测试通知/Dismiss all/打开配置/退出） | [TrayController.cs](src/WinNtf.App/TrayController.cs) |
| 单实例互斥 | [SingleInstanceGuard.cs](src/WinNtf.App/SingleInstanceGuard.cs) |
| HKCU Run 自启动写入 | [RegistryStartupManager.cs](src/WinNtf.App/RegistryStartupManager.cs) |
| 启动失败兜底窗口 | [StartupFailureWindow.xaml.cs](src/WinNtf.App/StartupFailureWindow.xaml.cs) |

## 关键事实（改动前先读）

- `OnStartup`：先 `SingleInstanceGuard` 判主实例，非主则 `Shutdown()` 退出；整个启动包在 try/catch 里，异常弹 `StartupFailureWindow` 而非崩溃。
- `DockPresenter` 实现 `INotificationSink`：`ShowAsync`/`ReportStateAsync` 线程安全写入 `DockStateStore` 后封送到 WPF Dispatcher 刷新唯一 `DockWindow`；按 `snapshot.NextTransitionAtUtc` 驱动精确 `DispatcherTimer` 调用 `Tick()`；1s 轮询 `SHQueryUserNotificationState` 做全屏/演示/锁屏退让；拖拽松手经 `SnapToNearestEdge` 更新 `AppConfig.DockAnchor` 并整体 `with` 保留其余字段后持久化。
- `DockWindow` 采用 Ticket 03 验证的配置 B：`WindowStyle=None` + `AllowsTransparency=True` + `ResizeMode=NoResize` + `ShowInTaskbar=True` + `ShowActivated=False` + `ShowInTaskbar` 保持 true（避免 WPF 隐式 owner）；`SourceInitialized` 立即套 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` 并清除 `WS_EX_APPWINDOW`，`WM_MOUSEACTIVATE` 返回 `MA_NOACTIVATE`。首次 `Show()` 前 `Left/Top=-32000` 防止 (0,0) 闪现，显示定位一律走物理像素 `SetWindowPos(..., HWND_TOPMOST, ..., SWP_NOACTIVATE)`。
- 零焦点拖拽：禁用 `Window.DragMove()`；左键按下记录 `GetCursorPos`/`GetWindowRect`，16ms `DispatcherTimer` 轮询 `GetAsyncKeyState(VK_LBUTTON)` 高位，超阈值进入拖拽持续 `SetWindowPos(SWP_NOACTIVATE|SWP_NOSIZE)`，松手未超阈值按单击（`ToggleEdgeBar`）处理。
- 左右吸附纵向（原型方案 B，名称在图标右侧）、上下吸附横向（方案 A，名称在图标下方）；`EdgeBar` 为物理像素 6×30 / 30×6 贴边短条（`flushToEdge: true`）。深浅色主题读 `AppsUseLightTheme` 并监听 `SystemEvents.UserPreferenceChanged` 动态切换。
- 自启动指向 `Environment.ProcessPath` 真实路径——**禁止**指向 temp publish 路径（历史曾因 stale HKCU Run 项踩坑）。
- `OnExit` 顺序：tray → presenter → guard → server `DisposeAsync`。

## 反模式

- 浮窗**必须**非侵入：无常驻 `×` 关闭、无悬停展开/暂停计时、不抢前台键盘焦点。
- 禁止用 Windows Toast 作为主 UI——全部 WPF 自绘。
- 业务逻辑（校验/状态机/定位计算）属于 `Core`，勿在此层重复。
- 禁止 `DragMove()` 或任何激活 API；窗口尺寸/位置变更只走 `SetWindowPos` 物理像素路径。
