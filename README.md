# servertry

把固定位置的 Windows 笔记本用作远程主机。托盘面板可以调节显示器、覆盖纯黑画面，或让已验证的独立虚拟屏接管桌面。

| 浅色 | 深色 |
| --- | --- |
| ![主机概览浅色示例](docs/panel.png) | ![主机概览深色示例](docs/dark.png) |

预览使用模拟读数。右上角可跟随 Windows 应用模式，或独立选择浅色和深色。

窗口支持拖动、缩放、最小化、最大化和还原。窄屏下导航文字自动收起，最窄时图标移动到顶部。修改开关和计划后点「保存设置」。亮度与暂停计时立即生效。

## 从这里开始

1. 运行 `servertry.exe`。新用户首次进入面板。已保存过设置的用户双击程序会立刻黑屏，单击托盘图标打开面板，也可以运行 `servertry.exe --settings`。
2. **调亮度**可拖动滑块或选择四档预设。多屏可以联调。左侧「显示器设置」「定时调光」「快捷键」分别管理原生外屏控制、日夜计划与键盘操作。
3. **临时遮挡画面**点「立即黑屏」。用 Esc 或双击左键恢复，移动鼠标不解除。背光可能仍然亮着。
4. **远程使用**先看[使用指南](docs/Guide.txt)。使用服务器模式前请在本机验证显示恢复，停用远程软件自己的虚拟屏、防窥和关屏。UU 用户将「远程期间关闭本机屏幕」设为「不关闭」。先在电脑旁接管，等内屏熄灭后再连。退出接管用 **Ctrl + Alt + Shift + F10** 或托盘菜单。

服务器模式在普通远程重连及键鼠输入时保持运行。进程避让只暂停未来的自动化动作。后台服务常驻也会被视为运行中。程序无法可靠判断第三方软件是否已连接。Windows 远程桌面会话内禁止启动虚拟屏接管。

> servertry 不修改电源计划，不阻止睡眠、合盖或关机。无法保证 24 小时在线。显示器熄灭不代表电脑已锁定。请在电脑旁完成首次试切。系统或驱动失去响应时，自动恢复可能失败。

## 常驻运维

### 主机健康

“主机概览”会显示处理器、内存、系统盘使用率和连续运行时间。“主机健康”中可以看到最近 60 秒的处理器曲线、本地固定盘、供电及电池电量。显示取决于系统提供的数据，缺失时显示横线。

面板打开时约每 2 秒采样一次，关闭面板后约每 10 秒采样一次。运行记录仅在内存保留最近 24 条，退出后清空。左侧“常规设置”可单独开启资源和连接变化通知。提醒由 Windows 显示，默认关闭。

“远程管理”列出优先选中的 IPv4 网卡、地址和收发速率。切换网卡后需要等两次采样。网卡连接不代表互联网可达。IP 仅在点击“复制 IP”后写入系统剪贴板。


### 任务守护

可添加最多 8 个本地应用。选取实际运行的 exe，保存后由当前用户的托盘程序每 3 秒检查一次。仅识别当前会话，按完整路径匹配。应用需要先自行启动一次并被观察到。移除条目只停止监测，不关闭应用。

每个条目默认只监测。只有主动打开“异常退出后重启”并保存，才会在观察到单个进程以非零退出码结束后等待 15 秒，尝试用原程序目录、无参数、无提权请求重新启动。每个监测实例 15 分钟最多尝试 3 次。保存设置会重新载入规则。正常退出不会重启，强制结束可能触发重启。多实例、无权限或文件变化会跳过重启。请勿用于依赖启动参数的程序。

守护不结束无响应的进程，不重启电脑，不阻止关机。快速启动又退出、系统失去响应等情形可能无法捕获。暂停空闲计时不影响独立的守护和调光计划。

## 构建与测试

面向 Windows 10/11 x64。需要 .NET Framework 4.8、Windows PowerShell 5.1 或 PowerShell 7。脚本使用系统自带的 C# 编译器，无需下载 NuGet 包。在解压后的项目目录执行以下命令。

```powershell
.\build.ps1
.\bin\servertry.exe --settings
```

| 命令 | 作用 |
| --- | --- |
| `.\test.ps1 -Quick` | 纯黑像素、退出方式、原生 API 列表、模拟调光、窗口布局和恢复按钮测试 |
| `.\test.ps1` | 额外生成测试程序验证任务守护，以及虚拟显示模拟、子进程失联和超时回退测试，约两分钟 |
| `.\test.ps1 -Quick -Probe` | 额外读取真实显示器亮度，无写入 |

测试在有桌面的交互会话中运行。模拟程序替换显示后端，亮度写入使用内存中的模拟屏。生成的程序及预览图在 `bin` 下。为保护隐私，提交报告请去掉机器路径、显示器标识、用户设置和历史记录。

## 可选组件

- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray#command-line-arguments) 通过公开命令行接口联动。仅识别当前用户标准安装目录中的运行实例。也可使用原生 [WMI 内屏亮度](https://learn.microsoft.com/en-us/windows/win32/wmicoreprov/wmimonitorbrightness) 和 [DDC/CI 外接屏控制](https://learn.microsoft.com/en-us/windows/win32/monitor/high-level-monitor-configuration-functions)。支持程度取决于显示器、驱动及连接方式。
- 服务器模式需要 [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver/wiki/Installation) 的 MttVDD 设备。请按驱动项目说明安装和配置所需分辨率。显示器配置变化后可能需要重新试切。纯黑和调光无需虚拟驱动。
- 独立项目，未捆绑第三方应用或驱动。为兼容旧版本，应用设置及验证记录仍保存在当前用户的 `HKCU\Software\ZhuangSi`。登录启动由用户选择。默认不启用自动接管、定时调光、全局亮度快捷键或原生 DDC/CI。

## 维护

- `src/Telemetry.cs`、`Operations.cs`、`TaskWatch.cs` 处理本地采样、通知和任务监测。
- `src/Appearance.cs`、`HostPanel.cs` 管理主题及运维页面。图标源文件为 `scripts/icon.ps1`。
- `src/Dashboard.cs`、`Settings.xaml`、`Options.cs` 管理 WPF 面板、缩放和设置。
- `src/Tray.cs`、`Tools.cs`、`Remote.cs` 管理托盘、快捷键、空闲和避让。
- `src/Light.cs` 和 `LightService.cs` 处理设备枚举、合并亮度请求和读回核对。
- `src/Display.cs`、`RouteWorker.cs`、`ServerState.cs` 负责显示路径验证、独立进程监护和恢复。
- 修改显示逻辑时请补上模拟场景，尤其是热插拔、陌生显示设备、重连和异常退出。

## License

[MIT](LICENSE) · Optional third-party software is distributed separately under its own license.
