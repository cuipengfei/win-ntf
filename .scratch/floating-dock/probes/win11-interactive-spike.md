# Ticket 03：无 owner 虚拟桌面与无焦点拖拽机械性实测

## 裁决与 Ticket 05 建议

**无焦点移动/缩放的机械链路通过；去掉 WPF 隐式 owner 后，公开 VirtualDesktopManager 仍未取得可用的窗口桌面 GUID。三种配置都不能作为已验证的跨虚拟桌面跟随路线。**

Ticket 05 的窗口创建建议采用 **B**：`ShowInTaskbar=true`（避免 WPF 隐式 owner），`ShowActivated=false`、`WindowStyle=None`、`AllowsTransparency=true`、`ResizeMode=NoResize`、`MinWidth=MinHeight=0`；在 `SourceInitialized` 添加 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，**清除 `WS_EX_APPWINDOW`**，装上 `WM_MOUSEACTIVATE -> MA_NOACTIVATE(3)` hook。保持 `Owner` 未设置，不再切换 `ShowInTaskbar`。本机实际 owner 为 0，显示后 exStyle `0x08080080`，三项样式读回正确；不需要 C 的事后拆 owner 操作。

- **虚拟桌面策略：No-Go（针对“公开 VDM 自动跟随已可用”的结论）。** 不可把 `IsWindowOnCurrentVirtualDesktop=true` 或 `MoveWindowToDesktop=S_OK` 当作已识别/已迁移/所有桌面固定的证据。B/C 的 `GetWindowDesktopId` 均为 `0x8002802B + GUID_NULL`，即使 Move 返回 S_OK，之后仍然失败。当前前台窗口确实有非零 GUID，但这不足以补全 Dock 的桌面归属。Ticket 05 不应上线“轮询 IsWindowOnCurrentVirtualDesktop + 前台 GUID + MoveWindowToDesktop”作为已验证的跟随保证；规格/ADR 要求跨桌面可见仍须另有实证路线，不能静默降级为仅当前桌面可见。
- **拖拽方式：**[INFERENCE] 用自有窗口的实际左键按下建立待拖状态，超过拖动阈值才进入跟踪；跟踪期间用 UI `DispatcherTimer(16ms)` 读取屏幕 `GetCursorPos`、按钮高位，按屏幕物理坐标及按下偏移更新窗口。位置使用 `SetWindowPos(hwnd, HWND_TOPMOST, x,y,0,0, SWP_NOACTIVATE | SWP_NOSIZE)`；形态切换使用无 `SWP_NOSIZE` 的 `SWP_NOACTIVATE`。松开/读取失败/窗口销毁即停止，未达到阈值的手势才按单击处理。不使用 `DragMove`、激活 API，也不依赖后台 WPF 捕获能持续收到跨进程事件。**本次已验证这些 API 的机械性和“按钮已经松开”退出分支，不是实际按下→拖动→松开的完整手势验收。**
- **坐标与频率：** PMv2 manifest + 物理像素窗口矩形；WPF 内容尺寸如使用 DIP，应按 `GetDpiForWindow/96` 换算。实际 UI 相邻帧间隔是 16–33ms，后台是 16–31ms；`16ms` 是设定间隔，不是硬实时承诺。

## 调查范围与安全边界

已先读 Ticket 03、`GLOSSARY.md`、ADR 0001，以及 `win11-probe-results.md` 中原始初测/补测 JSON（包括其完整长行）、WPF/COM 实现和 PowerShell harness；旧报告仅作线索，不冒充本次结果。旧报告 owner 混杂项在本次被直接拆开验证。

本次只有一次 publish、一次真实 Windows 运行。Win11 `10.0.26300.0`、`.NET 8.0.34`、PMv2=true，进程 PID 504；Windows 进程时长 2154ms，应用末尾 1933ms。framework-dependent，无安装/下载 Windows Runtime。所有源码/bin/obj/publish/log 位于 WSL `/tmp/win-ntf-interactive-spike` 和 Windows `%TEMP%\win-ntf-interactive-spike`；唯一仓库写入是本文。

- PowerShell 以 `CreateNoWindow=true` 启动自有探针，所有窗口 `ShowActivated=false` + NOACTIVATE；移动实验只改变探针自己的 z-order。
- 不切换桌面，不移动任何外部窗口，不发送真实/注入鼠标事件，不移动指针，不读取窗口标题/用户内容、不截屏，不调用 `SetForegroundWindow`、`SetActiveWindow`、`DragMove`。
- 只向自有 HWND 发送一次**合成非输入** `WM_MOUSEACTIVATE` 消息验证 hook 返回值，不发送 `WM_LBUTTONDOWN/UP`；不将此等同真实点击。
- 每阶段检查前台和探针矩形周围40px的真实指针位置；发生变化则退出，不试图“恢复”用户前台。10秒应用 watchdog、11秒宿主上限；本次均未触发。
- `GetForegroundWindow` 59 个阶段采样全部为 `0x700760`；另有20个输入帧内检查、17个移动/缩放结果内检查。注册全局 `EVENT_SYSTEM_FOREGROUND`（out-of-context、不跳过自进程），运行期回调 **0**；自有窗口 `WM_SETFOCUS`/非零 `WM_ACTIVATE`/激活 `WM_ACTIVATEAPP` 记录 **0**。末尾 `GetCapture=0`，三个窗口关闭，hook 成功移除。结论限定于这一受控运行；不是对未执行真实手势的普遍保证。

## 结构化验收清单

验收引用：`03-win11-interactive-spike.md` 条目1（真实宿主观测）、条目2（无焦点拖拽/退出）、条目3（owner/桌面 GUID/公开 API 边界）、条目4（彻底清理）；同时对应本次任务 Target/Change/Acceptance。

所有 PASS 的非空持久产物路径均为 `.scratch/floating-dock/probes/win11-interactive-spike.md`，具体区块/JSON 字段如下。原始临时文件已按要求删除，不把不存在的 `/tmp` 文件当作交付产物。

| ID / 验收引用 | 目标表面与调用 | 实际观测 | 判定 | 持久产物引用（本文区块/字段） |
|---|---|---|---|---|
| HOST-01 / 条目1 | Win11 实际 exe，PowerShell 无控制台启动 | 26300 / .NET 8.0.34 / PMv2；退出0、stderr空 | PASS | 原始实机 JSON `environment`、宿主清理 JSON、断言日志 |
| OWNER-01 / 条目3 | A/B/C WPF SourceInitialized、Show 后 GetWindow/GWL_EXSTYLE | A 非零 owner；B/C owner=0；三者 `0x08080080` 且无 APPWINDOW | PASS | 原始实机 JSON `variants[].sourceInitialized/afterShow` |
| VDM-A / 条目3 | A 自有 HWND，公开 COM 三方法 | Get=S_OK+GUID_NULL；Move=S_OK 后仍 GUID_NULL；未获得可用 GUID | FAIL（作为跟随候选） | 原始实机 JSON `variants[0]` |
| VDM-B / 条目3 | B 无 owner 自有 HWND，公开 COM 三方法 | Get=`0x8002802B`+GUID_NULL；Move=S_OK 后仍同样失败 | FAIL（作为跟随候选） | 原始实机 JSON `variants[1]` |
| VDM-C / 条目3 | C SourceInitialized 拆 owner 后同样查询/移动 | owner=0；Get=`0x8002802B`+GUID_NULL；Move后不变 | FAIL（作为跟随候选） | 原始实机 JSON `variants[2]` |
| FOCUS-01 / 条目1、2 | GetForegroundWindow + 全局前台事件 hook + 自有激活消息 | 全程采样一致，前台事件0，自有激活消息0，末尾无捕获 | PASS | 原始实机 JSON `focusSamples/foregroundEvents/windowMessages/end` |
| MA-01 / 条目2 | 对自有 B HWND 发送一次合成 WM_MOUSEACTIVATE | 返回3，hook计数1，前台未变 | PASS（仅合成消息） | 原始实机 JSON `mouseActivateProbe` |
| POLL-UI / 条目2 | DispatcherTimer设16ms，GetCursorPos/GetAsyncKeyState连续10帧 | 10/10 Cursor成功，error=0，无异常，前台不变 | PASS（读取机械性） | 原始实机 JSON `uiPollingFrames` |
| POLL-BG / 条目2 | Task.Run 后台，16ms延时，同样读取10帧 | 10/10 Cursor成功，error=0，无异常，前台不变 | PASS（读取机械性） | 原始实机 JSON `backgroundPollingFrames` |
| MOVE-10 / 条目2 | B HWND_TOPMOST + SWP_NOACTIVATE\|SWP_NOSIZE，10步 | 正屏→负X副屏→正屏；即时/32ms后矩形每步精确、前台不变 | PASS | 原始实机 JSON `trajectory` |
| SIZE-04 / 条目2 | B HWND_TOPMOST + SWP_NOACTIVATE，7次尺寸变换 | 240×180↔64×180↔6×30↔30×6，物理像素全部精确 | PASS | 原始实机 JSON `sizes` |
| EXIT-UP / 条目2 | 按钮高位已清除的真实 GetAsyncKeyState，进入有移动分支的受限跟踪循环 | 第1次读即退出，0次SetWindowPos，矩形前后相同 | PASS（已松开分支） | 原始实机 JSON `buttonUpExit` |
| DEAD-HWND / 条目2、3反例 | 关闭自有 C 后调用 GetWindowRect/SetWindowPos 和 COM 查询 | 原生两调用均false/error1400；COM OnCurrent竟仍S_OK/true，Get失败 | PASS（原生拒绝销毁窗口）；COM判断不可单用 | 原始实机 JSON `closedWindowBoundary` |
| DESKTOP-X / 条目3端到端 | 真实用户桌面切换、跨两个桌面的迁移/固定 | 未执行；本次禁止切换桌面，且三个候选均缺可用GUID | BLOCKED / 未验证 | 公开 API 边界与本表 |
| GESTURE-X / 条目2端到端 | 真实按下、阈值、跨进程指针路由、松开 | 未执行；禁止干扰用户鼠标；本次只有机械性轨迹及已松开分支 | BLOCKED / 未验证 | 原始实机 JSON `realMouseEventsSent=false`、`realPressOrReleaseTested=false` |
| CLEAN-01 / 条目4 | 宿主finally清理、独立Get-Process/Test-Path、WSL删除 | Windows探针进程0；两侧临时目录不存在 | PASS | 宿主清理 JSON、最终清理 JSON |

上述 VDM 的 FAIL 是实验发现，不是探针崩溃；本次信息采集和清理完成，不能把负面结果改写为“跟随成功”。

## A/B/C 虚拟桌面矩阵

CLSID `{AA509086-5CA9-4C25-8F95-589D3C07B48A}`、IID `{A5CD92FF-29BE-454C-8D04-D82879FB3F1B}`，IUnknown vtable 顺序为 IsWindowOnCurrentVirtualDesktop / GetWindowDesktopId / MoveWindowToDesktop，均 PreserveSig；CoCreateInstance=S_OK。

| 配置 | HWND | Source前owner→设置后→Show后owner | Show后exStyle | IsOnCurrent HR/值 | GetDesktopId HR/GUID非零 | Move HR / 后查结果 / 匹配目标 |
|---|---|---|---|---|---|---|
| A：ShowInTaskbar=false | `0x10B02F0` | `0x8A0370`→`0x8A0370`→`0x8A0370` | `0x08080080` | S_OK / true | S_OK / false | S_OK / GUID_NULL / false |
| B：ShowInTaskbar=true，原生工具/无激活样式 | `0xDF0D9C` | 0→0→0 | `0x08080080` | S_OK / true | `0x8002802B` / false | S_OK / 同HRESULT+GUID_NULL / false |
| C：ShowInTaskbar=false，清GWLP_HWNDPARENT | `0x410E78` | `0x2C0EB8`→0→0 | `0x08080080` | S_OK / true | `0x8002802B` / false | S_OK / 同HRESULT+GUID_NULL / false |
| 前台（仅查询，从不移动） | `0x700760` | 0 | `0x00200100` | S_OK / true | S_OK / true | 不适用 |

SourceInitialized 后用 `SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE` 刷新样式。A/C原始exStyle=`0x00080000`；B原始=`0x000C0000`含APPWINDOW，实测清除此位后到Show后仍未被WPF加回。

C 的 SetWindowLongPtr 返回非零旧owner `0x2C0EB8`，紧接读出的 lastError=1400，**原样记录，不据此把实际清owner说成失败**。返回值是非零旧值，Win32 的 last-error 失败判定用于零返回歧义；实际读回0及Show后0才是本实验的 owner 证据。该附带错误值不构成选择 C 的理由，B 不需要此操作。

目标 GUID 是经 IsOnCurrent=true、Get成功且非零确认的当前前台窗口 GUID。仅对同进程自有三个窗口调用 Move。目标就是当前桌面，**即使某窗口之后匹配目标，也仍不能据此宣称跨不同桌面迁移通过**；这里三个窗口实际都不匹配。

### 公开 API 的客观边界

**事实：** 无 owner 并不足以让本机这类无激活工具窗口获得可用桌面 GUID；IsOnCurrent 在已销毁 HWND 上仍返回 S_OK/true，不能当作有效句柄或桌面归属证明。GetDesktopId 是 top-level window 归属查询；它没有自动转换到“当前桌面 ID”的含义。

**文档契约：**公开 IVirtualDesktopManager 只有三个方法，没有“当前桌面 ID”直取、桌面枚举/切换事件、pin-all-desktops 接口。应用不应自动切换用户桌面；Move 的成功码不能替代归属复查。`WS_EX_TOOLWINDOW` 的契约是不进入任务栏/Alt-Tab，**不是**“固定所有虚拟桌面”。本次仅实测样式读回，不打开Alt-Tab、不操作任务栏进行视觉验收。

**未知：** 本机为何对无 owner 工具窗口返回此 HRESULT，是否与Shell窗口登记/工具样式有关，没有做普通可激活主窗口或内部Shell实现的因果对照。不能推断所有 unowned 窗口、所有 Windows 版本、所有公开API路线都不可能，也不能凭这个未知造一个未经验证的隐藏owner/内部COM/pin替代。

## 拖拽机械性明细

主屏 `(0,0)–(3440,1440)`，负X副屏 `(-2560,0)–(0,1440)`；work底边都1380。实际窗口DPI全为120，没有异DPI对照。指针两线程读取都是 `(-1657,615)`，没有操纵真实指针。

10步轨迹 Y=24、窗口240×180，X依次：`3160, 100, -100, -2536, -2512, -100, 100, 3112, 3136, 3160`。每步 `HWND_TOPMOST`、flags=`0x0011`，`GetWindowRect` 即时与32ms后的 left/top/width/height均与请求精确一致，SetWindowPos成功/error0，IsActive=false。

尺寸顺序 `240×180→64×180→6×30→30×6→6×30→64×180→240×180`，flags=`0x0010`，在(3160,24)全部精确，证明“NoResize + layered”不把Edge Bar宽度钳成16px。没有为6px尺寸增加min-track覆盖hook。

UI首帧 `GetAsyncKeyState(VK_LBUTTON)=1`，而 `leftButtonDown=false`；随后0。**必须看高位，不看低位**；低位不是“此刻仍按下”。GetAsyncKeyState 的0也可能表示访问失败/不在活动输入桌面，API没有独立成功码；因此这里只能判定调用无异常及读到清除高位，不能把全部0包装成“已实测真按下与松开”或全部访问条件均正常。官方文档说明VK_LBUTTON是物理左键；本机SM_SWAPBUTTON=false，交换按钮映射场景未测。

## 实际执行命令与日志

```bash
# 前置：目标临时路径无预存内容、报告目标为新文件；powershell.exe/dotnet/wslpath已解析。
# 程序、项目、manifest、harness、断言文件见末尾；恢复到指定WSL临时目录后执行。
set -o pipefail
dotnet publish /tmp/win-ntf-interactive-spike/Probe.csproj -c Release -r win-x64 --self-contained false -o /tmp/win-ntf-interactive-spike/publish -v minimal 2>&1 | tee /tmp/win-ntf-interactive-spike/publish.log
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File '\\wsl.localhost\Ubuntu\tmp\win-ntf-interactive-spike\run.ps1' 2>&1 | tee /tmp/win-ntf-interactive-spike/harness.log
python3 /tmp/win-ntf-interactive-spike/verify.py 2>&1 | tee /tmp/win-ntf-interactive-spike/assertions.log
```

publish退出0（3.22s），Windows harness退出0（2.69s），python3断言退出0。原始 JSON 与stdout解析内容完全相同、stderr为空。

一次最初的publish包装命令因工具禁止`cat`被拦截，没有运行构建；移除`cat`后才执行以上一次publish。辅助断言首次用`python`命令，因本机只有`python3`而退出127（`bash: line 1: python: command not found`），随后只改解释器执行断言，**没有重跑Windows探针**。

### publish 日志

```text
  Determining projects to restore...
  Restored /tmp/win-ntf-interactive-spike/Probe.csproj (in 80 ms).
  Probe -> /tmp/win-ntf-interactive-spike/bin/Release/net8.0-windows/win-x64/WinNtfInteractiveSpike.dll
  Probe -> /tmp/win-ntf-interactive-spike/publish/
```

### 断言日志

```text
VARIANT A OWNER 0x8A0370 NONZERO_GUID False MOVE_MATCH False
VARIANT B OWNER 0x0 NONZERO_GUID False MOVE_MATCH False
VARIANT C OWNER 0x0 NONZERO_GUID False MOVE_MATCH False
EVIDENCE_ASSERTIONS_PASS focus_samples=59 foreground_events=0 ui_frames=10 background_frames=10 moves=10 sizes=7
```

## 原始实机 JSON

下列保留全部原始值和全部帧/焦点观测，仅重排JSON空白。原始 `observations.json` 文件SHA-256：`2917ea7f94d8ee4feeef09b1c23335efc45bc3c7768dc915da89057d0176c41b`；下列紧凑排版不是原始字节文件，解析语义一致。

```json
{
  "environment": {"utc":"2026-11-29T15:51:20.1339115Z","windowsVersion":"10.0.26300.0","runtime":".NET 8.0.34","processId":504,"foregroundBefore":"0x700760","perMonitorV2":true,"foregroundEventHookInstalled":true,"swappedMouseButtons":false},
  "monitors": [{"device":"\\\\.\\DISPLAY2","primary":true,"monitor":{"left":0,"top":0,"right":3440,"bottom":1440,"width":3440,"height":1440},"work":{"left":0,"top":0,"right":3440,"bottom":1380,"width":3440,"height":1380}},{"device":"\\\\.\\DISPLAY1","primary":false,"monitor":{"left":-2560,"top":0,"right":0,"bottom":1440,"width":2560,"height":1440},"work":{"left":-2560,"top":0,"right":0,"bottom":1380,"width":2560,"height":1380}}],
  "createInstanceHr": "0x00000000",
  "foregroundQuery": {"hwnd":"0x700760","owner":"0x0","exStyle":"0x00200100","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopId":"7b64abb5-0ec0-416c-b765-851d1755ad0a","desktopIdNonZero":true},
  "moveTargetAvailable": true,
  "variants": [{"variant":"A","wpfShowInTaskbar":false,"sourceInitialized":{"ownerBefore":"0x8A0370","exStyleBefore":"0x00080000","stylePrevious":"0x80000","styleLastError":0,"ownerClearAttempted":false,"previousOwner":null,"ownerClearLastError":null,"ownerAfter":"0x8A0370","exStyleAfter":"0x08080080","frameChanged":true},"afterShow":{"hwnd":"0x10B02F0","owner":"0x8A0370","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"move":{"hr":"0x00000000","targetDesktopId":"7b64abb5-0ec0-416c-b765-851d1755ad0a","after":{"hwnd":"0x10B02F0","owner":"0x8A0370","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"desktopIdMatchesTarget":false},"isActive":false,"showActivated":false,"resizeMode":"NoResize","allowsTransparency":true,"windowStyle":"None"},{"variant":"B","wpfShowInTaskbar":true,"sourceInitialized":{"ownerBefore":"0x0","exStyleBefore":"0x000C0000","stylePrevious":"0xC0000","styleLastError":0,"ownerClearAttempted":false,"previousOwner":null,"ownerClearLastError":null,"ownerAfter":"0x0","exStyleAfter":"0x08080080","frameChanged":true},"afterShow":{"hwnd":"0xDF0D9C","owner":"0x0","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x8002802B","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"move":{"hr":"0x00000000","targetDesktopId":"7b64abb5-0ec0-416c-b765-851d1755ad0a","after":{"hwnd":"0xDF0D9C","owner":"0x0","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x8002802B","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"desktopIdMatchesTarget":false},"isActive":false,"showActivated":false,"resizeMode":"NoResize","allowsTransparency":true,"windowStyle":"None"},{"variant":"C","wpfShowInTaskbar":false,"sourceInitialized":{"ownerBefore":"0x2C0EB8","exStyleBefore":"0x00080000","stylePrevious":"0x80000","styleLastError":0,"ownerClearAttempted":true,"previousOwner":"0x2C0EB8","ownerClearLastError":1400,"ownerAfter":"0x0","exStyleAfter":"0x08080080","frameChanged":true},"afterShow":{"hwnd":"0x410E78","owner":"0x0","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x8002802B","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"move":{"hr":"0x00000000","targetDesktopId":"7b64abb5-0ec0-416c-b765-851d1755ad0a","after":{"hwnd":"0x410E78","owner":"0x0","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x8002802B","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false},"desktopIdMatchesTarget":false},"isActive":false,"showActivated":false,"resizeMode":"NoResize","allowsTransparency":true,"windowStyle":"None"}],
  "mouseActivateProbe": {"syntheticNonInputMessage":true,"realMouseEventsSent":false,"response":3,"expected":3,"receivedCount":1},
  "uiPollingFrames": [{"frame":0,"elapsedMs":930,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":1,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":1,"elapsedMs":953,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":2,"elapsedMs":986,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":3,"elapsedMs":1017,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":4,"elapsedMs":1037,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":5,"elapsedMs":1053,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":6,"elapsedMs":1071,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":7,"elapsedMs":1104,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":8,"elapsedMs":1121,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":9,"elapsedMs":1150,"threadId":1,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true}],
  "backgroundPollingFrames": [{"frame":0,"elapsedMs":930,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":1,"elapsedMs":953,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":2,"elapsedMs":970,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":3,"elapsedMs":1001,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":4,"elapsedMs":1020,"threadId":9,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":5,"elapsedMs":1037,"threadId":9,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":6,"elapsedMs":1053,"threadId":9,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":7,"elapsedMs":1071,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":8,"elapsedMs":1087,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true},{"frame":9,"elapsedMs":1103,"threadId":7,"cursorOk":true,"cursorError":0,"cursor":{"x":-1657,"y":615},"buttonState":0,"leftButtonDown":false,"foregroundUnchanged":true}],
  "trajectory": [{"stage":"move:0","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":3160,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"settled":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:1","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":100,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":100,"top":24,"right":340,"bottom":204,"width":240,"height":180},"settled":{"left":100,"top":24,"right":340,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:2","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":-100,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":-100,"top":24,"right":140,"bottom":204,"width":240,"height":180},"settled":{"left":-100,"top":24,"right":140,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:3","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":-2536,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":-2536,"top":24,"right":-2296,"bottom":204,"width":240,"height":180},"settled":{"left":-2536,"top":24,"right":-2296,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:4","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":-2512,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":-2512,"top":24,"right":-2272,"bottom":204,"width":240,"height":180},"settled":{"left":-2512,"top":24,"right":-2272,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:5","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":-100,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":-100,"top":24,"right":140,"bottom":204,"width":240,"height":180},"settled":{"left":-100,"top":24,"right":140,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:6","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":100,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":100,"top":24,"right":340,"bottom":204,"width":240,"height":180},"settled":{"left":100,"top":24,"right":340,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:7","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":3112,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3112,"top":24,"right":3352,"bottom":204,"width":240,"height":180},"settled":{"left":3112,"top":24,"right":3352,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:8","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":3136,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3136,"top":24,"right":3376,"bottom":204,"width":240,"height":180},"settled":{"left":3136,"top":24,"right":3376,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"move:9","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0011","requested":{"x":3160,"y":24,"width":0,"height":0},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"settled":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true}],
  "sizes": [{"stage":"size:240x180","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":240,"height":180},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"settled":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:64x180","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":64,"height":180},"expectedWidth":64,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3224,"bottom":204,"width":64,"height":180},"settled":{"left":3160,"top":24,"right":3224,"bottom":204,"width":64,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:6x30","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":6,"height":30},"expectedWidth":6,"expectedHeight":30,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3166,"bottom":54,"width":6,"height":30},"settled":{"left":3160,"top":24,"right":3166,"bottom":54,"width":6,"height":30},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:30x6","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":30,"height":6},"expectedWidth":30,"expectedHeight":6,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3190,"bottom":30,"width":30,"height":6},"settled":{"left":3160,"top":24,"right":3190,"bottom":30,"width":30,"height":6},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:6x30","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":6,"height":30},"expectedWidth":6,"expectedHeight":30,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3166,"bottom":54,"width":6,"height":30},"settled":{"left":3160,"top":24,"right":3166,"bottom":54,"width":6,"height":30},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:64x180","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":64,"height":180},"expectedWidth":64,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3224,"bottom":204,"width":64,"height":180},"settled":{"left":3160,"top":24,"right":3224,"bottom":204,"width":64,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true},{"stage":"size:240x180","hwnd":"0xDF0D9C","insertAfter":"HWND_TOPMOST(-1)","flags":"0x0010","requested":{"x":3160,"y":24,"width":240,"height":180},"expectedWidth":240,"expectedHeight":180,"setWindowPos":true,"win32Error":0,"immediate":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"settled":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"exact":true,"dpi":120,"isActive":false,"foregroundUnchanged":true}],
  "buttonUpExit": {"iterations":1,"moveCalls":0,"buttonState":0,"exitedBecauseButtonUp":true,"before":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"after":{"left":3160,"top":24,"right":3400,"bottom":204,"width":240,"height":180},"realPressOrReleaseTested":false},
  "closedWindowBoundary": {"hwnd":"0x410E78","isWindow":false,"getWindowRect":false,"getWindowRectError":1400,"setWindowPos":false,"setWindowPosError":1400,"desktopQuery":{"hwnd":"0x410E78","owner":"0x0","exStyle":"0x00000000","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x8002802B","desktopId":"00000000-0000-0000-0000-000000000000","desktopIdNonZero":false}},
  "completed": true,
  "focusSamples": [{"stage":"start","hwnd":"0x700760","unchanged":true,"elapsedMs":93},{"stage":"A:before-create","hwnd":"0x700760","unchanged":true,"elapsedMs":109},{"stage":"A:shown","hwnd":"0x700760","unchanged":true,"elapsedMs":571},{"stage":"A:after-move","hwnd":"0x700760","unchanged":true,"elapsedMs":619},{"stage":"B:before-create","hwnd":"0x700760","unchanged":true,"elapsedMs":621},{"stage":"B:shown","hwnd":"0x700760","unchanged":true,"elapsedMs":712},{"stage":"B:after-move","hwnd":"0x700760","unchanged":true,"elapsedMs":753},{"stage":"C:before-create","hwnd":"0x700760","unchanged":true,"elapsedMs":754},{"stage":"C:shown","hwnd":"0x700760","unchanged":true,"elapsedMs":854},{"stage":"C:after-move","hwnd":"0x700760","unchanged":true,"elapsedMs":899},{"stage":"B:mouseactivate-before","hwnd":"0x700760","unchanged":true,"elapsedMs":901},{"stage":"B:mouseactivate-after","hwnd":"0x700760","unchanged":true,"elapsedMs":902},{"stage":"ui-poll:0","hwnd":"0x700760","unchanged":true,"elapsedMs":930},{"stage":"ui-poll:1","hwnd":"0x700760","unchanged":true,"elapsedMs":953},{"stage":"ui-poll:2","hwnd":"0x700760","unchanged":true,"elapsedMs":986},{"stage":"ui-poll:3","hwnd":"0x700760","unchanged":true,"elapsedMs":1017},{"stage":"ui-poll:4","hwnd":"0x700760","unchanged":true,"elapsedMs":1037},{"stage":"ui-poll:5","hwnd":"0x700760","unchanged":true,"elapsedMs":1053},{"stage":"ui-poll:6","hwnd":"0x700760","unchanged":true,"elapsedMs":1071},{"stage":"ui-poll:7","hwnd":"0x700760","unchanged":true,"elapsedMs":1104},{"stage":"ui-poll:8","hwnd":"0x700760","unchanged":true,"elapsedMs":1121},{"stage":"ui-poll:9","hwnd":"0x700760","unchanged":true,"elapsedMs":1150},{"stage":"polling-complete","hwnd":"0x700760","unchanged":true,"elapsedMs":1150},{"stage":"move:0:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1151},{"stage":"move:0:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1187},{"stage":"move:1:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1188},{"stage":"move:1:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1232},{"stage":"move:2:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1232},{"stage":"move:2:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1271},{"stage":"move:3:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1271},{"stage":"move:3:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1306},{"stage":"move:4:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1306},{"stage":"move:4:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1348},{"stage":"move:5:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1348},{"stage":"move:5:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1386},{"stage":"move:6:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1387},{"stage":"move:6:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1433},{"stage":"move:7:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1433},{"stage":"move:7:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1470},{"stage":"move:8:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1470},{"stage":"move:8:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1505},{"stage":"move:9:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1505},{"stage":"move:9:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1550},{"stage":"size:240x180:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1550},{"stage":"size:240x180:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1585},{"stage":"size:64x180:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1586},{"stage":"size:64x180:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1636},{"stage":"size:6x30:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1636},{"stage":"size:6x30:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1683},{"stage":"size:30x6:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1683},{"stage":"size:30x6:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1729},{"stage":"size:6x30:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1729},{"stage":"size:6x30:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1770},{"stage":"size:64x180:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1770},{"stage":"size:64x180:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1818},{"stage":"size:240x180:before","hwnd":"0x700760","unchanged":true,"elapsedMs":1818},{"stage":"size:240x180:after","hwnd":"0x700760","unchanged":true,"elapsedMs":1869},{"stage":"button-up-exit","hwnd":"0x700760","unchanged":true,"elapsedMs":1869},{"stage":"closed-window-boundary","hwnd":"0x700760","unchanged":true,"elapsedMs":1875}],
  "foregroundEvents": [],
  "windowMessages": [{"variant":"A","mouseActivateCount":0,"activationMessages":[]},{"variant":"B","mouseActivateCount":1,"activationMessages":[]},{"variant":"C","mouseActivateCount":0,"activationMessages":[]}],
  "end": {"elapsedMs":1933,"foregroundAfter":"0x700760","foregroundUnchanged":true,"windowsClosed":3,"captureAfter":"0x0"},
  "foregroundHookRemoved": true
}
```

## 宿主清理 JSON

```json
{
    "windowsBuild":  26300,
    "processId":  504,
    "exitCode":  0,
    "processElapsedMs":  2154,
    "timedOut":  false,
    "exited":  true,
    "remainingProbeProcesses":  0,
    "windowsTempDirectoryExistsAfterCleanup":  false,
    "windowsTempDirectory":  "C:\\Users\\39764\\AppData\\Local\\Temp\\win-ntf-interactive-spike",
    "copiedFromWslToWindowsTemp":  true,
    "createNoWindow":  true
}
```

## 最终清理 JSON

独立复查Windows进程/路径后删除WSL临时目录；在内存保留本文所需证据，不留下测试副本或日志文件。实际调用：

```powershell
$remaining = @(Get-Process -Name WinNtfInteractiveSpike -ErrorAction SilentlyContinue)
$destination = Join-Path $env:TEMP "win-ntf-interactive-spike"
$exists = Test-Path -LiteralPath $destination
[ordered]@{remainingProbeProcesses=$remaining.Count;windowsTempDirectoryExists=$exists;windowsTempDirectory=$destination} | ConvertTo-Json -Compress
if ($remaining.Count -ne 0 -or $exists) { exit 1 }
```

```bash
rm -rf -- /tmp/win-ntf-interactive-spike
test ! -e /tmp/win-ntf-interactive-spike
```

两命令均退出0，最终观测：

```json
{
  "remainingProbeProcesses": 0,
  "windowsTempDirectoryExists": false,
  "windowsTempDirectory": "C:\\Users\\39764\\AppData\\Local\\Temp\\win-ntf-interactive-spike",
  "wslTempDirectory": "/tmp/win-ntf-interactive-spike",
  "wslTempDirectoryExists": false
}
```

## 已读官方契约

- [IVirtualDesktopManager](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ivirtualdesktopmanager)：三个公开方法、窗口所属桌面、不要自动切换用户桌面。
- [MoveWindowToDesktop](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ivirtualdesktopmanager-movewindowtodesktop) 与 [GetWindowDesktopId](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ivirtualdesktopmanager-getwindowdesktopid)：Context7返回正文，top-level HWND、目标GUID、HRESULT契约。
- [Extended Window Styles](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles)：TOOLWINDOW的任务栏/Alt-Tab契约、NOACTIVATE、APPWINDOW、TOPMOST。
- [SetWindowPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos)：SWP_NOACTIVATE/NOSIZE、HWND_TOPMOST、样式改变后的FRAMECHANGED。
- [GetAsyncKeyState](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getasynckeystate)：高位当前按下、低位不可靠、物理鼠标按钮及失败返回0的限制。

## 一次性探针复现源码

以下是本次实际构建的完整临时文件，不是生产实现。原文件已删除；需要复现时在目标不存在且无同名进程的前提下恢复到 `/tmp/win-ntf-interactive-spike`，按上述命令执行。harness自动复制至Windows TEMP并退出后删除；最后必须删除WSL目录。无Desktop Runtime或无负X屏幕的宿主不属于本次验收环境，不把未运行包装成PASS。

### Probe.csproj

SHA-256：`f6439904b8624c4583a652d1e36af4a80c5cb1385ad096f1e4961d3a62a0a0de`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <EnableWindowsTargeting>true</EnableWindowsTargeting>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <SelfContained>false</SelfContained>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>WinNtfInteractiveSpike</AssemblyName>
  </PropertyGroup>
</Project>
```

### app.manifest

SHA-256：`20aa5570cc0bf61c1e5c4b01d758323a1ea6c56ca3da1fd78a441a4b4c325eb4`

```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="WinNtfInteractiveSpike" />
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges><requestedExecutionLevel level="asInvoker" uiAccess="false" /></requestedPrivileges></security></trustInfo>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
  </windowsSettings></application>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" /></application></compatibility>
</assembly>
```

### Program.cs

SHA-256：`9476e607444002c5e8840d4f705d937db52300947eff94b4340488bb5e64489f`

```csharp
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

static class Program
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static readonly Dictionary<string, object?> Result = new();
    static readonly List<object> FocusSamples = new();
    static readonly List<object> ForegroundEvents = new();
    static readonly List<ProbeWindow> Windows = new();
    static readonly List<MONITORINFOEX> Monitors = new();
    static readonly Native.WinEventProc ForegroundCallback = (_, evt, hwnd, obj, child, thread, time) => ForegroundEvents.Add(new { hwnd = Handle(hwnd), eventId = evt, eventTime = time, elapsedMs = Clock.ElapsedMilliseconds });
    static IntPtr Foreground;
    static int ExitCode;
    static string Handle(IntPtr h) => $"0x{h.ToInt64():X}";
    static string Hr(int h) => $"0x{unchecked((uint)h):X8}";
    static object Rect(RECT r) => new { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom, width = r.Right - r.Left, height = r.Bottom - r.Top };
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Focus(string stage)
    {
        var now = Native.GetForegroundWindow();
        FocusSamples.Add(new { stage, hwnd = Handle(now), unchanged = now == Foreground, elapsedMs = Clock.ElapsedMilliseconds });
        Check(now == Foreground && ForegroundEvents.Count == 0, "Foreground changed; abort without restoring user focus.");
        Check(Clock.ElapsedMilliseconds < 9000, "Probe time limit.");
        Check(Native.GetCursorPos(out var cursor), "GetCursorPos safety guard failed.");
        foreach (var w in Windows.Where(w => w.IsVisible))
        {
            Check(Native.GetWindowRect(w.Handle, out var r), "GetWindowRect safety guard failed.");
            Check(!Contains(r.Left - 40, r.Top - 40, r.Right - r.Left + 80, r.Bottom - r.Top + 80, cursor), "Pointer entered probe region; abort.");
        }
    }
    static bool Contains(int x, int y, int width, int height, POINT p) => p.X >= x && p.X < x + width && p.Y >= y && p.Y < y + height;
    static void Safe(int x, int y, int width, int height)
    {
        Check(Native.GetCursorPos(out var p), "GetCursorPos failed.");
        Check(!Contains(x - 40, y - 40, width + 80, height + 80, p), "Requested rectangle too close to user pointer.");
    }
    [STAThread]
    static int Main(string[] args)
    {
        Foreground = Native.GetForegroundWindow();
        using var watchdog = new System.Threading.Timer(_ => Environment.Exit(124), null, 10000, Timeout.Infinite);
        var hook = Native.SetWinEventHook(3, 3, IntPtr.Zero, ForegroundCallback, 0, 0, 0);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Result["environment"] = new { utc = DateTime.UtcNow.ToString("O"), windowsVersion = Environment.OSVersion.Version.ToString(), runtime = RuntimeInformation.FrameworkDescription, processId = Environment.ProcessId, foregroundBefore = Handle(Foreground), perMonitorV2 = Native.AreDpiAwarenessContextsEqual(Native.GetThreadDpiAwarenessContext(), new IntPtr(-4)), foregroundEventHookInstalled = hook != IntPtr.Zero, swappedMouseButtons = Native.GetSystemMetrics(23) != 0 };
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            try { Check(hook != IntPtr.Zero, "SetWinEventHook failed."); await Run(); Result["completed"] = true; }
            catch (Exception ex) { Result["completed"] = false; Result["error"] = ex.ToString(); ExitCode = 1; }
            finally
            {
                foreach (var w in Windows.Where(w => !w.ClosedAlready)) w.Close();
                await Task.Delay(40);
                var after = Native.GetForegroundWindow();
                Result["focusSamples"] = FocusSamples;
                Result["foregroundEvents"] = ForegroundEvents;
                Result["windowMessages"] = Windows.Select(w => new { variant = w.Variant, mouseActivateCount = w.MouseActivateCount, activationMessages = w.ActivationMessages }).ToArray();
                Result["end"] = new { elapsedMs = Clock.ElapsedMilliseconds, foregroundAfter = Handle(after), foregroundUnchanged = after == Foreground && ForegroundEvents.Count == 0, windowsClosed = Windows.Count(w => w.ClosedAlready), captureAfter = Handle(Native.GetCapture()) };
                if (hook != IntPtr.Zero) Result["foregroundHookRemoved"] = Native.UnhookWinEvent(hook);
                var json = JsonSerializer.Serialize(Result, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(args[0], json); Console.WriteLine(json); app.Shutdown(ExitCode);
            }
        }));
        app.Run();
        return ExitCode;
    }
    static object Query(IVirtualDesktopManager vdm, IntPtr hwnd)
    {
        int onHr = vdm.IsWindowOnCurrentVirtualDesktop(hwnd, out bool on);
        int idHr = vdm.GetWindowDesktopId(hwnd, out Guid id);
        return new { hwnd = Handle(hwnd), owner = Handle(Native.GetWindow(hwnd, 4)), exStyle = $"0x{Native.GetWindowLongPtrW(hwnd, -20).ToInt64():X8}", isOnCurrentHr = Hr(onHr), onCurrent = on, desktopIdHr = Hr(idHr), desktopId = id, desktopIdNonZero = id != Guid.Empty };
    }
    static async Task Run()
    {
        Focus("start");
        Check(Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>(), Device = "" };
            Check(Native.GetMonitorInfoW(monitor, ref info), "GetMonitorInfoW failed."); Monitors.Add(info); return true;
        }, IntPtr.Zero), "EnumDisplayMonitors failed.");
        Result["monitors"] = Monitors.Select(m => new { device = m.Device, primary = (m.Flags & 1) != 0, monitor = Rect(m.Monitor), work = Rect(m.Work) }).ToArray();
        var main = Monitors.First(m => (m.Flags & 1) != 0);
        var negative = Monitors.FirstOrDefault(m => m.Work.Left < 0);
        Check(negative.Work.Left < 0, "Negative-X monitor missing.");
        Check(Native.GetCursorPos(out var cursor), "GetCursorPos failed.");
        int y = main.Work.Top + 24;
        if (cursor.Y >= y - 40 && cursor.Y < y + 220) y = Math.Min(main.Work.Bottom, negative.Work.Bottom) - 220;
        int x = main.Work.Right - 280;
        Safe(x, y, 240, 180);
        object? manager;
        int comHr = Native.CoCreateInstance(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"), IntPtr.Zero, 1, new Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), out manager);
        Result["createInstanceHr"] = Hr(comHr);
        Check(comHr >= 0 && manager is IVirtualDesktopManager, "VirtualDesktopManager creation failed.");
        var vdm = (IVirtualDesktopManager)manager!;
        try
        {
            Result["foregroundQuery"] = Query(vdm, Foreground);
            int fgOnHr = vdm.IsWindowOnCurrentVirtualDesktop(Foreground, out bool fgOn);
            int fgIdHr = vdm.GetWindowDesktopId(Foreground, out Guid target);
            bool canMove = fgOnHr >= 0 && fgOn && fgIdHr >= 0 && target != Guid.Empty;
            Result["moveTargetAvailable"] = canMove;
            var variants = new List<object>(); Result["variants"] = variants;
            foreach (string variant in new[] { "A", "B", "C" })
            {
                Focus(variant + ":before-create");
                var w = new ProbeWindow(variant) { Left = x, Top = y }; Windows.Add(w);
                new WindowInteropHelper(w).EnsureHandle();
                Safe(x, y, 240, 180);
                Check(Native.SetWindowPos(w.Handle, IntPtr.Zero, x, y, 240, 180, 0x0010 | 0x0004), "Initial SetWindowPos failed.");
                w.Show(); await Task.Delay(80); Focus(variant + ":shown");
                var before = Query(vdm, w.Handle);
                object? move = null;
                if (canMove)
                {
                    int hr = vdm.MoveWindowToDesktop(w.Handle, ref target);
                    await Task.Delay(40); Focus(variant + ":after-move");
                    int idHr = vdm.GetWindowDesktopId(w.Handle, out Guid id);
                    move = new { hr = Hr(hr), targetDesktopId = target, after = Query(vdm, w.Handle), desktopIdMatchesTarget = idHr >= 0 && id == target };
                }
                variants.Add(new { variant, wpfShowInTaskbar = w.ShowInTaskbar, sourceInitialized = w.SourceObservation, afterShow = before, move, isActive = w.IsActive, showActivated = w.ShowActivated, resizeMode = w.ResizeMode.ToString(), allowsTransparency = w.AllowsTransparency, windowStyle = w.WindowStyle.ToString() });
                if (variant != "B") w.Hide();
            }
            var dock = Windows.Single(w => w.Variant == "B");
            Focus("B:mouseactivate-before");
            var answer = Native.SendMessageW(dock.Handle, 0x0021, dock.Handle, new IntPtr((0x0201 << 16) | 1));
            Result["mouseActivateProbe"] = new { syntheticNonInputMessage = true, realMouseEventsSent = false, response = answer.ToInt64(), expected = 3, receivedCount = dock.MouseActivateCount };
            Check(answer.ToInt64() == 3, "WM_MOUSEACTIVATE did not return MA_NOACTIVATE."); Focus("B:mouseactivate-after");
            var uiFrames = new List<object>(); Result["uiPollingFrames"] = uiFrames;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
            var done = new TaskCompletionSource();
            timer.Tick += (_, _) =>
            {
                try
                {
                    Focus("ui-poll:" + uiFrames.Count);
                    bool ok = Native.GetCursorPos(out var p); int error = ok ? 0 : Marshal.GetLastWin32Error(); short state = Native.GetAsyncKeyState(1);
                    uiFrames.Add(new { frame = uiFrames.Count, elapsedMs = Clock.ElapsedMilliseconds, threadId = Environment.CurrentManagedThreadId, cursorOk = ok, cursorError = error, cursor = new { x = p.X, y = p.Y }, buttonState = state, leftButtonDown = (state & 0x8000) != 0, foregroundUnchanged = Native.GetForegroundWindow() == Foreground });
                    Check(ok, "UI GetCursorPos failed.");
                    if (uiFrames.Count == 10) { timer.Stop(); done.SetResult(); }
                }
                catch (Exception ex) { timer.Stop(); done.SetException(ex); }
            };
            timer.Start();
            var worker = Task.Run(async () =>
            {
                var frames = new List<object>();
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(16).ConfigureAwait(false);
                    bool ok = Native.GetCursorPos(out var p); int error = ok ? 0 : Marshal.GetLastWin32Error(); short state = Native.GetAsyncKeyState(1);
                    bool fgSame = Native.GetForegroundWindow() == Foreground;
                    frames.Add(new { frame = i, elapsedMs = Clock.ElapsedMilliseconds, threadId = Environment.CurrentManagedThreadId, cursorOk = ok, cursorError = error, cursor = new { x = p.X, y = p.Y }, buttonState = state, leftButtonDown = (state & 0x8000) != 0, foregroundUnchanged = fgSame });
                    Check(ok && fgSame, "Background input sampling failed or foreground changed.");
                }
                return frames;
            });
            try { await done.Task; Result["backgroundPollingFrames"] = await worker; }
            finally { timer.Stop(); if (!worker.IsCompleted) await worker; }
            Focus("polling-complete");
            var moves = new List<object>(); Result["trajectory"] = moves;
            int negX = negative.Work.Left + 24;
            int[] positions = { x, 100, -100, negX, negX + 24, -100, 100, x - 48, x - 24, x };
            for (int i = 0; i < positions.Length; i++) moves.Add(await Place(dock, positions[i], y, 0, 0, true, "move:" + i));
            var sizes = new List<object>(); Result["sizes"] = sizes;
            foreach (var size in new[] { (240,180), (64,180), (6,30), (30,6), (6,30), (64,180), (240,180) })
                sizes.Add(await Place(dock, x, y, size.Item1, size.Item2, false, "size:" + size.Item1 + "x" + size.Item2));
            Check(Native.GetWindowRect(dock.Handle, out var beforeStop), "GetWindowRect failed.");
            int iterations = 0, moveCalls = 0; short stopState;
            do
            {
                iterations++;
                stopState = Native.GetAsyncKeyState(1);
                if ((stopState & 0x8000) == 0) break;
                moveCalls++;
                Check(Native.SetWindowPos(dock.Handle, new IntPtr(-1), beforeStop.Left, beforeStop.Top, 0, 0, 0x0010 | 0x0001), "SetWindowPos failed.");
            } while (iterations < 10);
            Check(Native.GetWindowRect(dock.Handle, out var afterStop), "GetWindowRect failed.");
            Result["buttonUpExit"] = new { iterations, moveCalls, buttonState = stopState, exitedBecauseButtonUp = (stopState & 0x8000) == 0, before = Rect(beforeStop), after = Rect(afterStop), realPressOrReleaseTested = false };
            Focus("button-up-exit");
            var closed = Windows.Single(w => w.Variant == "C"); var deadHwnd = closed.Handle; closed.Close();
            bool rectOk = Native.GetWindowRect(deadHwnd, out _); int rectError = rectOk ? 0 : Marshal.GetLastWin32Error();
            bool moveOk = Native.SetWindowPos(deadHwnd, new IntPtr(-1), x, y, 0, 0, 0x0010 | 0x0001); int moveError = moveOk ? 0 : Marshal.GetLastWin32Error();
            Result["closedWindowBoundary"] = new { hwnd = Handle(deadHwnd), isWindow = Native.IsWindow(deadHwnd), getWindowRect = rectOk, getWindowRectError = rectError, setWindowPos = moveOk, setWindowPosError = moveError, desktopQuery = Query(vdm, deadHwnd) };
            Check(!rectOk && !moveOk, "Destroyed HWND was not rejected."); Focus("closed-window-boundary");
        }
        finally { Marshal.FinalReleaseComObject(vdm); }
    }
    static async Task<object> Place(ProbeWindow w, int x, int y, int width, int height, bool moveOnly, string stage)
    {
        Focus(stage + ":before"); Check(Native.GetWindowRect(w.Handle, out var before), "GetWindowRect failed.");
        int expectedWidth = moveOnly ? before.Right - before.Left : width, expectedHeight = moveOnly ? before.Bottom - before.Top : height;
        Safe(x, y, expectedWidth, expectedHeight);
        uint flags = 0x0010u | (moveOnly ? 0x0001u : 0u);
        bool ok = Native.SetWindowPos(w.Handle, new IntPtr(-1), x, y, width, height, flags); int error = ok ? 0 : Marshal.GetLastWin32Error();
        Check(Native.GetWindowRect(w.Handle, out var immediate), "Immediate GetWindowRect failed.");
        await Task.Delay(32); Check(Native.GetWindowRect(w.Handle, out var settled), "Settled GetWindowRect failed."); Focus(stage + ":after");
        bool exact = immediate.Left == x && immediate.Top == y && immediate.Right - immediate.Left == expectedWidth && immediate.Bottom - immediate.Top == expectedHeight && settled.Left == x && settled.Top == y && settled.Right - settled.Left == expectedWidth && settled.Bottom - settled.Top == expectedHeight;
        return new { stage, hwnd = Handle(w.Handle), insertAfter = "HWND_TOPMOST(-1)", flags = $"0x{flags:X4}", requested = new { x, y, width, height }, expectedWidth, expectedHeight, setWindowPos = ok, win32Error = error, immediate = Rect(immediate), settled = Rect(settled), exact, dpi = Native.GetDpiForWindow(w.Handle), isActive = w.IsActive, foregroundUnchanged = Native.GetForegroundWindow() == Foreground };
    }
    sealed class ProbeWindow : Window
    {
        public readonly string Variant;
        public IntPtr Handle;
        public object? SourceObservation;
        public int MouseActivateCount;
        public readonly List<object> ActivationMessages = new();
        public bool ClosedAlready;
        public ProbeWindow(string variant)
        {
            Variant = variant; Title = "Temporary WinNtf interactive spike " + variant;
            Width = 192; Height = 144; MinWidth = 0; MinHeight = 0; WindowStyle = WindowStyle.None;
            AllowsTransparency = true; Background = new SolidColorBrush(Color.FromArgb(8, 30, 30, 30));
            ShowActivated = false; ShowInTaskbar = variant == "B"; ResizeMode = ResizeMode.NoResize; Focusable = false;
            Closed += (_, _) => ClosedAlready = true;
            SourceInitialized += (_, _) =>
            {
                Handle = new WindowInteropHelper(this).Handle;
                var ownerBefore = Native.GetWindow(Handle, 4);
                var exBefore = Native.GetWindowLongPtrW(Handle, -20).ToInt64();
                var ex = (exBefore | 0x08000000L | 0x80L) & ~0x00040000L;
                Native.SetLastError(0); var previousStyle = Native.SetWindowLongPtrW(Handle, -20, new IntPtr(ex)); int styleError = Marshal.GetLastWin32Error();
                HwndSource.FromHwnd(Handle)!.AddHook(Hook);
                IntPtr? previousOwner = null; int? ownerError = null;
                if (variant == "C") { Native.SetLastError(0); previousOwner = Native.SetWindowLongPtrW(Handle, -8, IntPtr.Zero); ownerError = Marshal.GetLastWin32Error(); }
                bool frameChanged = Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002 | 0x0004 | 0x0020);
                SourceObservation = new { ownerBefore = Program.Handle(ownerBefore), exStyleBefore = $"0x{exBefore:X8}", stylePrevious = Program.Handle(previousStyle), styleLastError = styleError, ownerClearAttempted = variant == "C", previousOwner = previousOwner.HasValue ? Program.Handle(previousOwner.Value) : null, ownerClearLastError = ownerError, ownerAfter = Program.Handle(Native.GetWindow(Handle, 4)), exStyleAfter = $"0x{Native.GetWindowLongPtrW(Handle, -20).ToInt64():X8}", frameChanged };
            };
        }
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg == 0x0021) { MouseActivateCount++; handled = true; return new IntPtr(3); }
            if (msg == 0x0007 || (msg == 0x0006 && (wp.ToInt64() & 0xffff) != 0) || (msg == 0x001C && wp != IntPtr.Zero)) ActivationMessages.Add(new { message = $"0x{msg:X4}", wp = Program.Handle(wp), elapsedMs = Clock.ElapsedMilliseconds });
            return IntPtr.Zero;
        }
    }
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool on);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid id);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid id);
    }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    static class Native
    {
        public delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);
        public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetCapture();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int metric);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] public static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
        [DllImport("kernel32.dll")] public static extern void SetLastError(uint error);
        [DllImport("ole32.dll", PreserveSig = true)] public static extern int CoCreateInstance([MarshalAs(UnmanagedType.LPStruct)] Guid clsid, IntPtr outer, uint context, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? instance);
    }
}
```

### run.ps1

SHA-256：`c263f28e0222ed7fc6f33b85e1b156a742f6cbd147079b74d8a7853bfe0b3628`

```powershell
$ErrorActionPreference = 'Stop'
$source = '\\wsl.localhost\Ubuntu\tmp\win-ntf-interactive-spike'
$destination = Join-Path $env:TEMP 'win-ntf-interactive-spike'
if (Test-Path -LiteralPath $destination) { throw 'Refusing to overwrite existing Windows temporary directory.' }
if (Get-Process -Name WinNtfInteractiveSpike -ErrorAction SilentlyContinue) { throw 'Refusing concurrent probe process.' }
$process = $null
$exitCode = $null
$timedOut = $false
$watch = [Diagnostics.Stopwatch]::new()
$copied = $false
try {
    New-Item -ItemType Directory -Path $destination | Out-Null
    Copy-Item -Path (Join-Path $source 'publish\*') -Destination $destination -Recurse
    $copied = $true
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path $destination 'WinNtfInteractiveSpike.exe'
    $start.WorkingDirectory = $destination
    $start.Arguments = '"' + (Join-Path $destination 'observations.json') + '"'
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $watch.Start()
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit(11000)) { $timedOut = $true; $process.Kill(); $process.WaitForExit() }
    $watch.Stop()
    $exitCode = $process.ExitCode
    $outText = $stdout.GetAwaiter().GetResult()
    $errText = $stderr.GetAwaiter().GetResult()
    [IO.File]::WriteAllText((Join-Path $source 'stdout.json'), $outText)
    [IO.File]::WriteAllText((Join-Path $source 'stderr.log'), $errText)
    if (Test-Path -LiteralPath (Join-Path $destination 'observations.json')) { Copy-Item -LiteralPath (Join-Path $destination 'observations.json') -Destination (Join-Path $source 'observations.json') }
    if ($outText) { [Console]::WriteLine($outText) }
    if ($errText) { [Console]::Error.WriteLine($errText) }
} finally {
    if ($process -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
    $remaining = @(Get-Process -Name WinNtfInteractiveSpike -ErrorAction SilentlyContinue)
    $meta = [ordered]@{
        windowsBuild = [Environment]::OSVersion.Version.Build
        processId = if ($process) { $process.Id } else { $null }
        exitCode = $exitCode
        processElapsedMs = $watch.ElapsedMilliseconds
        timedOut = $timedOut
        exited = if ($process) { $process.HasExited } else { $null }
        remainingProbeProcesses = $remaining.Count
        windowsTempDirectoryExistsAfterCleanup = (Test-Path -LiteralPath $destination)
        windowsTempDirectory = $destination
        copiedFromWslToWindowsTemp = $copied
        createNoWindow = $true
    }
    $json = $meta | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $source 'launch-cleanup.json'), $json)
    [Console]::WriteLine('LAUNCH_CLEANUP=' + $json)
}
if ($exitCode -ne 0 -or $timedOut -or $remaining.Count -ne 0) { exit 1 }
```

### verify.py

SHA-256：`62e60be038865a5415b4e0ee08bc8bc6b8fb07aa1c4afdcc1628c6a2e2f66726`

```python
import json
from pathlib import Path
p = Path('/tmp/win-ntf-interactive-spike')
r = json.loads((p / 'observations.json').read_text())
h = json.loads((p / 'launch-cleanup.json').read_text(encoding='utf-8-sig'))
assert r == json.loads((p / 'stdout.json').read_text())
assert not (p / 'stderr.log').read_text()
assert r['completed'], r.get('error')
assert r['environment']['windowsVersion'] == '10.0.26300.0'
assert r['environment']['perMonitorV2']
assert h['exitCode'] == 0 and h['exited'] and not h['timedOut']
assert h['remainingProbeProcesses'] == 0 and not h['windowsTempDirectoryExistsAfterCleanup']
assert all(s['unchanged'] for s in r['focusSamples']) and not r['foregroundEvents']
assert r['end']['foregroundUnchanged'] and r['end']['windowsClosed'] == 3
assert all(not w['activationMessages'] for w in r['windowMessages'])
assert r['mouseActivateProbe']['response'] == 3
for key in ['uiPollingFrames', 'backgroundPollingFrames']:
    assert len(r[key]) == 10
    assert all(f['cursorOk'] and f['cursorError'] == 0 and f['foregroundUnchanged'] for f in r[key])
assert len(r['trajectory']) == 10
assert any(s['requested']['x'] < 0 for s in r['trajectory'])
assert r['trajectory'][0]['requested']['x'] >= 0 and r['trajectory'][-1]['requested']['x'] >= 0
for s in r['trajectory'] + r['sizes']:
    assert s['setWindowPos'] and s['exact'] and s['foregroundUnchanged'] and not s['isActive'], s
assert {(s['expectedWidth'],s['expectedHeight']) for s in r['sizes']} == {(240,180),(64,180),(6,30),(30,6)}
assert r['buttonUpExit']['exitedBecauseButtonUp'] and r['buttonUpExit']['iterations'] == 1
assert r['buttonUpExit']['moveCalls'] == 0 and r['buttonUpExit']['before'] == r['buttonUpExit']['after']
b = r['closedWindowBoundary']
assert not b['isWindow'] and not b['setWindowPos'] and b['setWindowPosError'] == 1400
assert not b['getWindowRect'] and b['getWindowRectError'] == 1400
for v in r['variants']:
    ex = int(v['afterShow']['exStyle'],16)
    assert ex & 0x08000000 and ex & 0x80 and not ex & 0x40000, v
    print('VARIANT', v['variant'], 'OWNER', v['afterShow']['owner'], 'NONZERO_GUID', v['afterShow']['desktopIdNonZero'], 'MOVE_MATCH', v['move']['desktopIdMatchesTarget'] if v['move'] else 'BLOCKED')
print('EVIDENCE_ASSERTIONS_PASS', 'focus_samples='+str(len(r['focusSamples'])), 'foreground_events='+str(len(r['foregroundEvents'])), 'ui_frames=10', 'background_frames=10', 'moves=10', 'sizes='+str(len(r['sizes'])))
```

**未检查与风险：** 未测真实点击/拖拽阈值/跨进程路由、真实按下后松开、异DPI、任务栏/Alt-Tab视觉或实际跨虚拟桌面迁移/固定。最重要风险是把owner=0、OnCurrent=true、Move=S_OK误当作跨桌面跟随通过；本次明确没有这样的证据。
