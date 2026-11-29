# WinNtf.Core

纯业务逻辑，不引用 WPF。所有逻辑在此单测。`App -> Server -> Core`，本层永不反向依赖。

## 在哪里找

| 任务 | 位置 |
|------|------|
| payload 校验/规范化和名称 | [NotificationNormalizer.cs](NotificationNormalizer.cs) · [RepoNameNormalizer.cs](RepoNameNormalizer.cs) |
| 状态/徽标 | [Docking/DockStateStore.cs](Docking/DockStateStore.cs) |
| 边缘吸附 | [Positioning/DockPositionCalculator.cs](Positioning/DockPositionCalculator.cs) |
| 视觉样式 | [RepoVisualResolver.cs](RepoVisualResolver.cs) |
| 配置 load/save/校验 + 默认路径 | [AppConfigStore.cs](AppConfigStore.cs) · [AppConfig.cs](AppConfig.cs) |

## 领域规则（改动前先读）

- `text` 必须非空白；分组时 `repo` 优先于 `title`。
- `durationMs`、`position`、`persistent` 仍是兼容的请求字段，但不决定 dock 生命周期。
- 每次 notify 都添加一个独立过期的徽标事件；working/blocked 会话保持活跃，直到被更新或变为 stale。
- variant 默认色硬编码在 `DefaultColorFor`：success `#4ADE80`、warning `#FBBF24`、error `#EF4444`、tool/info `#60A5FA`。`color` 只接受 `^#[0-9a-fA-F]{6}$`，否则回退 variant 默认色。
- `AppConfigStore.DefaultPath()` = `%APPDATA%/win-ntf/config.json`。`LoadOrCreate` 不存在则写默认；存在则反序列化 + `Validate()`。

## 约定

- 领域类型用 `record`（如 `NormalizedNotification`），small sealed 类。
- 校验失败统一抛 `NotificationValidationException`，由 `Server` 翻译成 `400`。

## 反模式

- 禁止 `using System.Windows` 或任何 WPF/ASP.NET 引用——破坏可测性与分层。
