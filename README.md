# servertry

把固定位置的笔记本用作远程主机。查看主机状态，手动或按空闲时长遮挡屏幕。Windows 版还可以调节多台显示器，让独立虚拟屏接管桌面。

[下载最新版本](https://github.com/CharonQAQ/servertry/releases/latest) · [Windows 使用指南](docs/Guide.txt) · [构建与测试](#构建与测试)

| 桌面系统 | 发布包后缀 | 打开方式 |
| --- | --- | --- |
| Windows 10/11 x64 | `-windows.zip` | 解压并运行 `servertry.exe`，点击托盘图标 |
| macOS 13 及以上，Apple 芯片和 Intel 通用 | `-macos-universal.zip` | 将解压得到的 app 移到「应用程序」，点击菜单栏月亮图标 |
| Ubuntu 24.04，Intel / AMD 64 位 | `-linux-amd64.deb` | 用应用中心安装，从应用列表启动 |
| Ubuntu 24.04，ARM64 | `-linux-arm64.deb` | 同上 |

**按 Esc 或双击左键恢复纯黑遮罩。** 如果远程软件也捕获了遮罩，请在远端按 Esc。遮罩不锁屏、不关闭背光、不修改睡眠策略。第一次使用请在电脑旁确认恢复方式。

## 功能范围

| 功能 | Windows | macOS | Linux |
| --- | --- | --- | --- |
| 多屏纯黑、暂停计时、显示器列表 | 支持 | 支持 | 支持，窗口位置取决于桌面环境 |
| 空闲后自动纯黑 | 支持 | 支持 | X11 或提供空闲时间接口的 GNOME Wayland |
| 主机状态 | 资源、告警与历史 | 开机时长、磁盘余量 | 开机时长、磁盘余量 |
| 登录启动 | 托盘 | 菜单栏 | 由桌面环境管理 |
| 亮度 | 内屏和兼容的外接屏 | 使用系统控制中心 | 可选 brightnessctl 内屏背光 |
| [局域网鼠标共享](#局域网键鼠共享) | 收发，Windows 之间可用键盘 | 收发 | X11 收发，Wayland 窗口内发送 |
| 独立虚拟屏接管、排布编辑、远程避让、任务守护 | 支持 | 暂无 | 暂无 |

### macOS 与 Linux

| macOS · SwiftUI | Linux · GTK 4 |
| --- | --- |
| ![macOS 面板](docs/macos.png) | ![Linux 面板](docs/linux-dark.png) |

[macOS 深色预览](docs/macos-dark.png) · [Linux 浅色预览](docs/linux.png)

两个面板都跟随桌面深浅主题。自动纯黑默认关闭，等待时间可设为 1 到 1440 分钟。屏幕列表变化时会解除遮罩。远程使用时可先暂停计时。

**macOS** 关闭面板后菜单栏继续运行。「登录时启动」若需要批准，请查看系统登录项。发布包只有 ad hoc 签名，未经 Apple 公证，系统可能阻止打开。没有受信任的签名时可审阅源码并自行编译。

**Linux** 最小化后继续计时，关闭面板会退出。应用菜单支持「立即纯黑」和「恢复画面」，也可用 `servertry --black` 和 `servertry --restore`。Wayland 下窗口位置和全屏行为由合成器决定。如果桌面未提供可靠的空闲时间，自动开关会停用。安装 brightnessctl 并检测到背光设备时可拖动滑块，写入需要当前用户有设备权限。应用不会提权。

## Windows 桌面

首次试切请留在电脑旁。同时按住 **1、2、3**，再按 **Esc** 可退出服务器模式。

| 浅色 | 深色 |
| --- | --- |
| ![主机概览浅色示例](docs/panel.png) | ![主机概览深色示例](docs/dark.png) |

预览使用模拟读数。右上角可跟随 Windows 应用模式，或独立选择浅色和深色。

窗口支持拖动、缩放、最小化、最大化和还原。窄屏下导航文字自动收起，最窄时图标移动到顶部。修改开关和计划后点「保存设置」。亮度与暂停计时立即生效。

正式接管稳定后，仍可浏览所有页面、调整任务守护和远程规则。保存会关闭面板，接管继续运行。左下角的「退出接管」可恢复显示。接管策略、切屏测试和立即黑屏会暂时锁定。

从单内屏接管时，程序记录本次内屏缩放，退出时在原显示模式恢复后核对并尝试还原。「服务器模式 → 虚拟屏缩放」默认保留虚拟屏原值，也可选择独立的 Windows 缩放档位。缩放读写依赖未公开的 CCD 请求，可能受系统版本和驱动影响。程序同时核对有效 DPI，无法确认时不强制写入。多屏布局不自动调整缩放。

「显示器设置」按 Windows 桌面坐标展示内屏、外屏和虚拟屏。复制组共用方框，待命的独立虚拟屏单独列出。日常使用可直接拖动每块受支持屏幕的亮度滑块。直接拖动屏幕方框即可排布，选中方框可设为主屏。“应用排布”会先试用 15 秒，确认后才保存。内屏单独输出时支持预览扩展独立虚拟屏。已扩展时进入服务器模式前请先在此停用虚拟屏并应用。支持 Lenovo EnergyDrv 背光接口的设备可在该页直接调整键盘背光。

从仅内屏进入已验证的同分辨率接管后，可用「内屏与亮度」请求同步显示桌面，或切回仅虚拟屏。**开启内屏会公开当前桌面，切换可能导致远程断流，首次使用请留在电脑旁。** 内屏关闭时可预设下次开启或手动恢复的亮度，仅本次会话有效。显示驱动需要支持跨适配器复制。

| 日常多屏 | 服务器接管 |
| --- | --- |
| ![显示器排布示例](docs/screens.png) | ![内屏亮度预设示例](docs/server-screens.png) |

## 从这里开始

1. 运行 `servertry.exe`。新用户首次进入面板。已保存过设置的用户双击程序会立刻黑屏，单击托盘图标打开面板，也可以运行 `servertry.exe --settings`。
2. **调亮度**可拖动滑块或选择四档预设。多屏可以联调。左侧「显示器设置」「定时调光」「快捷键」分别管理原生外屏控制、日夜计划与键盘操作。
3. **临时遮挡画面**点「立即黑屏」。用 Esc 或双击左键恢复，移动鼠标不解除。背光可能仍然亮着。
4. **远程使用**先看[使用指南](docs/Guide.txt)。使用服务器模式前请在本机验证显示恢复，停用远程软件自己的虚拟屏、防窥和关屏。UU 用户将「远程期间关闭本机屏幕」设为「不关闭」。先在电脑旁接管，等内屏熄灭后再连。退出时同时按住 **1 + 2 + 3**，再按 **Esc**。可在「快捷键」中测试按键，无需切屏。备用方式为 Ctrl + Alt + Shift + F10 或托盘菜单。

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

## 局域网键鼠共享

1. 两台电脑都运行 servertry 7.5 或更新版本。Windows 打开「键鼠共享」，Mac 和 Linux 在「鼠标共享」点「发现设备」。两台 Windows 可共享键盘和鼠标。跨平台只共享鼠标，支持移动、左右中键、拖动和垂直滚动。
2. 在控制端选择对方电脑，点击「请求接入」或「连接」。两端会显示同一组临时连接标识，无需输入地址或配对码。请当面核对标识和电脑名称，确认是自己发起的请求后，接收端点击「允许本次控制」。请求约 30 秒后过期。拒绝时点「断开」或「停止」。
3. Windows 可拖动对方的屏幕方框，Mac 和 Linux 用「对方位置」选择上、下、左或右。Mac 以主屏为范围，Windows 和 X11 使用整体桌面。将鼠标移到对应边缘停留片刻即可跨屏。如果 Windows 不允许自动激活窗口，点击「进入对方桌面」。
4. 向相接的边缘移回或按 Esc 返回本机。在控制窗口按 F12 可断开。接收端可点「停止」或关闭面板。保持连接时可最小化设置。仅支持一次连接一台电脑，重新连接要重新允许。当前方向在本次打开窗口期间保留。

Mac 接收控制前请将 app 移入「应用程序」，在系统设置「隐私与安全性」中允许 servertry 使用「辅助功能」。若系统询问「本地网络」，请仅在可信网络允许。重新安装后可能需要重新授权。菜单栏鼠标图标可随时停止共享。
Linux X11 使用 XTEST 接收操作。Wayland 仅能主动连接，在「进入桌面」打开的窗口内控制鼠标，移出窗口再移回可重新定位。Wayland 不接收控制，也不会自动跨屏。
Mac 和 Linux 在发现与共享期间暂停自动纯黑。关闭面板、手动纯黑或显示器变化会中止共享。断开后需重新点击「发现设备」。

只在发现时广播本机名称、连接端口和临时证书指纹。默认使用同一私有 IPv4 子网的 Wi-Fi 或以太网，优先使用 Wi-Fi，发现和连接端口为 UDP 与 TCP 41731。多个网卡、访客网络隔离、防火墙或禁止广播都可能导致无法互相发现。软件不会自动添加防火墙规则。仅在受信任的局域网开启。没有连接时，离开共享页将停止发现。

两个实例使用双向 TLS 1.2 和本次发现的证书指纹，需在接收端明确授权。设备名和广播本身不能证明身份。仅两台 Windows 之间在控制窗口处于前台时转发按键，不记录按键内容，不传输画面、剪贴板或文件。普通 Windows 桌面可接收输入，系统保留组合键、管理员窗口、锁屏和安全桌面不提供控制保证。不会自动开启服务器模式或更改电源管理。

![键鼠共享界面示例](docs/share.png)

## 构建与测试

GitHub Actions 在各平台编译并测试，所有构建通过后才会为版本标签发布四个包和 `SHA256SUMS.txt`。工作流见 [desktop.yml](.github/workflows/desktop.yml)。Windows 包的使用说明单独收录在 [Guide.txt](docs/Guide.txt)。

### macOS

安装 Xcode、Go 1.22 或以上版本和 Python 3，在有图形会话的 Mac 上运行 `bash platforms/macos/build.sh`。脚本使用 Swift 编译两个架构，合并并签名，检查通用架构、浅色和深色界面、计时与恢复。

### Ubuntu 24.04

```bash
sudo apt install build-essential pkg-config python3 libadwaita-1-dev libx11-dev libxss-dev libxtst-dev golang-go xvfb xauth dbus-daemon desktop-file-utils fonts-noto-cjk
bash platforms/linux/build.sh
```

脚本在 Xvfb 中运行界面测试，再按本机架构生成 deb 包。两种平台的产物都在 `dist/`。

### Windows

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
- 临时布局使用 [Windows SetDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setdisplayconfig) 验证后再应用，不保存接管布局。
- 键盘背光档位与驱动接口参考 [IdeaPad Keyboard Backlight](https://github.com/gonwan/ideapad-keyboard-backlight)，仅使用背光查询和档位设置。
- macOS 与 Linux 的共享传输层使用 Go 标准库。运行 `cd platforms/link` 和 `go test ./...` 可检查发现、双向认证、授权与消息格式。Windows 上还会用项目内的 C# 实现做双向回环测试。
- Windows 键鼠共享使用 [SslStream](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream) 与 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)，独立实现，不使用 ShareMouse 的服务或协议。
- 服务器模式需要 [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver/wiki/Installation) 的 MttVDD 设备。请按驱动项目说明安装和配置所需分辨率。显示器配置变化后可能需要重新试切。纯黑和调光无需虚拟驱动。
- 独立项目，未捆绑第三方应用或驱动。为兼容旧版本，应用设置及验证记录仍保存在当前用户的 `HKCU\Software\ZhuangSi`。登录启动由用户选择。默认不启用自动接管、定时调光、全局亮度快捷键或原生 DDC/CI。

## 维护

- `src/Telemetry.cs`、`Operations.cs`、`TaskWatch.cs` 处理本地采样、通知和任务监测。
- `src/Appearance.cs`、`HostPanel.cs` 管理主题及运维页面。图标源文件为 `scripts/icon.ps1`。
- `src/Dashboard.cs`、`Settings.xaml`、`Options.cs` 管理 WPF 面板、缩放和设置。
- `src/Tray.cs`、`Tools.cs`、`Remote.cs` 管理托盘、快捷键、空闲和避让。
- `src/Light.cs` 和 `LightService.cs` 处理设备枚举、合并亮度请求和读回核对。
- `src/Display.cs`、`DisplayScale.cs`、`RouteWorker.cs`、`ServerState.cs` 负责显示路径验证、缩放、独立进程监护和恢复。
- 修改显示逻辑时请补上模拟场景，尤其是热插拔、陌生显示设备、重连和异常退出。

## License

[MIT](LICENSE) · Optional third-party software is distributed separately under its own license.
