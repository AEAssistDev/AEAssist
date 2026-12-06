# 世界机制的外部核对表（诗人 Lv100 / Patch 7.5）

本表核对模拟战斗世界与诗人职业包的数值事实，记录多源交叉核对结果、故意差异项与单一来源建模假设。变更客户端版本时按表逐条复核。

- **G7.5**：官方 [Bard Job Guide](https://na.finalfantasyxiv.com/jobguide/bard/)（Patch 7.5，Lv100）。
- **XIV**：[xivanalysis](https://github.com/xivanalysis/xivanalysis)（提交 `f532855`，`dawntrail` 分支；判定规则与门槛见 `ai-acr/evaluation.md`）。
- **本仓**：`acr/src/AEAssist4.JobPack.Bard/` 与 `src/AEAssist4.JobPack.Contracts/` 现行代码。

## 1. 状态与时长

| 事实 | G7.5 | XIV | 本仓落点 |
|---|---|---|---|
| Hawk's Eye `3861`（30s） | ✔ | ✔ `STATUSES/root/BRD.ts` | `BardActionTable.cs:101,114,128,139,150,183,205` |
| Blast Arrow Ready `2692`（10s，Apex ≥80） | ✔ | ✔ | `BardActionTable.cs:196` |
| Resonant Arrow Ready `3862`（30s，Barrage 附带） | ✔ | ✔ | `BardActionTable.cs:255` |
| Radiant Encore Ready `3863`（30s，RF 附带） | ✔ | ✔ | `BardActionTable.cs:328` |
| Barrage `128`（10s） | ✔ | ✔ | `BardActionTable.cs:254` |
| 三首歌各 45s / RS `125` 20s / BV `141` 20s / RF `2964` 20s | ✔ | ✔ | `BardActionTable.cs:245,267,274,281,289,326` |
| Army's Muse `1932`（10s）/ Army's Ethos `1933`（30s） | ✔ | ✔ | `BardGaugeFacts.cs:37,43`、`BardGaugeModel.cs:30-44` |

## 2. 威力、复唱与倍率

| 事实 | G7.5 | XIV | 本仓落点 |
|---|---|---|---|
| Caustic Bite 直伤 150 + DoT 20/跳；Stormbite 直伤 100 + DoT 25/跳 | ✔ | XIV `potency` 仅记 DoT 20/25 | `BardActionTable.cs:70-82,135-151` |
| Refulgent 280 / Burst 220 / Ladonsbite 140 / Shadowbite 200（Barrage 300）/ IJ 100 | ✔ | ✔ | `BardActionTable.cs:123,159,170,182,204,374` |
| Apex 140–700 / Blast 700 / Resonant 640 / Encore 700-800-1100 | ✔ | ⚠ XIV 为旧版展示值（600/600/500-600-900） | `BardActionTable.cs:191,212,222,230,378-386`（以 G7.5 为准） |
| Pitch Perfect 100 / 220 / 360，复唱 1s | ✔ | ✔ | `BardActionTable.cs:296-306,368-373` |
| Empyreal 260 / Sidewinder 400 / Bloodletter 130 / Rain of Death 100 / Heartbreak 180 | ✔ | ✔ | `BardActionTable.cs:258,279,284,293,333` |
| Bloodletter / Rain of Death / Heartbreak 共用 3 充能、15s | ✔ | ✔ | `BardActionTable.cs:258,279,333`（`RecastGroup = 9`） |
| Radiant Finale 复唱 110s，增伤 2%/4%/6%；RS +15%；MB +1% | ✔ | ✔ | `BardActionTable.cs:319,345-351` |
| WM 暴击 +2%、AP 直击 +3%、BV 直击 +20% | ✔ | ✔ | `BardActionTable.cs:356-361` |
| Army's Muse 加速曲线：1/2/3/4 层 = 1%/2%/4%/12%（10s） | ✔ | ✔ | `BardGaugeFacts.cs:24-37`、`BardGaugeModel.cs:408-409` |

- **故意不一致**：XIV `ACTIONS/root/BRD.ts` 中 Blast (600)、Resonant (600)、Encore (500/600/900) 为旧补丁展示值，本仓按 G7.5 取 700 / 640 / 700-800-1100。

## 3. 速度公式（精确一致）

- XIV `src/utilities/speedStatMapper.ts`：`attributeMultiplier = 1000 - floor(130 * (speed - 420) / 2780)`，`duration = floor(attributeMultiplier * base / 1000)`。
- 本仓 `src/AEAssist4.JobPack.Contracts/SimulatedActionTiming.cs:44-48`：`base * (1000 + ceil(130 * (420 - speed) / 2780)) / 1000` 向下取整。基准 GCD = `2500ms`（420 技能速度）；1162 技能速度下两边均得 `2415ms`。

## 4. 建模约定与单一来源项

| 机制 | 本仓现行口径 | 落点与说明 |
|---|---|---|
| Army's Ethos 速度 | 不带加速，仅存层数等下一次切歌换 Muse | `BardGaugeModel.cs:33-34,187-194` |
| DoT 3s 跳伤相位 | 全局 3s 时钟，刷新不重置相位 | `SimulatedCombatWorld.Time.cs`、`SimulatedActionTiming.cs:29` |
| 歌曲 Repertoire 网格 | 挂在歌自身 3s 计时器上，45s 共 14 次判定（剩 42/39/…/3s），与 DoT 时钟解耦 | `BardGaugeModel.cs` |
| Hawk's Eye 概率 | 真概率采样（350‰ / 200‰），支持 `SimulatedProcScript` 覆盖 | `BardActionTable.cs:94-101,183` |
| 动画锁 | `DefaultAnimationLockMs = 600`（真机 `ActionManager.AnimationLock` 峰值约 589–593ms）；喝药 `1500ms` | `SimulatedActionTiming.cs:26`、`BardActionTable.cs:48` |
| 状态落地延迟 | 服务器固定 `StatusLandDelayMs = 300ms`（`WorldEventKind.StatusLand`），网络抖动不建模 | `SimulatedCombatWorld.cs:72` |
| 辅助/防御技效果 | Peloton / Warden's Paean / Troubadour / Nature's Minne 仅复唱进表，减伤/治疗/移速效果不进威力账 | `BardActionTable.cs:292,307-314` |
| 药水建模 | 4 级巧力之宝药（item `49235`，status `49`，HQ 复唱 270s，持续 30s），折算 ×1.10 定时增伤 | `BardActionTable.cs:46-64,350` |
