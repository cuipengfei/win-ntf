# win-ntf

`win-ntf` 在 Windows 桌面上集中呈现本地 coding agent 的运行状态与需要用户关注的提醒。

## Language

**Floating Dock**:
跨所有 Windows 虚拟桌面可见、贴靠屏幕边缘并支持四边吸附的浮动容器，集中列出运行中的 coding agent 会话行。

**Agent Row**:
浮窗中的一行会话条目，对应一个打开的根 agent 会话，由左侧 Herdr 风格状态圆点与右侧仓库名文本组成。

**Status Dot**:
会话行左侧的状态指示圆点：运行中（`working`）为黄色实心点，阻塞或报错（`blocked`、`error`）为红色实心点，已停止或空闲（`idle`、`done`）为绿色空心圆环，未知状态（`unknown`）为灰色小点。

**Edge Bar**:
贴合当前吸附边并随边呈现的极窄短条；当没有需要关注的会话活动或用户主动点击收起浮窗时，浮窗缩为该短条而非完全消失，用来指示 `win-ntf` 仍在运行并供随时点击展开。
