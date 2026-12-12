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

阶段锚点必须**取“新阶段开场的那个技能读条”**，并让同一技能同时充当上一阶段的转移条件——运行时进入新阶段会重置阶段时钟，这样时间轴偏移与转移时刻严格同源，不会整段提前或滞后。`atMs` 锚点会就近吸附 5s 内的已有事件（`toleranceMs` 可调），所以不必手算时间。

跨场观测落在不同阶段的事件（多数派 <100%）会记入 `unresolved[].kind == "straddling-phase-boundary"`，按多数派归入对应阶段，少数派观测丢弃。

`specs/` 是作者输入，随仓库保存以便复核阶段划分依据；它不参与运行时加载。

机制名覆盖表 `specs/<分类>/<slug>.names.json` 同样属于作者输入，只有确实需要补名时才写（纯对象：数字键为技能 ID，`_source` 之类的说明键会被忽略）：

```json
{
  "_source": "为什么这几个技能需要补名（证据出处）",
  "11475": "家长会·风"
}
```

已按本流程重做并全量通过的案例：`specs/ultimate/uwu.phases.json`（7 阶段：风 / 火 / 土 / 转场 LB3 / 一运 / 二运 / 三运）+ `specs/ultimate/uwu.names.json`，合成的 `uwu.encounter.json` 跑 `validate --level=all` 五级全过。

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
      "transitions": [ { "to": "p2", "trigger": { "kind": "ability-cast", "actionId": 11103, "bnpcNameId": 8730 }, "priority": 0 } ] },
    { "id": "p2", "name": "P2 火神 伊弗利特", "rationale": "...",
      "start": { "actionId": 11103, "occurrence": 1 },
      "transitions": [ { "to": "p3", "trigger": { "kind": "ability-cast", "actionId": 11517, "bnpcNameId": 8727 } } ] }
  ]
}
```

- `start`：`{actionId, occurrence}` 或 `{atMs, toleranceMs}`；首阶段可省略（锚点 0）。
- `trigger`：`ability-cast` / `action-effect` / `action-sync` 支持 `actionId`（+ `bnpcNameId` 过滤来源 NPC）、`hp-below` 支持 `hpPercent`、`targetable-changed` 支持 `targetable`，均受最大嵌套深度 16 限制。
- `trigger.occurrence`：**第 N 次读条/判定**才触发（进入当前阶段起计数，默认 1）。同一技能在一个副本里多次出现、而阶段边界只对应其中某一次时用它，例如 UCoB 的 `9917` 第 2 次进 P3、`9942` 第 4 次进 P4。合成器会为 `occurrence > 1` 的转移自动补一条时间兜底 `any[ cast(#N), time(目标锚点 + 5s) ]`，避免观测缺失时状态机永远卡在旧阶段；运行时 `EncounterPhaseTracker` 按阶段内累计计数判定。
- 阶段数、`initialPhaseId` 由数组顺序推断（`phases[0]` 为初始阶段）。

## 一键（旧：不分阶段的机械生成）

```bash
bash acr/config/timelines/tools/regenerate.sh
```

该路径下 `finalize.py` 会把所有事件平铺进 `phases[0]`，只适合**确实没有阶段区分**的副本；有阶段轴的副本请走上面的 `analyze-encounter` + `compose-encounter`。

## 分步

| 步骤 | 脚本 | 说明 |
|---|---|---|
| 1 | `gen-encounters.sh <tag> <slug...>` | FFLogs 采样生成副本草稿；可多 tag 并行；读 `../fights.tsv` |
| 2 | `finalize.py <out> <fights.json> <lumina.json> <slug> <draft>` | 剔除普攻、250ms 同技能去重、同名 1s 合并、中文名/读条补全；**结果平铺进 `phases[0]`** |
| — | `merge-encounter-parts.py --part a.encounter.json --part b.encounter.json --link-action 46376 --restart-action 46376` | 同一副本被 FFLogs 拆成多段时拼接（如 m12s 的 104/105）。阶段按段顺序重编号、事件 id 加前缀；**事件偏移不平移**——运行时进入阶段会把阶段时钟归零，阶段内偏移一律相对本阶段起点，只有 `schedule.segments` 按前段 `lengthMs` 平移；`--link-action` 把前段末阶段接到后段首阶段（连续打通），`--restart-action` 同一条边也从初始阶段接一份（后半灭团检查点重来）。合并后仍要跑 `validate --level=all` |
| 3 | `stage.py` | 校验通过的副本轴归档到 `encounters/<分类>/` |
| 4 | `genjobs.py <enc...>` | 按 `job-profiles/*.json` 排职业轴，L3 回修后归档到 `jobs/<分类>/<acrId>/` |
| 5 | `apply_guides.py` | 把 `guides/*.md` 的来源 URL 回填到各 `.job.json` 的 `evidence` |
| 6 | `render_jobs.py` / `gen_summary.py` | 生成 `reports/<slug>.md` 与 `reports/summary.md` |
| 7 | `verify_archive.py` | 全量复检（副本 L1/L2、职业轴 L1–L3） |

`fixjob.py` 是 `genjobs.py` 内部的 L3 回修器：以校验器的 `L3-CD-CONFLICT` / `L3-DAMAGE-TYPE-MISMATCH` / `L3-EFFECTIVE-AGAINST-MISMATCH` 作为口径，删除冲突的减伤条目直到通过。
