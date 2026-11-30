# win-ntf

`win-ntf` 是 Windows 本地 agent 状态浮窗。一个自绘 **Floating Dock** 跨 Windows 虚拟桌面显示，每个打开的 agent 会话独立占一行：左侧 Herdr 风格状态圆点，右侧仓库名。同一仓库的多个会话分别显示。

服务只监听 `127.0.0.1`，默认端口 `9876`。OMP 扩展通过 `POST /state` 上报生命周期，其他 agent hooks 可继续通过 `POST /notify` 发送临时提醒。

静默 8 秒后列表收缩。仍有运行或等待确认的会话时保留紧凑列表；全部会话空闲且显示保留期限结束后，收为极小贴边短条。没有会话时也保留短条，表示程序仍在运行。点击收起或展开，拖动吸附屏幕四边，全程不抢前台焦点。全屏、演示、锁屏期间临时退让。托盘菜单提供测试通知、打开配置、清除提醒和退出，默认开启当前用户登录自启动。

## 下载与运行

在 [GitHub Releases](https://github.com/cuipengfei/win-ntf/releases) 页面选择带有 `win-ntf-win-x64.7z` 附件的版本，下载并解压后运行 `win-ntf.exe`。自包含压缩包不要求单独安装 .NET。若 Release 暂无附件，可从成功的 [GitHub Actions 构建](https://github.com/cuipengfei/win-ntf/actions/workflows/build-windows.yml)下载 `win-ntf-win-x64` artifact。

启动后可通过托盘查看运行状态。默认配置文件位于 `%APPDATA%/win-ntf/config.json`。

## 本地开发与发布

```bash
export PATH="$HOME/.dotnet:$PATH"
make build
make test
make publish-self-contained       # dist/win-ntf-self-contained，无需预装 .NET
make publish-framework-dependent  # dist/win-ntf-framework-dependent，需安装匹配的 .NET 运行时
```

仓库的 framework-dependent 发布说明要求 .NET Desktop Runtime 和 ASP.NET Core Runtime。Windows 上也可运行 `./scripts/package-win-x64.ps1`，生成自包含 `dist/win-ntf-win-x64.7z`；打包需要 PowerShell 和 7-Zip。

## 配置

```json
{
  "port": 9876,
  "startOnLogin": true,
  "defaultPosition": "TopRight",
  "dockAnchor": null,
  "shrinkSeconds": 8,
  "retentionSeconds": 30,
  "staleSessionSeconds": 120
}
```

`dockAnchor` 保存拖动后的显示器、吸附边和沿边位置。列表包含全部会话，超出当前屏幕空间时可滚动查看。其他配置与请求字段见 [API 文档](docs/api.md)。

## Windows 冒烟检查

进入发布目录或解压目录后运行：

```powershell
.\smoke-win.ps1 -ExePath .\win-ntf.exe -ScreenshotPath .\smoke.png
```

脚本启动程序，检查 `/health`、`/notify` 和 `/state`，确认启动边条与双会话列表可见且没有抢占前台焦点，保存截图并清理本次启动的进程。`-DurationMs` 是兼容性通知参数，不改变 Dock 的计时。`-RemoveTempDir` 只删除 exe 所在且目录名匹配 `wnt-*` 的测试临时目录。

也可手动发送请求：

```bash
curl http://127.0.0.1:9876/health
curl -X POST http://127.0.0.1:9876/notify \
  -H 'Content-Type: application/json' \
  -d '{"repo":"win-ntf","text":"hello from hook","variant":"success"}'
curl -X POST http://127.0.0.1:9876/state \
  -H 'Content-Type: application/json' \
  -d '{"repo":"win-ntf","sessionId":"example","state":"working","seq":1}'
```

检查 `/health` 返回 `ok`，两个 POST 均返回 `202`，Dock 显示对应仓库；退出程序后端口应释放。拖动、四边吸附、短条恢复、虚拟桌面和全屏退让需要在 Windows 主机上交互检查。

## 更多资料

- [API 与配置](docs/api.md)
- [架构](docs/architecture.md)
- [Agent 集成与 OMP 扩展](docs/agent-integrations.md)
