# Floating Dock：Windows 11 Build 26300 实机探针

## 结论与唯一推荐路线

**选择 `VariantLayered + ResizeMode=NoResize` 作为低打扰浮窗的唯一基础路线：无激活工具窗口、物理像素定位、自绘圆角/半透明色块，不把系统毛玻璃当成必要条件。** 理由是本机零焦点位置/朝向变化和 `6×30px` / `30×6px` 真尺寸已有直接观测，而系统材质的 `S_OK` 尚不足以证明视觉呈现。`VariantChrome + NoResize` 也通过尺寸实测，但在本次环境中没有足够视觉证据，故不作为另一条并列推荐。

**这不是一条已证实满足“跨虚拟桌面始终可见”的端到端实现。** 对本次 `ShowInTaskbar=false` 的两类 WPF 窗口，公开 COM 的查询/移动均可能 `S_OK + GUID_NULL`。不能依此选择自动跟随桌面的生产实现，也不能宣称 `TOOLWINDOW` 等于系统 pin。若“跨桌面始终可见”是硬性验收条件，当前应对完整成品路线作 **No-Go**，而不是把未经测试的 pin、桌面轮询或内部 Shell COM 塞进已验证方案。这是证据裁决，不是已实现功能的降级。

| 领域 | 推荐/裁决 | 证据级别 |
|---|---|---|
| 窗口形态 | `WindowStyle=None`、`AllowsTransparency=true`、`ResizeMode=NoResize`；自绘形状和色块 | 该组合尺寸直接实测；精确胶囊视觉未截图验收 |
| 无激活 | `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`、`ShowActivated=false`、`WM_MOUSEACTIVATE→MA_NOACTIVATE(3)`；只用 `SetWindowPos(SWP_NOACTIVATE | SWP_NOZORDER)` 变更位置/尺寸 | 显示、捕获调用、模拟位置/朝向变化的前台 HWND 采样全部不变；没有真实点击 |
| 手势 | 不把 `CaptureMouse()==true` 当作跨进程连续拖拽保证；[INFERENCE] 真拖拽可仅在已开始的手势期间读屏幕指针/按钮状态，松开即停止 | 本次只测捕获状态和合成轨迹，没有移动真实鼠标或注入输入 |
| 坐标 | PMv2 manifest，监视器原点/工作区/窗口矩形使用物理像素；长度再按目标 DPI 换算 WPF DIP | 正坐标主屏和负 X 副屏位置及尺寸误差 0px；本机不具备混合 DPI |
| 材质 | 不依赖 DWM 圆角/Backdrop 成功码；基础层采用真实自绘颜色，而不是假定已生效的 Acrylic | 两套矩阵所有调用及读回 S_OK；视觉采样因归属门失败而未获取颜色；系统透明效果关闭 |
| 虚拟桌面 | 不用本次 owned WPF HWND 的 GUID_NULL 做 current GUID，也不把 Move 的 S_OK 当作迁移证明 | 两类自有窗口移动后仍 GUID_NULL；跨桌面切换/固定未测试 |
| 打扰策略 | 只把 `SHQueryUserNotificationState` 当作通知 UI 许可查询；不映射为 Windows 11 DND 检测 | 当前 QUNS_ACCEPTS_NOTIFICATIONS(5)，S_OK；未切换 DND/全屏 |

## 实机环境与非侵入边界

- Windows 侧 `dotnet --list-runtimes` 实际存在 `Microsoft.WindowsDesktop.App 8.0.34` 和 `Microsoft.NETCore.App 8.0.34`。所以本次使用 **framework-dependent** 发布；未下载运行时或安装系统依赖。探针源码、项目和 manifest 均自包含在本报告复现段中，发布物需该已确认的 Desktop Runtime。
- WSL SDK：`8.0.421`；目标 `net8.0-windows / win-x64`；Windows 实际运行 `.NET 8.0.34`。探针确认线程处于 PMv2。
- 通过 `powershell.exe` 和 `ProcessStartInfo(CreateNoWindow=true, UseShellExecute=false)` 启动；先从 WSL 复制发布物至 Windows `%TEMP%\win-ntf-probe`，没有从 UNC 直接运行 exe。
- 所有可见探针窗口均 `ShowActivated=false`、`WS_EX_NOACTIVATE`。实验 A/B/C 是工具窗口；实验 D 的“普通窗口”按要求去掉 `WS_EX_TOOLWINDOW`，但仍保留无激活、不显示任务栏设置。后者在 WPF 中有非零 owner，详见 D。
- 未移动鼠标，未调用 SendInput、SetForegroundWindow、SetActiveWindow 或 DragMove，未切换桌面，未改变 DPI、透明效果、DND 或全屏设置。窗口不置顶，选避开指针的角落；若前台改变或指针进入实验矩形则结束，不恢复用户焦点。
- 8 秒进程内退出 watchdog，加 9 秒宿主等待/强制退出上限。两次实机运行分别回答初始矩阵和新增 NoResize/移动后查询/像素归属问题，不是完整测试套件。
- 只输出 HWND、显示器几何、颜色归属状态和桌面 GUID 是否非零/最后四位；不读取窗口标题、进程内容、完整桌面 GUID，不保存用户桌面截图。

### 退出与清理

| 运行 | 进程 PID | 进程时长 | 应用末尾时长 | 前台采样数 | 退出码 | 残留探针进程 | Windows 临时目录 |
|---|---:|---:|---:|---:|---:|---:|---|
| 初始 | 25732 | 3386ms | 2825ms | 47 | 0 | 0 | 已删除 |
| 补测 | 11180 | 3744ms | 3316ms | 66 | 0 | 0 | 已删除 |

宿主两次均确认 `HasExited=true`、`timedOut=false`、进程名查询结果 0、Windows 临时可执行目录不存在。末尾 `GetCapture=0`，三个窗口关闭。针对这些原始 JSON 的小型断言检查已通过，且 stdout 解析内容与日志完全一致、stderr 为空。完成报告后删除 WSL 探针临时目录（含 bin/obj/publish）；本任务仓库内唯一写入为本文，不涉及 `src/`、`tests/`、提交、全局测试或格式化器。

## 实验 A：显示器、DPI 和负坐标

| 设备 | 主屏 | rcMonitor 物理像素 | rcWork 物理像素 | DPI X/Y | 缩放 | GetDpiForMonitor HRESULT |
|---|---|---|---|---|---|---|
| `\\.\DISPLAY2` | 是 | (0, 0) → (3440, 1440) | (0, 0) → (3440, 1380) | 120/120 | 125% | `0x00000000` |
| `\\.\DISPLAY1` | 否 | (-2560, 0) → (0, 1440) | (-2560, 0) → (0, 1380) | 120/120 | 125% | `0x00000000` |

| 放置对象 | 请求 (x,y,w,h) | GetWindowRect（即时及45ms后相同） | 位置/尺寸误差 | GetDpiForWindow |
|---|---|---|---|---|
| `A:\\.\DISPLAY2` | (24,24,240,160) | (24, 24) → (264, 184)，240×160 | (0,0,0,0)px | 120 |
| `A:\\.\DISPLAY1` | (-2536,24,240,160) | (-2536, 24) → (-2296, 184)，240×160 | (0,0,0,0)px | 120 |

**观测：**虚拟屏幕 `(-2560,0,6000,1440)`，负 X 副屏实测成立。**并不是混合 DPI 现场**：两屏均 120 DPI / 125%，因此没有验证跨异 DPI 的 WM_DPICHANGED/WPF 缩放竞态。未为了凑实验改变用户显示设置。

`GetDpiForMonitor` 按任务调用并记录；微软明确说不应在 per-monitor-aware 线程中把它作为 DPI-aware 路径。生产推荐使用对应 HWND 的 `GetDpiForWindow`，不要把本次相等结果扩展为该旧 API 在所有 PMv2 场景都受保证。

## 实验 B：前台保持与后台 CaptureMouse

- 前台开始/结束 HWND：`0x700760` / `0x700760`；补测 66 个离散采样全部相同，初始 47 个采样也全部相同。窗口 `IsActive=false`，`ShowActivated=false`。这是采样结果，不是对采样间瞬时激活的连续证明。
- Layered HWND `0x4A0E80`；B 阶段 exStyle `0x08080180`，包括 NOACTIVATE、TOOLWINDOW、LAYERED。
- `CaptureMouse()` 返回 **true**；`GetCapture` 从 `0x0` 变为自身 `0x4A0E80`；立即释放后 `0x0`。调用前后前台不变。
- 未移动真实鼠标，没有真实鼠标按钮按下/跨进程路由实验。`WM_MOUSEACTIVATE` hook 设置返回 3，但实际消息计数是 0，因为没有点击。

| 合成步骤 | 请求 (x,y,w,h) | 实际物理尺寸 | 位置/尺寸误差 |
|---|---|---|---|
| B:step0 | (24,24,30,130) | 30×130 | 0px |
| B:step1 | (32,28,130,30) | 130×30 | 0px |
| B:step2 | (40,32,30,130) | 30×130 | 0px |
| B:step3 | (48,36,130,30) | 130×30 | 0px |

**裁决：**“后台 CaptureMouse 必然返回 false / GetCapture 必然为空”在本机不成立；但这并不推翻 Win32 文档对**实际事件路由**的限制。后台捕获状态成立，与跨其他进程窗口后能持续收到输入是两回事。不能将这个 true 当作零焦点跨进程拖拽的证书。

## 实验 C：DWM 矩阵与最小窗口陷阱

两种窗口都 `WindowStyle=None`、`Background=Transparent`，初始 `ResizeMode=CanResize`、`MinWidth=MinHeight=0`。Layered 的 AllowsTransparency=true；Chrome 为 false，使用 `WindowChrome(GlassFrameThickness=-1, CaptionHeight=0, ResizeBorderThickness=0, UseAeroCaptionButtons=false)`。NoResize 后样式见原始日志。

### 无激活态 DWM 属性结果

| 窗口 | 属性/值 | Set HRESULT | Get HRESULT/读回值 | EXTENDED_FRAME_BOUNDS HRESULT | 实际 frame bounds |
|---|---|---|---|---|---|
| VariantLayered | 20 / 1 (`USE_IMMERSIVE_DARK_MODE`) | `0x00000000` | `0x00000000` / 1 | `0x00000000` | (24, 24) → (264, 184) / 240×160 |
| VariantLayered | 33 / 2 (`WINDOW_CORNER_PREFERENCE_ROUND`) | `0x00000000` | `0x00000000` / 2 | `0x00000000` | (24, 24) → (264, 184) / 240×160 |
| VariantLayered | 38 / 3 (`SYSTEMBACKDROP_TRANSIENTWINDOW`) | `0x00000000` | `0x00000000` / 3 | `0x00000000` | (24, 24) → (264, 184) / 240×160 |
| VariantLayered | 38 / 2 (`SYSTEMBACKDROP_MAINWINDOW`) | `0x00000000` | `0x00000000` / 2 | `0x00000000` | (24, 24) → (264, 184) / 240×160 |
| VariantChrome | 20 / 1 (`USE_IMMERSIVE_DARK_MODE`) | `0x00000000` | `0x00000000` / 1 | `0x00000000` | (40, 24) → (280, 184) / 240×160 |
| VariantChrome | 33 / 2 (`WINDOW_CORNER_PREFERENCE_ROUND`) | `0x00000000` | `0x00000000` / 2 | `0x00000000` | (40, 24) → (280, 184) / 240×160 |
| VariantChrome | 38 / 3 (`SYSTEMBACKDROP_TRANSIENTWINDOW`) | `0x00000000` | `0x00000000` / 3 | `0x00000000` | (40, 24) → (280, 184) / 240×160 |
| VariantChrome | 38 / 2 (`SYSTEMBACKDROP_MAINWINDOW`) | `0x00000000` | `0x00000000` / 2 | `0x00000000` | (40, 24) → (280, 184) / 240×160 |

全部调用时 `IsActive=false`、前台 HWND 不变。`S_OK` 及读回值仅证实属性请求被接受/保留，**不是圆角或毛玻璃视觉出现的证据**。微软圆角文档排除逐像素 alpha layering，故即使 Layered 圆角属性返回 S_OK，也不能宣称获得系统圆角。

### 6×30px / 30×6px 真尺寸

| 窗口 | 设置 | 请求 | GetWindowRect 实际尺寸 | 结果 |
|---|---|---|---|---|
| VariantLayered | CanResize，默认 WM_GETMINMAXINFO | 6×30 | **16×30** | 未达到 |
| VariantLayered | CanResize，hook 覆盖 ptMinTrackSize=1×1 | 6×30 | **16×30** | 未达到 |
| VariantLayered | CanResize，WPF Width/Height 换算 DIP | 6×30 | **16×30** | 未达到 |
| VariantLayered | CanResize，覆盖+WPF Width/Height | 6×30 | **16×30** | 未达到 |
| VariantLayered | NoResize，无 min-track 覆盖 | 6×30 | **6×30** | 通过 |
| VariantLayered | NoResize，无 min-track 覆盖 | 30×6 | **30×6** | 通过 |
| VariantLayered | NoResize，WPF Width/Height 换算 DIP | 6×30 | **6×30** | 通过 |
| VariantChrome | CanResize，默认 WM_GETMINMAXINFO | 6×30 | **16×30** | 未达到 |
| VariantChrome | CanResize，hook 覆盖 ptMinTrackSize=1×1 | 6×30 | **16×30** | 未达到 |
| VariantChrome | CanResize，WPF Width/Height 换算 DIP | 6×30 | **16×30** | 未达到 |
| VariantChrome | CanResize，覆盖+WPF Width/Height | 6×30 | **16×30** | 未达到 |
| VariantChrome | NoResize，无 min-track 覆盖 | 6×30 | **6×30** | 通过 |
| VariantChrome | NoResize，无 min-track 覆盖 | 30×6 | **30×6** | 通过 |
| VariantChrome | NoResize，WPF Width/Height 换算 DIP | 6×30 | **6×30** | 通过 |

**关键观测：**系统 `SM_CXMINTRACK/SM_CYMINTRACK=170/47`，但这里的真实窗口不是被钳制到 170px。真实 `WM_GETMINMAXINFO` 进入 hook 的样本在 CanResize 阶段为 **16×16**，NoResize 为 **2×2**。两套 CanResize 的 6px 宽都成为 16px，覆盖 `ptMinTrackSize=1×1` 仍是 16px。换 `NoResize` 且关闭该覆盖后两种朝向都精确通过；不用特殊 min-track hook 才是更小方案。

[INFERENCE] CanResize 残留的可调整尺寸框架是重要解释（初始 style `0x160F0000`；NoResize 最终 `0x16080000`，已不含 WS_THICKFRAME）。没有对所有 Win32 非客户区尺寸规则作完整拆解，不能把 16px 说成任何 Windows/WPF 窗口的通用最小值。

原始日志 `defaultMinTrack=(0,0)` 来自**手工 SendMessage 且传入零初始化 MINMAXINFO**，不等于系统真实默认约束为 0。补测的 `incomingMinTrackSamples` 才记录真实尺寸处理时输入的 16×16/2×2；其中零样本对应这两次人工查询。不要混淆系统 metric、人工消息缓冲区和真正调整窗口后的物理矩形。

### 局部屏幕像素尝试（未获得视觉证据）

追加实验把 Layered 的内容暂时改成自有不透明双色背景 `#202020/#E0E0E0`，Chrome 内容透明；比较 NONE/Acrylic/Mica，各尝试 6 个内点。**先检查 `WindowFromPoint` 的根 HWND 是否为目标探针**，只有归属确认才读屏幕颜色，避免记录用户窗口。

- 四组共24点 `ownWindowAtPoint=false`、`valid=false`、`rgb=null`，未保存任何屏幕颜色/图像。
- NONE、Acrylic、Mica 的 DWM 设置和 DwmFlush 均 S_OK；保持 inactive。
- 读取到本用户 `EnableTransparency=0`，`HighContrast=false`。未更改系统设置。
- 为什么点位没有归属于探针，未进一步强制改变 z-order、置顶或激活去排查。

**因此，不能声称已核验“失活 Acrylic 变纯色”，也不能把透明效果关闭归因于失活。** 这里至少缺少有效像素证据和对照环境；这是可选视觉尝试的真实失败边界，不是假成功。

## 实验 D：公开 VirtualDesktopManager COM

CLSID `{AA509086-5CA9-4C25-8F95-589D3C07B48A}`；IID `{A5CD92FF-29BE-454C-8D04-D82879FB3F1B}`；方法 vtable 顺序 IsWindowOnCurrentVirtualDesktop / GetWindowDesktopId / MoveWindowToDesktop，均 PreserveSig。CoCreateInstance HRESULT `0x00000000`。

| 对象 | HWND / owner | exStyle | IsOnCurrent HRESULT / 值 | GetDesktopId HRESULT | GUID 非零 / 末4位 |
|---|---|---|---|---|---|
| tool-noactivate | `0x4A0E80` / `0x16600E4` | `0x08080080` | `0x00000000` / true | `0x00000000` | false / `0000` |
| ordinary-noactivate | `0x10A02F0` / `0x370DF6` | `0x08000100` | `0x00000000` / true | `0x00000000` | false / `0000` |
| foregroundBefore | `0x700760` / `0x0` | `0x00200100` | `0x00000000` / true | `0x00000000` | true / `ad0a` |

两类自有窗口均 `ShowInTaskbar=false`，即使去掉 TOOLWINDOW，WPF 仍有**非零 owner**。普通非 TOOLWINDOW 行确实不含 TOOLWINDOW，但它不是 unowned 普通主窗口。**owner 是重要混杂变量，未实验拆除 owner 验证因果；不能把 GUID_NULL 直接归因于 TOOLWINDOW、NOACTIVATE 或 owner 单一因素。** 不人为让普通窗口进入用户任务栏来扩大实验。

初始运行仅尝试从自有 ordinary 窗口找 current GUID，因为该 GUID_NULL，没有移动。补测使用 `fgBefore` 的 GUID：先确认 IsOnCurrent=true 且 GUID 非零，再仅移动**同进程自有**两窗到该 GUID，从未移动用户前台窗口。

| 自有目标 | Move HRESULT | 移动后 GetDesktopId HRESULT | 移动后 GUID | 与目标 GUID 相等 | 再查 OnCurrent | 前台不变 |
|---|---|---|---|---|---|---|
| VariantLayered | `0x00000000` | `0x00000000` | GUID_NULL / `0000` | false | `0x00000000` / true | true |
| OrdinaryNoActivate | `0x00000000` | `0x00000000` | GUID_NULL / `0000` | false | `0x00000000` / true | true |

**裁决：**MoveWindowToDesktop 返回成功，且不改变前台；但移动后归属依然 GUID_NULL。此次目标桌面就是当前桌面，窗口本来 OnCurrent=true，不能据这个同桌面调用证明实际桌面迁移，更不能证明始终跨桌面可见。没有桌面切换、所有桌面 pin、桌面事件或内部 COM 的观测。完整产品的跨桌面保证仍不成立。

## 实验 E：通知许可

`SHQueryUserNotificationState` 返回 `HRESULT=0x00000000`，枚举 **QUNS_ACCEPTS_NOTIFICATIONS=5**（两次相同）。这是当前通知 UI 许可结果，不是 Windows 11 DND 开关值。没有切换 DND/全屏来测试映射，也不能根据一次允许结果宣称所有打扰场景都已覆盖。

## 原始实机 JSON 与宿主清理日志

下列 JSON 保留所有原始观测字段/采样；只重排空白为单行 JSON，未替换观测值。初始运行缺少 Move 是当时没有从自有窗口获得非零 GUID 的实际结果；补测完整补齐了 Move/移动后查询/NoResize 和像素尝试。

### 初始运行

```json
{"environment":{"utc":"2026-11-29T15:17:38.1088414Z","windowsVersion":"10.0.26300.0","runtime":".NET 8.0.34","processId":25732,"foregroundBefore":"0x60B16","perMonitorV2":true,"systemMinTrack":{"x":170,"y":47},"virtualScreen":{"x":-2560,"y":0,"width":6000,"height":1440}},"A":{"monitors":[{"device":"\\\\.\\DISPLAY2","primary":true,"rcMonitor":{"left":0,"top":0,"right":3440,"bottom":1440,"width":3440,"height":1440},"rcWork":{"left":0,"top":0,"right":3440,"bottom":1380,"width":3440,"height":1380},"dpiX":120,"dpiY":120,"scaleX":1.25,"scaleY":1.25,"getDpiForMonitorHr":"0x00000000"},{"device":"\\\\.\\DISPLAY1","primary":false,"rcMonitor":{"left":-2560,"top":0,"right":0,"bottom":1440,"width":2560,"height":1440},"rcWork":{"left":-2560,"top":0,"right":0,"bottom":1380,"width":2560,"height":1380},"dpiX":120,"dpiY":120,"scaleX":1.25,"scaleY":1.25,"getDpiForMonitorHr":"0x00000000"}],"hasNegativeX":true,"mixedDpi":false,"placements":[{"stage":"A:\\\\.\\DISPLAY2","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":240,"height":160},"immediate":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"settled":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"A:\\\\.\\DISPLAY1","setWindowPos":true,"win32Error":0,"requested":{"x":-2536,"y":24,"width":240,"height":160},"immediate":{"left":-2536,"top":24,"right":-2296,"bottom":184,"width":240,"height":160},"settled":{"left":-2536,"top":24,"right":-2296,"bottom":184,"width":240,"height":160},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120}]},"B":{"hwnd":"0x165087C","exStyle":"0x08080180","isActive":false,"showActivated":false,"capture":{"wpfReturn":true,"before":"0x0","during":"0x165087C","hwndMatches":true,"released":"0x0","foregroundUnchanged":true,"realPointerMovedByProbe":false,"externalMouseRoutingTested":false},"mouseActivateHookReturn":3,"mouseActivateMessagesObserved":0,"trajectory":[{"stage":"B:step0","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":30,"height":130},"immediate":{"left":24,"top":24,"right":54,"bottom":154,"width":30,"height":130},"settled":{"left":24,"top":24,"right":54,"bottom":154,"width":30,"height":130},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step1","setWindowPos":true,"win32Error":0,"requested":{"x":32,"y":28,"width":130,"height":30},"immediate":{"left":32,"top":28,"right":162,"bottom":58,"width":130,"height":30},"settled":{"left":32,"top":28,"right":162,"bottom":58,"width":130,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step2","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":32,"width":30,"height":130},"immediate":{"left":40,"top":32,"right":70,"bottom":162,"width":30,"height":130},"settled":{"left":40,"top":32,"right":70,"bottom":162,"width":30,"height":130},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step3","setWindowPos":true,"win32Error":0,"requested":{"x":48,"y":36,"width":130,"height":30},"immediate":{"left":48,"top":36,"right":178,"bottom":66,"width":130,"height":30},"settled":{"left":48,"top":36,"right":178,"bottom":66,"width":130,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120}]},"C":[{"variant":"VariantLayered","hwnd":"0x165087C","allowsTransparency":true,"windowStyle":"None","resizeMode":"CanResize","style":"0x160F0000","exStyle":"0x08080180","attributes":[{"attribute":20,"name":"USE_IMMERSIVE_DARK_MODE","requestedValue":1,"hr":"0x00000000","readHr":"0x00000000","readValue":1,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":33,"name":"WINDOW_CORNER_PREFERENCE_ROUND","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_TRANSIENTWINDOW","requestedValue":3,"hr":"0x00000000","readHr":"0x00000000","readValue":3,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_MAINWINDOW","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false}],"defaultMinTrack":{"x":0,"y":0,"overrideEnabled":false},"nativeShortDefault":{"stage":"C:VariantLayered:native-6x30-default","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":6,"height":30},"immediate":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"settled":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortDefault":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"overriddenMinTrack":{"x":1,"y":1,"overrideEnabled":true},"nativeShortOverride":{"stage":"C:VariantLayered:native-6x30-override","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":6,"height":30},"immediate":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"settled":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortOverride":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"wmGetMinMaxInfoObserved":18,"visualBlurOrCornerVerified":false},{"variant":"VariantChrome","hwnd":"0x340F44","allowsTransparency":false,"windowStyle":"None","resizeMode":"CanResize","style":"0x160F0000","exStyle":"0x08000180","attributes":[{"attribute":20,"name":"USE_IMMERSIVE_DARK_MODE","requestedValue":1,"hr":"0x00000000","readHr":"0x00000000","readValue":1,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":33,"name":"WINDOW_CORNER_PREFERENCE_ROUND","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_TRANSIENTWINDOW","requestedValue":3,"hr":"0x00000000","readHr":"0x00000000","readValue":3,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_MAINWINDOW","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false}],"defaultMinTrack":{"x":0,"y":0,"overrideEnabled":false},"nativeShortDefault":{"stage":"C:VariantChrome:native-6x30-default","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":6,"height":30},"immediate":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"settled":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortDefault":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"overriddenMinTrack":{"x":1,"y":1,"overrideEnabled":true},"nativeShortOverride":{"stage":"C:VariantChrome:native-6x30-override","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":6,"height":30},"immediate":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"settled":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortOverride":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"wmGetMinMaxInfoObserved":11,"visualBlurOrCornerVerified":false}],"D":{"queries":[{"target":"tool-noactivate","hwnd":"0x165087C","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":false,"desktopIdSuffix":"0000"},{"target":"ordinary-noactivate","hwnd":"0x1E00E18","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":false,"desktopIdSuffix":"0000"},{"target":"foregroundBefore","hwnd":"0x60B16","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":true,"desktopIdSuffix":"ad0a"}],"moves":[],"createInstanceHr":"0x00000000","currentGuidSource":"own ordinary-noactivate window, confirmed on-current; no foreground or foreign window moved","currentGuidObtained":false},"E":{"hr":"0x00000000","value":5,"name":"QUNS_ACCEPTS_NOTIFICATIONS","doNotDisturbSettingChanged":false,"fullscreenSettingChanged":false},"completed":true,"focusSamples":[{"stage":"VariantLayered:shown","foreground":"0x60B16","unchanged":true,"elapsedMs":933},{"stage":"A:\\\\.\\DISPLAY2:before","foreground":"0x60B16","unchanged":true,"elapsedMs":933},{"stage":"A:\\\\.\\DISPLAY2:after","foreground":"0x60B16","unchanged":true,"elapsedMs":992},{"stage":"A:\\\\.\\DISPLAY1:before","foreground":"0x60B16","unchanged":true,"elapsedMs":993},{"stage":"A:\\\\.\\DISPLAY1:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1042},{"stage":"B:initial:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1042},{"stage":"B:initial:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1094},{"stage":"B:capture-released","foreground":"0x60B16","unchanged":true,"elapsedMs":1100},{"stage":"B:step0:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1101},{"stage":"B:step0:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1161},{"stage":"B:step1:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1161},{"stage":"B:step1:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1211},{"stage":"B:step2:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1211},{"stage":"B:step2:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1260},{"stage":"B:step3:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1261},{"stage":"B:step3:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1310},{"stage":"VariantChrome:shown","foreground":"0x60B16","unchanged":true,"elapsedMs":1427},{"stage":"C:VariantLayered:normal:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1427},{"stage":"C:VariantLayered:normal:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1480},{"stage":"C:VariantLayered:USE_IMMERSIVE_DARK_MODE","foreground":"0x60B16","unchanged":true,"elapsedMs":1535},{"stage":"C:VariantLayered:WINDOW_CORNER_PREFERENCE_ROUND","foreground":"0x60B16","unchanged":true,"elapsedMs":1587},{"stage":"C:VariantLayered:SYSTEMBACKDROP_TRANSIENTWINDOW","foreground":"0x60B16","unchanged":true,"elapsedMs":1643},{"stage":"C:VariantLayered:SYSTEMBACKDROP_MAINWINDOW","foreground":"0x60B16","unchanged":true,"elapsedMs":1708},{"stage":"C:VariantLayered:native-6x30-default:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1709},{"stage":"C:VariantLayered:native-6x30-default:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1760},{"stage":"C:VariantLayered:wpf-size-default","foreground":"0x60B16","unchanged":true,"elapsedMs":1827},{"stage":"C:VariantLayered:native-6x30-override:before","foreground":"0x60B16","unchanged":true,"elapsedMs":1827},{"stage":"C:VariantLayered:native-6x30-override:after","foreground":"0x60B16","unchanged":true,"elapsedMs":1873},{"stage":"C:VariantLayered:wpf-size-override","foreground":"0x60B16","unchanged":true,"elapsedMs":2009},{"stage":"C:VariantLayered:restore-normal:before","foreground":"0x60B16","unchanged":true,"elapsedMs":2010},{"stage":"C:VariantLayered:restore-normal:after","foreground":"0x60B16","unchanged":true,"elapsedMs":2074},{"stage":"C:VariantChrome:normal:before","foreground":"0x60B16","unchanged":true,"elapsedMs":2074},{"stage":"C:VariantChrome:normal:after","foreground":"0x60B16","unchanged":true,"elapsedMs":2127},{"stage":"C:VariantChrome:USE_IMMERSIVE_DARK_MODE","foreground":"0x60B16","unchanged":true,"elapsedMs":2189},{"stage":"C:VariantChrome:WINDOW_CORNER_PREFERENCE_ROUND","foreground":"0x60B16","unchanged":true,"elapsedMs":2244},{"stage":"C:VariantChrome:SYSTEMBACKDROP_TRANSIENTWINDOW","foreground":"0x60B16","unchanged":true,"elapsedMs":2294},{"stage":"C:VariantChrome:SYSTEMBACKDROP_MAINWINDOW","foreground":"0x60B16","unchanged":true,"elapsedMs":2359},{"stage":"C:VariantChrome:native-6x30-default:before","foreground":"0x60B16","unchanged":true,"elapsedMs":2359},{"stage":"C:VariantChrome:native-6x30-default:after","foreground":"0x60B16","unchanged":true,"elapsedMs":2411},{"stage":"C:VariantChrome:wpf-size-default","foreground":"0x60B16","unchanged":true,"elapsedMs":2476},{"stage":"C:VariantChrome:native-6x30-override:before","foreground":"0x60B16","unchanged":true,"elapsedMs":2476},{"stage":"C:VariantChrome:native-6x30-override:after","foreground":"0x60B16","unchanged":true,"elapsedMs":2527},{"stage":"C:VariantChrome:wpf-size-override","foreground":"0x60B16","unchanged":true,"elapsedMs":2656},{"stage":"C:VariantChrome:restore-normal:before","foreground":"0x60B16","unchanged":true,"elapsedMs":2656},{"stage":"C:VariantChrome:restore-normal:after","foreground":"0x60B16","unchanged":true,"elapsedMs":2711},{"stage":"OrdinaryNoActivate:shown","foreground":"0x60B16","unchanged":true,"elapsedMs":2794},{"stage":"E:notification-query","foreground":"0x60B16","unchanged":true,"elapsedMs":2809}],"end":{"elapsedMs":2825,"foregroundAfter":"0x60B16","foregroundUnchanged":true,"captureAfter":"0x0","windowsClosed":3}}
```

```json
{
  "windowsBuild": 26300,
  "processId": 25732,
  "exitCode": 0,
  "processElapsedMs": 3386,
  "timedOut": false,
  "exited": true,
  "remainingProbeProcesses": 0,
  "windowsTempDirectoryExistsAfterCleanup": false,
  "copiedFromWslToWindowsTemp": true,
  "createNoWindow": true
}
```

### 补测运行

```json
{"environment":{"utc":"2026-11-29T15:21:04.7792793Z","windowsVersion":"10.0.26300.0","runtime":".NET 8.0.34","processId":11180,"foregroundBefore":"0x700760","perMonitorV2":true,"systemMinTrack":{"x":170,"y":47},"virtualScreen":{"x":-2560,"y":0,"width":6000,"height":1440}},"A":{"monitors":[{"device":"\\\\.\\DISPLAY2","primary":true,"rcMonitor":{"left":0,"top":0,"right":3440,"bottom":1440,"width":3440,"height":1440},"rcWork":{"left":0,"top":0,"right":3440,"bottom":1380,"width":3440,"height":1380},"dpiX":120,"dpiY":120,"scaleX":1.25,"scaleY":1.25,"getDpiForMonitorHr":"0x00000000"},{"device":"\\\\.\\DISPLAY1","primary":false,"rcMonitor":{"left":-2560,"top":0,"right":0,"bottom":1440,"width":2560,"height":1440},"rcWork":{"left":-2560,"top":0,"right":0,"bottom":1380,"width":2560,"height":1380},"dpiX":120,"dpiY":120,"scaleX":1.25,"scaleY":1.25,"getDpiForMonitorHr":"0x00000000"}],"hasNegativeX":true,"mixedDpi":false,"placements":[{"stage":"A:\\\\.\\DISPLAY2","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":240,"height":160},"immediate":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"settled":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"A:\\\\.\\DISPLAY1","setWindowPos":true,"win32Error":0,"requested":{"x":-2536,"y":24,"width":240,"height":160},"immediate":{"left":-2536,"top":24,"right":-2296,"bottom":184,"width":240,"height":160},"settled":{"left":-2536,"top":24,"right":-2296,"bottom":184,"width":240,"height":160},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120}]},"B":{"hwnd":"0x4A0E80","exStyle":"0x08080180","isActive":false,"showActivated":false,"capture":{"wpfReturn":true,"before":"0x0","during":"0x4A0E80","hwndMatches":true,"released":"0x0","foregroundUnchanged":true,"realPointerMovedByProbe":false,"externalMouseRoutingTested":false},"mouseActivateHookReturn":3,"mouseActivateMessagesObserved":0,"trajectory":[{"stage":"B:step0","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":30,"height":130},"immediate":{"left":24,"top":24,"right":54,"bottom":154,"width":30,"height":130},"settled":{"left":24,"top":24,"right":54,"bottom":154,"width":30,"height":130},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step1","setWindowPos":true,"win32Error":0,"requested":{"x":32,"y":28,"width":130,"height":30},"immediate":{"left":32,"top":28,"right":162,"bottom":58,"width":130,"height":30},"settled":{"left":32,"top":28,"right":162,"bottom":58,"width":130,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step2","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":32,"width":30,"height":130},"immediate":{"left":40,"top":32,"right":70,"bottom":162,"width":30,"height":130},"settled":{"left":40,"top":32,"right":70,"bottom":162,"width":30,"height":130},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},{"stage":"B:step3","setWindowPos":true,"win32Error":0,"requested":{"x":48,"y":36,"width":130,"height":30},"immediate":{"left":48,"top":36,"right":178,"bottom":66,"width":130,"height":30},"settled":{"left":48,"top":36,"right":178,"bottom":66,"width":130,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120}]},"C":[{"variant":"VariantLayered","hwnd":"0x4A0E80","allowsTransparency":true,"windowStyle":"None","baselineResizeMode":"CanResize","finalResizeMode":"NoResize","style":"0x16080000","exStyle":"0x08080080","attributes":[{"attribute":20,"name":"USE_IMMERSIVE_DARK_MODE","requestedValue":1,"hr":"0x00000000","readHr":"0x00000000","readValue":1,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":33,"name":"WINDOW_CORNER_PREFERENCE_ROUND","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_TRANSIENTWINDOW","requestedValue":3,"hr":"0x00000000","readHr":"0x00000000","readValue":3,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_MAINWINDOW","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":24,"top":24,"right":264,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false}],"defaultMinTrack":{"x":0,"y":0,"overrideEnabled":false},"nativeShortDefault":{"stage":"C:VariantLayered:native-6x30-default","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":6,"height":30},"immediate":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"settled":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortDefault":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"overriddenMinTrack":{"x":1,"y":1,"overrideEnabled":true},"nativeShortOverride":{"stage":"C:VariantLayered:native-6x30-override","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":6,"height":30},"immediate":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"settled":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortOverride":{"left":24,"top":24,"right":40,"bottom":54,"width":16,"height":30},"wmGetMinMaxInfoObserved":24,"noResizeShort":{"stage":"C:VariantLayered:noresize-6x30","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":6,"height":30},"immediate":{"left":24,"top":24,"right":30,"bottom":54,"width":6,"height":30},"settled":{"left":24,"top":24,"right":30,"bottom":54,"width":6,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},"noResizeHorizontal":{"stage":"C:VariantLayered:noresize-30x6","setWindowPos":true,"win32Error":0,"requested":{"x":24,"y":24,"width":30,"height":6},"immediate":{"left":24,"top":24,"right":54,"bottom":30,"width":30,"height":6},"settled":{"left":24,"top":24,"right":54,"bottom":30,"width":30,"height":6},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},"noResizeWpfShort":{"left":24,"top":24,"right":30,"bottom":54,"width":6,"height":30},"incomingMinTrackSamples":[{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":0,"y":0,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":0,"y":0,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"}],"visualBlurOrCornerVerified":false},{"variant":"VariantChrome","hwnd":"0x1080F6E","allowsTransparency":false,"windowStyle":"None","baselineResizeMode":"CanResize","finalResizeMode":"NoResize","style":"0x16080000","exStyle":"0x08000080","attributes":[{"attribute":20,"name":"USE_IMMERSIVE_DARK_MODE","requestedValue":1,"hr":"0x00000000","readHr":"0x00000000","readValue":1,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":33,"name":"WINDOW_CORNER_PREFERENCE_ROUND","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_TRANSIENTWINDOW","requestedValue":3,"hr":"0x00000000","readHr":"0x00000000","readValue":3,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false},{"attribute":38,"name":"SYSTEMBACKDROP_MAINWINDOW","requestedValue":2,"hr":"0x00000000","readHr":"0x00000000","readValue":2,"frameBoundsHr":"0x00000000","extendedFrameBounds":{"left":40,"top":24,"right":280,"bottom":184,"width":240,"height":160},"foregroundUnchanged":true,"isActive":false}],"defaultMinTrack":{"x":0,"y":0,"overrideEnabled":false},"nativeShortDefault":{"stage":"C:VariantChrome:native-6x30-default","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":6,"height":30},"immediate":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"settled":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortDefault":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"overriddenMinTrack":{"x":1,"y":1,"overrideEnabled":true},"nativeShortOverride":{"stage":"C:VariantChrome:native-6x30-override","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":6,"height":30},"immediate":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"settled":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"errorPx":{"x":0,"y":0,"width":10,"height":0},"getDpiForWindow":120},"wpfShortOverride":{"left":40,"top":24,"right":56,"bottom":54,"width":16,"height":30},"wmGetMinMaxInfoObserved":17,"noResizeShort":{"stage":"C:VariantChrome:noresize-6x30","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":6,"height":30},"immediate":{"left":40,"top":24,"right":46,"bottom":54,"width":6,"height":30},"settled":{"left":40,"top":24,"right":46,"bottom":54,"width":6,"height":30},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},"noResizeHorizontal":{"stage":"C:VariantChrome:noresize-30x6","setWindowPos":true,"win32Error":0,"requested":{"x":40,"y":24,"width":30,"height":6},"immediate":{"left":40,"top":24,"right":70,"bottom":30,"width":30,"height":6},"settled":{"left":40,"top":24,"right":70,"bottom":30,"width":30,"height":6},"errorPx":{"x":0,"y":0,"width":0,"height":0},"getDpiForWindow":120},"noResizeWpfShort":{"left":40,"top":24,"right":46,"bottom":54,"width":6,"height":30},"incomingMinTrackSamples":[{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":0,"y":0,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":false,"resizeMode":"CanResize"},{"x":0,"y":0,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":16,"y":16,"overrideEnabled":true,"resizeMode":"CanResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"},{"x":2,"y":2,"overrideEnabled":false,"resizeMode":"NoResize"}],"visualBlurOrCornerVerified":false}],"CMaterialPixels":{"controlledBacking":"own opaque two-column WPF content RGB(32,32,32)/RGB(224,224,224); no user screenshot saved","samples":[{"name":"controlled-backing","pixels":[{"offsetX":40,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null}],"inactive":true},{"name":"NONE","hr":"0x00000000","dwmFlushHr":"0x00000000","pixels":[{"offsetX":40,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null}],"inactive":true},{"name":"ACRYLIC_TRANSIENTWINDOW","hr":"0x00000000","dwmFlushHr":"0x00000000","pixels":[{"offsetX":40,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null}],"inactive":true},{"name":"MICA_MAINWINDOW","hr":"0x00000000","dwmFlushHr":"0x00000000","pixels":[{"offsetX":40,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":40,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":60,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":90,"ownWindowAtPoint":false,"valid":false,"rgb":null},{"offsetX":190,"offsetY":120,"ownWindowAtPoint":false,"valid":false,"rgb":null}],"inactive":true}],"enableTransparency":0,"highContrast":false},"D":{"queries":[{"target":"tool-noactivate","hwnd":"0x4A0E80","owner":"0x16600E4","exStyle":"0x08080080","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":false,"desktopIdSuffix":"0000"},{"target":"ordinary-noactivate","hwnd":"0x10A02F0","owner":"0x370DF6","exStyle":"0x08000100","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":false,"desktopIdSuffix":"0000"},{"target":"foregroundBefore","hwnd":"0x700760","owner":"0x0","exStyle":"0x00200100","isOnCurrentHr":"0x00000000","onCurrent":true,"desktopIdHr":"0x00000000","desktopIdNonZero":true,"desktopIdSuffix":"ad0a"}],"moves":[{"target":"VariantLayered","hr":"0x00000000","desktopIdAfterHr":"0x00000000","desktopIdAfterNonZero":false,"desktopIdAfterSuffix":"0000","desktopIdAfterMatchesTarget":false,"isOnCurrentAfterHr":"0x00000000","onCurrentAfter":true,"foregroundUnchanged":true},{"target":"OrdinaryNoActivate","hr":"0x00000000","desktopIdAfterHr":"0x00000000","desktopIdAfterNonZero":false,"desktopIdAfterSuffix":"0000","desktopIdAfterMatchesTarget":false,"isOnCurrentAfterHr":"0x00000000","onCurrentAfter":true,"foregroundUnchanged":true}],"createInstanceHr":"0x00000000","currentGuidSource":"foregroundBefore, IsWindowOnCurrentVirtualDesktop=true and nonzero ID; query only, never moved","currentGuidObtained":true},"E":{"hr":"0x00000000","value":5,"name":"QUNS_ACCEPTS_NOTIFICATIONS","doNotDisturbSettingChanged":false,"fullscreenSettingChanged":false},"completed":true,"focusSamples":[{"stage":"VariantLayered:shown","foreground":"0x700760","unchanged":true,"elapsedMs":479},{"stage":"A:\\\\.\\DISPLAY2:before","foreground":"0x700760","unchanged":true,"elapsedMs":480},{"stage":"A:\\\\.\\DISPLAY2:after","foreground":"0x700760","unchanged":true,"elapsedMs":528},{"stage":"A:\\\\.\\DISPLAY1:before","foreground":"0x700760","unchanged":true,"elapsedMs":529},{"stage":"A:\\\\.\\DISPLAY1:after","foreground":"0x700760","unchanged":true,"elapsedMs":576},{"stage":"B:initial:before","foreground":"0x700760","unchanged":true,"elapsedMs":576},{"stage":"B:initial:after","foreground":"0x700760","unchanged":true,"elapsedMs":626},{"stage":"B:capture-released","foreground":"0x700760","unchanged":true,"elapsedMs":632},{"stage":"B:step0:before","foreground":"0x700760","unchanged":true,"elapsedMs":632},{"stage":"B:step0:after","foreground":"0x700760","unchanged":true,"elapsedMs":681},{"stage":"B:step1:before","foreground":"0x700760","unchanged":true,"elapsedMs":681},{"stage":"B:step1:after","foreground":"0x700760","unchanged":true,"elapsedMs":734},{"stage":"B:step2:before","foreground":"0x700760","unchanged":true,"elapsedMs":734},{"stage":"B:step2:after","foreground":"0x700760","unchanged":true,"elapsedMs":791},{"stage":"B:step3:before","foreground":"0x700760","unchanged":true,"elapsedMs":791},{"stage":"B:step3:after","foreground":"0x700760","unchanged":true,"elapsedMs":842},{"stage":"VariantChrome:shown","foreground":"0x700760","unchanged":true,"elapsedMs":957},{"stage":"C:VariantLayered:normal:before","foreground":"0x700760","unchanged":true,"elapsedMs":957},{"stage":"C:VariantLayered:normal:after","foreground":"0x700760","unchanged":true,"elapsedMs":1009},{"stage":"C:VariantLayered:USE_IMMERSIVE_DARK_MODE","foreground":"0x700760","unchanged":true,"elapsedMs":1075},{"stage":"C:VariantLayered:WINDOW_CORNER_PREFERENCE_ROUND","foreground":"0x700760","unchanged":true,"elapsedMs":1125},{"stage":"C:VariantLayered:SYSTEMBACKDROP_TRANSIENTWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":1179},{"stage":"C:VariantLayered:SYSTEMBACKDROP_MAINWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":1241},{"stage":"C:VariantLayered:native-6x30-default:before","foreground":"0x700760","unchanged":true,"elapsedMs":1242},{"stage":"C:VariantLayered:native-6x30-default:after","foreground":"0x700760","unchanged":true,"elapsedMs":1292},{"stage":"C:VariantLayered:wpf-size-default","foreground":"0x700760","unchanged":true,"elapsedMs":1360},{"stage":"C:VariantLayered:native-6x30-override:before","foreground":"0x700760","unchanged":true,"elapsedMs":1360},{"stage":"C:VariantLayered:native-6x30-override:after","foreground":"0x700760","unchanged":true,"elapsedMs":1408},{"stage":"C:VariantLayered:wpf-size-override","foreground":"0x700760","unchanged":true,"elapsedMs":1541},{"stage":"C:VariantLayered:noresize-6x30:before","foreground":"0x700760","unchanged":true,"elapsedMs":1575},{"stage":"C:VariantLayered:noresize-6x30:after","foreground":"0x700760","unchanged":true,"elapsedMs":1640},{"stage":"C:VariantLayered:noresize-30x6:before","foreground":"0x700760","unchanged":true,"elapsedMs":1640},{"stage":"C:VariantLayered:noresize-30x6:after","foreground":"0x700760","unchanged":true,"elapsedMs":1695},{"stage":"C:VariantLayered:noresize-wpf-size","foreground":"0x700760","unchanged":true,"elapsedMs":1825},{"stage":"C:VariantLayered:restore-normal:before","foreground":"0x700760","unchanged":true,"elapsedMs":1825},{"stage":"C:VariantLayered:restore-normal:after","foreground":"0x700760","unchanged":true,"elapsedMs":1875},{"stage":"C:VariantChrome:normal:before","foreground":"0x700760","unchanged":true,"elapsedMs":1875},{"stage":"C:VariantChrome:normal:after","foreground":"0x700760","unchanged":true,"elapsedMs":1926},{"stage":"C:VariantChrome:USE_IMMERSIVE_DARK_MODE","foreground":"0x700760","unchanged":true,"elapsedMs":1981},{"stage":"C:VariantChrome:WINDOW_CORNER_PREFERENCE_ROUND","foreground":"0x700760","unchanged":true,"elapsedMs":2039},{"stage":"C:VariantChrome:SYSTEMBACKDROP_TRANSIENTWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":2093},{"stage":"C:VariantChrome:SYSTEMBACKDROP_MAINWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":2144},{"stage":"C:VariantChrome:native-6x30-default:before","foreground":"0x700760","unchanged":true,"elapsedMs":2144},{"stage":"C:VariantChrome:native-6x30-default:after","foreground":"0x700760","unchanged":true,"elapsedMs":2192},{"stage":"C:VariantChrome:wpf-size-default","foreground":"0x700760","unchanged":true,"elapsedMs":2259},{"stage":"C:VariantChrome:native-6x30-override:before","foreground":"0x700760","unchanged":true,"elapsedMs":2259},{"stage":"C:VariantChrome:native-6x30-override:after","foreground":"0x700760","unchanged":true,"elapsedMs":2309},{"stage":"C:VariantChrome:wpf-size-override","foreground":"0x700760","unchanged":true,"elapsedMs":2441},{"stage":"C:VariantChrome:noresize-6x30:before","foreground":"0x700760","unchanged":true,"elapsedMs":2476},{"stage":"C:VariantChrome:noresize-6x30:after","foreground":"0x700760","unchanged":true,"elapsedMs":2536},{"stage":"C:VariantChrome:noresize-30x6:before","foreground":"0x700760","unchanged":true,"elapsedMs":2536},{"stage":"C:VariantChrome:noresize-30x6:after","foreground":"0x700760","unchanged":true,"elapsedMs":2590},{"stage":"C:VariantChrome:noresize-wpf-size","foreground":"0x700760","unchanged":true,"elapsedMs":2717},{"stage":"C:VariantChrome:restore-normal:before","foreground":"0x700760","unchanged":true,"elapsedMs":2717},{"stage":"C:VariantChrome:restore-normal:after","foreground":"0x700760","unchanged":true,"elapsedMs":2764},{"stage":"C:pixels-backing:before","foreground":"0x700760","unchanged":true,"elapsedMs":2769},{"stage":"C:pixels-backing:after","foreground":"0x700760","unchanged":true,"elapsedMs":2815},{"stage":"C:pixels-chrome:before","foreground":"0x700760","unchanged":true,"elapsedMs":2819},{"stage":"C:pixels-chrome:after","foreground":"0x700760","unchanged":true,"elapsedMs":2868},{"stage":"C:pixels:NONE","foreground":"0x700760","unchanged":true,"elapsedMs":2976},{"stage":"C:pixels:ACRYLIC_TRANSIENTWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":3093},{"stage":"C:pixels:MICA_MAINWINDOW","foreground":"0x700760","unchanged":true,"elapsedMs":3210},{"stage":"OrdinaryNoActivate:shown","foreground":"0x700760","unchanged":true,"elapsedMs":3290},{"stage":"D:move:VariantLayered","foreground":"0x700760","unchanged":true,"elapsedMs":3300},{"stage":"D:move:OrdinaryNoActivate","foreground":"0x700760","unchanged":true,"elapsedMs":3300},{"stage":"E:notification-query","foreground":"0x700760","unchanged":true,"elapsedMs":3301}],"end":{"elapsedMs":3316,"foregroundAfter":"0x700760","foregroundUnchanged":true,"captureAfter":"0x0","windowsClosed":3}}
```

```json
{
  "windowsBuild": 26300,
  "processId": 11180,
  "exitCode": 0,
  "processElapsedMs": 3744,
  "timedOut": false,
  "exited": true,
  "remainingProbeProcesses": 0,
  "windowsTempDirectoryExistsAfterCleanup": false,
  "copiedFromWslToWindowsTemp": true,
  "createNoWindow": true
}
```

## 精确复现：一次性探针源码

下面四个文件属于 throwaway instrument，不是生产代码。复制到 `/tmp/win-ntf-win11-probe` 后运行：

```bash
# 先检查宿主 Desktop Runtime，不修改系统安装。
powershell.exe -NoProfile -NonInteractive -Command 'dotnet --list-runtimes'
# 本次已确认 Microsoft.WindowsDesktop.App 8.0.34，故用 false；无 8.* Desktop Runtime 则改 true。
dotnet publish /tmp/win-ntf-win11-probe/Probe.csproj -c Release -r win-x64 --self-contained false -o /tmp/win-ntf-win11-probe/publish -v minimal
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File '\\wsl.localhost\Ubuntu\tmp\win-ntf-win11-probe\run.ps1'
# 运行 harness 会复制 JSON/清理证据回上述 WSL 临时目录，再删除 Windows TEMP 下发布物。
# 取出需要的观测后删除整个 WSL 临时目录：
rm -rf /tmp/win-ntf-win11-probe
```

本次 WSL distro 是 Ubuntu；不同 distro 要把 run.ps1 的 `$source` 及最后命令改为实际 `wslpath -w /tmp/win-ntf-win11-probe` 所给 UNC。harness 遇到预存同名 Windows TEMP 目录或已有同名探针进程会拒绝覆盖。**不要为获得视觉证据擅自激活窗口、置顶、打开透明效果或切换桌面。**

### Probe.csproj

<!-- probe-file:Probe.csproj -->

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
    <AssemblyName>WinNtfSpikeProbe</AssemblyName>
  </PropertyGroup>
</Project>
```

### app.manifest

<!-- probe-file:app.manifest -->

```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="WinNtfSpikeProbe" />
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges><requestedExecutionLevel level="asInvoker" uiAccess="false" /></requestedPrivileges></security></trustInfo>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
  </windowsSettings></application>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" /></application></compatibility>
</assembly>
```

### Program.cs

<!-- probe-file:Program.cs -->

```csharp
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

static class Program
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static readonly Dictionary<string, object?> Result = new();
    static readonly List<object> FocusSamples = new();
    static readonly List<ProbeWindow> Windows = new();
    static readonly List<Monitor> Monitors = new();
    static IntPtr Foreground;
    static string LogPath = "";
    static int ExitCode;
    static string Hr(int hr) => $"0x{unchecked((uint)hr):X8}";
    static string Handle(IntPtr hwnd) => $"0x{hwnd.ToInt64():X}";
    static object Rect(RECT r) => new { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom, width = r.Right - r.Left, height = r.Bottom - r.Top };
    static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    static void Focus(string stage)
    {
        var fg = Native.GetForegroundWindow();
        FocusSamples.Add(new { stage, foreground = Handle(fg), unchanged = fg == Foreground, elapsedMs = Clock.ElapsedMilliseconds });
        Check(fg == Foreground, "Foreground changed; aborting without attempting to restore it.");
        Check(Clock.ElapsedMilliseconds < 7500, "Safety time budget reached.");
    }
    static POINT SafeCorner(Monitor m, int offset = 0)
    {
        Check(Native.GetCursorPos(out var cursor), "GetCursorPos failed.");
        var r = m.Info.Work;
        var choices = new[] { new POINT(r.Left + 24 + offset, r.Top + 24), new POINT(r.Right - 300 - offset, r.Top + 24), new POINT(r.Left + 24 + offset, r.Bottom - 240), new POINT(r.Right - 300 - offset, r.Bottom - 240) };
        foreach (var p in choices)
            if (!(cursor.X >= p.X - 40 && cursor.X < p.X + 300 && cursor.Y >= p.Y - 40 && cursor.Y < p.Y + 220)) return p;
        throw new InvalidOperationException("No corner clear of real pointer.");
    }
    static async Task<object> Place(ProbeWindow w, POINT p, int width, int height, string stage)
    {
        Focus(stage + ":before");
        Check(Native.GetCursorPos(out var cursor), "GetCursorPos failed.");
        Check(!(cursor.X >= p.X && cursor.X < p.X + Math.Max(300, width) && cursor.Y >= p.Y && cursor.Y < p.Y + Math.Max(200, height)), "Real pointer entered probe area; aborting.");
        var ok = Native.SetWindowPos(w.Handle, IntPtr.Zero, p.X, p.Y, width, height, 0x0010 | 0x0004);
        var error = ok ? 0 : Marshal.GetLastWin32Error();
        Check(Native.GetWindowRect(w.Handle, out var immediate), "GetWindowRect failed.");
        await Task.Delay(45);
        Check(Native.GetWindowRect(w.Handle, out var settled), "GetWindowRect failed.");
        Focus(stage + ":after");
        return new { stage, setWindowPos = ok, win32Error = error, requested = new { x = p.X, y = p.Y, width, height }, immediate = Rect(immediate), settled = Rect(settled), errorPx = new { x = settled.Left - p.X, y = settled.Top - p.Y, width = settled.Right - settled.Left - width, height = settled.Bottom - settled.Top - height }, getDpiForWindow = Native.GetDpiForWindow(w.Handle) };
    }
    static async Task<ProbeWindow> Show(string name, bool layered, bool tool, bool chrome, POINT p)
    {
        var w = new ProbeWindow(name, layered, tool, chrome) { Left = p.X, Top = p.Y };
        Windows.Add(w);
        new WindowInteropHelper(w).EnsureHandle();
        Check(Native.SetWindowPos(w.Handle, IntPtr.Zero, p.X, p.Y, 240, 160, 0x0010 | 0x0004), "Initial positioning failed.");
        w.Show();
        await Task.Delay(60);
        Focus(name + ":shown");
        return w;
    }
    [STAThread]
    static int Main(string[] args)
    {
        Foreground = Native.GetForegroundWindow();
        LogPath = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "observations.json");
        using var watchdog = new System.Threading.Timer(_ => Environment.Exit(124), null, 8000, Timeout.Infinite);
        Result["environment"] = new { utc = DateTime.UtcNow.ToString("O"), windowsVersion = Environment.OSVersion.Version.ToString(), runtime = RuntimeInformation.FrameworkDescription, processId = Environment.ProcessId, foregroundBefore = Handle(Foreground), perMonitorV2 = Native.AreDpiAwarenessContextsEqual(Native.GetThreadDpiAwarenessContext(), new IntPtr(-4)), systemMinTrack = new { x = Native.GetSystemMetrics(34), y = Native.GetSystemMetrics(35) }, virtualScreen = new { x = Native.GetSystemMetrics(76), y = Native.GetSystemMetrics(77), width = Native.GetSystemMetrics(78), height = Native.GetSystemMetrics(79) } };
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            try { await Run(); Result["completed"] = true; }
            catch (Exception ex) { ExitCode = 1; Result["completed"] = false; Result["error"] = ex.ToString(); }
            finally
            {
                foreach (var w in Windows) { w.ReleaseMouseCapture(); w.Close(); }
                Native.ReleaseCapture();
                Result["focusSamples"] = FocusSamples;
                Result["end"] = new { elapsedMs = Clock.ElapsedMilliseconds, foregroundAfter = Handle(Native.GetForegroundWindow()), foregroundUnchanged = Native.GetForegroundWindow() == Foreground, captureAfter = Handle(Native.GetCapture()), windowsClosed = Windows.Count };
                var json = JsonSerializer.Serialize(Result, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(LogPath, json);
                Console.WriteLine(json);
                app.Shutdown(ExitCode);
            }
        }));
        app.Run();
        return ExitCode;
    }
    static async Task Run()
    {
        Check(Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>(), Device = "" };
            Check(Native.GetMonitorInfoW(monitor, ref info), "GetMonitorInfoW failed.");
            var hr = Native.GetDpiForMonitor(monitor, 0, out var x, out var y);
            Monitors.Add(new Monitor(monitor, info, x, y, hr));
            return true;
        }, IntPtr.Zero), "EnumDisplayMonitors failed.");
        Check(Monitors.Count > 0, "No displays.");
        var main = Monitors.First(m => (m.Info.Flags & 1) != 0);
        var a = new List<object>();
        Result["A"] = new { monitors = Monitors.Select(m => new { device = m.Info.Device, primary = (m.Info.Flags & 1) != 0, rcMonitor = Rect(m.Info.Monitor), rcWork = Rect(m.Info.Work), dpiX = m.X, dpiY = m.Y, scaleX = m.X / 96.0, scaleY = m.Y / 96.0, getDpiForMonitorHr = Hr(m.DpiHr) }).ToArray(), hasNegativeX = Monitors.Any(m => m.Info.Monitor.Left < 0), mixedDpi = Monitors.Select(m => m.X).Distinct().Count() > 1, placements = a };
        var layered = await Show("VariantLayered", true, true, false, SafeCorner(main));
        foreach (var m in Monitors) a.Add(await Place(layered, SafeCorner(m), 240, 160, "A:" + m.Info.Device));
        var origin = SafeCorner(main);
        await Place(layered, origin, 240, 160, "B:initial");
        var captureFgBefore = Native.GetForegroundWindow();
        var captureBefore = Native.GetCapture();
        var captured = layered.CaptureMouse();
        var captureHandle = Native.GetCapture();
        var captureFgAfter = Native.GetForegroundWindow();
        layered.ReleaseMouseCapture();
        var captureReleased = Native.GetCapture();
        Focus("B:capture-released");
        var moves = new List<object>();
        Result["B"] = new { hwnd = Handle(layered.Handle), exStyle = $"0x{Native.GetWindowLongPtrW(layered.Handle, -20).ToInt64():X8}", isActive = layered.IsActive, showActivated = layered.ShowActivated, capture = new { wpfReturn = captured, before = Handle(captureBefore), during = Handle(captureHandle), hwndMatches = captureHandle == layered.Handle, released = Handle(captureReleased), foregroundUnchanged = captureFgBefore == captureFgAfter && captureFgAfter == Foreground, realPointerMovedByProbe = false, externalMouseRoutingTested = false }, mouseActivateHookReturn = 3, mouseActivateMessagesObserved = layered.MouseActivateCount, trajectory = moves };
        for (int i = 0; i < 4; i++) moves.Add(await Place(layered, new POINT(origin.X + i * 8, origin.Y + i * 4), i % 2 == 0 ? 30 : 130, i % 2 == 0 ? 130 : 30, "B:step" + i));

        var chrome = await Show("VariantChrome", false, true, true, SafeCorner(main, 16));
        var c = new List<object>();
        Result["C"] = c;
        foreach (var w in new[] { layered, chrome })
        {
            var point = SafeCorner(main, w == chrome ? 16 : 0);
            await Place(w, point, 240, 160, "C:" + w.Title + ":normal");
            var attributes = new List<object>();
            foreach (var setting in new[] { (attribute: 20, value: 1, name: "USE_IMMERSIVE_DARK_MODE"), (attribute: 33, value: 2, name: "WINDOW_CORNER_PREFERENCE_ROUND"), (attribute: 38, value: 3, name: "SYSTEMBACKDROP_TRANSIENTWINDOW"), (attribute: 38, value: 2, name: "SYSTEMBACKDROP_MAINWINDOW") })
            {
                int value = setting.value;
                int hr = Native.DwmSetWindowAttribute(w.Handle, setting.attribute, ref value, sizeof(int));
                await Task.Delay(50);
                int boundsHr = Native.DwmGetWindowAttribute(w.Handle, 9, out RECT bounds, Marshal.SizeOf<RECT>());
                int readHr = Native.DwmGetWindowAttributeInt(w.Handle, setting.attribute, out int readValue, sizeof(int));
                attributes.Add(new { attribute = setting.attribute, name = setting.name, requestedValue = value, hr = Hr(hr), readHr = Hr(readHr), readValue, frameBoundsHr = Hr(boundsHr), extendedFrameBounds = Rect(bounds), foregroundUnchanged = Native.GetForegroundWindow() == Foreground, isActive = w.IsActive });
                Focus("C:" + w.Title + ":" + setting.name);
            }
            var defaultTrack = QueryMinTrack(w);
            var nativeShort = await Place(w, point, 6, 30, "C:" + w.Title + ":native-6x30-default");
            var dpi = Native.GetDpiForWindow(w.Handle) / 96.0;
            w.Width = 6 / dpi; w.Height = 30 / dpi;
            await Task.Delay(65);
            Native.GetWindowRect(w.Handle, out var wpfDefault);
            Focus("C:" + w.Title + ":wpf-size-default");
            w.OverrideMinTrack = true;
            var overriddenTrack = QueryMinTrack(w);
            var overriddenShort = await Place(w, point, 6, 30, "C:" + w.Title + ":native-6x30-override");
            w.Width = 240 / dpi; w.Height = 160 / dpi; await Task.Delay(30);
            w.Width = 6 / dpi; w.Height = 30 / dpi; await Task.Delay(65);
            Native.GetWindowRect(w.Handle, out var wpfOverride);
            Focus("C:" + w.Title + ":wpf-size-override");
            w.ResizeMode = ResizeMode.NoResize; w.OverrideMinTrack = false; await Task.Delay(30); var noResizeShort = await Place(w, point, 6, 30, "C:" + w.Title + ":noresize-6x30"); var noResizeHorizontal = await Place(w, point, 30, 6, "C:" + w.Title + ":noresize-30x6"); w.Width = 240 / dpi; w.Height = 160 / dpi; await Task.Delay(30); w.Width = 6 / dpi; w.Height = 30 / dpi; await Task.Delay(65); Native.GetWindowRect(w.Handle, out var noResizeWpf); Focus("C:" + w.Title + ":noresize-wpf-size");
            c.Add(new { variant = w.Title, hwnd = Handle(w.Handle), allowsTransparency = w.AllowsTransparency, windowStyle = w.WindowStyle.ToString(), baselineResizeMode = "CanResize", finalResizeMode = w.ResizeMode.ToString(), style = $"0x{Native.GetWindowLongPtrW(w.Handle, -16).ToInt64():X8}", exStyle = $"0x{Native.GetWindowLongPtrW(w.Handle, -20).ToInt64():X8}", attributes, defaultMinTrack = defaultTrack, nativeShortDefault = nativeShort, wpfShortDefault = Rect(wpfDefault), overriddenMinTrack = overriddenTrack, nativeShortOverride = overriddenShort, wpfShortOverride = Rect(wpfOverride), wmGetMinMaxInfoObserved = w.MinMaxCount, noResizeShort, noResizeHorizontal, noResizeWpfShort = Rect(noResizeWpf), incomingMinTrackSamples = w.MinTrackSamples, visualBlurOrCornerVerified = false });
            await Place(w, point, 240, 160, "C:" + w.Title + ":restore-normal");
        }
        await SampleMaterials(layered, chrome, SafeCorner(main, 16));
        var ordinary = await Show("OrdinaryNoActivate", false, false, false, SafeCorner(main, 32));
        object? manager = null;
        var desktopQueries = new List<object>();
        var desktopMoves = new List<object>();
        Result["D"] = new Dictionary<string, object?> { ["queries"] = desktopQueries, ["moves"] = desktopMoves };
        var d = (Dictionary<string, object?>)Result["D"]!;
        int comHr = Native.CoCreateInstance(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"), IntPtr.Zero, 1, new Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), out manager);
        d["createInstanceHr"] = Hr(comHr);
        if (comHr >= 0 && manager is IVirtualDesktopManager vdm)
        {
            try
            {
                Guid current = Guid.Empty;
                string currentGuidSource = "none";
                foreach (var target in new[] { (name: "tool-noactivate", hwnd: layered.Handle), (name: "ordinary-noactivate", hwnd: ordinary.Handle), (name: "foregroundBefore", hwnd: Foreground) })
                {
                    int onHr = vdm.IsWindowOnCurrentVirtualDesktop(target.hwnd, out bool on);
                    int idHr = vdm.GetWindowDesktopId(target.hwnd, out Guid id);
                    desktopQueries.Add(new { target = target.name, hwnd = Handle(target.hwnd), owner = Handle(Native.GetWindow(target.hwnd, 4)), exStyle = $"0x{Native.GetWindowLongPtrW(target.hwnd, -20).ToInt64():X8}", isOnCurrentHr = Hr(onHr), onCurrent = on, desktopIdHr = Hr(idHr), desktopIdNonZero = id != Guid.Empty, desktopIdSuffix = id == Guid.Empty ? "0000" : id.ToString("N")[^4..] });
                    if (target.name == "ordinary-noactivate" && onHr >= 0 && on && idHr >= 0 && id != Guid.Empty) current = id;
                    if (current == Guid.Empty && target.name == "foregroundBefore" && onHr >= 0 && on && idHr >= 0 && id != Guid.Empty) { current = id; currentGuidSource = "foregroundBefore, IsWindowOnCurrentVirtualDesktop=true and nonzero ID; query only, never moved"; }
                }
                d["currentGuidSource"] = currentGuidSource;
                d["currentGuidObtained"] = current != Guid.Empty;
                if (current != Guid.Empty)
                    foreach (var w in new[] { layered, ordinary })
                    {
                        var before = Native.GetForegroundWindow();
                        int hr = vdm.MoveWindowToDesktop(w.Handle, ref current);
                        int afterIdHr = vdm.GetWindowDesktopId(w.Handle, out Guid afterId); int afterOnHr = vdm.IsWindowOnCurrentVirtualDesktop(w.Handle, out bool afterOn);
                        desktopMoves.Add(new { target = w.Title, hr = Hr(hr), desktopIdAfterHr = Hr(afterIdHr), desktopIdAfterNonZero = afterId != Guid.Empty, desktopIdAfterSuffix = afterId == Guid.Empty ? "0000" : afterId.ToString("N")[^4..], desktopIdAfterMatchesTarget = afterId == current, isOnCurrentAfterHr = Hr(afterOnHr), onCurrentAfter = afterOn, foregroundUnchanged = Native.GetForegroundWindow() == before && before == Foreground });
                        Focus("D:move:" + w.Title);
                    }
            }
            finally { Marshal.FinalReleaseComObject(manager); }
        }
        int notificationHr = Native.SHQueryUserNotificationState(out QUNS state);
        Result["E"] = new { hr = Hr(notificationHr), value = (int)state, name = state.ToString(), doNotDisturbSettingChanged = false, fullscreenSettingChanged = false };
        Focus("E:notification-query");
    }
    static async Task SampleMaterials(ProbeWindow layered, ProbeWindow chrome, POINT point)
    {
        var backing = new Grid(); backing.ColumnDefinitions.Add(new ColumnDefinition()); backing.ColumnDefinitions.Add(new ColumnDefinition());
        var dark = new Border { Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)) }; var light = new Border { Background = new SolidColorBrush(Color.FromRgb(224, 224, 224)) }; Grid.SetColumn(light, 1); backing.Children.Add(dark); backing.Children.Add(light);
        layered.Content = backing; chrome.Content = new Border { Background = Brushes.Transparent };
        chrome.Hide(); await Place(layered, point, 240, 160, "C:pixels-backing");
        var samples = new List<object>(); Result["CMaterialPixels"] = new { controlledBacking = "own opaque two-column WPF content RGB(32,32,32)/RGB(224,224,224); no user screenshot saved", samples, enableTransparency = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", null), highContrast = SystemParameters.HighContrast };
        samples.Add(new { name = "controlled-backing", pixels = Pixels(layered.Handle, point), inactive = !layered.IsActive });
        chrome.Show(); await Place(chrome, point, 240, 160, "C:pixels-chrome");
        foreach (var material in new[] { (name: "NONE", value: 1), (name: "ACRYLIC_TRANSIENTWINDOW", value: 3), (name: "MICA_MAINWINDOW", value: 2) })
        {
            int value = material.value; int hr = Native.DwmSetWindowAttribute(chrome.Handle, 38, ref value, 4); await Task.Delay(100); int flushHr = Native.DwmFlush();
            samples.Add(new { name = material.name, hr = Hr(hr), dwmFlushHr = Hr(flushHr), pixels = Pixels(chrome.Handle, point), inactive = !chrome.IsActive }); Focus("C:pixels:" + material.name);
        }
    }
    static object[] Pixels(IntPtr expected, POINT origin)
    {
        var dc = Native.GetDC(IntPtr.Zero); Check(dc != IntPtr.Zero, "Screen DC unavailable.");
        try
        {
            var pixels = new List<object>();
            foreach (int x in new[] { 40, 190 }) foreach (int y in new[] { 60, 90, 120 })
            {
                var point = new POINT(origin.X + x, origin.Y + y); bool ownVisible = Native.GetAncestor(Native.WindowFromPoint(point), 2) == expected;
                uint rgb = ownVisible ? Native.GetPixel(dc, point.X, point.Y) : 0xFFFFFFFF;
                pixels.Add(new { offsetX = x, offsetY = y, ownWindowAtPoint = ownVisible, valid = rgb != 0xFFFFFFFF, rgb = rgb == 0xFFFFFFFF ? null : $"#{rgb & 255:X2}{(rgb >> 8) & 255:X2}{(rgb >> 16) & 255:X2}" });
            }
            return pixels.ToArray();
        }
        finally { Native.ReleaseDC(IntPtr.Zero, dc); }
    }
    static object QueryMinTrack(ProbeWindow w)
    {
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<MINMAXINFO>());
        try
        {
            Marshal.StructureToPtr(new MINMAXINFO(), memory, false);
            Native.SendMessageW(w.Handle, 0x0024, IntPtr.Zero, memory);
            var minmax = Marshal.PtrToStructure<MINMAXINFO>(memory);
            return new { x = minmax.MinTrack.X, y = minmax.MinTrack.Y, overrideEnabled = w.OverrideMinTrack };
        }
        finally { Marshal.FreeHGlobal(memory); }
    }
    sealed record Monitor(IntPtr Handle, MONITORINFOEX Info, uint X, uint Y, int DpiHr);
    sealed class ProbeWindow : Window
    {
        public IntPtr Handle;
        public bool OverrideMinTrack;
        public int MinMaxCount, MouseActivateCount;
        public readonly List<object> MinTrackSamples = new();
        public ProbeWindow(string name, bool layered, bool tool, bool chrome)
        {
            Title = name; Width = 240; Height = 160; MinWidth = 0; MinHeight = 0;
            WindowStyle = WindowStyle.None; AllowsTransparency = layered; Background = Brushes.Transparent;
            ShowActivated = false; ShowInTaskbar = false; ResizeMode = ResizeMode.CanResize;
            Content = new Border { Background = new SolidColorBrush(Color.FromArgb(40, 24, 28, 35)), BorderBrush = new SolidColorBrush(Color.FromArgb(80, 120, 130, 145)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = new TextBlock { Text = "Temporary native probe", Foreground = Brushes.Gray, Margin = new Thickness(12), FontSize = 10 } };
            SourceInitialized += (_, _) =>
            {
                Handle = new WindowInteropHelper(this).Handle;
                var ex = Native.GetWindowLongPtrW(Handle, -20).ToInt64();
                ex = (ex | 0x08000000L | (tool ? 0x80L : 0L)) & ~0x00040000L;
                if (!tool) ex &= ~0x80L;
                Native.SetWindowLongPtrW(Handle, -20, new IntPtr(ex));
                HwndSource.FromHwnd(Handle)!.AddHook(Hook);
            };
            if (chrome) WindowChrome.SetWindowChrome(this, new WindowChrome { GlassFrameThickness = new Thickness(-1), CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
        }
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg == 0x0021) { MouseActivateCount++; handled = true; return new IntPtr(3); }
            if (msg == 0x0024)
            {
                MinMaxCount++;
                var incoming = Marshal.PtrToStructure<MINMAXINFO>(lp); MinTrackSamples.Add(new { x = incoming.MinTrack.X, y = incoming.MinTrack.Y, overrideEnabled = OverrideMinTrack, resizeMode = ResizeMode.ToString() });
                if (OverrideMinTrack)
                {
                    var data = Marshal.PtrToStructure<MINMAXINFO>(lp);
                    data.MinTrack = new POINT(1, 1);
                    Marshal.StructureToPtr(data, lp, false);
                    handled = true;
                }
            }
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
    enum QUNS { QUNS_NOT_PRESENT = 1, QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4, QUNS_ACCEPTS_NOTIFICATIONS = 5, QUNS_QUIET_TIME = 6, QUNS_APP = 7 }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    static class Native
    {
        public delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);
        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] public static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int metric);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd); [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc); [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point); [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags); [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr dc, int x, int y); [DllImport("dwmapi.dll")] public static extern int DwmFlush();
        [DllImport("user32.dll")] public static extern IntPtr GetCapture();
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("ole32.dll", PreserveSig = true)] public static extern int CoCreateInstance([MarshalAs(UnmanagedType.LPStruct)] Guid clsid, IntPtr outer, uint context, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? instance);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out QUNS state);
    }
}
```

### run.ps1

<!-- probe-file:run.ps1 -->

```powershell
$ErrorActionPreference = 'Stop'
$source = '\\wsl.localhost\Ubuntu\tmp\win-ntf-win11-probe'
$destination = Join-Path $env:TEMP 'win-ntf-probe'
if (Test-Path -LiteralPath $destination) { throw 'Refusing to overwrite a pre-existing Windows temporary directory.' }
if (Get-Process -Name WinNtfSpikeProbe -ErrorAction SilentlyContinue) { throw 'Refusing to overlap an existing probe process.' }
$process = $null
$exitCode = $null
$timedOut = $false
$watch = [Diagnostics.Stopwatch]::new()
try {
    New-Item -ItemType Directory -Path $destination | Out-Null
    Copy-Item -Path (Join-Path $source 'publish\*') -Destination $destination -Recurse
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path $destination 'WinNtfSpikeProbe.exe'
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
    if (-not $process.WaitForExit(9000)) {
        $timedOut = $true
        $process.Kill()
        $process.WaitForExit()
    }
    $watch.Stop()
    $exitCode = $process.ExitCode
    $outText = $stdout.GetAwaiter().GetResult()
    $errText = $stderr.GetAwaiter().GetResult()
    [IO.File]::WriteAllText((Join-Path $source 'stdout.json'), $outText)
    [IO.File]::WriteAllText((Join-Path $source 'stderr.log'), $errText)
    if (Test-Path -LiteralPath (Join-Path $destination 'observations.json')) {
        Copy-Item -LiteralPath (Join-Path $destination 'observations.json') -Destination (Join-Path $source 'observations.json')
    }
    if ($outText) { [Console]::WriteLine($outText) }
    if ($errText) { [Console]::Error.WriteLine($errText) }
} finally {
    if ($process -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
    $remaining = @(Get-Process -Name WinNtfSpikeProbe -ErrorAction SilentlyContinue)
    $meta = [ordered]@{
        windowsBuild = [Environment]::OSVersion.Version.Build
        processId = if ($process) { $process.Id } else { $null }
        exitCode = $exitCode
        processElapsedMs = $watch.ElapsedMilliseconds
        timedOut = $timedOut
        exited = if ($process) { $process.HasExited } else { $null }
        remainingProbeProcesses = $remaining.Count
        windowsTempDirectoryExistsAfterCleanup = (Test-Path -LiteralPath $destination)
        copiedFromWslToWindowsTemp = $true
        createNoWindow = $true
    }
    $metaJson = $meta | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $source 'launch-cleanup.json'), $metaJson)
    [Console]::WriteLine('LAUNCH_CLEANUP=' + $metaJson)
}
if ($exitCode -ne 0 -or $timedOut -or $remaining.Count -ne 0) { exit 1 }
```

## 官方契约对照（已读正文）

- [SetCapture](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setcapture)：后台捕获状态不等于跨其他进程事件路由；不能据 true 反证文档。
- [MINMAXINFO](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-minmaxinfo)：系统 tracking metric 与窗口实际尺寸必须分开观测。
- [WindowChrome (.NET 8)](https://learn.microsoft.com/en-us/dotnet/api/system.windows.shell.windowchrome?view=windowsdesktop-8.0)：负 GlassFrameThickness 扩展全窗；glass 开启时其 CornerRadius 不起作用。
- [系统圆角限制](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/ui/apply-rounded-corners)：圆角偏好不保证视觉效果，per-pixel alpha layering 不支持系统圆角。
- [DWM_SYSTEMBACKDROP_TYPE](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type)：2 对应长期窗口 Mica，3 对应 Desktop Acrylic，不是相同材质。
- [GetDpiForMonitor](https://learn.microsoft.com/en-us/windows/win32/api/shellscalingapi/nf-shellscalingapi-getdpiformonitor)：对 PM-aware 线程有明确使用限制，生产不据一次相等值忽略该限制。
- [IVirtualDesktopManager](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ivirtualdesktopmanager)：公开只有查询/归属/移动三个方法，没有 pin-all 保证；不应切换用户桌面。
- [SHQueryUserNotificationState](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shqueryusernotificationstate)：通知 UI 许可查询；全屏启停没有对应通知，不能替代完整 DND/全屏事件流。

**未检查与风险：**未测异 DPI、真实点击/拖拽路由、连续焦点消息、系统圆角像素、有效 Acrylic 像素、不同虚拟桌面切换/固定、unowned 普通窗口及 DND 切换。核心风险是把“属性/COM 成功码”冒充“视觉效果/实际桌面迁移/跨桌面始终可见”。
