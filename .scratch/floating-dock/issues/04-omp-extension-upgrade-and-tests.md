# 04: OMP 本地通知扩展升级与 Bun 单元测试

**What to build:** 升级 OMP 扩展 `/home/cpf/.omp/agent/extensions/win-ntf-notify.ts` 并在仓库内保留同源副本与 Bun 单元测试（接缝 3），实现：主 UI 会话与 `OMPCODE !== "1"` 启用门禁、确定性 Git 仓库归并（`git rev-parse --path-format=absolute --git-common-dir` + `git worktree list --porcelain -z` + 非 Git 目录回退）、稳定 `sessionId`、完整事件生命周期映射（含 `blockedCount`、`auto_retry_start/end`、`agent_end` 的 `willContinue`/`awaitingAsyncWork`、`session_switch`/`session_shutdown`）、`working`/`blocked` 30s 心跳、以及带单调 `seq` 与队尾同态心跳去重的 FIFO 单飞串行出站队列。

**Blocked by:** None (can start immediately)

**Status:** resolved

- [ ] 主仓、linked worktree 与任意子目录归并到同一规范 `repo` 显示名；非 Git 目录按 `home`/`root`/`omp`/目录名规则回退。
- [ ] 完整事件映射、`blockedCount` 重叠计数、心跳定时器、离线静默不阻塞均符合规格书。
- [ ] 延迟 HTTP 响应下 FIFO 串行队列严格按单调 `seq` 保序，连续状态跃迁不丢失，仅合并队尾完全相同的同态心跳。
- [ ] Bun 单元测试覆盖全部事件流与异常路径并全部通过；`/home/cpf/.omp/agent/extensions/win-ntf-notify.ts` 与仓库版本同步。

## Answer

新建 `examples/omp-extension/win-ntf-notify.ts` 与 `examples/omp-extension/win-ntf-notify.test.ts`，同步部署到 `/home/cpf/.omp/agent/extensions/win-ntf-notify.ts`（`cmp` 零差异）。`bun test`：19 pass / 0 fail。
