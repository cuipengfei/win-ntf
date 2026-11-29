# 01: WinNtf.Core Floating Dock 状态机、配置与四边吸附定位

**What to build:** 在 `WinNtf.Core` 中构建零 WPF 依赖的 **Floating Dock** 核心领域逻辑：扩展 `AppConfig`（`dockAnchor`、`shrinkSeconds`、`retentionSeconds`、`staleSessionSeconds`、`repoOverrides` 及向后兼容默认值与校验）、仓库名规范化与 FNV-1a 确定性图标/色板映射器、可注入时钟驱动的 `DockStateStore`（含独立事件到期、红点 `-1`、`Expanded`/`Compact`/`EdgeBar`/`Hidden`、多会话优先级与子任务、`seq` 保序、`working`/`blocked` 保留与失联回收、未知会话首条 `blocked` 触发 `+1`、`error`/`blocked` 置顶排序、`maxVisible` + `overflowCount`、`DismissAll`），以及 Per-Monitor V2 物理像素四边吸附与多屏归一化定位计算器。本 ticket 保持既有公共契约编译通过（expand 阶段），为后续 Server 与 App 切换铺路。

**Blocked by:** None (can start immediately)

**Status:** resolved

- [ ] 仓库名规范化剥离前导 emoji 及 `oc:`/`cc:`/`cx:`/`omp:` 前缀并做大小写不敏感归并，FNV-1a 确定性映射固定图标索引与色板并支持 `repoOverrides` 覆盖。
- [ ] `DockStateStore` 在可注入时钟下准确驱动每条提醒独立过期（`shrinkSeconds + retentionSeconds`）、逐条 `-1`、新提醒不延长旧提醒寿命、`Expanded` → `Compact` → `Hidden`、`EdgeBar` 折叠期间计时继续直至自动隐藏。
- [ ] `working`/`blocked` 会话在红点归零后保留 **Repo Owner** 图标；超过 `staleSessionSeconds` 回收为 `idle`；`seq <= lastSeq` 迟到包被丢弃；未知 `(repo, sessionId)` 首条 `blocked` 触发红点 `+1`，后续同态心跳只刷新时间戳；子任务不触发红点。
- [ ] `error`/`blocked` 仓库排序置顶，同级按最近活跃倒序；活跃仓库超出 `maxVisible` 时返回前 `maxVisible` 项与准确 `overflowCount`，过期后自动递补。
- [ ] 四边吸附定位器在物理像素 `rcWork`（含负坐标副屏）下计算最近吸附边、左右纵向/上下横向联动、0.0–1.0 沿边比例归一化与拓扑变化夹紧 0px 越界。
- [ ] `AppConfig` 与 `AppConfigStore` 兼容缺失新字段的旧版 `config.json`，新字段往返持久化正常，非法秒数被 `Validate()` 拒绝。
- [ ] 所有行为在 `tests/WinNtf.Core.Tests` 中以 TDD 覆盖并通过 `make build && make test`。

## Answer

Core 状态机（`DockStateStore`）、配置扩展（`AppConfig`）、规范化与 FNV-1a 视觉映射器、四边吸附多屏物理像素定位器（`DockPositionCalculator`）已完成。74/74 测试全通过，`make build` 0 警告。
