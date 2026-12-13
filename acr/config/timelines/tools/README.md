# 时间轴数据再生成脚本

这些脚本把 `acr/config/timelines/` 下的数据从 FFLogs 与国服游戏数据重新生成。**从仓库根目录执行**。

## 前置

1. 构建校验器：`dotnet build acr/tools/AEAssist4.Timeline.Validator -c Release -p:Platform=x64`（产物 `Output/Tools/Timeline.Validator/`）。
2. FFLogs OAuth 凭据：`config/local/fflogs.json`（`init` 子命令可写）。
3. 国服游戏数据导出：`Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll lumina-export <输出路径>`（需要本机 FFXIV 国服客户端），默认读到 `artifacts/timeline-gen/lumina.json`。
4. 草稿与缓存目录 `artifacts/timeline-gen/{drafts,final,cache,jobs-work}`（gitignore，脚本自建）。

## 副本轴：AI 分阶段 + 脚本机械合成（当前流程）

阶段划分是**需要理解副本语义的判断**，不能由脚本猜。因此副本轴拆成两步，中间由 AI 撰写一份阶段规格：

| 步骤 | 命令 | 说明 |
|---|---|---|
| 1 | `Timeline.Validator analyze-encounter --encounter <fflogsId> --realm cn --cache-dir artifacts/timeline-gen/cache --id <slug> --title <标题> --territory-id <id> [--lumina-json <path>] [--names specs/<分类>/<slug>.names.json] --out artifacts/timeline-gen/analysis/<slug>.analysis.json` | 纯机械采样：多场日志归一化到本场开场、按演员角色剔除宠物/镜像 NPC、去普攻与镜像重复读条、剔除 FFLogs 合成记账条目（`500000` 合并 DoT、`1000000+` 假 ID）与坏血型，产出血量样本、阶段候选（`boss-hp-depleted` / `ability-cast` / `untargetable`）、事件序列与未决项；`--names` 是可选的名字覆盖表（技能 ID → 显示名），用于游戏 Action 表里没有条目、FFLogs 只能落成 `unknown_<hex>` 占位名的技能 |
| 2 | 人工/AI 写 `specs/<分类>/<slug>.phases.json` | **唯一需要判断的产物**：阶段名、每阶段 rationale、`start` 锚点、`transitions[]` 触发条件。规范见下方「阶段规格 schema」 |
| 3 | `Timeline.Validator compose-encounter --analysis <analysis.json> --phase-spec <phases.json> --out <slug>.encounter.json` | 纯机械合成：按每场日志各自的阶段边界切事件、相对新阶段锚点重排偏移、合成 syncPoints/窗口、跑 L1+L2 后才落盘 |

一般以新阶段开场的真实读条为零点。若旧 Boss 的退场取决于输出，且与下个读条间存在空档，则先用独立转场节点结束旧阶段，保留已经发生的跨段结算。禁止从开战时间或全场击杀速度推断退场。`atMs` 只用于离线定位（默认吸附 5s 内的已有事件）。

先按每场实际边界切段，再按阶段内的技能序号对齐、按局部时长分桶。保留因早退而在部分场次不可见的尾段机制，标记 `skippable`。同步点只选观测到 `begincast` 的稳定事件，`cast`/伤害结算不能替代读条。旧分析缺乏 `castStarts` 和 `targetability`，请重新 analyze。

`specs/` 是作者输入，随仓库保存以便复核阶段划分依据；它不参与运行时加载。

机制名覆盖表 `specs/<分类>/<slug>.names.json` 同样属于作者输入，只有确实需要补名时才写（纯对象：数字键为技能 ID，`_source` 之类的说明键会被忽略）：

```json
{
  "_source": "为什么这几个技能需要补名（证据出处）",
  "11475": "家长会·风"
}
```

### 全量独立回放

每个日志段都有同名 `*.replay.json`。将各组报告按 `--reports` 分批缓存为 `<缓存根>/<slug>/<报告码>_<战斗号>.json`（也支持平铺到缓存根）。原始缓存不入库。下面命令只读缓存，缺样本或任一轨迹不符就停止。输出放在 `artifacts/timeline-gen/replays/`。

```powershell
python acr/config/timelines/tools/replay-baselines.py --cache-dir artifacts/timeline-gen/migration
python acr/config/timelines/tools/replay-baselines.py --cache-dir artifacts/timeline-gen/migration --set holdout m9s m12s
```

默认跑所有非空样本组，先原样回放，再逐个屏蔽主读条。`--normal-only` 只跑原样，`--joined-only` 只查 M12S 连续路径。M12S 将 104、105 分别回放以检查前半和检查点重开，再按组内顺序配对、重编号演员、串接两段真实读条以检查连续路径。拼接不是同场击杀，不计入实战样本；不推断中场时长。当前结果和局限见[汇总](../_baseline/reports/summary.md)。

#### 单本示例（UWU：7 个主阶段 + 3 个退场节点）

作者另写 `specs/ultimate/uwu.replay.json`，从原始日志指定有序的 `boundaries`（开场、真实读条、读条前最后退场、备用读条）和已核实的 `dataIds`。不得从待测轴生成回放输入。`fights` 为合成集；`holdout` 用于检查快慢、延长和异常路径；一旦依其结果调整条件，需用未参与调整的 `confirmation` 再验证。按各组 `报告码_战斗号` 转成 `报告码:战斗号` 用 `analyze-encounter --reports` 分组缓存，禁止把验证集并入合成数据。

```powershell
$cli = 'Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll'
$oracle = 'acr/config/timelines/tools/specs/ultimate/uwu.replay.json'
$enc = 'acr/config/timelines/_baseline/encounters/ultimate/uwu.encounter.json'
dotnet $cli validate --level=all --encounter $enc
if ($LASTEXITCODE) { throw 'validation failed' }
foreach ($set in 'training','holdout','confirmation') {
    $cache = if ($set -eq 'training') { 'artifacts/timeline-gen/cache' } else { 'artifacts/timeline-gen/uwu-holdout' }
    foreach ($drop in 0,11103,11517,11122,11143,11596,11597) {
        dotnet $cli replay-encounter --encounter $enc --oracle $oracle --cache-dir $cache --set $set `
            --drop-first-cast $drop --json "artifacts/timeline-gen/uwu-$set-$drop.json"
        if ($LASTEXITCODE) { throw "replay failed: $set / $drop" }
    }
}
```

正常与逐一漏读条轨迹都须满足阶段顺序完全一致、入段时间及初始阶段时钟各误差 ≤500ms。`--drop-first-cast` 只屏蔽追踪器输入，不删除判据中的原始锚点；备用读条允许迟入段，但必须恢复正确的时钟。L5 是合成轨迹，回放是事件投影，两者都不能代替实机核查对象表、退场帧 HP 和读条可见性。最后按新哈希重生成并验证配套职业轴。

### 阶段规格 schema（`specs/<分类>/<slug>.phases.json`）

```json
{
  "schemaVersion": 1,
  "encounterId": "uwu",
  "title": "究极神兵绝境战",
  "author": "...",
  "notes": "整份划分的整体说明",
  "phases": [
    { "id": "p1", "name": "P1 风神 迦楼罗", "rationale": "为什么这些内容属于本阶段",
      "transitions": [ { "to": "p2", "trigger": { "kind": "ability-cast", "actionId": 11103 }, "priority": 2 },
                       { "to": "p2", "trigger": { "kind": "ability-cast", "actionId": 11102 }, "entryOffsetMs": 7282 } ] },
    { "id": "p2", "name": "P2 火神 伊弗利特", "rationale": "...",
      "start": { "actionId": 11103, "occurrence": 1 },
      "transitions": [] }
  ]
}
```

- `start`：`{actionId, occurrence}` 或 `{atMs, toleranceMs}`；首阶段可省略（锚点 0）。
- `start.retirementGameId` 配合 `actionId` 定位该读条前的退场，`windowGameId` 从指定 FFLogs 演员的边沿提取阶段内停手窗。运行时使用独立核实的 `entityDataId` 或 `bnpcNameId`，绝不能把 FFLogs gameID 当作名称 ID。`all` 中同过滤器的 `hp-below` 与 `targetable-changed:false` 必须由同一实例满足，低血量本身不切 P。
- 多目标用 `windowGameIds` 取全部指定演员都不可选中的交集，不与 `windowGameId` 混填。`[]` 表示缺少可靠边沿，不推断停手窗。短暂离场也可能是零血（TEA），用外层 `all(time, all(hp-below, targetable-changed))` 限制最早退场，时间到达本身不能切段；保留内层同实例判断。
- `trigger.occurrence` 是当前阶段内第 N 次读条/判定（默认 1），与用于离线定位的 `start.occurrence` 区分。没有隐式定时兜底；`priority` 高者优先，同优先级按声明顺序。只在已确认的固定转场使用显式 `time`。备用边的 `entryOffsetMs` 是命中时目标阶段已流逝的时间，不是延迟执行；使用新字段需同步升级宿主和校验器。
- 阶段数、`initialPhaseId` 由数组顺序推断（`phases[0]` 为初始阶段）。

## 一键（旧：不分阶段的机械生成）

```bash
bash acr/config/timelines/tools/regenerate.sh
```

该路径下 `finalize.py` 会把所有事件平铺进 `phases[0]`，只适合**确实没有阶段区分**的副本；有阶段轴的副本请走上面的 `analyze-encounter` + `compose-encounter`。

## 旧流程分步

不要对动态阶段基准执行下表的一键归档或报表生成。旧报表按静态轴排版，会覆盖逐本回放结果；旧复检也不包含真实日志回放。M12S 合并步骤可独立用于上方 `compose-encounter` 的两份分段产物。

| 步骤 | 脚本 | 说明 |
|---|---|---|
| 1 | `gen-encounters.sh <tag> <slug...>` | FFLogs 采样生成副本草稿；可多 tag 并行；读 `../fights.tsv` |
| 2 | `finalize.py <out> <fights.json> <lumina.json> <slug> <draft>` | 剔除普攻、250ms 同技能去重、同名 1s 合并、中文名/读条补全；**结果平铺进 `phases[0]`** |
| — | `merge-encounter-parts.py --part a.encounter.json --part b.encounter.json --link-action 46376 --restart-action 46376 --recovery-action 46296 --recovery-offset-ms 14569 --out m12s.encounter.json` | 合并 104/105。重编号阶段与事件，只有 `schedule.segments` 平移，阶段内偏移不变。连续、检查点重开均以 46376 起算；漏读时由 46296 恢复到后半 14.569 秒。合并后跑 `validate --level=all` 和两段回放。 |
| 3 | `stage.py` | 校验通过的副本轴归档到 `encounters/<分类>/` |
| 4 | `genjobs.py <enc...>` | 按 `job-profiles/*.json` 排职业轴，L3 回修后归档到 `jobs/<分类>/<acrId>/` |
| 5 | `apply_guides.py` | 把 `guides/*.md` 的来源 URL 回填到各 `.job.json` 的 `evidence` |
| 6 | `render_jobs.py` / `gen_summary.py` | 生成 `reports/<slug>.md` 与 `reports/summary.md` |
| 7 | `verify_archive.py` | 全量复检（副本 L1/L2、职业轴 L1–L3） |

`fixjob.py` 是 `genjobs.py` 内部的 L3 回修器：以校验器的 `L3-CD-CONFLICT` / `L3-DAMAGE-TYPE-MISMATCH` / `L3-EFFECTIVE-AGAINST-MISMATCH` 作为口径，删除冲突的减伤条目直到通过。
