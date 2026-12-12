# 时间轴数据：副本轴与职业应对轴

本目录是 AEAssist4 的**官方基线时间轴仓库**（`_baseline`），随发布包分发；分两棵树：

- `encounters/` —— **副本轴**（`schema v4` `.encounter.json`）：Boss 的技能节拍、读条/生效偏移、严重度、阶段图、判定同步点。
- `jobs/` —— **职业应对轴**（`schema v4` `.job.json`）：在某个副本轴上，某个 ACR 职业的减伤交法（`mitigationPlan`）、爆发窗口/药水（`burstPlan`）与待人工确认项（`unresolved`）。
- `guides/` —— **职业攻略**：`ai.<job>.md`，记录该职业的减伤/辅助技能表、爆发口径与公开攻略来源；`.job.json` 的 `evidence[kind=job-guide]` 引用同一批来源。
- `fights.json` / `fights.tsv` —— 本目录数据覆盖的副本目录（FFLogs encounter id、副本 ID、区域、版本、分类）。

## 覆盖范围

FF7.4 起全部高难（零式 + 极神）与全版本绝本：

| 分类 | 目录 | 副本 |
|---|---|---|
| 零式 `savage/` | 7.4 阿卡狄亚零式登天斗技场 重量级 | M9S / M10S / M11S / M12S（P1+P2 合并，`m12s`） |
| 极神 `extreme/` | 7.4 / 7.5 讨伐战 | 格莱杨拉波尔歼殛战 `ex74`、恩欧歼殛战 `ex75` |
| 绝本 `ultimate/` | 4.1–7.5 | 巴哈姆特绝境战 `ucob`、究极神兵绝境战 `uwu`、亚历山大绝境战 `tea`、幻想龙诗绝境战 `dsr`、欧米茄绝境验证战 `top`、光暗未来绝境战 `fru`、妖星乱舞绝境战 `dmad` |

职业应对轴覆盖 8 个 ACR：`ai.war`（战士）、`ai.pld`（骑士）、`ai.whm`（白魔）、`ai.sch`（学者）、`ai.brd`（诗人）、`ai.mch`（机工）、`ai.sam`（武士）、`ai.blm`（黑魔）。当前共 **13 份副本轴 + 104 份职业应对轴 + 8 份职业攻略 + 13 份可读报告**，全量统计见 `reports/summary.md`。

## 文件命名与布局

```
acr/config/timelines/_baseline/
  timeline-repo.json     # 仓库清单（schema v1，official: true）
  encounters/<savage|extreme|ultimate>/<slug>.encounter.json
  jobs/<savage|extreme|ultimate>/<acrId>/<slug>.job.json
  guides/ai.<job>.md
  reports/<slug>.md      # 每个副本一份可读「应对轴」渲染（副本机制表 + 8 职业减伤/爆发表）
  reports/summary.md     # 全量统计：事件数、威胁分布、各职业减伤/爆发条目数
  fights.json  fights.tsv
acr/config/timelines/tools/   再生成与校验脚本（finalize / fixjob / genjobs / stage / merge-m12s / apply_guides / render_jobs / verify_archive / gen-encounters.sh / regenerate.sh）
acr/config/timelines/README.md  仓库模型与第三方仓库规则
```

`slug` 例：`m9s`、`ex74`、`ucob`、`fru`、`dmad`；带 P2 的零式终局以 `-p2` 草稿参与合并，不单独分发。

## 数据来源与生成流水线

1. **FFLogs（global realm）** 采样：每个副本取若干场击杀（快/中/慢分桶），抽取 Boss 施法与伤害事件，按时间聚类得到 `offsetMs` / `impactOffsetMs` / `castMs` / `severity`。
2. **国服游戏数据（Lumina）** 补全：`actionId` → 中文技能名、读条时长、伤害类型；Boss `gameID` 无法映射 DataId 的条目记入 `unresolved`。
3. **后处理**：剔除全职业普攻（`actionId 48039`），同技能 250ms 窗口去重（保留高严重度/长读条），中文名覆盖，证据链写入 `evidence`。
4. **职业轴**：`generate-job` 按 `acr/config/job-profiles/*.json` 的 CD/持续/适用范围/互斥组，在副本轴上排 `mitigationPlan` 与 `burstPlan`；随后用 L3 校验器作为口径回修（删除与共享 recast group 冲突的条目）。
5. **攻略印证**：`guides/*.md` 的来源 URL 回填到每份 `.job.json` 的 `evidence[job-guide]`。

再生成入口：`tools/regenerate.sh`（副本草稿 → 后处理 → 归档 → 职业轴 → 攻略回填 → 校验），需要 FFLogs 凭据 `config/local/fflogs.json` 与 `artifacts/timeline-gen/lumina.json`。

## 校验

```powershell
# 单副本
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll validate --level=L2 --encounter acr/config/timelines/_baseline/encounters/savage/m9s.encounter.json
# 副本 + 职业轴（L1 结构 / L2 阶段图 / L3 能力绑定与 CD）
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll validate --level=L3 --encounter <enc> --job <job> --capabilities Output/Release/TimelineSkills/capabilities
```

交付口径：全部副本轴 **L1 + L2 通过**；全部职业轴 **L1 + L2 + L3 通过**。L4（脚本沙箱）因无 `scripts[]` 直接通过；L5（多路径离线仿真）当前会因 ACR 运行时拒绝部分自动减伤而报 `L5-MITIGATION-REJECTED`，属已知限制，不作为本目录的交付门禁。

## 已知限制

- `severity` 由伤害量启发式判定，未逐条人工标注；`Lethal` 条目的减伤覆盖需要人工复核（`unresolved` 中有痕迹）。
- 普攻与部分无读条瞬发技能的时间是统计中位数；极端网络环境下 ±200ms 抖动。
- 历史绝本（UCoB/UWU/TEA）的机制节拍来自 4.x/5.x 版本日志，与当前版本数值/技能名可能有一处差异，已在 `evidence` 中注明采样版本。
- 8 个职业的应对轴为「自动排轴 + L3 口径回修」的初稿，`mitigationPlan` 的 `origin=auto` 条目建议按团队实际分工微调；`guides/` 提供人工复核依据。

## 使用

- 部署到游戏时间轴目录：`dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll deploy --encounter <enc> --job <job> --repo _baseline`
- 可视化/编辑：`dotnet exec ... studio`（Timeline Studio）。
- 离线推演：`... validate --level=L5` 或 `eval-acr`（职业轴 + ACR 包）。
