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
- `repo`：可选，用于仓库分组；未提供或为空时使用 `title`。仓库名会去除开头的 emoji 和 `oc:`、`cc:`、`cx:`、`omp:` 前缀，分组时忽略大小写。
- `title`：可选，默认 `win-ntf`。
- `variant`：可选，支持 `info`、`success`、`warning`、`error`、`tool`，默认 `info`。`color` 可选，须为 `#RRGGBB`，否则使用 variant 默认色。这些字段保留兼容；Dock 图标由仓库视觉配置决定。
- `durationMs`、`position`、`persistent`：为兼容旧调用而接受，但不控制 Dock 的停留时间或位置。`position` 支持 `center`、`top-right`、`bottom-right`；`durationMs` 通常须为非负整数，`persistent: true` 时会先归一化为 `0`。

每次成功请求都为对应仓库增加一条独立计时的提醒。静默 `shrinkSeconds` 后 Dock 收缩，每条提醒在收到后 `shrinkSeconds + retentionSeconds` 到期。新提醒不会延长已有提醒的期限。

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
- `state`：必填，支持 `working`、`blocked`、`done`、`error`、`idle`，大小写不敏感。
- `seq`：可选的 64 位整数。会话仍被追踪时，序号不大于已记录序号的报告会被忽略；建议同一仓库和会话的报告使用递增序号。
- `app`：可选字符串，标记来源。
- `parentSessionId`：可选字符串，用于标记子会话。子会话状态变化不增加红点。

根会话进入 `blocked`、`done`、`error` 时增加一条提醒；重复上报相同状态只刷新活动时间。`working` 和 `blocked` 会话即使红点到期也保留图标，直到状态改变或超过 `staleSessionSeconds` 未刷新。

- `202 Accepted`：请求已接受，返回 `{"status":"accepted"}`；序号过旧的报告也返回 `202`。
- `400 Bad Request`：JSON 无效、必填字段缺失或字段值非法，通常返回 `{"error":"..."}`。
- `413 Payload Too Large`：请求体超过 16 KiB。

## AppConfig

配置文件位于 `%APPDATA%/win-ntf/config.json`，字段使用 camelCase。以下为配置示例；`repoOverrides` 默认为 `null`：

```json
{
  "port": 9876,
  "startOnLogin": true,
  "defaultPosition": "TopRight",
  "maxVisible": 10,
  "dockAnchor": null,
  "shrinkSeconds": 8,
  "retentionSeconds": 30,
  "staleSessionSeconds": 120,
  "repoOverrides": {
    "project-name": { "icon": "Code", "color": "#4ADE80" }
  }
}
```

- `port`：监听端口，范围 1–65535；`startOnLogin`：是否随当前用户登录启动。
- `defaultPosition`：没有保存锚点时的初始位置，支持 `Center`、`TopRight`、`BottomRight`。
- `maxVisible`：最多显示的仓库数，默认 10，须大于等于 1；超出的仓库以 `+N` 表示。
- `dockAnchor`：可选，格式为 `{"monitorId":"显示器标识","edge":"Right","edgeOffsetRatio":0.0}`。`edge` 支持 `Left`、`Right`、`Top`、`Bottom`；比例范围为 0.0–1.0。拖动后程序会保存锚点。
- `shrinkSeconds`：静默多久后收缩，默认 8 秒；`retentionSeconds`：计算每条提醒到期时间时，在 `shrinkSeconds` 基础上增加的时长，默认 30 秒；`staleSessionSeconds`：活跃会话失联后回收的时长，默认 120 秒。三者均须为正整数。
- `repoOverrides`：可选，按仓库名设置 `icon` 和 `color`。图标名见 `RepoIconKind`，颜色为 `#RRGGBB`；无效值使用自动分配的视觉样式。

旧配置缺少新增字段时使用以上默认值。
