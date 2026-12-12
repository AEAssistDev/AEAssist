# AEAssist4

基于 Dalamud 的 FFXIV 插件，面向本地开发与测试，不发布到 Dalamud 公共插件仓库。

## 快速开始

1. 使用 .NET 10 SDK 构建宿主与 ACR：
   - 宿主：`dotnet build AEAssist4.sln -c Debug -p:Platform=x64`
   - ACR：`dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64`
   - Release 全量：`.\build-release.bat`
   - 发布新版本：`.\publish-release.bat`（先按 `tools\AEAssist4.ReleaseTool\release.config.example.json` 填 `config\local\release.json`）
2. 游戏中打开 `/xlsettings` → Experimental → Dev Plugin Locations → 添加 `Output\<Config>\AEAssist4\AEAssist4.Loader.dll`。
3. 离线运行模拟器：
   - 窗口模式：`dotnet run --project test/AEAssist4.Simulator -p:Platform=x64`
   - 无头健康校验：`dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke`

全仓约定见 [AGENTS.md](AGENTS.md)，宿主文档索引见 [docs/README.md](docs/README.md)，ACR 文档索引见 [acr/docs/README.md](acr/docs/README.md)。
