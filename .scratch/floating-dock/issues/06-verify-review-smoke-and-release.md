# 06: 契约脚本与文档更新、Code Review、Windows 11 真机验收与 GitHub Release 发布

**What to build:** 更新仓库验证脚本（`scripts/verify-popup-ui-contract.sh` / `scripts/verify-build-contract.sh` / `scripts/smoke-win.ps1` / `scripts/package-win-x64.ps1` / `.github/workflows/build-windows.yml`）与文档（`docs/api.md`、`docs/architecture.md`、`docs/agent-integrations.md`、`AGENTS.md`）；执行双轴 Code Review 并修复发现问题；在真实 Windows 11 宿主运行构建产物做冒烟与截图视觉验收（接缝 4）；清理工作区，按小步有序提交并推送到 `origin/master`；发布自包含 Windows x64 压缩包（`.zip` / `.tar.gz`，绝不上传裸 `.exe`）到本仓库 GitHub Release。

**Blocked by:** 02, 04, 05

**Status:** resolved

- [x] 全量编译、单元测试、Bun 测试与所有契约脚本通过。
- [x] 双轴 Code Review（Standards + Spec）无未修复阻塞问题。
- [x] Windows 11 真机冒烟（`/health`、`/notify`、`/state`、截图可见性、零前台焦点变化、进程干净退出）实测通过。
- [x] 代码与文档有序 commit 并推送到 `origin/master`。
- [x] GitHub Release 已创建并附带自包含 Windows x64 压缩包资产（验证压缩包内含 `win-ntf.exe` 等完整产物，非裸 exe）。

## Answer

全量编译、86 项 .NET 单元测试、23 项 Bun 单元测试及 3 个契约脚本全部通过；双轴 Code Review 发现的问题全部修复。Windows 11 Build 26300 真机冒烟全部通过：`winNtfTookFocusCount=0`、`owner=0`、`exStyle=0x08080088`；展开态 `132x240` 自动收缩为 `74x199`；两边 96-DPI 导出图像完整无裁剪。

跨虚拟桌面验证：对本机 4 个虚拟桌面及隔离 Dock HWND 实测 owner=0、exStyle=0x08080088、IsWindowOnCurrentVirtualDesktop=True、DWMWA_CLOAKED=0（与系统跨桌面工具栏同级豁免虚拟桌面遮蔽）。

真实虚拟桌面切换测试：从 7b64abb5-0ec0-416c-b765-851d1755ad0a 切换到 ff57929e-9198-4153-b626-4101e069ef65 再恢复原桌面，隔离 Dock (HWND 6033234) 在两个虚拟桌面上均满足 visible=true、cloaked=0、WindowFromPoint/GetAncestor(GA_ROOT)=6033234（matchesDock=true）。
