# 世界机制的外部核对表

模拟战斗世界里的每个数值都该能回答"凭什么是这个数"。这份表记的是**同一份事实被两个以上独立来源对上**的那些，
以及**故意不一致**的那些（写了原因，免得下一个人把它"修"回去）。用途有两个：

1. 加/改机制之前先查这里：多半已经核过了，别再从头查一遍；
2. 换客户端版本（7.5 → 7.6）时按表逐条重核，而不是等某条断言变红才发现。

**这份表只管数值。**xivanalysis 对诗人的**判定规则与门槛**（爆发窗内的逐动作期望、空转容忍、DoT 裁剪分档、AoE 目标数）不在本文，定义在 [ai-acr/evaluation.md](ai-acr/evaluation.md)；两处引用的是同一棵树，升级版本时一起重核。

来源缩写：

- **G7.5** = 官方 Job Guide（bard 页，`Last Update: 10/13/2026`，页首自述 "All descriptions are based on action attributes and bonuses attained by level 100"）。
- **XIV** = [xivanalysis](https://github.com/xivanalysis/xivanalysis)（读的是 `f532855` 那棵树，本地稀疏克隆在 `artifacts/ref/xivanalysis`，gitignore）。
- **本仓** = 已有的实现与文档。

## 1. 状态与时限

| 事实 | G7.5 | XIV | 本仓落点 |
| --- | --- | --- | --- |
| Hawk's Eye **3861** 30s | ✔（Heavy Shot / Burst Shot / Ladonsbite / Caustic / Stormbite / Iron Jaws 各带） | ✔ `STATUSES/root/BRD.ts` `duration: 30000` | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:110`（`30_000`） |
| Blast Arrow Ready **2692** 10s | ✔（Apex ≥80） | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:214` |
| Resonant Arrow Ready **3862** 30s | ✔（Barrage 附带） | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:291` |
| Radiant Encore Ready **3863** 30s | ✔（Radiant Finale 附带） | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:372` |
| Barrage **128** 10s | ✔ | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:290` |
| 三首歌各 45s / Raging Strikes 20s / Battle Voice 20s / Radiant Finale 20s | ✔ | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:280,303,313,321,330,372` |
| Army's Muse **1932** 10s、Army's Ethos **1933** 30s | ✔（同一段 trait 文字里两条） | ✔（两个 id 都在，`ARMYS_MUSE` / `ARMYS_ETHOS`） | 见 §3 |

## 2. 威力与复唱

| 事实 | G7.5 | XIV | 本仓 |
| --- | --- | --- | --- |
| Caustic Bite 直伤 150 + DoT 20；Stormbite 直伤 100 + DoT 25 | ✔ | XIV 的 `potency` 字段只记 DoT 那一半（20/25），**不是笔误** | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:148,159`（150/100，DoT 20/25） |
| Refulgent 280 / Burst 220 / Shadowbite 200（Barrage 300）/ Iron Jaws 100 | ✔ | ✔（Shadowbite 只写 200，Barrage 的 300 在技能说明里） | 同表 |
| Apex 140（灵魂之声越高越高，上限 700）/ Blast 700 / Resonant 640 | ✔ | ⚠ 见表下"故意不一致" | 同表 |
| Radiant Encore 700 / 800 / 1100（按尾声种类） | ✔ | ⚠ `[500, 600, 900]` | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:426-442` + `BardPotencyScalings` |
| Pitch Perfect 100 / 220 / 360（按诗心层数），复唱 1s | ✔ | ✔ | 同表 |
| Empyreal 260 / Sidewinder 400 / Bloodletter 130 / Rain of Death 100 / Heartbreak 180 | ✔ | ✔ | 同表 |
| Bloodletter / Rain of Death / Heartbreak 共用一条复唱、3 充能、15s | ✔ | ✔（`cooldownGroup: 5`, `charges: 3`） | `RecastGroup = 9`（本仓自己的组号） |
| Radiant Finale 复唱 **110s**（不是 120s） | ✔ | ✔ | `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:363` |

**故意不一致（别改回去）**：XIV 的 `ACTIONS/root/BRD.ts` 里 Blast 600、Resonant 600、Encore `[500,600,900]`，
这三个数**比 7.0 的资料还旧**（xiva 的威力字段只用于展示，没人拿它算 DPS，所以不会跟着补丁更新）。
本仓取 G7.5 的 700/640/700-800-1100。判断依据是"两边打架时以官方 Job Guide 当版为准"，
而不是"更权威的工具"——它在威力这件事上不是权威。

## 3. Army's Muse / Army's Ethos

G7.5 的 `Enhanced Army's Paeon` 一段里写了**两条**出口：

- 在军神里且身上有诗心，唱 Mage's Ballad / Wanderer's Minuet → **Army's Muse**，10s；
- 让军神和诗心**自然到期**（没唱那两首）→ **Army's Ethos**，30s；在 Ethos 期间唱那两首 → 照样给 Army's Muse。

落点：`acr/src/AEAssist4.JobPack.Bard/BardGaugeModel.cs` 的 `EthosDurationMs`/`GrantMuse`/`AdvanceTime`，
测试 `SimulatedCombatWorldTests.PaeonExpiringNaturallyBanksArmysEthosForTheNextSongSwitch` 与
`ArmysEthosExpiresAfterThirtySecondsWithoutASwitch`。

**一条显式假设**：Ethos 本身**不带速度**。G7.5 只给 Muse 写 potency（"the number of which will determine
the potency of the latter"），Ethos 的 30 秒里没有百分比；把它当成"存层数的容器"是三份文本都读得通的解释，
而且方向保守（不会让"放着不打"在推演里变得划算）。真机上若 Ethos 也带加速，这条假设要以真机读数修正。

这条机制让"晚点切歌"在推演里不严格劣于"立刻切歌"：策略因此能学到"把 Muse 挪到团辅窗口"这个动作。

## 4. 速度公式（精确一致，可以直接互证）

XIV `src/utilities/speedStatMapper.ts:30-35`：

```
attributeMultiplier = 1000 - floor(130 * (speed - 420) / 2780)
duration(centisecond) = floor(attributeMultiplier * base / 1000)
```

本仓 `src/AEAssist4.JobPack.Contracts/SimulatedActionTiming.cs:41` 的 `SpeedScaledMs`：

```
base * (1000 + ceil(130 * (420 - speed) / 2780)) / 1000   // 向下取整到毫秒
```

`speed < 420` 时 `floor(负值) == -ceil(正值)`，两条式子是**同一件事**。两边基准也一致：
XIV `data/CONSTANTS.ts:2` `BASE_GCD = 2500`，本仓 `GcdRecastMs = 2500`（420 技能速度）。
1162 技能速度 → 2415ms，两边一致，也与 2026-10-18 真机读数一致。

## 5. 单一来源或未对齐的（记在这里，别当成已核）

- **3 秒 DoT 跳伤相位**：DoT 跳伤仍是"从 `Reset` 起算的全局 3 秒时钟"（`SimulatedCombatWorld.Time.cs`），
  XIV 只统计施加/剪辑、不模拟 tick，所以这一条**没有第二个来源**，只有本仓的真机探针 + B2 缓存复核。
  **2026-10-25 owner 裁决：全局时钟，刷新不重相位**，与实现一致；B2 `data facts` 的缓存复核
  （71 份 parse、2143 段、11772/12107 个共享跳伤时刻）支持这条。
- **动画锁 600ms**：XIV `CONSTANTS.ts:1` 写的是 `ANIMATION_LOCK = 100`（那是它算 GCD 内可插入技能用的
  最小粒度，不是诗人实测锁）。**2026-11-23 真机复核**：205 秒 / 134 发 / 19 个动作的 `WORLD lock` 峰值全域
  589~593 ms、逐动作均值 590.13~592.57，逐动作看不出差异；旧记录「2026-10-18 真机 535~540 ms 峰值、
  只有 6 条采样」是过时数字，已作废。`DefaultAnimationLockMs = 600` 是 0.6 s 这一档的建模声明，真机由
  `MemApiAction` 读 `ActionManager.AnimationLock`（≈590）；`WeaveLockBudgetMs = 600` 是
  `ActionExecutionHost.cs:32` 的独立宿主常量。见 `docs/combat-routine-release-baseline.md`。
- **诗心 80%、鹰眼 35% / 20%**：G7.5 给了概率，本仓用确定性节拍近似（项目禁止随机数）。
  XIV 不模拟概率，没有可比对的实现。
  **2026-10-22 实测**（5 场国服零式，量谱主人就是被解析的诗人；报告
  `artifacts/reports/fflogs-v2/a7-constants.md`，gitignored）：
  鹰眼（单目标）**35.5 %**（184/518 个武器技能，95 % 区间 31.5~39.7）——与 35 % 不矛盾；
  AoE 的 20 % **测不了**（这 5 场里 0 次 Ladonsbite，Shadowbite 只当消费者）。
  诗心的口径**必须先钉住"每跳"还是"每拍"**再谈数值：按"房间有空位就给"算 **95.0 %**
  （323/651，区间 92.1~96.9），而 `1 − (1 − 0.8)² = 0.96` 正好对上——也就是说真机是
  **每条 DoT 跳各自 80 %**，两条都在时"这一拍至少给一层"是 96 %；按"实际层数增量 ÷ 跳数"算出来的
  77.7 % 是**封顶浪费**（3/4 层满了就不进），拿它当证据会错误地"确认" 80 %。
  世界里的节拍是确定性近似；B3 已把**网格**改为歌自己的 3 秒计时器（45 s 14 次、首判 3 s），
  每拍 roll 数仍待裁决，改常数要先重算 `tableHash` 并重跑。
  **2026-10-25 owner 裁决（只回答网格）**：一首歌 **14 次**判定，第 45 秒那次没有意义；相位是剩
  42 / 39 / … / 3 秒，即挂在**歌自己的计时器**上，与 DoT 跳时钟无关（`ffxiv-brd-pve.md` §3）。
  B3 已落这条网格；**每拍 roll 数（几条 DoT 各 80 %）** 仍按本节实测口径，未提升为裁决。
- **军神的速度**：本仓代码按 7.5 的 Army's Muse 曲线，1/2/3/4 层分别是 **1 % / 2 % / 4 % / 12 %** 加速
  （`BardGaugeModel.cs:473-480` 取 `BardGaugeFacts.MuseSpeedFor`，`:33` 起有曲线注释），Muse 持续 10 秒
  （`BardGaugeFacts.cs:63`）；不是"每层 4 %"。2026-10-22 实测的 **4.03 %/层**正好落在 4 层读数上
  （4 层时 GCD 比 = 0.8386，137 个样本，区间 0.8383~0.8390），两者只在这一档可对照。
- **GCD 上限**：2026-10-22 实测 810 个 GCD 间隔，众数 **2500 ms**、中位 2495 ms（区间 2494~2495），
  与 `GcdRecastMs = 2500`（420 技能速度）一致。
- **动画锁**：2026-10-22 实测**量不到**（只有提交时刻，最小相邻间隔 530 ms 只是下界）。600 ms 仍然只有
  2026-10-18 的真机读数这一个来源。
- **完美音调档位**：87 次施放的伤害比 1 : 2.245 : 3.580（10056 / 22576 / 35998），
  与 100/220/360 的 1 : 2.2 : 3.6 对得上，但 2 档与 3 档单发之间不干净（团辅系数波动 ±20 %），
  所以**档位→系数仍然是 derived**，不进 `tableHash`。
- **Peloton / Warden's Paean / Troubadour / Nature's Minne** 的效果本身（移速、减伤、治疗量）不进世界：
  它们不影响威力账。复唱时长进了表（G7.5 逐条给值）。
