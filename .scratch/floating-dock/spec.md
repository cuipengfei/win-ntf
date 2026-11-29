# Floating Dock 与 OMP 状态接入规格书

Status: ready-for-agent

## Problem Statement

当前 `win-ntf` 每次收到本地 HTTP 通知都会弹出一个独立的矩形弹窗并按槽位堆叠。并行运行多个 coding agent 会话时，屏幕边角很快被成排弹窗占满，正文文本会分散注意力，旧弹窗要么长期霸占屏幕、要么需要手动逐个点关闭按钮。用户无法一眼看清哪些项目仓库正在运行、哪些仓库等待输入或刚完成任务，也缺少与 OMP 会话生命周期同步的状态反馈。

## Solution

将 `win-ntf` 重构为单个跨 Windows 虚拟桌面可见、默认停靠右上角、支持拖拽并自动吸附屏幕四边且不抢占前台键盘焦点的 **Floating Dock**。容器按项目仓库聚合所有通知与会话状态，每个仓库对应一个 **Repo Owner**（平面线条矢量图标、项目名称与右上角 **Event Badge** 数字红点），不渲染通知正文。新通知到达时自动展开，静默一段时间后自动收缩为紧凑图标栏，每条提醒按各自独立计时过期并使红点逐条递减；存在持续 `working` 或 `blocked` 会话的项目保留图标指示，直到活跃会话结束且红点归零后自动隐藏。用户左键点击浮窗可立即收起为贴边 **Edge Bar**，（吸附左右边时纵向排列配竖向短条，吸附上下边时横向排列配横向短条）再次点击即可恢复。OMP 侧的本地扩展在关键生命周期节点直接通过本地 `127.0.0.1` HTTP 向 `win-ntf` 上报仓库与会话状态，同时保留原有提醒入口兼容其他 agent 的 hook 脚本。

## User Stories

1. As a developer running multiple coding agents across Windows virtual desktops, I want a single **Floating Dock** that stays visible on every virtual desktop without stealing keyboard focus, so that I always see agent activity regardless of which desktop or window I am typing in.
2. As a developer working in full-screen editors, I want the **Floating Dock** to start anchored at my configured default corner (`TopRight` by default) while letting me drag it to snap onto any of the four screen edges (`Left`, `Right`, `Top`, `Bottom`) with per-request position overrides ignored, so that I can park it wherever it stays out of my way and keep that position across restarts.
3. As a developer running Claude Code, Codex, OpenCode, and OMP on the same repository, I want all events for that repository grouped under one **Repo Owner** by explicit `repo` field or normalized `title` prefix stripping (`oc: `, `cc: `, `cx: `, `omp: ` and leading emoji), so that one repository never spawns duplicate entries.
4. As a developer who only needs to know which repository needs attention, I want the **Floating Dock** to hide notification body `text` while still accepting `text` on `POST /notify`, so that visual clutter disappears without breaking existing hook scripts.
5. As a developer glancing at the corner of my monitor, I want each **Repo Owner** to receive a deterministic flat vector icon and soft theme color computed from its normalized repository name, so that the same repository always looks recognizable without manual setup.
6. As a developer with favorite repositories, I want optional per-repository icon and color overrides in `config.json`, so that I can customize specific projects when desired.
7. As a developer avoiding notification fatigue, I want the **Floating Dock** to omit permanent close buttons, hover auto-expansion, hover timer pausing, and `persistent: true` pinning, so that the dock never demands manual dismissal or traps my pointer.
8. As a developer receiving bursts of reminders, I want the **Floating Dock** to show expanded icon + repository name rows when a new signal arrives and smoothly shrink to a compact vertical icon capsule after `shrinkSeconds` (default 8 seconds) of silence, so that screen space is reclaimed automatically.
9. As a developer tracking multiple reminders for the same repository, I want each reminder event to carry its own independent expiration timestamp (`shrinkSeconds + retentionSeconds`, default 38 seconds), so that a new event increments **Event Badge** by 1 without extending older events' remaining lifetimes.
10. As a developer watching reminders age out, I want each expired event to decrement that **Repo Owner**'s **Event Badge** by 1, and remove the **Repo Owner** once its count reaches 0 and it has no active `working` or `blocked` sessions, so that the dock cleans itself up automatically.
11. As a developer waiting on a long-running OMP task, I want a `working` session to keep its **Repo Owner** icon visible with a gentle breathing ring without incrementing **Event Badge**, even after earlier red-dot reminders expire, so that I always know which repositories are still running.
12. As a developer who stepped away while OMP asked a question or waited for approval, I want a `blocked` session to increment **Event Badge** by 1 on entry and keep its **Repo Owner** icon visible with a waiting ring even after the red dot expires, so that I do not miss a stalled prompt.
13. As a developer monitoring task completion or failure, I want a root session entering `done` or `error` to increment **Event Badge** by 1 and allow the **Repo Owner** to hide once its reminders expire and no other session is `working` or `blocked`, so that finished items fade away cleanly.
14. As a developer whose agent may send duplicate state reports, I want repeated identical states for the same `(repo, sessionId)` to refresh liveness without double-counting **Event Badge**, so that red-dot numbers remain accurate.
15. As a developer opening multiple OMP sessions on the same repository, I want those sessions to share one **Repo Owner** icon with small status dots at the bottom of the icon and top-level icon status prioritized as `error > blocked > done > working > idle`, so that multi-session state stays compact and legible.
16. As a developer whose OMP session spawns subagents or child tasks, I want child tasks to belong to their parent root session without incrementing **Event Badge**, so that internal subagent churn never floods my badge count.
17. As a developer whose OMP session retries after a 429 or transient network error, I want the OMP extension to keep reporting `working` during `auto_retry_start` through `auto_retry_end` (and when `agent_end` sets `willContinue` or `awaitingAsyncWork`), so that transient retries never trigger false `done` or `idle` notifications.
18. As a developer switching sessions inside OMP, I want `session_switch` to report `idle` for the previous session ID before tracking the new `sessionId`, so that an abandoned session never leaves a stale `working` icon behind.
19. As a developer running a nested OMP command inside an agent shell (`OMPCODE=1`) or a non-UI sub-session, I want the OMP extension to ignore those nested processes, so that short-lived helper invocations never overwrite my root session state.
20. As a developer whose terminal pane might crash or whose WSL instance might restart mid-task, I want the OMP extension to send periodic heartbeats (every 30 seconds) while in `working` or `blocked` state and `win-ntf` to auto-expire unrefreshed `working` or `blocked` sessions after `staleSessionSeconds` (default 120 seconds), so that crashed sessions never pin an icon forever.
21. As a developer temporarily blocked by the **Floating Dock** over a UI control, I want left-clicking (without dragging past a ~5px threshold) anywhere on the **Floating Dock** to collapse it into a slim translucent **Edge Bar** hugging the snapped edge (`6×30px` vertical on left/right edges, `30×6px` horizontal on top/bottom edges), and dragging past the threshold to reposition and snap it without collapsing, so that click-to-hide and drag-to-snap never interfere.
22. As a developer dragging the **Floating Dock** between side edges and top/bottom edges, I want the dock to automatically switch to vertical layout when snapped to the left or right edge and horizontal layout when snapped to the top or bottom edge, recalculating and clamping its size inside the target monitor's `WorkArea` while anchoring the snapped outer edge, so that layout orientation matches screen geometry and never overflows off-screen or over the taskbar.
23. As a developer who collapsed the dock into an **Edge Bar**, I want reminders and stale-session timers to keep ticking normally while minimized and hide the **Edge Bar** completely once nothing active remains, so that the edge handle disappears when no longer needed.
24. As a developer using the system tray, I want left-clicking the tray icon or selecting `Dismiss all notifications` to clear all **Event Badge** items and reset tracked sessions so the **Floating Dock** hides immediately, while active OMP sessions naturally reappear on their next heartbeat or state change.
25. As a developer upgrading `win-ntf` with an existing `config.json`, I want missing new timing or override fields to load with safe defaults and invalid timing values to fail validation clearly, so that existing installations continue working smoothly.
26. As a developer with existing Claude Code, Codex, and OpenCode hook scripts calling `POST /notify`, I want those requests to continue returning `202 Accepted` and increment the corresponding **Repo Owner**'s **Event Badge** using the global lifecycle timers, so that no existing hook breaks.
27. As a developer watching a fullscreen video, presenting, or locking my screen, I want the **Floating Dock** to hide automatically when `SHQueryUserNotificationState` reports fullscreen, presentation, or lock state (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`, `QUNS_NOT_PRESENT`) while timers continue ticking, and reappear automatically once notifications are accepted again, so that the dock stays invisible during presentations and fullscreen work.
28. As a developer juggling several repositories at once, I want **Repo Owner** items in `error` or `blocked` state to sort ahead of ordinary `working` / `done` / `idle` repositories (breaking ties by most recent activity), so that repositories needing my intervention always stay at the top of the dock.
29. As a developer who occasionally exceeds `maxVisible` active repositories, I want the **Floating Dock** to display the top `maxVisible` **Repo Owner** items and a compact `+N` overflow capsule at the end for the remaining active repositories, promoting hidden repositories automatically as visible ones clear, so that the dock stays bounded without silently hiding overflow count.
30. As a developer who restarts `win-ntf` while an OMP session is already waiting in `blocked` state, I want the first incoming `blocked` heartbeat for an unknown `(repo, sessionId)` to trigger an **Event Badge** `+1` along with the `blocked` ring (while subsequent `blocked` heartbeats only refresh liveness), so that pending blockers remain immediately noticeable after a restart.

## Implementation Decisions

### 1. 分层与模块职责

- **WinNtf.Core（纯业务逻辑，零 WPF 依赖）**：
  - 新增确定性 **Floating Dock** 状态机（`DockStateStore` 及相关值类型），以可注入时钟驱动全部时间推进，管理 **Repo Owner** 列表、每条通知的独立到期时间戳、多会话状态树、子任务归属、自动收缩状态（`Expanded` / `Compact` / `EdgeBar` / `Hidden`）、手动折叠状态与失联 `working` 与 `blocked` 会话回收。可见 **Repo Owner** 按紧迫层级排序（含 error/blocked 优先于普通 working/done/idle，同级按最近活跃倒序）；超出 maxVisible 时输出前 maxVisible 项与溢出计数 overflowCount（UI 末尾渲染紧凑 +N 胶囊）；未知 (repo, sessionId) 首次收到 blocked（含重启后首条心跳）按从 idle 跃迁计一次红点 +1，后续同态心跳仅刷新时间戳。
  - 新增仓库名规范化与确定性视觉映射器（FNV-1a 哈希映射到内置平面线条矢量图标索引与深浅色柔和色板，并支持配置项按仓库名覆盖）。
  - 新增四边吸附与多屏归一化定位计算模块：在 Per-Monitor V2 物理像素坐标系下，按松手时窗口中心所在显示器的 MONITORINFO.rcWork 计算最近吸附边（Left / Right / Top / Bottom），依据吸附边联动排列方向（Left/Right 纵向、Top/Bottom 横向），以“显示器标识 + 吸附边 + 沿边归一化比例（0.0–1.0）”表示持久化锚点，兼容负坐标副屏（实测本机副屏 X=-2560..0），并在显示器拓扑变化或 DPI 变化时按目标显示器 WorkArea 重新夹紧，确保 0px 越界且锚定贴边外缘。
  - 扩展配置模型 `AppConfig`：保留 `port`、`startOnLogin`、`defaultPosition`（首次启动或未拖拽时的默认起始角，默认 `TopRight`）、`maxVisible`；新增可选 `dockAnchor`（记录显示器标识、吸附边 `Left`/`Right`/`Top`/`Bottom` 与 0.0–1.0 沿边比例，供跨重启与多屏拓扑变化后恢复）；新增 `shrinkSeconds`（默认 `8`）、`retentionSeconds`（默认 `30`）、`staleSessionSeconds`（默认 `120`）以及可选 `repoOverrides`。`Validate()` 对三个秒数配置执行正整数检查，旧版缺省这些字段的 `config.json` 反序列化时自动回填默认值。
  - 扩展 `NotificationNormalizer`：支持可选 `repo` 字段；保留对非空 `text` 与非负 `durationMs` 的兼容校验，静默忽略 `position`、`persistent` 与 `durationMs` 对显示生命周期的影响。
- **WinNtf.Server（仅绑定 `127.0.0.1` 的本地 HTTP 服务）**：
  - 保留 `GET /health` 与 `POST /notify`（返回 `202 Accepted`，兼容现有 hook 脚本）。
  - 新增 `POST /state` 端点（返回 `202 Accepted`），接收结构化会话状态上报：`{ repo, sessionId, state, seq?, app?, parentSessionId? }`，其中 `state` 允许 `working`、`blocked`、`done`、`error`、`idle`（大小写不敏感解析），非法字段或超过请求体大小限制返回对应 4xx。当携带单调递增整数 seq 时，状态机按 (repo, sessionId) 丢弃 seq <= lastSeq 的迟到旧请求，防止延迟心跳覆盖较新的 done / idle。
  - 服务端下沉接口统一将 `/notify` 事件与 `/state` 状态变更投递到 **Floating Dock** 控制器，保持 loopback-only 安全边界不变。
- **WinNtf.App（WPF 自绘界面与托盘控制）**：
  - 用唯一的自绘 **Floating Dock** 窗口替代多实例 `PopupWindow` 与槽位队列展示器。
  - 窗口基线采用 WindowStyle="None"、AllowsTransparency="True"、ResizeMode="NoResize"、ShowActivated="False"、WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW 与 PerMonitorV2 应用清单：保持类 macOS 磨砂/毛玻璃视觉目标：以 WPF 自绘圆角半透明分层背景与柔和阴影作为在 EnableTransparency=0 与失活态下仍可稳定呈现的基础层（DWM Acrylic 在真机 EnableTransparency=0 下尚未取得有效像素验收，后续按真机视觉实测决定是否叠加）。NoResize 解除 CanResize 的 16×16 最小跟踪限制以实现真实的 6×30px 竖向与 30×6px 横向 Edge Bar。定位与尺寸调整统一通过物理像素 SetWindowPos(..., SWP_NOACTIVATE | SWP_NOZORDER) 执行；响应 WM_DPICHANGED 与 SystemEvents.DisplaySettingsChanged 重算吸附位置。
  - 排列方向随吸附边自动联动：吸附左/右边采用纵向紧凑布局（原型方案 B，右侧显示仓库名与副标），吸附上/下边采用横向布局（原型方案 A，下方显示仓库名与副标）。展开态显示圆形平面矢量图标、右上角白边红底数字角标与仓库名；静默满 `shrinkSeconds` 后收缩为仅含图标与红点的紧凑胶囊。手势与焦点隔离：拦截 WM_MOUSEACTIVATE 返回 MA_NOACTIVATE (3)，禁用 Window.DragMove()；左键按下后位移超过系统拖动阈值（SystemParameters.MinimumHorizontalDragDistance / MinimumVerticalDragDistance）进入拖拽状态且不触发 Edge Bar，候选拖拽跟踪方案（待真机跨进程鼠标实测验收）：拖拽期间仅在手势进行时读取 GetCursorPos 与 GetAsyncKeyState(VK_LBUTTON) 并以 SetWindowPos(SWP_NOACTIVATE) 更新坐标，规避 Win32 文档中后台窗口 SetCapture 无法跨进程路由的限制，松手立即停止跟踪、吸附最近边缘并持久化；未超过阈值直接抬起则收起为贴合当前吸附边的半透明 Edge Bar（左右边 6×30px 竖条，上下边 30×6px 横条），点击 Edge Bar 恢复；无活跃项目时隐藏窗口。
  - 托盘左键点击与 `Dismiss all notifications` 调用状态机重置接口，清空所有红点与追踪会话并立即隐藏浮窗；`Show test notification` 向 `win-ntf` 仓库投递一条测试提醒。
  - **跨虚拟桌面可见机制与实证**：窗口采用配置 B（ShowInTaskbar=True 避免 WPF 隐式 owner，SourceInitialized 设置 WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE 并清除 WS_EX_APPWINDOW）。Windows 11 Build 26300 真机对系统全部 4 个虚拟桌面与全部可见窗口的 DWMWA_CLOAKED(14) 枚举证实：归属单一虚拟桌面的普通窗口在切走后 GetWindowDesktopId 返回非零 GUID 且 DWMWA_CLOAKED=2（DWM_CLOAKED_SHELL），而 owner=0 的顶层 WS_EX_TOOLWINDOW 窗口（与 Shell_TrayWnd、NVIDIA GeForce Overlay、Twinkle Tray Panel 同级）不被 VirtualDesktopManager 绑定到单一桌面（GetWindowDesktopId 返回 0x8002802B TYPE_E_ELEMENTNOTFOUND、IsWindowOnCurrentVirtualDesktop=True、DWMWA_CLOAKED=0），天然在所有虚拟桌面保持未遮蔽可见，无需切屏跟随或未公开 Shell COM；在真实虚拟桌面切换实测中（7b64abb5-... → ff57929e-... → 7b64abb5-...），切换前、处于第二虚拟桌面时与切回原桌面后，对隔离 Dock (HWND 6033234) 中心坐标调用 WindowFromPoint 与 GetAncestor(GA_ROOT) 均 100% 命中该 Dock HWND 且 DWMWA_CLOAKED=0。
  - **全屏与演示自动退让**：按周期轮询 SHQueryUserNotificationState，返回 QUNS_BUSY、QUNS_RUNNING_D3D_FULL_SCREEN、QUNS_PRESENTATION_MODE 或 QUNS_NOT_PRESENT 时自动隐藏浮窗（后台提醒与失联计时继续运行），恢复为 QUNS_ACCEPTS_NOTIFICATIONS 后自动恢复显示；不将 Windows 7 遗留枚举 QUNS_QUIET_TIME 当作 Windows 11 Do Not Disturb 开关。
- **OMP 本地通知扩展**：
  - 在原有 `win-ntf` OMP 扩展上升级，仅在主 UI 会话且非嵌套进程（`OMPCODE !== "1"`）中启用，以 `sessionManager.getSessionId()` 作为稳定的 `sessionId`，以当前工作目录对应仓库名作为 `repo`。仓库名归并采用确定性 Git 解析：先执行 git -C cwd rev-parse --path-format=absolute --git-common-dir 取得规范仓库身份，再用 git -C cwd worktree list --porcelain -z 首条主工作树记录取目录名作为显示名（使主仓、linked worktree 与任意深层子目录自动归并至同一 Repo Owner）；非 Git 目录按规则回退（用户家目录为 home、根目录为 root、空目录为 omp，其余取规范化目录名）。直接向 `http://127.0.0.1:<port>/state` 发送 JSON（离线时静默失败，不阻塞会话）。出站请求使用 FIFO 单飞串行队列并附带单调递增 seq：每次有效状态跃迁都按序排队发送，仅对队尾完全相同的同态心跳去重合并，避免丢失 blocked/done/error 跃迁或让旧 working 心跳晚于 done/idle 到达。
  - 事件映射规则（使用 `blockedCount` 计数跟踪重叠等待，计数大于 0 时为 `blocked`）：
    - `agent_start` / `turn_start` → 标记活跃并上报 `working`（无等待计数时）。
    - `tool_execution_start`（`toolName === "ask"`）、`tool_approval_requested`、`plan_review_requested` → 等待计数 `+1` 并上报 `blocked`。
    - `tool_execution_end`（`toolName === "ask"`）、`tool_approval_resolved`、`plan_review_resolved` → 等待计数 `-1`，归零且仍活跃时恢复上报 `working`。
    - `auto_retry_start` → 保持 `working`；`auto_retry_end` 若 `success: false` → `error`，成功则维持 `working` 等待后续回合。
    - `agent_end` → 若 `willContinue` 或 `awaitingAsyncWork` 为 `true`，保持 `working`；否则若本轮终止于错误则上报 `error`，正常结束则上报 `done`。
    - `session_switch` → 先对旧 `sessionId` 上报 `idle`，重置等待计数并记录新 `sessionId` 后上报 `idle`。
    - `session_shutdown` → 停止心跳定时器并立即上报 `idle`。
    - 处于 `working` 或 `blocked` 期间每 30 秒发送一次同态刷新心跳，供服务端重置失联计时器（重复同态不增加红点）。

### 2. 原型固化的核心状态机规则

以下精简片段来自已确认的 HTML 原型，记录了仓库名规范化、确定性哈希、状态优先级与红点触发的核心判定（真实实现需在此基础上补齐 `blocked` 图标保留与 `staleSessionSeconds` 失联回收）：

```js
const priority = ['error', 'blocked', 'done', 'working', 'idle'];

function normalizeRepo(name) {
  return name.trim()
    .replace(/^[\p{Extended_Pictographic}\uFE0F\u200D\s]+/u, '')
    .replace(/^(?:oc|cc|cx|omp):\s*/i, '')
    .trim();
}

function repoHash(name) {
  let hash = 2166136261;
  for (let i = 0; i < name.length; i++) {
    hash ^= name.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  return hash >>> 0;
}

// 状态切换仅在根会话进入 blocked / done / error 时触发 Event Badge +1；
// 相同状态重复上报（含 working 心跳）只刷新时间戳，不重复计数。
function reportStatus(repo, session, nextState, now, ttl) {
  if (session.state === nextState) {
    session.lastUpdated = now;
    return false;
  }
  session.state = nextState;
  session.lastUpdated = now;
  if (['idle', 'done', 'error'].includes(nextState)) {
    for (const child of session.children) child.state = nextState;
  }
  if (['blocked', 'done', 'error'].includes(nextState)) {
    repo.events.push(now + ttl);
  }
  return true;
}
```

### 3. 本次拍板的可逆默认值

以下 9 项接口与边界策略采用可逆默认值直接纳入规格，后续如需调整可在单点修改：

1. 使用独立 `POST /state` 端点承载有状态会话上报，`POST /notify` 专注兼容无状态提醒。
2. `working` 与 `blocked` 期间每 30 秒心跳，服务端默认 120 秒未刷新自动回收失联会话为 `idle`。（近期 80 个真实 OMP 会话 65.8 小时回放显示：无心跳在 120 秒阈值下产生 296 次候选误伤，30 秒心跳降至 0；保持 8/30 秒且不引入短窗口事件合并，实测 2s/5s 合并反而使弹开次数上升 0.5%–4.6%）。
3. `blocked` 与 `working` 同样在红点过期后保留 **Repo Owner** 图标，直到离开等待态且红点归零。
4. `POST /notify` 统一采用全局 `shrinkSeconds + retentionSeconds` 计时，静默忽略单次请求的 `durationMs`。
5. 托盘左键与 `Dismiss all notifications` 同时清空红点与已追踪会话，立即隐藏浮窗。
6. 全屏、演示或锁屏态（SHQueryUserNotificationState 非 QUNS_ACCEPTS_NOTIFICATIONS 的上述四值）自动隐藏浮窗，退出后自动恢复。
7. 多仓库排序将 error 与 blocked 置顶高于普通 working，同级按最近活跃倒序。
8. 活跃仓库超出 maxVisible 时展示前 maxVisible 项并在末尾附加紧凑 +N 溢出胶囊。
9. win-ntf 重启后收到未知会话的首条 blocked 心跳时照常触发 Event Badge +1，后续重复心跳不加数。

## Testing Decisions

- **测试原则**：只验证外部可观察行为（HTTP 状态码、状态机输出快照、图标映射结果、配置校验与扩展发出的请求序列），不绑定内部字段名或私有方法。
- **接缝 1（最高优先，`WinNtf.Server` + `WinNtf.Core` 集成接缝）**：沿用现有自定义测试运行器与 `LocalHttpServerTests` 模式，在回环端口启动真实 `LocalHttpServer`，接入使用可注入时钟的 `DockStateStore`，通过真实 HTTP 请求（`POST /notify`、`POST /state`、`GET /health`）端到端验证：
  - 仓库名规范化（剥离前缀与 emoji 后合并同一 **Repo Owner**）与确定性图标/颜色分配。
  - 独立事件到期与红点逐条 `-1`，新提醒不延长旧提醒寿命。
  - `Expanded` → `Compact` → `Hidden` 演进，以及 `EdgeBar` 折叠/恢复与折叠期间继续到期隐藏。
  - `working` 与 `blocked` 在红点归零后保留图标；`done`、`error`、`idle` 随红点归零移除。
  - 重复同态上报与 `working` 与 `blocked` 心跳不重复增加红点；超过 `staleSessionSeconds` 后失联的 `working` 与 `blocked` 会话均自动回收；乱序到达的旧 seq 状态上报被服务端忽略，不会把已进入 done/idle 的会话回写成 working。
  - 多会话优先级合并、子任务不触发红点、托盘 `DismissAll` 清空全部状态。
  - 多仓库排序优先级：error/blocked 仓库排在普通 working 仓库之前，同级按最近活跃倒序。
  - 溢出计算：活跃仓库数大于 maxVisible 时，仅输出前 maxVisible 项并返回准确 overflowCount，项过期后自动递补。
  - 重启恢复首条 blocked 心跳：空状态机收到首个 blocked 上报时触发 Event Badge +1，后续同态心跳仅刷新失联时钟不重复加数。
  - 四边吸附与方向联动计算：拖拽松手选取最近边、左右边纵向与上下边横向尺寸切换、换边后在目标 WorkArea 内夹紧防越界，以及吸附锚点持久化与旧配置默认右上角回退（含负坐标副屏、显示器拓扑变化与 0.0–1.0 归一化锚点夹紧）。
  - 旧版 `/notify` 请求（含 `position`、`persistent`、`durationMs`）保持 `202 Accepted` 并按全局策略生效。
- **接缝 2（配置持久化接缝，`AppConfigStore`）**：沿用 `AppConfigStoreTests` 模式，验证旧版缺少新字段的 `config.json` 正常加载默认值、新配置项往返读写以及非法秒数被 `Validate()` 拒绝。
- **接缝 3（OMP 扩展事件接缝）**：使用 Bun 单元测试驱动模拟扩展事件流（`session_start`、`agent_start`、`tool_execution_start(ask)` / `tool_execution_end(ask)` / `tool_approval_requested` / `tool_approval_resolved` / `plan_review_requested` / `plan_review_resolved`、`auto_retry_start`/`auto_retry_end`、`agent_end` 含 `willContinue`/`awaitingAsyncWork`、`session_switch`、`session_shutdown`、`OMPCODE=1` 与 `working` 与 `blocked` 的 30 秒心跳、延迟响应下的 FIFO 串行出站、单调 seq 递增与连续状态跃迁不丢失（仅合并同态心跳）），断言发往本地 HTTP stub 的 payload 序列。
- **接缝 4（Windows 11 真机界面与系统集成验收）**：发布 Windows x64 产物后，在真实 Windows 11 主机通过冒烟脚本与人工交互核验：全程 GetForegroundWindow() 零变化（含真实鼠标点击收起与跨进程快速拖拽）、真实虚拟桌面切换后的可见性、NoResize 下 6×30px 与 30×6px Edge Bar 真实尺寸、四边拖拽吸附与横纵方向切换、全屏退让行为，以及深浅色主题可读性。

## Out of Scope

- 不实现 OSC 7501 终端转义序列解析或采集链路。
- 不修改 Herdr 或 SIP 的任何源码与配置。
- 不为 Claude Code、Codex、OpenCode 等其他 CLI 新增额外状态桥接守护进程（它们继续通过原有 `POST /notify` 接入）。
- 不新增局域网/远程访问或 token 鉴权，严格维持 `127.0.0.1` loopback-only 边界。
- 不引入 WebView2、Electron、Tauri 或改用 Windows Toast 作为主界面。
- 不提供点击浮窗跳转到对应终端窗口的功能。
- 不提供常驻 `×` 关闭按钮、悬停暂停计时或 `persistent` 永久驻留通知。
- 不承诺检测 Windows 11 系统 Do Not Disturb（DND）开关（微软未提供公开 Win32 DND 查询接口，QUNS_QUIET_TIME 不代表 Win11 DND）。

## Further Notes

- 领域术语以根目录 `GLOSSARY.md` 为准（**Floating Dock**、**Repo Owner**、**Event Badge**、**Edge Bar**）。
- 核心架构约束记录在 ADR `0001-single-floating-dock-and-auto-decay-badges`。
- 视觉尺寸、动效节奏与横纵布局（方案 A / 方案 B）参考已确认原型 `prototypes/notification-dock.html`。
- 一手基线、worktree 边界、官方 RTFM 与 Windows 11 Build 26300 真机探针证据存档于 .scratch/floating-dock/probes/（含可复跑脚本 replay-sessions.py、audit-worktrees.py 及完整实测报告）。
