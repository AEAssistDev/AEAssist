# 白魔法师 PvE 基线

在白魔法师的循环列表选择 `White Mage`（`AEAssist.ACR.WhiteMageAI::ai.whm`）。入口和职业包位于 `Output/<配置>/ACR/WhiteMageAI/`，需要同配置的宿主。动作解锁与替换读客户端，策略按同步后的等级计算伤害收益。

| 职责 | 实现 |
| --- | --- |
| 职业事实 | `WhiteMageActionTable` 声明等级动作、射程、威力、持续伤害和状态；`WhiteMageGaugeModel` 维护百合与血百合 |
| 输出与时机 | `WhiteMageDamage` 维持自身 DoT，按威力和实际覆盖比较神圣、苦难之心、闪飒与单体填充；神速咏唱和 DoT 的时间常量集中在该类 |
| 治疗与减伤 | `WhiteMageHealing` 根据血量、治疗能力技窗口、队员位置和覆盖选招。宿主识别到AoE读条时，根据预计命中时间选择全大赦或节制 |
| 驱散 | `WhiteMageCleanse` 用康复驱散射程内队员的减益 |
| 玩家意图 | `WhiteMageSettings` 提供治疗、康复、神速咏唱和AoE填充开关。护盾与减伤由宿主的「自动减伤」开关控制 |
| 调度 | 宿主负责 GCD、插槽、时间轴控制和提交前目标验证。复活和读条许可在框架的「技能」页设置 |

百合时间轴字段为 `lily`、`bloodLily`、`lilyRemainingMs`。满百合时剩余时间读数为 0。真机探针在层数改变或新充能开始时记录同一组值。

基础循环、百合、移动与复活优先级参考 The Balance 的 7.3 攻略。技能 ID、状态与等级按国服 PvE EXD 核对，威力与全大赦团减按官方 7.5 技能指南核对。[The Balance 基础攻略](https://www.thebalanceffxiv.com/jobs/healers/white-mage/basic-guide/) · [The Balance 等级同步参考](https://www.thebalanceffxiv.com/jobs/healers/white-mage/leveling-guide/) · [官方白魔法师技能指南](https://na.finalfantasyxiv.com/jobguide/whitemage/)

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64 --filter FullyQualifiedName~WhiteMageCombatRunTests
```

离线场景经包加载、生产调度和模拟动作提交覆盖等级同步、治疗与驱散、复活、圆形AoE、闪飒层数和百合。模拟治疗场景从显式血线输入做选招验证，治疗量、护盾吸收和副本轴治疗规划仍待与真机对账。基线采用固定策略，白魔的 FFLogs 参考集、留出集与训练门槛尚未建立。
