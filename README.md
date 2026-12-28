# servertry

把固定位置的 Windows 笔记本用作远程主机。托盘面板可以调节显示器、覆盖纯黑画面，或让已验证的独立虚拟屏接管桌面。

![servertry 通用设置](docs/panel.png)

窗口支持拖动、缩放、最小化、最大化和还原。窄屏下导航文字自动收起，最窄时图标移动到顶部。修改开关和计划后点「保存设置」。亮度与暂停计时立即生效。

## 从这里开始

1. 运行 `servertry.exe`。新用户首次进入面板。已保存过设置的用户双击程序会立刻黑屏，单击托盘月亮打开面板，也可以运行 `servertry.exe --settings`。
2. **调亮度**可拖动滑块或选择四档预设。多屏可以联调。左侧「显示器设置」「定时调光」「快捷键」分别管理原生外屏控制、日夜计划与键盘操作。
3. **临时遮挡画面**点「立即黑屏」。用 Esc 或双击左键恢复，移动鼠标不解除。背光可能仍然亮着。
4. **远程使用**先看[使用指南](docs/Guide.txt)。使用主机模式前请在本机验证显示恢复，停用远程软件自己的虚拟屏、防窥和关屏。UU 用户将「远程期间关闭本机屏幕」设为「不关闭」。先在电脑旁接管，等内屏熄灭后再连。退出接管用 **Ctrl + Alt + Shift + F10** 或托盘菜单。

主机模式在普通远程重连及键鼠输入时保持运行。进程避让只暂停未来的自动化动作。后台服务常驻也会被视为运行中。程序无法可靠判断第三方软件是否已连接。Windows 远程桌面会话内禁止启动虚拟屏接管。

> servertry 不修改电源计划，不阻止睡眠、合盖或关机。无法保证 24 小时在线。显示器熄灭不代表电脑已锁定。请在电脑旁完成首次试切。系统或驱动失去响应时，自动恢复可能失败。

## 构建与测试

面向 Windows 10/11 x64。需要 .NET Framework 4.8、Windows PowerShell 5.1 或 PowerShell 7。脚本使用系统自带的 C# 编译器，无需下载 NuGet 包。在解压后的项目目录执行以下命令。

```powershell
.\build.ps1
.\bin\servertry.exe --settings
```

| 命令 | 作用 |
| --- | --- |
| `.\test.ps1 -Quick` | 纯黑像素、退出方式、原生 API 列表、模拟调光、窗口布局和恢复按钮测试 |
| `.\test.ps1` | 追加虚拟显示模拟、子进程失联和超时回退测试，约两分钟 |
| `.\test.ps1 -Quick -Probe` | 额外读取真实显示器亮度，无写入 |

测试在有桌面的交互会话中运行。模拟程序替换显示后端，亮度写入使用内存中的模拟屏。生成的程序及预览图在 `bin` 下。为保护隐私，提交报告请去掉机器路径、显示器标识、用户设置和历史记录。

## 可选组件

- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray#command-line-arguments) 通过公开命令行接口联动。仅识别当前用户标准安装目录中的运行实例。也可使用原生 [WMI 内屏亮度](https://learn.microsoft.com/en-us/windows/win32/wmicoreprov/wmimonitorbrightness) 和 [DDC/CI 外接屏控制](https://learn.microsoft.com/en-us/windows/win32/monitor/high-level-monitor-configuration-functions)。支持程度取决于显示器、驱动及连接方式。
- 主机模式需要 [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver/wiki/Installation) 的 MttVDD 设备。请按驱动项目说明安装和配置所需分辨率。显示器配置变化后可能需要重新试切。纯黑和调光无需虚拟驱动。
- 独立项目，未捆绑第三方应用或驱动。为兼容旧版本，应用设置及验证记录仍保存在当前用户的 `HKCU\Software\ZhuangSi`。登录启动由用户选择。默认不启用自动接管、定时调光、全局亮度快捷键或原生 DDC/CI。

## 维护

- `src/Dashboard.cs`、`Settings.xaml`、`Options.cs` 管理 WPF 面板、缩放和设置。
- `src/Tray.cs`、`Tools.cs`、`Remote.cs` 管理托盘、快捷键、空闲和避让。
- `src/Light.cs` 和 `LightService.cs` 处理设备枚举、合并亮度请求和读回核对。
- `src/Display.cs`、`RouteWorker.cs`、`ServerState.cs` 负责显示路径验证、独立进程监护和恢复。
- 修改显示逻辑时请补上模拟场景，尤其是热插拔、陌生显示设备、重连和异常退出。

## License

[MIT](LICENSE) · Optional third-party software is distributed separately under its own license.
