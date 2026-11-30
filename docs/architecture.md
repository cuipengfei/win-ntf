# 架构说明

`win-ntf` 用一个跨 Windows 虚拟桌面的自绘 **Floating Dock** 显示 agent 会话。每个打开的根会话独立占一行：左侧状态圆点，右侧仓库名。同仓库的两个会话分别显示。术语见 [GLOSSARY.md](../GLOSSARY.md)，窗口规则见 [ADR 0001](adr/0001-single-floating-dock-and-auto-decay-badges.md)。

## 组件与数据流

`WinNtf.Server` 只绑定 `127.0.0.1`，提供 `/health`、`/notify`、`/state`，限制请求体大小并校验输入。`/notify` 经过 `NotificationNormalizer` 归一化；`/state` 携带仓库名、会话标识、状态和递增序号。

`WinNtf.Core` 的 `DockStateStore` 记录独立会话、临时提醒及显示期限，生成会话行快照。`DockPositionCalculator` 计算四边吸附位置。Core 不引用 WPF。

`WinNtf.App` 的 `DockPresenter` 将快照交给唯一的 `DockWindow`，负责计时、锚点保存、屏幕变化和全屏退让。托盘菜单提供测试、打开配置、清除和退出操作。

## 状态与显示

状态圆点采用 [Herdr v0.9.5 的圆点样式](https://github.com/herdrdev/herdr/blob/v0.9.5/src/client/shell.rs)：`working` 黄色实心点、`blocked` 红色实心点、`done` 青色实心点、`idle` 绿色空心点、`unknown` 灰色小点。配色使用 [Gruvbox 深浅主题](https://github.com/herdrdev/herdr/blob/v0.9.5/src/app/state.rs)。兼容状态 `error` 使用红色实心点。

会话首次出现或状态改变时展开列表，静默 `shrinkSeconds` 后收为紧凑列表。两种列表都显示状态圆点和仓库名。`working` 或 `blocked` 会话存在时，紧凑列表保持可见；所有会话均无活动且显示期限到达后，浮窗收为贴边 **Edge Bar**。启动后尚无会话、关闭最后一个会话或清除列表后，也保留极小短条。

所有打开状态都需要保活，包括 `idle`、`done`、`error`。相同状态的心跳只刷新失联期限，不重启显示计时或重新排列条目。`closed` 移除对应会话；任何状态超过 `staleSessionSeconds` 未更新，也会被移除。序号高水位在移除后保留，迟到的旧报告不会复活会话。子会话不独立显示。

旧 `/notify` 为仓库提供临时文本提醒；同仓库已有根会话时，只唤醒现有列表。提醒按全局显示期限到期，`durationMs` 和 `persistent` 保留请求兼容性。状态紧急的条目优先；列表显示全部根会话，超出屏幕空间时可滚动查看。

## 窗口与定位

应用使用 Per-Monitor V2 DPI 感知。拖动松开后，按显示器工作区选择最近的上、下、左、右边并保存锚点。左右边纵向排列，上下边横向排列，每个条目始终是圆点在左、文字在右。状态心跳和状态更新刷新列表时保留滚动位置。显示器或 DPI 变化时重新计算位置。

左键点击列表可收为 Edge Bar，再次点击恢复。手动收起期间，心跳与新报告继续更新状态；用户点击后恢复列表。自动收起的边条会在新会话或状态变化时展开。左右边短条为 6×30 物理像素，上下边为 30×6 物理像素。

窗口保留无 owner 的工具窗口样式，通过 `WM_MOUSEACTIVATE`、`WS_EX_NOACTIVATE` 和不激活的 `SetWindowPos` 保持前台焦点。`SHQueryUserNotificationState` 报告忙碌、全屏、演示或用户不在时暂时隐藏，计时继续；系统恢复后重新显示当前列表或边条。
