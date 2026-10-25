---
name: fflogs-cn-data
description: 下载/分析国服 FFLogs (cn.fflogs.com) v2 数据时使用——战斗施法序列、damage/cast/deaths、boss 轴草稿，供模拟器 FightSchedule/训练器数据用。
---

# CN FFLogs v2 数据通道

目标场景：拿某场战斗的诗人序列与敌方事件，归一成训练器/模拟器可吃的参考序列与 boss 轴草稿。
**只走 v2 OAuth GraphQL**；v1 api_key 与 `Download-BardTop.ps1` / `Analyze-Downtime.ps1` 链已删除，
不再作为数据来源。

## API 事实

- 端点：`https://cn.fflogs.com/api/v2/client`（国际站 `www`）；取票口共用
  `POST https://www.fflogs.com/oauth/token`，`grant_type=client_credentials`，HTTP Basic。
- 凭据是 FFLogs 资料页的 **Web API 客户端**（client id + secret），不是 v1 api_key；
  走环境变量 `FFLOGS_CLIENT_ID` / `FFLOGS_CLIENT_SECRET`，或 `--credentials=<json>`。
- 事件查询：`events(fightIDs: [N], startTime, endTime, limit: 10000, includeResources: true, useAbilityIDs: false)`
  → `{data, nextPageTimestamp}`；按 2 分钟切窗、`nextPageTimestamp` 翻页，重叠窗事件要去重。
- v2 提供 `cast` / `damage` / `calculateddamage` / `applybuff` / `gaugeupdate` / `death` 等事件；
  `combatantInfo` 只在开场快照。报告级 actor 表有 `id` / `gameID` / `subType`，**没有 game DataId**。
- 2026-10-24 实测整站 503（body `Temporarily offline for maintenance.`）是服务端维护，不是本机网络；
  别换凭据、别按每块重试跑整场。

## 缓存与命令

训练器把一份 fight 落到 `artifacts/fflogs/v2/<report>/f<fight>/`（`meta.json` / `actors.json` /
`events.jsonl`，缺一即视为没有缓存；写是原子的）。子命令：

```powershell
# 下载/探针/导入参考序列
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fflogs-v2-fetch --report=<code> --fight=<id>
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fflogs-v2-probe --report=<code> --fight=<id>
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fflogs-v2-import --report=<code> --fight=<id>

# 单数据集 boss 轴草稿（schema 2）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fflogs-v2-schedule `
  --report=<code> --fight=<id> --id=<kebab-id> [--length-ms=390000]
```

- `fflogs-v2-schedule` 只用**一份**缓存数据集：诗人 cast gap 找停手，gap 内有诗人 damage 事件就剔除；
  输出 `artifacts/fflogs/schedules/<id>.json`（schema 2），落盘前过 `FightScheduleFile.Parse`。
- 它是**单 parse 初稿**：top-20 共识与 target DataId 都写进 `unresolved`，人工复核后才拷进
  `test/AEAssist4.Simulation/Schedules/`。不要把它当成多份 parse 的共识轴。
- 凭据缺失退出码 2；503 退出码 1 并直说维护中。

## 下游

- 参考循环：`reference-sequences.jsonl`（一行一个 parse，`target` 是分类不是 actor id），
  消费者是重放、`intent-match`、`dot-timing`、`window-order`、`proc-script`。
- boss 轴：`test/AEAssist4.Simulation/Schedules/*.json`（schema 2，契约
  `docs/contracts/fight-schedule.md`），宿主 `FightSchedules.LoadDirectory` 注册，训练器/模拟器
  `--schedule=<id>` 直接用。
- `gaugeupdate` 的量谱 id / `data1..4` 解码在 `FflogsV2Gauge`；诗心证据等级见 `FflogsV2Reading`。
