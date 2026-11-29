# WinNtf.Server

loopback-only HTTP 层，依赖 `Core`。校验 HTTP `/notify` 和 `/state` 请求后交给 `INotificationSink`。

## 在哪里找

| 任务 | 位置 |
|------|------|
| 路由 `/health`、`/notify`、`/state` 和 body 限额 | [LocalHttpServer.cs](LocalHttpServer.cs) |
| sink 抽象（由 App 的 DockPresenter 实现） | [INotificationSink.cs](INotificationSink.cs) |
| host/port 选项 | [LocalHttpServerOptions.cs](LocalHttpServerOptions.cs) |

## 关键事实（改动前先读）

- 构造函数**强制** `options.Host == "127.0.0.1"`，否则抛 `ArgumentException`。这是安全边界，勿放宽。
- `MaxRequestBodyBytes = 16 * 1024`（16 KiB），body 超限返回 `413`。
- 用 `TcpListener` 实现最小 HTTP/1.1 处理，只支持 `/health`、`/notify` 和 `/state`；不要引回 ASP.NET Core/Kestrel，避免为本地路由拉入整套 Web host。
- JSON converter 包括 `KebabCasePositionJsonConverter`（接受 `top-right`/`TopRight` 双写）和 `JsonStringEnumConverter(allowIntegerValues: false)`（variant 和 state 只收字符串名）。
- `/notify` 成功返回空的 `202 Accepted`；`/state` 成功返回 `202` 和 JSON 状态 `accepted`；无效请求返回 `400`。
- `/state` 必须提供 `repo`、`sessionId` 和 `state`，可选 `seq`、`app` 和 `parentSessionId`。
- `Core` 的 `NotificationNormalizer` 负责 notify 校验，`DockStateStore` 负责 state 排序。

## 反模式

- 禁止新增 token auth、远程绑定、CLI/IPC 端点。安全模型 = loopback-only。
