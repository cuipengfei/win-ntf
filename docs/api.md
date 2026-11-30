# HTTP API

服务只监听 `127.0.0.1`，默认端口为 `9876`。POST 请求使用 `Content-Type: application/json`，请求体上限为 16 KiB。

## `GET /health`

返回 `200`，正文为 `ok`。

## `POST /notify`

```json
{
  "repo": "project-name",
  "title": "oc: project-name",
  "text": "Task completed",
  "variant": "success"
}
```

- `text`：必填，空白文本返回 `400`。浮窗不显示正文。
- `repo`：可选，用于仓库文本显示与临时提醒归组；未提供或为空时使用 `title`。仓库名会去除开头的 emoji 和 `oc:`、`cc:`、`cx:`、`omp:` 前缀，分组时忽略大小写。
- `title`：可选，默认 `win-ntf`。
- `variant`：可选，支持 `info`、`success`、`warning`、`error`、`tool`，默认 `info`。`color` 可选，须为 `#RRGGBB`，否则使用 variant 默认色。这些字段保留兼容；临时提醒使用 `unknown` 状态圆点。
- `durationMs`、`position`、`persistent`：为兼容旧调用而接受，但不控制 Dock 的停留时间或位置。`position` 支持 `center`、`top-right`、`bottom-right`；`durationMs` 通常须为非负整数，`persistent: true` 时会先归一化为 `0`。

`/notify` 在没有对应根会话时显示一条仓库文本提醒；有对应会话时只唤醒列表。静默 `shrinkSeconds` 后列表收缩；提醒在收到后 `shrinkSeconds + retentionSeconds` 到期。没有活动会话或有效提醒时保留贴边短条。

- `202 Accepted`：请求已接受，响应体为空。
- `400 Bad Request`：JSON、字段类型、枚举值或文本校验失败，通常返回 `{"error":"..."}`。
- `413 Payload Too Large`：请求体超过 16 KiB。

## `POST /state`

```json
{
  "repo": "project-name",
  "sessionId": "session-123",
  "state": "working",
  "seq": 1,
  "app": "omp",
  "parentSessionId": null
}
```

- `repo`、`sessionId`：必填，不能为空白字符串。
- `state`：必填，支持 `working`、`blocked`、`done`、`error`、`idle`、`unknown`、`closed`，大小写不敏感。`closed` 用于会话关闭并移除条目，`idle` 表示会话仍然打开。
- `seq`：可选的 64 位整数。提供时，同一仓库和会话的序号须递增；不大于高水位的报告会被忽略，会话关闭或超时后仍保留高水位。
- `app`：可选字符串，标记来源。
- `parentSessionId`：可选字符串，用于标记子会话，列表只显示根会话。

每个根会话独立显示状态圆点和仓库名；同一仓库的多个会话各占一行。所有打开状态（包括 `idle`、`done`、`error`）都需要保活。重复同态报告只刷新失联期限，不重启显示计时。`closed` 立即移除对应会话；任何状态超过 `staleSessionSeconds` 未刷新也会移除。无 `working` 或 `blocked` 会话时，列表在显示计时结束后收为常驻贴边短条，点击可查看仍打开的空闲会话。

- `202 Accepted`：请求已接受，返回 `{"status":"accepted"}`；序号过旧的报告也返回 `202`。
- `400 Bad Request`：JSON 无效、必填字段缺失或字段值非法，通常返回 `{"error":"..."}`。
- `413 Payload Too Large`：请求体超过 16 KiB。

## AppConfig

配置文件位于 `%APPDATA%/win-ntf/config.json`，字段使用 camelCase。以下为配置示例：

```json
{
  "port": 9876,
  "startOnLogin": true,
  "defaultPosition": "TopRight",
  "dockAnchor": null,
  "shrinkSeconds": 8,
  "retentionSeconds": 30,
  "staleSessionSeconds": 120
}
```

- `port`：监听端口，范围 1–65535；`startOnLogin`：是否随当前用户登录启动。
- `defaultPosition`：没有保存锚点时的初始位置，支持 `Center`、`TopRight`、`BottomRight`。
- `dockAnchor`：可选，格式为 `{"monitorId":"显示器标识","edge":"Right","edgeOffsetRatio":0.0}`。`edge` 支持 `Left`、`Right`、`Top`、`Bottom`；比例范围为 0.0–1.0。拖动后程序会保存锚点。
- `shrinkSeconds`：展开列表收缩前的静默时间，默认 8 秒；`retentionSeconds`：静默后继续保留紧凑列表的时间，默认 30 秒，`working`/`blocked` 期间保持紧凑列表；`staleSessionSeconds`：所有状态的会话保活超时，默认 120 秒。三者均须为正整数。

旧配置缺少新增字段时使用以上默认值。
