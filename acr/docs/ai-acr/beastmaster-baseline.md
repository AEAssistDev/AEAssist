# 驯兽师（BST）Lv 1–50 PvE 循环基线

适用 1–50 级限定职业（FFXIV 7.56/7.58 国服口径），按有效等级、活跃兽笛、技力/魔兽技力与兽心技属性选择动作。循环键 `AEAssist.ACR.BeastmasterAI::ai.bst`，包与职业包位于 `Output/<配置>/ACR/BeastmasterAI/`（`BeastmasterAI.dll`、`BeastmasterAI.jobpack.dll`）。时间轴 `jobGauge` 可查询 7 项自定义字段：`tpGauge`（0..100）、`petTpGauge`（0..100）、`activeBattlehorn`（0..3）、`currentAffinity`（0..6）、`chainCount`（0..10）、`naturalInstinct`（0..3）与 `masteredInstinct`（0..3）。

## 输出与兽心协作逻辑

- **自动召唤魔兽**：开启 `auto-summon-battlehorn`（默认开启）且无活跃魔兽（`ActiveBattlehorn == 0`）时，在倒计时预拉窗口最后 3 秒或战斗中自动施放 `一号兽笛`（`44881`）。
- **1-2-3 蓄力连击**：按 `碎击斩`（`44879`）→ `碎咬斧`（`44883`）→ `裂盾劈`（`44885`）顺序累积主人技力（TP）与魔兽技力（Pet TP），连击终结技同时刷新 `人兽同调`（`4601`）。
- **兽心技属性循环（`山崩斧`/`寒风斧`/`回旋斧`/`风啸斧` + `大招`）**：
  - 主人技力达到 `100` 时立即优先施放衔接当前属性的兽心技战技（5s 独立复唱组 `CooldownGroup 16`，触发 7s 属性状态与 `兽心技一式/二式` 协作追击）：
    - `翔`（Volant，`4595`）→ `山崩斧`（`44884`，猛 Rampant）
    - `猛`（Rampant，`4596`）→ `寒风斧`（`44887`，坚 Durant）
    - `坚`（Durant，`4597`）→ `回旋斧`（`44888`，魔 Eldritch）
    - `魔`（Eldritch，`4598`）→ `风啸斧`（`44889`，翔 Volant）
    - 无活跃属性时优先以 `风啸斧`（16 级前以 `山崩斧`）起手，低等级同步自动回退至已解锁战技。
  - 魔兽同行且 `PetTP == 100` 时在 oGCD 窗内穿插 `大招`（`47093`），延续属性循环并积累协作层数。
- **能力技与技力转化**：
  - `声援`（`44904`，40 级）：保留至拥有至少 1 层 `兽灵之心`（`NaturalInstinct >= 1`）且 `PetTP <= 30`（或终战前）时释放，稳定兑现 `30 + 70` 点满额魔兽技力。
  - `鼓劲`（`44905`，28 级）：保留至拥有至少 1 层 `御兽之心`（`MasteredInstinct >= 1`）且 `TP <= 30`（或终战前）时释放，稳定兑现 `40 + 70` 点满额主人技力。
  - `释放`（`44890`，18 级）与 `借用`（`44895`，22 级）：在 `人兽同调`（`4601`）激活时自动穿插；`盾牌冲击`（`44893`，24 级）在超出近战范围突进、2 目标及以上 AoE 或非保留窗内按冷却穿插。

## 防御、捕获与控制面

- **职能技能说明**：核对 7.58 国服 `role-actions.json`，`内丹`、`浴血`、`真北`、`牵制`、`扫腿`、`亲疏自行` 均不包含 `驯兽师`（`ClassJobCategoryId = 203`），因此不注册跨职业近战职能技能。
- **减伤回调与自保（`BeastmasterDefense`）**：宿主的「自动减伤」与 `Mitigation` 回调在无防护皮肤覆盖时优先使用借用获得的防御向 `魔兽技`（`44886`：`百兽肤` / `百虫肤` / `甲鳞肤`），或先消耗 `人兽同调` 施放 `借用`（`44895`）。
- **命名命令（`BeastmasterCommands`）**：
  - `util.battlehorn_1` / `util.battlehorn_2` / `util.battlehorn_3`：手动召唤一/二/三号兽笛（支持空闲 oGCD 队列）。
  - `mit.self.borrow`：在 `人兽同调` 状态下施放 `借用`。
- **面板控件与热键（`BeastmasterSettings`）**：
  - `auto-summon-battlehorn`（默认开启）：自动召唤一号兽笛。
  - `auto-capture`（默认关闭）：对血量 ≤ 30% 的非首领、非木桩且未带 `待捕获`（`4626`）目标自动使用 `捕获`（`44880`）。
  - `use-final-sting`（默认关闭）：时间轴终战前（`<= 2 * gcdMs`）使用 `最后一击`（`44891`）收尾。
  - `auto-beast-tech`（默认关闭）：持有借用本能时自动在 GCD 施放 `魔兽技`（`44886`）。
  - `potion`（默认关闭）：团辅/爆发窗使用力量药。
  - 热键：`Ctrl+Alt+1/2/3`（一至三号兽笛）、`Ctrl+Alt+B`（借用本能）。

## Lv 50 多场景回归门禁（`BeastmasterStrategyBenchmarkTests`）

| 场景 | 等级 | 门禁下限（均 0 失败动作） |
|---|---:|---|
| `free`（390s 木桩） | 50 | `rPPS >= 100.0`，`SupportBuffShare >= 10%`，`FamiliarUptime >= 95%`，`Axis+Signature >= 30` |
| `lindwurm`（390s 时间轴） | 50 | `rPPS >= 100.0`，`SupportBuffShare >= 10%`，`FamiliarUptime >= 95%` |
| `m1s`（515.9s 时间轴） | 50 | `rPPS >= 100.0`，`SupportBuffShare >= 10%`，`FamiliarUptime >= 95%` |
| `m2s`（573.3s 双目标） | 50 | `rPPS >= 35.0`，`FamiliarUptime >= 90%` |

## 验证

```powershell
dotnet build acr/src/AEAssist4.JobPack.Beastmaster/AEAssist4.JobPack.Beastmaster.csproj -c Debug -p:Platform=x64
dotnet build acr/src/AEAssist.ACR.BeastmasterAI/AEAssist.ACR.BeastmasterAI.csproj -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.BeastmasterCombatRunTests -class AEAssist4.CombatRoutine.Tests.BeastmasterStrategyBenchmarkTests
```

动作与状态数据核对国服 7.56/7.58 `BST.json`、`role-actions.json` 与 `statuses.json`。
