# 02: WinNtf.Server /state 与 /notify 统一对接及端到端集成测试

**What to build:** 在 `WinNtf.Server` 中新增 `POST /state` 端点接收结构化会话状态（`repo`、`sessionId`、`state`、`seq?`、`app?`、`parentSessionId?`），与保留向后兼容的 `POST /notify` 统一投递至 **Floating Dock** 下沉接口，保持 `127.0.0.1` loopback-only 与请求体大小限制边界不变；在真实 `LocalHttpServer` + 可注入时钟 `DockStateStore` 接缝上建立完整端到端 HTTP 集成测试。

**Blocked by:** 01

**Status:** resolved

- [ ] `POST /state` 接受大小写不敏感的 `working`/`blocked`/`done`/`error`/`idle`，返回 `202 Accepted`；非法字段、非法 JSON 或超限请求体返回 4xx。
- [ ] `POST /notify` 保持 `202 Accepted`，支持可选 `repo` 字段，兼容包含 `position`/`persistent`/`durationMs` 的旧版 hook 请求并静默忽略它们对生命周期的影响。
- [ ] 端到端 HTTP 集成测试（接缝 1）覆盖仓库归并、独立到期与红点 `-1`、收缩/隐藏/`EdgeBar`、`working`/`blocked` 留存与失联回收、`seq` 乱序防覆盖、多会话优先级与子任务、`error`/`blocked` 置顶、`maxVisible` + `overflowCount`、重启后首条 `blocked` 心跳及 `DismissAll`。
- [ ] `make build && make test` 全绿。

## Answer

在 `LocalHttpServer.cs` 新增 `POST /state` 端点并统一转发至 `INotificationSink.ReportStateAsync`，补充 5 项端点校验测试与 14 项接缝 1 端到端 HTTP 集成测试（`DockEndToEndTests.cs`）。
