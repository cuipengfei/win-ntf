# Floating Dock 与会话状态规格

Status: ready-for-agent

## 用户需求

用户需要跨 Windows 虚拟桌面可见的 Herdr 风格 agent 列表。每个打开的根会话独立显示状态圆点与仓库名；同仓库多个会话分别显示。保留自动展开、收缩、四边吸附与极小贴边短条。

## 界面

1. 一个 WPF 自绘 Floating Dock，跨 Windows 虚拟桌面可见，不抢前台焦点。默认右上角，拖动后吸附最近屏幕边并保存位置。
2. 每个 Agent Row 是左侧 Status Dot 加右侧仓库名文本。左右边纵向排列，上下边横向排列，每个条目的圆点与文字顺序一致。
3. 圆点采用实心/空心圆方案：working 黄色实心点（8px），blocked 与 error 红色实心点（8px），idle 与 done 统一为绿色空心圆环（直径 9px、描边 1.5px，因浮窗无终端窗格焦点感知，已停止与空闲不可区分故统一显示空心绿环），unknown 灰色小实心点（4.5px）。配色使用 Gruvbox 深浅主题：working #FABD2F/#B57614，blocked/error #FB4934/#9D0006，idle/done #B8BB26/#79740E，unknown #928374/#928374。
4. 根会话以仓库标识和 sessionId 区分。同仓库两个会话各占一行，状态更新互不覆盖。子会话不增加行。仓库名去除 agent 前缀及前导 emoji，忽略大小写归组。
5. Expanded 与 Compact 均显示圆点和仓库名；Compact 减少间距。状态紧急的条目优先，心跳不改变排序。全部根会话均显示，超过屏幕空间时通过滚动查看。
6. Edge Bar 为贴靠当前边的极小短条，左右边为 6×30 物理像素，上下边为 30×6 物理像素。启动无会话、关闭最后一个会话或自动计时结束后仍保留短条。

## 生命周期

1. 新会话、新提醒或会话状态变化时展开。静默 shrinkSeconds（默认8秒）后收为 Compact。
2. working 或 blocked 存在时保持 Compact。所有会话均无活动，且显示期限到达后收为 Edge Bar；默认期限为最近一次相关变化后的 shrinkSeconds + retentionSeconds（8+30秒）；调度延迟不重置该期限。
3. 所有打开的会话均保活，包括 idle、done、error。相同状态的重复报告只刷新失联期限，不重启显示计时。
4. closed 立即移除对应会话。任意状态超过 staleSessionSeconds（默认120秒）未更新时移除该会话。移除后仍保留序号高水位，拒绝旧报告复活会话。
5. 自动收起的 Edge Bar 在新会话、状态变化或新提醒到达时展开。手动点击收起后保持短条，直到再次点击；其间状态与期限继续更新。
6. 用户点击空列表边条时可展开查看空状态，随后按显示计时收起。拖动超过系统阈值时移动窗口并吸附，不同时触发点击收起。
7. 全屏、演示、忙碌、锁屏期间按系统通知状态临时隐藏；恢复后显示当前列表或边条。

## HTTP 与 OMP

服务严格绑定 127.0.0.1，默认9876端口，保留 GET /health、POST /notify、POST /state 及16 KiB请求体上限。

/state 要求 repo、sessionId、state。状态支持 working、blocked、done、error、idle、unknown、closed；可选seq递增，重复或过旧序号忽略。app标记来源，parentSessionId标记不单独显示的子会话。

/notify 保留既有hook字段与校验。没有根会话的仓库显示临时文本提醒；有对应会话时唤醒现有列表。正文不显示，durationMs、position、persistent 不覆盖全局计时与位置。

OMP 扩展仅对 hasUI=true 且 OMPCODE!=1 的根会话工作。session_start 上报idle，所有打开状态每30秒保活。开始执行上报working；问题、审批、计划审阅期间blocked；结束为done或error，willContinue/awaitingAsyncWork时保持执行状态。切换会话先closed旧会话，再idle新会话；关闭会话发送closed并等待出站完成。FIFO队列保留状态跃迁，只合并队尾同态心跳，每会话seq递增。HTTP与网络失败可观察，通知失败不打断OMP。

## 验证

- Core：同仓库双会话状态独立；idle/done保活仍可查看；closed与超时移除；展开、收缩、自动EdgeBar、手动EdgeBar及恢复；序号高水位；临时notify；排序与超过10个同仓库会话的完整显示；四边定位与DPI所用物理尺寸。
- Server：真实loopback HTTP覆盖新状态、关闭语义、旧notify兼容和错误输入。
- OMP：事件序列、所有状态心跳、切换与关闭、异步继续、FIFO、旧报告顺序与HTTP失败警告。真实宿主加载使用隔离会话核查，禁止将手动POST冒充宿主事件。
- Windows：隔离配置运行实际exe，查看同仓库双会话列表、圆点、Compact、常驻EdgeBar、焦点和原生窗口样式。

## 范围约束

不修改Herdr或SIP；不解析OSC 7501；不增加网络访问、鉴权、WebView2、Electron、Tauri或Windows Toast主界面。其他agent继续使用现有notify hooks。没有常驻关闭按钮、悬停展开或点击跳转终端。

词汇见 [GLOSSARY.md](../../GLOSSARY.md)，窗口规则见 [ADR 0001](../../docs/adr/0001-single-floating-dock-and-auto-decay-badges.md)。
