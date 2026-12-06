# 白魔法师 PvE 基线

适用 1–100 级 PvE，按客户端解锁与同步等级计算伤害收益。循环键 `AEAssist.ACR.WhiteMageAI::ai.whm`，包与职业包位于 `Output/<配置>/ACR/WhiteMageAI/`（`WhiteMageAI.dll`、`WhiteMageAI.jobpack.dll`）。

## 模块分工

| 职责 | 实现 |
|---|---|
| 职业事实 | `WhiteMageActionTable` 声明等级动作、射程、威力、DoT 与状态；`WhiteMageGaugeModel` 维护百合与血百合 |
| 输出与时机 | `WhiteMageDamage` 维持自身 DoT，按威力与实际覆盖比较神圣、苦难之心、闪飒与单体填充；神速咏唱与 AoE 遵循宿主「启用爆发」/「启用AoE」 |
| 治疗与减伤 | `WhiteMageHealing` 按血量、治疗能力技窗口、队员位置与覆盖选招；AoE 团减（全大赦 / 节制）由宿主「自动减伤」触发 |
| 驱散 | `WhiteMageCleanse` 以康复驱散射程内队员可驱散减益 |
| 玩家控制 | `WhiteMageSettings` 提供 `heal`（自动治疗，默认开）与 `esuna`（自动康复，默认开）；复活与读条许可在宿主「技能」页配置 |

- **决策优先级（`WhiteMagePolicy`）**：紧急治疗 GCD → 康复驱散 → 常规治疗 GCD → 输出 GCD；oGCD 车道优先治疗能力技，空余插槽交输出能力技。
- **时间轴字段**：百合在 `jobGauge` 中使用 `lily`、`bloodLily`、`lilyRemainingMs`（满百合时剩余时间为 0）。
- **当前边界**：离线模拟以显式血线输入验证选招，未建治疗量/护盾吸收对账与训练模型。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64 --filter FullyQualifiedName~WhiteMageCombatRunTests
```

技能 ID、状态与等级按国服客户端核对，威力与团减按官方 7.5 [白魔法师技能指南](https://na.finalfantasyxiv.com/jobguide/whitemage/)，基础循环参考 The Balance 7.3 攻略。
