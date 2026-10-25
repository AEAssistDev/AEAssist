# AEAssist4

基于 Dalamud 的 FFXIV 插件，仅用于本地开发，不发布到 Dalamud 公共插件仓库。

## 快速开始

1. 用 IDE 打开 `AEAssist4.sln`，构建。
2. 游戏中 `/xlsettings` → Experimental → Dev Plugin Locations → 添加 Loader 的 DLL。
3. 或运行 `dotnet run --project test/AEAssist4.Simulator` 进行离线 UI 测试。

全仓约定见 [AGENTS.md](AGENTS.md)，文档索引见 [docs/README.md](docs/README.md)。
