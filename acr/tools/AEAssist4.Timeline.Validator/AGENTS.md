# AEAssist4.Timeline.Validator — 时间轴离线校验器

时间轴与副本轴 JSON 离线校验 CLI（输出 `Output/Tools/Timeline.Validator/`）：委托宿主 `AEAssist4.CombatRoutine.Contracts` 的共享 schema v4 校验器 `TimelineDocumentValidator.Validate(json, path, requireAcrId: false)` 统一执行顶层字段、触发器树结构与 `schedule` 语义校验（`Program.ValidateFile`）。不校验 action / mutation / command / hotkey 是否归属某个 rotation。

## 直属类型

- `Program`：CLI 参数解析、文件/目录收集与校验结果汇总。

## 行为与退出码

- `--dir <folder>` 递归枚举 `*.json` 并按序校验，自动跳过名为 `responses` 的子目录（`Program.CollectDirectoryJsonFiles`，`responses/<fight-id>.json` 为 schema v1 应对轴信封，非 schema v4 时间轴文档）。
- 退出码：`0` 全部通过；`1` 存在校验失败或文件不可读；`2` 参数错误、目录不存在或未匹配到任何 JSON 文件。

## 验证

```powershell
dotnet run --project acr/tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64 -- --file <timeline.json>
dotnet run --project acr/tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64 -- --dir <folder>
```
