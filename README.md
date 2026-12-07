# BatteryHelper

Windows 11 x64 任务栏硬件监控小程序。任务栏显示直接嵌入任务栏，默认左侧、紧凑两行、登录自启动、全屏自动隐藏；详情窗口提供类似 HWMONITOR 的 CPU / GPU / 主板 / 内存 / 存储 / 网络 / 电池 / 电源传感器列表。

任务栏功率区域使用透明背景，直接透出任务栏底色与材质；文字和图标保留各自的透明度及平滑边缘。点击文字或图标打开硬件监控，空白区域的点击由任务栏处理。

![BatteryHelper 实际任务栏显示](docs/images/taskbar-power.png)

![BatteryHelper 硬件监控界面](docs/images/dashboard-1.1.png)

![BatteryHelper 全部传感器](docs/images/sensors-1.1.png)

## 功能

- **任务栏显示**：功率、温度、功率 + 温度、负载、自定义五种模式，以及按间隔轮播。每行最多选择 3 个指标；可选 CPU 温度、GPU 温度、整机输入/整机功耗、风扇、硬盘温度、电池健康、网络速率等，也可以固定任意原始传感器。
- **自动缩小**：空间不足时从双行全宽降到单行紧凑，再降到图标 + 主值，不再整块消失；空位恢复后自动放大。
- **传感器页**：按 CPU、GPU（核显/独显）、主板、内存、各硬盘、各网卡、电池、电源分组显示全部可用传感器，含当前值、会话最小/最大、单位、状态、更新时间和来源；支持搜索、仅显示可用、重置最小/最大和固定到任务栏。
- **总览**：整机功耗/输入主卡片、CPU/GPU/电池/内存/存储/风扇卡片与 2 分钟趋势图；温度按阈值着色。
- **诊断**：采集连接、显示可见性原因、档位、任务栏/显示器矩形、空位查询、心跳、日志尾部，提供重新连接、重新挂载、复制诊断、导出快照和打开日志目录。
- **托盘**：打开监控、快速切换显示模式、轮播、左右位置、显示/隐藏、自启动、重新挂载显示和退出。

## 安装与使用

运行安装包 `BatteryHelper-Setup-1.1.1-win-x64.exe`，接受 Windows 管理员授权以配置 PawnIO 驱动与采集服务。日常界面以普通权限运行。

- 任务栏第一行按供电状态显示电池放电功率、电池充电功率，或接电时的整机功耗估算（`≈`）；第二行默认 CPU / GPU 功率。
- CPU / GPU 始终保留；无电池时第一行显示总功率。
- 传感器缺失、权限不足或超过 5 秒未更新时显示“— W”并给出原因。电池查询失败不会被判定为无电池。
- 点击任务栏功率或托盘图标打开硬件监控。托盘右键可切换模式、位置、显示/隐藏、自启动和退出。
- “显示”页可实时预览任务栏效果，设置模式、两行指标、布局、字号、温度单位、位置、显示器、全屏隐藏和自启动。
- 空间不足或无法确认安全区域时保留托盘入口；空位恢复后自动重新显示。任务栏自动隐藏时显示随父任务栏隐藏，Explorer 重建后自动重新挂载。
- 不再创建桌面悬浮窗。任务栏挂载使用 Win32 子窗口，微软未承诺 Windows 11 任务栏内部结构兼容性；未来系统更新造成挂载不可用时，仍可从托盘查看数据。

1.1.1 重点修复了“有时消失不见”：恢复时不再销毁显示画布、不立即清空任务栏空位缓存，并把已验证的摆放位置持久化；supervisor 增加心跳与逐轮异常恢复，UI 进程退出后通常 3 秒左右回来，而不是等待计划任务一分钟。1.1.1 同时把任务栏双行高度从 44 DIP 收紧到 38 DIP、缩小第二行字号，解决显示偏高的问题。具体行为与排查见 [任务栏显示模式与恢复](docs/DISPLAY.md)。

## 数据范围

电池来自 Windows BatteryReport；CPU/GPU 来自固定源码版本的 LibreHardwareMonitor、PawnIO 与 Intel IGCL；主板 / 内存 / 存储 / 网络 / 电池传感器来自 LibreHardwareMonitor 的相应硬件组。采集服务以 LocalSystem 运行，普通权限界面只读取命名管道。

CPU 功率仍是“封装功率 − 同一封装的核显域（RAPL PP1）”。整机功耗不是简单相加：有实测整机输入传感器时使用实测；放电时直接用电池放电功率；接电时估算为“处理器封装（含核显，只算一次）+ 独显 + 其他部件”，其中屏幕、内存、转换损耗等“其他部件”会在用电池供电时按本机放电数据自动校准（未校准时默认 5 W + 12%）。估算值带 `≈` 标记；整机功耗不含电池充电，整机输入才包含。

详细指标、聚合规则、整机公式与已知限制见 [传感器与功率口径](docs/SENSORS.md)；CPU 功率依据见 [CPU 功率口径](docs/CPU-POWER.md)。

本机 Intel Arc B390 核显未通过 IGCL 暴露独立 GPU 温度，界面会显示不可用；可在显示选项中选用明确标注的“GPU 温度（封装）”代理值（CPU 封装温度近似，不会冒充独立传感器）。

## 卸载

卸载通过 Windows“已安装的应用”或开始菜单执行，移除应用、采集服务和自启动项。PawnIO 是可供其他监测工具共用的驱动，应用卸载后保留；如不再需要，可单独卸载 PawnIO。用户设置位于 `%LOCALAPPDATA%\BatteryHelper`。

“登录后自动启动”由任务计划程序中的当前用户专属 BatteryHelper 任务管理，界面和恢复进程均以普通权限运行。关闭自启动会移除该任务；选择“退出”会同时停止本次常驻恢复进程。恢复与显示日志位于用户设置目录的 `lifecycle.log`，采集服务日志位于 `%ProgramData%\BatteryHelper\service.log`。

## 开发与验证

仓库包含应用、采集服务、自动测试和构建脚本。构建产物、下载的 SDK 和上游依赖放在已忽略的 `artifacts/`、`.tools/`、`.vendor/` 中。

在 Windows 11 x64 上克隆仓库后，在项目根目录运行下面的构建脚本。首次构建需要联网，从微软下载已校验 SHA-512 的 .NET SDK、从固定提交下载 LibreHardwareMonitor 源码，并通过 NuGet 恢复包。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\Build.ps1
powershell -ExecutionPolicy Bypass -File scripts\Build.ps1 -Installer
```

构建脚本准备项目内的 .NET 10 SDK、固定的上游源码并应用 MSR 读取修正，然后运行测试与发布。构建安装包需要 Inno Setup 7；可通过 `-InnoCompiler` 指定 ISCC.exe。

```powershell
artifacts\publish\service\BatteryHelper.Service.exe --watch-pipe --seconds 10 --out samples.jsonl
artifacts\publish\service\BatteryHelper.Service.exe --probe --seconds 10 --details
artifacts\publish\service\BatteryHelper.Service.exe --probe-sensors --seconds 5
```

`--watch-pipe` 验证普通权限读取服务；`--probe` 直接探测硬件；`--probe-sensors` 输出全部传感器表。CPU MSR 部分可能要求与采集服务相同的权限。

1.1.1 自动检查 117 项通过，覆盖指标回退、整机功耗口径、传感器过期、显示模式、原传感器选择、布局分档、空位缓存、摆放持久化和旧协议兼容。本机验证记录见 [docs/VALIDATION.md](docs/VALIDATION.md)。自动测试不能代替拔插充电器、外接屏和真实休眠等人工验收。

## 许可证

BatteryHelper 自有代码采用 [MIT License](LICENSE)。LibreHardwareMonitor 派生文件保留 MPL-2.0；其他依赖保留各自的许可证。详细范围与修改说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)，完整上游许可证和依赖声明见 [licenses/](licenses/)。
