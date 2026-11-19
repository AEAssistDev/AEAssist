# Timeline Validator

离线校验时间轴 JSON：顶层字段、`schedule` 语义与触发器树结构。不解析运行语义，也不校验 action/mutation/command/hotkey 是否属于某个 rotation。

```powershell
dotnet run --project tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64 -- --file <timeline.json>
dotnet run --project tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64 -- --dir <folder>
```

退出码 0 全通过、1 有失败、2 参数错误。`schedule` 复用 `AEAssist4.CombatRoutine.Contracts` 里的 `TimelineScheduleReader`；触发器树只做结构与取值校验。带 `root` 的触发器文档要求 `acrId`；纯 `schedule` 文档（模拟器的 fight schedule）不要求。
