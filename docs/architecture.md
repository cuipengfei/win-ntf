# 架构说明

`win-ntf` 用一个自绘 **Floating Dock** 集中呈现仓库提醒与会话状态。术语见 [GLOSSARY.md](../GLOSSARY.md)，设计决定见 [ADR 0001](adr/0001-single-floating-dock-and-auto-decay-badges.md)。

## 组件与数据流

- `WinNtf.Server`：`LocalHttpServer` 只绑定 `127.0.0.1`，提供 `/health`、`/notify` 和 `/state`，限制请求体大小并校验输入。
- `WinNtf.Core`：`NotificationNormalizer` 处理通知，`DockStateStore` 聚合仓库、会话和提醒；`DockPositionCalculator` 计算四边吸附位置；`RepoVisualResolver` 分配图标与颜色。核心逻辑不依赖 WPF。
- `WinNtf.App`：`DockPresenter` 实现服务端 sink，将状态快照交给唯一的 `DockWindow`，并负责计时、锚点保存、屏幕变化和全屏退让。托盘菜单提供测试、打开配置、清除和退出操作。

```text
Agent hooks       -> POST /notify -> NotificationNormalizer ┐
OMP 本地扩展      -> POST /state  ---------------------------┤
                                                       DockStateStore
                                                            │ 快照
                                                       DockPresenter
                                                            │
                                                       DockWindow
```

## 状态与显示

每个仓库在 Dock 中对应一个 **Repo Owner**；提醒数量显示为 **Event Badge**（数字红点），通知正文不显示。每条提醒独立到期；相同 `/notify` 请求再次到达时也会增加一条提醒。静默 `shrinkSeconds` 后展开态收缩为图标栏；没有提醒且没有活跃会话时隐藏。

根会话进入 `blocked`、`done` 或 `error` 会增加一条提醒。`working` 与 `blocked` 会话维持仓库图标，重复状态用于刷新活动时间。子会话不增加红点；过期的活跃会话按配置回收。紧急仓库优先显示，超过 `maxVisible` 的仓库以 `+N` 显示数量。托盘左键或 `Dismiss all notifications` 会清除提醒与追踪会话；活跃会话可在下次报告时重新出现。

## 窗口与定位

应用使用 Per-Monitor V2 DPI 感知。拖动松开后，`DockPositionCalculator` 按显示器工作区选择最近的上、下、左或右边并保存锚点。左右边纵向排列，上下边横向排列；显示器或 DPI 变化时重新计算位置。左键点击 Dock 可收为贴边 **Edge Bar**，再次点击恢复；短条显示期间计时继续运行。

`DockWindow` 通过 `WM_MOUSEACTIVATE`、不激活的扩展样式和 `SetWindowPos` 保持前台焦点。`SHQueryUserNotificationState` 报告忙碌、全屏、演示或用户不在时，Dock 暂时隐藏，计时继续；系统恢复后重新显示。虚拟桌面切换、实际拖动和全屏行为仍需在 Windows 主机上验收。
