> **归档（非现行）**：旧影子价格契约已废弃归档，代码已在 R4.3 彻底删除。
>
> 回答什么问题 / 读者 / 不回答什么：回答「影子价格」的**机读形状**——`prices.json` 的五个系数、单位、拟合方法（NNLS）、样本 / 日期 / `factsHash` 出处与 `pricesHash` 规则；读者是写 B5 价格拟合、B5 生成器与求解器叶分的人。不回答职业事实（见 [brd-facts-v1.md](../../contracts/brd-facts-v1.md)）、不回答门槛（见 [brd-thresholds-v1.md](../../contracts/brd-thresholds-v1.md)）、不回答续期价值 `V` 本身（见 [ai-acr/target-architecture.md](../../ai-acr/target-architecture.md) 的分层）。

> 状态：**已实装（D3，2026-10-26）**。`schema = "brd-prices-v1"`、`version = 1`；真实 `prices.json` 与
> `Prices.g.cs` 已在 `artifacts/prices/` 产出（不参与编译）。**v1 固定 5 个系数**；扩展（第 6、7 个）走 v2，不在 v1 加可选键。
>
> **D3 已中止，代码已删（R4.3）。** 实验结论：接进叶子后 Selection −0.73 %、留出 −1.98 %，门（留出劣化 ≤ 0.5 %）不过；见
> [negative-results.md §15](../../ai-acr/negative-results.md)。`BardPrices`、训练器 `Prices/` 与 `eval prices` 已按边界契约的删除清单移除，
> **生产装配里没有这条臂，也没有 `--prices` 开关**。本文保留为**历史契约**：`artifacts/prices/` 下的产物仍是那次实验的复现证据，
> 若将来重启价格层，读本文能知道当年的形状与两处口径落差，但**不会**在现行代码里找到实现。
>
> 实现状态（2026-10-26，D3）：`eval prices`（`tools/AEAssist4.BardAI.Trainer/Prices/`）已按本契约跑通一次完整拟合，
> 产物在 `artifacts/prices/`（`prices.json` + `fit.json` / `fit.md` + `Prices.g.cs`）。**Codegen 没有扩展**：价格层是
> opt-in、`Prices.g.cs` 不参与编译，训练器里的小写入器按本文件的规范形状直接生成；`pricesHash` 的规范 JSON 只在
> `PriceDocument` 一处实现。叶子接线只在 `--prices=<path>` 下发生（`BardPolicyOptions.Prices`，默认 `null` ⇒ 与没有
> 价格层逐位相同）。**三处实现口径**：① 样本确实是逐特征中心差分（每行只有一列非零），NNLS 用 Lawson–Hanson 主动集
> 在 5 列上求，不做跨特征信息；② `windowSecond` 的扰动对象是**世界的队友支援窗**（本契约的来源特征），叶子读的是
> **策略自己的爆发窗剩余**——两个窗不是同一个对象，系数是代理、不是严格可迁移的斜率；③ `dotThreeSecondRemaining`
> 与叶子已有的 `TerminalStock` 覆盖范围重叠（同一批 DoT 剩余会被记两次）。②③ 是 D3 实测掉分的主要嫌疑（见计划 D3
> 状态与 [negative-results.md](../../ai-acr/negative-results.md)）。

# 一句话

价格层回答「这些东西值多少」：每点灵魂之声、每层诗心、每 3 秒 DoT 剩余、每个窗口秒、一个 GCD 机会成本，各折成**威力**。它拟合的是**价值对状态的偏导 `∂V/∂x`**，不是 `V` 的水平；所以**没有截距、没有基线项**，叶分 = `Exact + Π + Σ price·x`，GCD 机会成本单独减。

# 文件与形状

```json
{
  "schema": "brd-prices-v1",
  "version": 1,
  "gameVersion": "7.5",
  "pricesHash": "0123…（64 位小写十六进制）",
  "factsHash": "（facts 的 factsHash；价格只对这张事实表有效）",
  "fittedOn": "2026-10-26",
  "samples": 4800,
  "method": "nnls",
  "coefficients": {
    "soulVoicePoint": 0.42,
    "repertoireStack": 1.7,
    "dotThreeSecondRemaining": 0.9,
    "windowSecond": 12.3,
    "gcdOpportunity": 850.0
  },
  "diagnostics": {
    "r2": 0.93,
    "activeSet": ["soulVoicePoint", "dotThreeSecondRemaining", "gcdOpportunity"],
    "unfitted": []
  }
}
```

# `coefficients`（五个键固定；值可为 null）

| 字段 | 单位 | 含义（∂V/∂x） | 来源特征 |
|---|---|---|---|
| `soulVoicePoint` | 威力 / 点 | 灵魂之声每一点的价值 | 配对扰动 `SoulVoice ± 1` |
| `repertoireStack` | 威力 / 层 | 诗心每层的价值 | 配对扰动 `Repertoire ± 1` |
| `dotThreeSecondRemaining` | 威力 / 3 秒 | **标准 20 威力跳伤**每 3 秒剩余的价值；求解器对实际 DoT 按 `实际跳伤 / 20` 缩放 | 配对扰动 DoT 剩余 `± 3 000 ms` |
| `windowSecond` | 威力 / 秒 | 一个爆发 / 团辅窗每多一秒覆盖的价值 | 配对扰动窗口剩余 `± 1 000 ms` |
| `gcdOpportunity` | 威力 / GCD | 一个 GCD 槽的机会成本 | 配对移除 / 加入一个 GCD 槽 |

- **未拟合写 `null`，不写 0**：0 是"这一项没有价值"的读数，`null` 是"还没有价格"。`null` 必须同时出现在 `diagnostics.unfitted[]`。
- 任何系数为 `null` → B5 生成器**拒绝出包**；`Codegen --verify` 报红。
- 五个键必须都在 `coefficients` 里（值可为 `null`）；不能新增第 6 个键（v1 固定 5 个，扩展走 v2）。
- **单位**：本版的 `y` 与 `β` 都用 `ObjectiveValue = ExpectedDamage + PartyBuffDamage` 的伤害单位（威力 × 增伤倍率），
  与 [brd-kpi-v1.md](../../contracts/brd-kpi-v1.md) 同口径；不是原始威力。0 只表示"NNLS 把负的无约束斜率压到边界"，不是"没有价格"。

# `pricesHash`

1. 覆盖 `{schema, version, factsHash, coefficients}` 四个键（不含 `gameVersion` / `fittedOn` / `samples` / `method` / `diagnostics` / `pricesHash`）。
2. **`coefficients` 里值为 `null` 的键不参与规范 JSON**（`null` 是"没有价格"，不是 0）；非 null 的键按上表固定顺序写出。
3. 规范 JSON：无空白、键按本文件顺序、浮点写 IEEE **双精度**位模式的 16 位十六进制（`BitConverter.DoubleToInt64Bits` 的 `X16`）、整数按 `InvariantCulture`、字符串最小转义。
4. 对 UTF-8 字节取 SHA-256，小写十六进制。
5. **`factsHash` 进哈希**：换一张事实表，同一组系数不再是同一份价格。`fittedOn` / `samples` / `diagnostics` 是证据，不进哈希。
6. 生成器（B5）比对 `pricesHash` 与 `Prices.g.cs`；不一致即红。

# 拟合方法（NNLS，v1 逐特征回归）

- **样本**：训练器的配对 rollout——同一状态、同一 seed，只把**一个**目标特征扰动 `ε`，两侧的 `ObjectiveValue` 差 `ΔV`；该行特征 `Δx` 就是这次扰动的实际变化（单特征中心差分为 `2ε`）。
- **回归式**：`y = ΔV`（**不除 `2ε`**），设计矩阵行 `A = Δx`（不是 1），解 `min_β ||Aβ − y||₂`、`β ≥ 0`（Lawson–Hanson）。这样 `β` 直接是斜率 `∂V/∂x`；若把 `y` 除以 `2ε` 再配 `A=1`，系数会差 `2ε` 倍。
- **v1 是逐特征回归**：每行只有一列非零，`A` 是五个对角块；**没有跨特征信息**（不做联合最小二乘）。同时扰动多个特征的样本只作交叉验证，不进拟合。
- **报告**：`samples`、逐特征 `ε`、`r2`、`activeSet`（非零系数）、`unfitted`（`null` 的系数）、`factsHash`、`fittedOn`。`r2` / `activeSet` 只是诊断，不参与哈希。
- **可复现**：同一批 rollout、同一 `factsHash`、同一 ε，两次拟合逐位相同（训练器无随机数；排序/求和顺序固定）。
- **不做**：不用 Python / PyTorch；不把 `V` 的水平、常数项或"训练奖励"混进价格。

# 使用方式（B5 之后）

求解器叶分：

```
Exact + Π + Σ price·x − gcdOpportunity × 已用 GCD 槽
```

其中 `x` 是**当前状态的可兑现量**：灵魂之声、诗心层数、DoT 剩余 / 3 000（按标准 20 威力缩放）、窗口剩余 / 1 000。`gcdOpportunity` 不放进 `Σ`，而是按**已经用掉的 GCD 槽**单独扣（或等价地把 `x` 定义成"将被消耗的槽"——两种写法只选一种，`Prices.g.cs` 里写死）。

`dotThreeSecondRemaining` 的单位固定为「标准 20 威力跳伤 / 3 秒」：求解器对每条具体 DoT 乘 `实际跳伤 / 20`，不把不同 DoT 的跳伤混进价格本身。

价格只做排序项，**不写进 KPI、不作为训练奖励**（`ObjectiveValue` 不变）。

# 出处与失效

- 一份 `prices.json` 只对一份 `factsHash` 有效；facts 改了必须重拟合。
- 版本变化（`gameVersion`）、机制改动（B3/B4/B7）都会让旧价格失效；`fittedOn` 记录日期，读的人自己判断是否过期。
- 样本不足或某特征从未被扰动 → 该键写 `null` 并进 `unfitted[]`，B5 拒绝出包；不写 0 冒充价格。

# 不做什么

- 不拟合 `V` 的水平，不写截距，不做值迭代的替代品。
- 不定义事实（[brd-facts-v1.md](../../contracts/brd-facts-v1.md)）或门槛（[brd-thresholds-v1.md](../../contracts/brd-thresholds-v1.md)）。
- 不作为奖励或验收读数：价格是求解器的叶分，KPI 在 [brd-kpi-v1.md](../../contracts/brd-kpi-v1.md)。
