# CombatRoutine Timeline — 通用时间轴

`net10.0` 纯库，引用 `AEAssist4.CombatRoutine.Contracts` 与 AEAS 分析器；不引用 Core、Dalamud 或任何职业包。

## 目录

- `TimelineScheduleReader.cs` — 把统一文档的 `schedule` 段解析成 `TimelineSchedule` 纯值，全部格式错误抛 `FormatException`。
- `CombatTimeline.cs` — 通用时间轴查询：窗口、目标表、DoT 黑名单、爆发时段、战斗总长；`PlayerDead` 在构造时折算成 `ActionLocked`。

## 消费与装载

| 工程 | 关系 |
|---|---|
| `src/AEAssist4` | 引用并发布本 dll；`PackageAssemblyLoadContext` 以 `typeof(CombatTimeline).Assembly` 共享给 ACR 包。 |
| `src/AEAssist.ACR.BardAI` | `ProjectReference Private="false"`；`BardTimeline : CombatTimeline` 只增加职业查询。 |
| `test/AEAssist4.Simulation` | 解析 `Schedules/*.json` 的 `schedule` 段。 |
| `tools/AEAssist4.Timeline.Validator` | 离线校验时间轴 JSON。 |

## 约定

- 时间字段一律是战斗毫秒（进战起算），窗口按半开区间 `[start, end)`。
- 本库只做数据和查询；不读文件、不读帧、不绑定 live actor。
- 爆发时段判据：未声明返回 `null`；`Forbidden` 压过 `Allowed`；只声明 `Allowed` 时窗外为 `false`；只声明 `Forbidden` 时窗外为 `null`。
- 职业扩展放在子类里，不往基类塞职业字段。

## 验证

```powershell
dotnet build src/AEAssist4.CombatRoutine.Timeline
dotnet run --project tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64 -- --file <timeline.json>
```
