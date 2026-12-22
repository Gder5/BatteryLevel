# BatteryLevel 设备电量

一个常驻托盘的轻量小工具，统一查看连接到电脑上的蓝牙设备和 2.4G 无线设备（鼠标、键盘、耳机、手柄等）的电量，不需要再分别打开各家驱动软件。

- 程序只有一个约 184 KB 的 exe，无需安装。依赖 Windows 10/11 自带的 .NET Framework 4.8，不需要另装运行时。
- 面板隐藏时常驻内存（工作集）约 2 MB。
- **自动发现**：启动后自动扫描所有外接的鼠标、键盘（USB、2.4G 接收器、蓝牙），设备插拔时也会立即重新扫描。读不到电量的设备也会列出来，至少能看出它是鼠标还是键盘、通过什么方式连接。
- 面板标题直接说结论（“电量都够用”或“1 台设备该充电了”）。每台设备画成一节横放的电池，底色填充到当前电量：红色表示到了提醒线（默认 20%），黄色表示比提醒线高出不到 15%，其余为绿色。需要充电的设备排在前面。
- 界面跟随系统的深色/浅色主题。图标按设备类型配色：鼠标蓝、键盘紫、耳机粉、手柄靛、音箱青。
- **剩余时间与电量曲线**：程序会在本机记录电量变化，数据足够后显示“剩约 24 小时”；点开设备可以看到最近 7 天的曲线、上次充电时间和每小时耗电。
- 托盘图标是一个小电池，填充长度和颜色表示**电量最低**的那台设备，也可以改成直接显示数字；鼠标悬停可以看到各设备的电量。
- 设备电量降到提醒线时弹出一次提醒，点击提醒会打开面板并展开那台设备。提醒线可选 10% / 15% / 20% / 30% 或不提醒，也可以打开“充满时提醒”。
- 每 60 秒自动刷新一次；设备连接或断开时也会立即刷新。

## 使用

1. 运行仓库根目录的 `BatteryLevel.exe`，右下角会弹出面板。
2. 之后**单击托盘图标**打开面板，点击面板以外的地方或按 `Esc` 关闭，按 `F5` 或点 ↻ 刷新。
3. **查看详情**：单击设备展开电量曲线，鼠标在曲线上移动可以读出当时的电量；再点一次收起。设备太多时用滚轮滚动。
4. **固定面板**：点右上角的图钉，或直接按住标题区把面板拖到别处，面板就会一直留在屏幕上，下次启动时回到原位。再点一次图钉恢复自动收起。
5. **右键托盘图标**：列出各设备的电量（点击查看详情），以及打开面板 / 立即刷新 / 重新获取设备和各项设置。面板右下角的齿轮也能打开设置。设置保存在注册表 `HKCU\Software\BatteryLevel\Settings`。
6. **重新获取**：面板左下角的“重新获取”会清空识别缓存，从头查找所有设备，已删除的设备也会恢复显示。右上角的 ↻ 只刷新电量。
7. **删除设备**：展开设备后点“删除设备”，或右键设备选择，它就不再显示，重启后依然有效。删除后 6 秒内可以点“撤销”；之后需要找回时点“重新获取”。删除记录保存在注册表 `HKCU\Software\BatteryLevel\Hidden`。
8. **重命名设备**：双击设备，或展开后点“重命名”，输入名称后回车保存（Esc 取消）。清空名称或右键选“恢复默认名称”，就会还原成设备自身报告的名称。别名保存在注册表 `HKCU\Software\BatteryLevel\Aliases`。
9. **键盘操作**：`↑` `↓` 选择设备，`Enter` 展开或收起，`F2` 重命名，`Del` 删除，`Ctrl+Z` 撤销删除。

剩余时间按设备**在线的时间**计算，不含关机和断开的时段。至少观察到掉电 3%、累计在线半小时后才会给出；电量每 10% 才变一次的耳机需要更久。记录保存在 `%LOCALAPPDATA%\BatteryLevel\history.txt`，只留最近 30 天，不会上传，删掉这个文件就会重新开始记录。

> Windows 11 默认会把新的托盘图标收进 `^` 溢出区。可以把它拖到任务栏上，或在「设置 → 个性化 → 任务栏 → 其他系统托盘图标」中把 BatteryLevel 打开，常驻显示。

已在运行时再次双击 exe，会直接弹出已有的面板，不会重复启动。

## 构建

不需要安装任何 SDK，用 Windows 自带的 C# 编译器即可：

```bash
build.bat
```

产物输出到仓库根目录的 `BatteryLevel.exe`。它会随源码一起提交，克隆后可以直接运行；修改代码后请重新构建，并把 exe 一起提交。如果程序正在运行，构建脚本会先把它关闭再覆盖。

诊断用的命令行输出：

```bash
BatteryLevel.exe --dump
```

## 能读到哪些设备

| 设备 | 是否支持 | 读取方式 |
| --- | --- | --- |
| 蓝牙鼠标、键盘、手柄等（BLE HID） | ✅ | Windows 蓝牙栈写入的电量属性 `DEVPKEY_Bluetooth_Battery`，和系统设置里显示的数字同源 |
| 蓝牙耳机、音箱（经典蓝牙 HFP） | ✅ | 同上 |
| **罗技** Unifying / Bolt / Lightspeed 接收器，以及有线 HID++ 设备 | ✅ | HID++ 2.0 协议，支持统一电量(0x1004)、电量状态(0x1000)、电压(0x1001)三种特性 |
| **罗技** 游戏耳机：G533 / G535 / G633 / G733 / G933 / G935 / PRO X | 🧪 | HID++ 电压特性 (0x1F20)，按型号的放电曲线由电压换算，是估算值 |
| **罗技** PRO X 2 / G522 / G325 LIGHTSPEED、ASTRO A20 X 耳机 | 🧪 | Centurion 协议 |
| **雷蛇** 无线接收器 / 有线设备 | ✅ 大部分型号 | 雷蛇 90 字节特性报告协议（命令 0x07/0x80） |
| 下表列出的其他品牌 | 🧪 | 各家的私有协议，按 VID/PID 识别 |
| 在 HID 描述符中声明了标准电量字段的 USB/2.4G 设备 | ✅ | HID Battery Strength (0x06:0x20) 或 Battery System 页 (0x85) |
| **主动上报电量的 2.4G 接收器**（已实测：雷神 ML7，矽力 Shinetek 方案） | ✅ | 只读监听厂商通道，解析接收器约每 10 秒上报一次的电量帧 `AA 55 CC 33 FD [电量] [状态]` |
| Xbox 手柄（无线适配器） | 🧪 | XInput，只有四档，显示为 5% / 20% / 60% / 100% |
| 笔记本自身电池 | ✅ | 自动显示在第一行 |
| 其他品牌的私有 2.4G 接收器 | ❓ | 会被自动发现并显示在“未提供电量”里；要读电量，先用下面的数据抓取功能看看接收器会不会主动上报 |
| 有线鼠标/键盘 | — | 没有电池，会显示在“未提供电量”里 |

🧪 表示协议来自公开的逆向资料，代码用模拟数据测试过，但**没有在真实设备上验证**。

### 其他品牌（🧪）

| 类别 | 品牌与型号 |
| --- | --- |
| 鼠标 | **赛睿** Aerox 3/5/9、Prime (Mini) Wireless、Rival 3 / 650 / Pro<br>**HyperX** Pulsefire Haste / Haste 2 系列、Saga Pro、Dart<br>**海盗船** Slipstream 接收器、Sabre V2 Pro<br>**华硕** ROG Keris / Harpe / Gladius / Chakram / Spatha X 等、TUF M4 Wireless<br>**VGN / VXE / ATK**、Kysona、Pulsar CrazyLight 系列（8K 接收器 `3710:5406` 与数据线 `3414` / `3510`）、漫步者 HECATE、红龙、HATOR、Hitscan（Compx 方案）<br>**Attack Shark** R3、R11 Ultra、X3 / X6 / X8 / X11、V3 Pro、V6；**英菲克** IN10 MAX；**多彩** M900 Pro<br>**雷柏** VT 系列；**达尔优** EM901X、A950 Wing、A980 Pro；**迈从** A5、L7、M7、A7、K7 系列<br>**Glorious** Model O / D 系列；**LAMZU**；**G-Wolves**；WLMouse YING<br>**Keychron** M 系列；达摩鲨 M3S Pro；酷冷至尊 MM712 / MM731；ZOWIE EC-CW；摩豹 X6；黑爵 AJ139 |
| 键盘 | **华硕** ROG Azoth / Falchion / Strix Scope 无线系列<br>**荣源方案接收器**（AJAZZ、Akko、MonsGeek、Attack Shark 等，键鼠套装会分别显示）<br>**狼蛛** F75 / F87 Pro / F99 / F87S；**迈从** K / G / X 系列；红龙 Horus Pro；VGN V87 / V98 Pro<br>**松翰方案**（黑爵 AK820、RK R75、EPOMAKER、NuPhy、CIDOO、Zoom 等）；达尔优 EK75 Pro |
| 耳机 | **赛睿** Arctis 1 / 7 / 7+ / 9 / Pro Wireless、Nova 3P / 5 / 7 / Pro Wireless、GameBuds<br>**海盗船** Void、Virtuoso、HS 系列；**捷波朗** Link 适配器与直连耳机<br>**HyperX** Cloud II / III / III S / Alpha / Alpha 2 / Flight / Stinger 2、3；**华硕** ROG Pelta / Delta II |
| 手柄 | DualSense (Edge)（USB）、DualShock 4（官方无线适配器）、Switch Pro（USB）、**八位堂**、**盖世小鸡** Nova / T3 |

补充说明：

- 无线设备休眠后不会应答查询，此时会继续显示最后一次读到的电量，最多保留 10 分钟；一个接收器带多台设备时，每台分别计时。接收器明确报告设备已关机时会立即移除。
- 插线充电时，部分设备会同时出现数据线和接收器两个入口，此时只显示一份，两边都有应答时以数据线为准。程序启动时鼠标已插着线的，闲置的接收器也不会单独列出；若同系列的另一只鼠标正好在休眠，它的接收器可能暂时被当成闲置，唤醒后恢复显示。
- 部分设备充电时不上报实时电量（部分雷柏、Attack Shark 鼠标，HyperX Cloud Flight，盖世小鸡手柄，`41E4:2004` 键盘等），会显示充电前的读数，并标注“充电前电量”。程序启动时已在充电、还没有读数的，先列在“未提供电量”里，标注充电中。
- HyperX Cloud Stinger 2 的接收器在配对时被查询可能断开连接，因此插入后先等 15 秒，查询失败后会隔 2～30 分钟再试，点“重新获取”也不会提前。
- 查询只发给已知使用对应协议的产品。多数协议按具体型号匹配；Compx 方案（VGN / VXE / ATK、G-Wolves 等）的型号太多，按厂商 ID 和通道特征匹配，并排除已知使用其他协议的型号。Pulsar 有的接收器收到不匹配的查询后会停止响应，因此只查询上面列出的型号。
- 要加新型号，在对应文件的型号表里补上 VID/PID 即可。`--dump --hid` 会在每个集合后面标出匹配到的协议。

设备类型由 Windows 为设备加载的驱动类别（鼠标类/键盘类）决定，与品牌无关。连接方式根据产品名称推断：名称里带 Receiver、Wireless、Dongle 等字样的判断为 2.4G 接收器，否则显示为 USB。笔记本内置的键盘和触控板不会列出。

### 适配新的 2.4G 接收器

被动监听模块（[PassiveHid.cs](src/PassiveHid.cs)）对 `AA 55 CC 33 FD` 帧**不区分品牌**，只按格式识别；雷柏和 Xenta 的帧较短、容易误判，只对对应的 VID 启用。所以用同一套芯片方案的其他品牌接收器，不需要改代码就能直接显示。

遇到不认识的接收器，可以先抓一次数据：

```bash
BatteryLevel.exe --sniff
```

工具会只读监听所有厂商自定义通道 60 秒，结果保存为 exe 同目录下的 `sniff-时间.txt`。抓取期间打开官方驱动，记下它显示的电量，然后在数据里找对应的字节：
- **接收器会主动上报**：找到电量所在的字节后，在 `PassiveHid.Decode` 里加一种帧格式即可。
- **数据里看不到电量**：说明这个接收器只在被查询时才回复，需要用 USBPcap 抓下官方驱动发出的查询指令再适配。工具不会盲目向设备发送指令试探。

对各品牌设备，工具只发送**查询指令**（读取特性索引、电量、名称、充电状态），不会修改设备的任何设置。罗技和雷蛇设备可以与 G HUB、Logi Options+、Synapse 同时使用；其他品牌的官方驱动如果独占了通道，可能需要先退出驱动才能读到电量。

协议细节参考了以下开源项目，本项目只使用其中的协议信息（VID/PID、指令、应答格式），代码为独立实现：

- [Solaar](https://github.com/pwr-Solaar/Solaar)（罗技）、[openrazer](https://github.com/openrazer/openrazer)（雷蛇）
- [Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor)（覆盖最广的多品牌协议整理）
- [HeadsetControl](https://github.com/Sapd/HeadsetControl)（赛睿、海盗船、HyperX、罗技耳机）、[rivalcfg](https://github.com/flozz/rivalcfg)（赛睿鼠标）
- [mxw](https://github.com/korkje/mxw)（Glorious）、[OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol)（多品牌鼠标）
- [kb-mouse-battery-hid](https://github.com/OuO1107/kb-mouse-battery-hid)（雷柏等）、[attack-shark-battery-tray](https://github.com/recurtis/attack-shark-battery-tray)、[Attack-Shark-Battery-KDE](https://github.com/Kxinha/Attack-Shark-Battery-KDE)、[pulsar-battery-notifier](https://github.com/gvrnsky/pulsar-battery-notifier)

除雷神 ML7 和蓝牙设备外，其他读取代码都还没有在真实硬件上验证过。如果你的设备没有显示或电量不准，请把 `BatteryLevel.exe --dump --hid` 的输出发给开发者。

## 项目结构

```
BatteryLevel.exe    编译产物（随源码提交）
src/
  BatteryReader.cs  汇总各来源电量；蓝牙部分通过 SetupAPI 读取
  Hid.cs            USB HID 集合枚举、带超时的异步读写通道
  Logitech.cs       罗技 HID++ 2.0
  Razer.cs          雷蛇特性报告协议
  Vendors.cs        其他厂商协议的框架：按 VID/PID 分派、并行查询、休眠保留
  SteelSeries.cs    赛睿耳机与鼠标
  Corsair.cs        海盗船 Void / Bragi
  HyperX.cs         HyperX 耳机与鼠标
  AsusRog.cs        华硕 ROG / TUF
  Headsets.cs       捷波朗、罗技 Centurion 耳机
  Mice.cs           Compx、DriverCore、迈从、达尔优、Keychron 等鼠标
  Keyboards.cs      荣源、BY、松翰、Semico 等键盘方案
  Gamepads.cs       PlayStation、Switch、八位堂、盖世小鸡、Xbox 手柄
  StandardHid.cs    标准 HID 电量字段
  PassiveHid.cs     被动监听接收器主动上报的电量帧；--sniff 数据抓取
  Discovery.cs      自动发现已连接的鼠标/键盘（含读不到电量的）
  Aliases.cs        设备别名（重命名）的保存与套用
  Native.cs         Win32 P/Invoke 声明
  PopupForm.cs      弹出面板的窗口行为与交互
  PopupPaint.cs     面板的布局与绘制
  History.cs        电量变化记录与剩余时间估算
  Settings.cs       用户设置
  Theme.cs          浅色/深色配色，托盘电池图标绘制
  Program.cs        托盘常驻、定时刷新、低电量提醒、开机自启动、单实例
  app.manifest      DPI 感知、通用控件 v6
assets/app.ico      构建时自动生成
build.ps1 / build.bat
```
