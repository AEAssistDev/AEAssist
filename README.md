<p align="center">
  <img src="src/AEAssist4/Branding/AE2Logo.png" width="156" height="156" alt="AEAssist Logo">
</p>

<h1 align="center">AEAssist4</h1>

<p align="center">
  基于 Dalamud 的《最终幻想 XIV》战斗辅助插件<br>
  <sub>23 个职业循环包　 /　 战斗时间轴　 /　 离线模拟器</sub>
</p>

<p align="center">
  <a href="#功能介绍"><strong>功能介绍</strong></a>　·　<a href="#快速开始">快速开始</a>　·　<a href="docs/README.md">宿主文档</a>　·　<a href="acr/docs/README.md">ACR 文档</a>　·　<a href="CONTRIBUTING.md">参与贡献</a>
</p>

## 功能介绍

**职业循环（ACR）**<br>
内置 23 个职业循环包。战斗中，当前职业的策略会根据技能冷却、职业量谱和目标状态选择下一招，由宿主负责执行。

**副本与职业时间轴**<br>
用副本轴标记机制，用职业轴安排技能。例如，在首领发动全屏攻击前安排减伤，或把爆发留到下一个输出窗口。两种时间轴可以分开维护，也可以写在同一份文件里。

**自动选敌**<br>
根据副本、临危受命（FATE）、狩猎或训练假人练习等场景选择目标。选敌开关独立于职业循环，暂停循环后也可以继续自动选敌。

**信息栏快捷控制**<br>
在 Dalamud 服务器信息栏查看循环和选敌状态。左键启动、暂停或恢复循环，<kbd>Shift</kbd> + 左键停止循环，右键单独切换自动选敌。

**离线战斗模拟**<br>
不用启动游戏就能运行职业循环。调整技能优先级后，可以单独测试一个职业，也可以批量检查职业包能否正常加载。

## 快速开始

AEAssist4 面向本地开发与测试，不在 Dalamud 公共插件仓库发布。首次运行可以先用模拟器检查职业包，无需启动游戏。

**开发环境**　Windows x64 · .NET 10 SDK · Node.js 20+ · FFXIV 与 XIVLauncherCN 的 Dalamud 开发依赖

在仓库根目录打开 PowerShell，依次构建宿主和职业循环包（ACR）：

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
```

### 离线运行

直接打开模拟器窗口，或展开下方示例，从命令行测试指定职业。

```powershell
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll
```

<details>
<summary>命令行示例：检查职业包加载、测试吟游诗人循环</summary>

**检查加载** — 模拟器推进 10 帧，输出帧数和已加载的职业包数量。

```powershell
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
```

**测试单个职业** — 以吟游诗人为例，将 `BardAI` 换成要测试的职业包目录名即可。

```powershell
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --combat-smoke --folder=BardAI
```

更多参数见[模拟器运行模式](docs/combat-routine-simulator-fixtures.md)。

</details>

### 游戏内加载

输入 `/xlsettings`，进入 **Experimental → Dev Plugin Locations**。在仓库根目录运行以下命令，将输出的完整路径添加到开发插件列表：

```powershell
(Resolve-Path .\Output\Debug\AEAssist4\AEAssist4.Loader.dll).Path
```

### macOS 开发指引（社群实测）

官方开发环境为 Windows x64。以下为 Apple Silicon Mac + XIV on Mac（国际服 Dalamud）实测可行的构建步骤，main 分支不承诺 macOS 支持。本分支（`macos`）维护模拟器与时间轴工具链的 macOS 支持（Studio 原生 arm64、模拟器经 Rosetta 运行、一键启动脚本）。

**环境** Apple Silicon Mac · XIV on Mac · .NET 10 SDK（osx-arm64）· Node.js 20+

用 `git clone` 取得源码，不要用 ZIP（ZIP 内路径为反斜线，macOS Finder 解压会产生含反斜线的文件名）。

依次构建宿主和 ACR。`DalamudDevPath` 默认指向 XIVLauncherCN，macOS 用命令行参数指定 XIV on Mac 的 Dalamud 目录（版本号依实际安装为准），无需修改 `Directory.Build.props`，也不会误提交本地路径。macOS 需加 `-p:EnableWindowsTargeting=true`；ACR 加 `-p:GenerateTimelineApiDocs=false`，因 Timeline Validator 为 Windows 目标工具，在 macOS 执行会崩溃，它仅生成时间轴 API 文档：

```bash
dotnet build AEAssist4.sln -c Debug -p:Platform=x64 -p:EnableWindowsTargeting=true -p:DalamudDevPath="$HOME/Library/Application Support/XIV on Mac/dalamud/Hooks/15.0.4.3"
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64 -p:EnableWindowsTargeting=true -p:GenerateTimelineApiDocs=false -p:DalamudDevPath="$HOME/Library/Application Support/XIV on Mac/dalamud/Hooks/15.0.4.3"
```

游戏内加载：`/xlsettings` → Experimental → Dev Plugin Locations，加入 Loader 的 Wine 路径 `Z:\Users\<用户>\<仓库路径>\Output\Debug\AEAssist4\AEAssist4.Loader.dll`；并将 `~/Library/Application Support/XIV on Mac/pluginConfigs/AEAssist4.Loader/loader.config.json` 的 `autoUpdate` 设为 `false`，避免推送版覆盖自编版。

时间轴数据不在构建产物内，需从推送版复制 `Timelines/` 到 `Output/Debug/AEAssist4/`，或在插件可选内容页下载官方时间轴数据。

**模拟器一键启动（macOS）**　在仓库根目录执行 `bash scripts/ae-mac-simulator.sh`，脚本自动侦测 XIV on Mac 的 Dalamud 版本，准备 x64 .NET、按 Dalamud 子模块提交编译 cimgui、编译 ACR 与模拟器，并以 Rosetta 启动窗口模式；首次运行需联网下载 .NET、CMake 与 gc-cimgui，之后增量运行。`bash scripts/ae-mac-simulator.sh --rebuild` 强制重编 cimgui 与 ACR。

**已知限制**

- 时间轴 Studio 可在 macOS 原生运行（arm64）：以 `-p:PlatformTarget=AnyCPU` 构建 Validator 后，`dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll studio --timelines-dir <Timelines目录> --acr-dir Output/Debug/ACR`。注意增量构建会保留旧 x64 产物，需 `-t:Rebuild`
- 离线模拟器可在 macOS 经 Rosetta 运行（headless 与窗口模式）：安装 x64 .NET（`dotnet-install.sh --channel 10.0 --architecture x64 --install-dir ~/.dotnet-x64`），以 `-p:PlatformTarget=AnyCPU` 构建后执行 `arch -x86_64 ~/.dotnet-x64/dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke --acr=Output/Debug/ACR`。因 Dalamud.dll 为 x64，arm64 进程无法直接运行；Validator 的 `eval-acr` 同理需 Rosetta
- 模拟器窗口模式另需自编 cimgui：Dalamud 绑定按文件名加载模拟器输出目录下的 `cimgui.dll`，须用与 Dalamud 子模块一致的 gc-cimgui 提交（Dalamud 15.0.4.3 对应 `ecd32e56fe2f1d9072e01a090bc447b4f932e5d4`，含多页字体图集改造，上游 cimgui 或其他版本会在字体图集/输入框处崩溃）。以 CMake 以 `-DCMAKE_OSX_ARCHITECTURES=x86_64` 构建后，将产物复制为 `Output/Debug/Simulator/cimgui.dll`，再去掉 `--headless-smoke` 运行。注意输出目录只能保留这一份：若同时存在 `cimgui.dylib`，两条加载路径会载入两个实例、ImGui 上下文不共享而崩溃。中文显示自动使用系统 Hiragino Sans GB；GLFW 在 macOS 不支持输入法组字，中文搜索可用 Cmd+V 粘贴（剪贴簿已接 pbpaste/pbcopy）。UI test（--ui-test）已可经 Rosetta 运行
- 游戏内时间轴编辑器在 Wine 下经 `start /unix` 以 Mac 原生 dotnet 启动 Studio（arm64），不需在 Wine 内放置 Windows 版 dotnet；Validator 需以 AnyCPU 构建并放入 TimelineSkills/cli，Timelines 需同步至 Output
- 更新源码时 `git pull` 后重新构建即可，本地无路径修改需要暂存

## 开发指南

**职业循环**　从[现有职业包](acr/src/)入手，对照 [ACR 编写指南](docs/combat-routine-package-authoring.md)和[职业动作与量谱](docs/contracts/jobs.md)，调整技能优先级。

**战斗时间轴**　按[时间轴格式](docs/combat-routine-timeline-format.md)编排爆发和减伤，再通过[时间轴仓库](docs/contracts/timeline-repository-v1.md)管理与分发。

**宿主与调试**　查看[宿主架构](docs/architecture.md)了解动作调度。遇到目标选择或运行异常时，参考[自动选敌规则](docs/target-selector.md)和[真机排障指南](docs/field-testing.md)。

<details>
<summary><strong>提交前验证</strong></summary>

以下脚本按 Git 改动选择需要构建的工程和对应测试：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1
```

[仓库约定](AGENTS.md) · [测试规范](docs/conventions/testing.md) · [发布门禁](docs/combat-routine-release-baseline.md)

</details>

<details>
<summary><strong>维护者：构建 Release 与发布新版本</strong></summary>

只需本地构建和打包时，运行：

```powershell
.\build-release.bat
```

宿主的 `Output/Release/OssRelease/` 包含 `Core/`、`Loader/`、`TimelineSkills/` 与官方副本轴 `Timelines/_baseline/`，**不包含 ACR**。详见[运行时更新机制](docs/runtime-auto-update.md)。

正式发布前，按[配置示例](tools/AEAssist4.ReleaseTool/release.config.example.json)填写本地 `config/local/release.json`。常规发布（`y+1, z=0`）与小改动发布（仅 `z+1`）分别运行：

```powershell
.\publish-release.bat   # 常规版本（y+1, z=0）
.\publish-small.bat     # 小版本（仅 z+1）
```

</details>
