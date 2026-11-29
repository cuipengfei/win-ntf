# UI/UX 已确认设计共识（Floating Dock 重构）

关联原型：[`prototypes/notification-dock.html`](../../prototypes/notification-dock.html)
领域词汇：[`GLOSSARY.md`](../../GLOSSARY.md) · 架构决策：[`docs/adr/0001-single-floating-dock-and-auto-decay-badges.md`](../../docs/adr/0001-single-floating-dock-and-auto-decay-badges.md)

## 1. 容器与桌面存在方式（Floating Dock）

- **唯一常驻浮窗**：废除每次 HTTP 请求生成独立 `PopupWindow` 并按槽位排队的模式。整个应用只维护唯一一个 WPF 自绘 **Floating Dock** 窗口。
- **跨虚拟桌面可见**：无论当前切换到哪一个 Windows 虚拟桌面，**Floating Dock** 都保持可见，且绝不抢占前台键盘焦点。
- **默认右上角起步，支持四边拖拽吸附**：首次启动按 config.json 的 defaultPosition 锚定（默认右上角 TopRight）；用户可按住浮窗拖拽至当前显示器左、右、上、下任意一边松手自动吸附并持久化到 config.json，单次请求传入的 position 字段继续静默忽略。
- **高质感类 macOS 外观**：采用大圆角毛玻璃/磨砂质感容器（深浅色主题自适应、克制的细亮内边框与柔和投影），去除左侧粗色条与传统矩形弹窗边框。
- **全屏与演示自动退让**：通过 SHQueryUserNotificationState 检测到全屏、演示或锁屏态（QUNS_BUSY、QUNS_RUNNING_D3D_FULL_SCREEN、QUNS_PRESENTATION_MODE、QUNS_NOT_PRESENT）时自动隐藏浮窗（计时继续），恢复可通知态后自动重新显示。

## 2. 盒内元素与布局（Repo Owner & Event Badge）

- **按仓库聚合（Repo Owner）**：盒内每一项代表一个项目仓库（优先读取显式仓库/分组字段；未提供时从 `title` 自动剥离 `oc: `、`cc: `、`cx: `、`omp: ` 等前缀与前导 emoji，使同一仓库的不同 agent 共享同一个 **Repo Owner**）。
- **无长文干扰**：界面不渲染 `text` 正文详情（HTTP 接口继续接收 `text` 以保持现有脚本兼容），只传达“哪个仓库有动静”。
- **方向随吸附边自动联动与圆润造型**：吸附左/右边时采用紧凑纵向排列（方案 B，名称在右侧）；吸附上/下边时自动切换为横向排列（方案 A，名称在下方）。两侧留白紧凑、尺寸随内容自适应，换边后按目标显示器 WorkArea 重新计算尺寸并限制范围、锚定贴边外缘，防止越界或跳动。
- **平面矢量符号图标**：摒弃老气的双字母缩写（Monogram）拟物方块，每个 **Repo Owner** 采用轻量、现代的平面线条矢量图标（SVG/Path 几何图形）配柔和主题色；新消息到达时触发一次柔和的透明度/高亮呼吸提示。
- **右上角数字红点（Event Badge）**：每个 **Repo Owner** 图标右上角挂载独立白边红色数字角标。无论在展开态还是收缩态，红点数字始终挂在**每个项目自己的图标上**，不在旁边单独挂通知总数汇总球（仅活跃仓库超出 maxVisible 时在末尾显示 +N 溢出仓库胶囊）。
- **确定性自动分配图标与颜色**：内置一组现代平面线条矢量图标池与柔和主题色板，对规范化后的 Repo 名称计算确定性哈希（Deterministic Hash）自动绑定固定的矢量图标与主题色（同一仓库每次出现外观恒定，无需手动配置），同时支持在 `config.json` 中按仓库名覆盖。
- **紧迫状态置顶排序**：多个 **Repo Owner** 同时可见时，处于 error 或 blocked 状态的仓库置顶高于普通 working 仓库，同级按最近活跃倒序排列。
- **超出上限显示 +N 溢出胶囊**：活跃仓库数超过 maxVisible 时，展示优先级最高的前 maxVisible 个项目，并在末尾附加紧凑的 +N 溢出胶囊，项目消退后自动递补。

## 3. 免交互生命周期与逐条递减机制

- **彻底免点击、废除常驻 `×` 与永久驻留**：
  - 界面不设常驻 `×` 关闭按钮，不做鼠标悬停（Hover）自动展开或暂停计时，不拉扯用户注意力。
  - 废除 `persistent: true`（服务端接收旧脚本参数时静默忽略，不再允许任何通知永久驻留屏幕）。
- **三段式时间演进（秒数可在 `config.json` 配置，默认静默 8 秒后收缩，每条提醒在收到后保留 38 秒（8 + 30））**：
  1. **Expanded（展开态）**：新通知到达时展示 **Repo Owner** 图标、项目名称（吸附左右边在右侧，吸附上下边在下方）与右上角 **Event Badge** 数字，按 error/blocked 置顶、同级按最近活跃倒序排列。
  2. **Compact（收缩态）**：距离最近一条通知到达满 `shrinkSeconds`（如 8 秒）无新消息时，平滑隐去项目名称文字，收缩为只保留各项目微缩图标与各自右上角 **Event Badge** 的紧凑胶囊（随吸附边呈纵向或横向）。
  3. **Hidden（隐藏态）**：所有项目的提醒计数归零，且没有 agent 处于 working 或 blocked 状态时，整个 **Floating Dock** 隐藏；仍有 working 或 blocked 会话时保留收缩态项目图标。
- **单条通知独立计时、红点数字自动递减**：
  - 同一个 **Repo Owner** 收到的每一条通知事件拥有各自独立的到期时间戳（`shrink + retention`）。
  - 新通知到达时只为该项目追加一条新计时事件（使 **Event Badge** 数字 `+1`），**不会重置或延长该项目此前旧通知的剩余寿命**。
  - 每当一条旧通知事件到期，该项目的 **Event Badge** 数字自动 `-1`；当数字减至 `0` 且该项目没有处于 working 或 blocked 状态时，该 **Repo Owner** 图标单独从浮窗移除。
- **持续活跃状态（working 与 blocked）保持图标常驻，不受红点过期影响**：当某个 **Repo Owner** 中有会话处于 working 或 blocked 状态时，该项目的图标在 **Floating Dock** 中保持常驻并展示对应状态环（working 不增加红点，blocked 在进入时增加一颗红点）；即使该项目此前的红点全部到期归零，只要 working 或 blocked 状态未结束，该项目的图标就不会消失，待活跃状态结束（含失联超时回收）且红点计数为 0 时移除。
- **状态变化产生提醒**：根会话进入 `blocked`、`done` 或 `error` 时新增一个数字红点；进入 `working` 不新增红点。相同状态的重复上报不重复计数。win-ntf 重启后首次收到未知会话的 blocked 心跳时，按跃迁进入 blocked 触发红点 +1，后续同态心跳仅刷新失联计时。

## 4. 手动避让交互（贴边短条 Edge Bar）

- 左键单击 **Floating Dock**（未拖动超过约 5px 阈值）立即贴靠当前吸附边收窄为半透明 **Edge Bar**（左右边为约 6×30px 竖条，上下边为约 30×6px 横条）；按住拖动超过阈值则进入位置拖拽（保持不抢前台焦点），不触发 **Edge Bar**。
- 有尚未过期的提醒或持续活跃的 agent 时，点击 **Edge Bar** 可恢复展开。
- **Edge Bar** 状态下，提醒继续独立计时；只有全部提醒过期且没有会话处于 working 或 blocked 状态时，短条才自动隐藏。

## 5. 多会话与子任务视觉规则（已在原型确认）

- 同一 **Repo Owner** 下存在多个会话时，共用一个项目图标，图标底部以小状态点表示各会话状态；图标主态按优先级呈现：`error > blocked > done > working > idle`。
- 子任务归属于根会话，不额外增加 **Event Badge** 红点数字；仅根会话进入 `blocked`、`done` 或 `error` 时触发红点 `+1`。

## 6. Agent 状态接入方式

- `win-ntf` 通过本地 `127.0.0.1:<port>` HTTP 服务直接接收 agent 会话状态与通知提醒。
- OMP 侧由 `~/.omp/agent/extensions/win-ntf-notify.ts` 监听生命周期事件，携带仓库名（`repo`）与会话标识（`session`），直接向本地 `win-ntf` 上报 `working`、`blocked`、`done`、`error`、`idle` 状态；原有 `POST /notify` 通知入口继续兼容其他 agent 的 hook 脚本。
