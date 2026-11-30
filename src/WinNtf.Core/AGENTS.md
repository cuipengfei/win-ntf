# WinNtf.Core

纯业务逻辑，不引用 WPF。所有逻辑在此单测。`App -> Server -> Core`，本层永不反向依赖。

## 在哪里找

| 任务 | 位置 |
|------|------|
| payload 校验/规范化和名称 | [NotificationNormalizer.cs](NotificationNormalizer.cs) · [RepoNameNormalizer.cs](RepoNameNormalizer.cs) |
| 会话行/浮窗状态机 | [Docking/DockStateStore.cs](Docking/DockStateStore.cs) |
| 边缘吸附 | [Positioning/DockPositionCalculator.cs](Positioning/DockPositionCalculator.cs) |
| 配置 load/save/校验 + 默认路径 | [AppConfigStore.cs](AppConfigStore.cs) · [AppConfig.cs](AppConfig.cs) |

## 领域规则（改动前先读）

- `text` 必须非空白；分组时 `repo` 优先于 `title`。
- `durationMs`、`position`、`persistent` 仍是兼容的请求字段，但不决定 dock 生命周期。
- 每个打开的根会话独立一行（`AgentRowSnapshot`），保持直到上报 `closed` 或 `staleSessionSeconds` 失联；子会话（带 `parentSessionId`）不单独显示，上报整体忽略。`closed` 是生命周期请求，绝不渲染成行。
- 所有状态（含 idle/done/error/unknown）靠心跳保活；同态心跳仅续期 `LastActiveUtc`，不重启收缩/保留倒计时、不改变行排序（排序用状态变化时间戳）。
- 新根会话注册与状态变化唤醒浮窗；自动 EdgeBar 可被新活动唤醒，手动收起的 EdgeBar 只有用户点击恢复。
- 模式计时：`Expanded` →（`shrinkSeconds`，默认 8 秒）→ `Compact` →（无 working/blocked 会话再 `retentionSeconds`，默认 30 秒）→ 自动 `EdgeBar`；working/blocked 会话保持 `Compact`；初始化、清除、无行时都是 `EdgeBar`，绝不彻底隐藏（`DockMode` 无 `Hidden`）。
- `/notify` 兼容旧脚本：仓库无根会话时加一条临时文本行（`SessionId=null`，寿命 `shrink+retention`）；仓库已有根会话时只唤醒现有列表、不额外加行；新根会话行会替换该仓库未到期的临时行。
- `seq` 高水位按 (repo, sessionId) 在会话移除后保留，迟到旧状态不能复活已关闭/失联的会话。
- variant 默认色硬编码在 `DefaultColorFor`：success `#4ADE80`、warning `#FBBF24`、error `#EF4444`、tool/info `#60A5FA`。`color` 只接受 `^#[0-9a-fA-F]{6}$`，否则回退 variant 默认色。
- `AppConfigStore.DefaultPath()` = `%APPDATA%/win-ntf/config.json`。`LoadOrCreate` 不存在则写默认；存在则反序列化 + `Validate()`。

## 约定

- 领域类型用 `record`（如 `NormalizedNotification`），small sealed 类。
- 校验失败统一抛 `NotificationValidationException`，由 `Server` 翻译成 `400`。

## 反模式

- 禁止 `using System.Windows` 或任何 WPF/ASP.NET 引用——破坏可测性与分层。
