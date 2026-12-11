---
name: fflogs-cn-data
description: 下载/分析国服 FFLogs (cn.fflogs.com) v2 数据时使用——战斗施法序列、damage/cast/deaths 与 boss 轴草稿，供模拟器 FightSchedule 与时间轴生成用。
---

# CN FFLogs v2 数据通道

目标场景：拉取 FFLogs v2 战斗事件，归一成时间轴生成与模拟器可消费的参考序列和 boss 轴草稿。
**只走 v2 OAuth GraphQL**；v1 端点不在活树代码里，盘上的历史脚本见 `artifacts/fflogs/`，不再作为数据来源。

## API 事实

- 端点：`https://cn.fflogs.com/api/v2/client`（国际站 `www`）；取票口共用
  `POST https://www.fflogs.com/oauth/token`，`grant_type=client_credentials`，HTTP Basic。
- 凭据是 FFLogs 资料页的 **Web API 客户端**（client id + secret），基于 OAuth client credentials；
  走环境变量 `FFLOGS_CLIENT_ID` / `FFLOGS_CLIENT_SECRET`，或 `--credentials=<json>`。
- 事件查询：`events(fightIDs: [N], startTime, endTime, limit: 10000, includeResources: true, useAbilityIDs: false)`
  → `{data, nextPageTimestamp}`；按 2 分钟切窗、`nextPageTimestamp` 翻页，重叠窗事件要去重。
- v2 提供 `cast` / `damage` / `calculateddamage` / `applybuff` / `gaugeupdate` / `death` 等事件；
  `combatantInfo` 只在开场快照。报告级 actor 表有 `id` / `gameID` / `subType`，**没有 game DataId**。
- 2026-10-24 实测整站 503（body `Temporarily offline for maintenance.`）是服务端维护，不是本机网络；
  别换凭据、别按每块重试跑整场。

## 下游与时间轴生成

- boss 轴：`test/AEAssist4.Simulation/Schedules/*.json`（schema 4，契约 `docs/contracts/fight-schedule.md`），宿主 `FightSchedules.LoadDirectory` 注册，模拟器 `--schedule=<id>` 直接使用。
- 从 FFLogs 原始 JSON / 事件生成 `.encounter.json` 与 `.job.json` 见 `aeassist4-encounter-timeline` 与 `acr/tools/AEAssist4.Timeline.Validator/`（`Timeline.Validator.dll generate-encounter` / `analyze-encounter` / `validate`）。
