# 03: Windows 11 Build 26300 跨虚拟桌面与无焦点拖拽真机 Spike

**What to build:** 在真实 Windows 11 Build 26300 宿主上运行受控微型 WPF/Win32 实验，给出两项 WPF 窗口关键交互的实测可执行结论并记录到 `.scratch/floating-dock/probes/win11-interactive-spike.md`：
1. 无隐式 owner（`ShowInTaskbar=true` 移除任务栏或原生 `CreateWindowEx` / 清除 `GWLP_HWNDPARENT` + `WS_EX_TOOLWINDOW`）与 `IVirtualDesktopManager` 在本机上的 `GetWindowDesktopId` 与跨虚拟桌面跟随机制可行性；
2. `WM_MOUSEACTIVATE -> MA_NOACTIVATE` + 左键拖动阈值判断 + 拖动中轮询 `GetCursorPos`/`GetAsyncKeyState(VK_LBUTTON)` + `SetWindowPos(SWP_NOACTIVATE)` 方案的零焦点验证与坐标更新表现。

**Blocked by:** None (can start immediately)

**Status:** resolved

- [ ] 在真实 Windows 11 宿主执行探针并记录结构化观测数据到 `.scratch/floating-dock/probes/win11-interactive-spike.md`。
- [ ] 明确无焦点拖拽方案（含 `WM_MOUSEACTIVATE` 与 `SetWindowPos(SWP_NOACTIVATE)`）是否保持 `GetForegroundWindow()` 零变化以及拖动循环退出的可靠性。
- [ ] 明确去掉 WPF 隐式 owner 后 `GetWindowDesktopId` 是否返回非零 GUID，给出本机可行的跨虚拟桌面策略及任何 Windows 11 公开 API 的边界限制。
- [ ] 探针执行后彻底清理所有临时构建目录与进程，不改动仓库源码。

## Answer

推荐窗口创建配置 B：`ShowInTaskbar=true` + `ShowActivated=false` + `WindowStyle=None` + `AllowsTransparency=true` + `ResizeMode=NoResize`，并在 `SourceInitialized` 中设置 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`、清除 `WS_EX_APPWINDOW`；实测 `owner=0`。

拖拽机械性测试中，10 步跨负 X 副屏及 4 尺寸切换全部精确，前台焦点 0 变化。公开 `IVirtualDesktopManager` 在 Windows 11 Build 26300 上对 TOOLWINDOW 返回 `0x8002802B` + `GUID_NULL`。详细数据见 `.scratch/floating-dock/probes/win11-interactive-spike.md`。

后续对本机 4 个虚拟桌面与全部可见 WS_EX_TOOLWINDOW 顶层窗口的 DWMWA_CLOAKED(14) 枚举进一步证实：归属单一虚拟桌面的窗口在非当前桌面被设为 DWMWA_CLOAKED=2，而配置 B（owner=0 + WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE）不被绑定到单一桌面（0x8002802B），与系统 Shell_TrayWnd / NVIDIA Overlay 同级保持 IsWindowOnCurrentVirtualDesktop=True 且 DWMWA_CLOAKED=0，天然跨所有虚拟桌面可见。
