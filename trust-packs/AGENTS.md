# trust-packs — Trust v3 14 分区剧本包

独立解决方案 `AEAssist4.TrustPacks.sln`（不并入宿主 `AEAssist4.sln`），仅引用 `src/AEAssist4.Trust.EncounterSdk` 与 `src/AEAssist4.CombatRoutine.Contracts`（均 `Private=false`），并挂载 `AEAssist4.Analyzers` 做编译期硬门禁。产物统一输出至 `Output/<Config>/TrustPacks/`。

## 14 分区包职责

| # | 分区包 | 职责 |
|---:|---|---|
| 1 | `TrustPack.ARR.Dungeons` | 2.0 重生之境 31 个四人本流式 C# 流程与全部 Boss 机制 |
| 2 | `TrustPack.HW.Dungeons` | 3.0 苍穹之禁城 18 个四人本流式 C# 流程与全部 Boss 机制 |
| 3 | `TrustPack.SB.Dungeons` | 4.0 红莲之狂潮 15 个四人本流式 C# 流程与全部 Boss 机制 |
| 4 | `TrustPack.ShB.Dungeons` | 5.0 暗影之逆焰 13 个四人本流式 C# 流程与全部 Boss 机制 |
| 5 | `TrustPack.EW.Dungeons` | 6.0 晓月之终途 13 个四人本流式 C# 流程与全部 Boss 机制 |
| 6 | `TrustPack.DT.Dungeons` | 7.0 金曦之遗辉 13 个四人本流式 C# 流程与全部 Boss 机制 |
| 7 | `TrustPack.Ultimates` | 全版本 8 大绝境战机制包（UCOB/UWU/TEA/DSW1/DSW2/TOP/FRU/DMU，含跨阶段黑板追踪） |
| 8 | `TrustPack.Raids.ARR_SB` | 2.0–4.0 大型任务、零式与 24 人团队任务 |
| 9 | `TrustPack.Raids.ShB_EW` | 5.0–6.0 大型任务、零式与 24 人团队任务 |
| 10 | `TrustPack.Raids.DT` | 7.0 大型任务、零式、24 人团队任务、灭暗黑之云与量子 |
| 11 | `TrustPack.Trials.ARR_SB` | 2.0–4.0 讨伐歼灭战与极神 |
| 12 | `TrustPack.Trials.ShB_DT` | 5.0–7.0 讨伐歼灭战、极神与幻巧战 |
| 13 | `TrustPack.DeepDungeons` | 深层迷宫、多变迷宫与异闻迷宫 |
| 14 | `TrustPack.Special` | 探索区域（Foray）、主线剧情战、狩猎、FATE、青魔假面与全局模块 |

## 红线与解耦边界

1. **零 Core / 零 Dalamud / 零瞬移**：绝不引用 `src/AEAssist4` 宿主工程或 `Dalamud`/`FFXIVClientStructs`；严禁任何 `SetPos`/`SetPosition`、`System.IO`、`System.Net`、`System.Threading` 与 `unsafe`。
2. **零警告与全仓分析器门禁**：严守 `AEAS0001`（零中文字面量）、`AEAS0008`（无墙钟）、`AEAS0010`/`AEAS0011`（单线程无静态可变状态）；顶层类必带中文 XML `<summary>` 注释。
3. **跨阶段黑板规范**：凡跨阶段存活的追踪组件须覆写 `KeepOnPhaseChange => true` 或使用 `PersistentObjectTracker`，且 `EncounterBlackboard` 读写成对配对。

## 离线重新生成与验收命令

```powershell
dotnet build tools/AEAssist4.TrustScriptGen -c Release -p:Platform=x64
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll extract
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll compile-all
dotnet build trust-packs/AEAssist4.TrustPacks.sln -c Debug -p:Platform=x64
dotnet build trust-packs/AEAssist4.TrustPacks.sln -c Release -p:Platform=x64
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll audit
```
