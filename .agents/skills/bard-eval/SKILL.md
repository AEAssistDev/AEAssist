---
name: bard-eval
description: 评估 BardAI 的一次改动或一个版本打得好不好时使用——按五条原则逐项核对，门槛取自 xivanalysis 的诗人裁定，给出可复现的读数与缺口清单。
---

# BardAI 效果评估

用途：一次改动能不能进、一个版本到底强在哪弱在哪。**判的是五条原则的逐项指标，不是 aggregate 一个数。**

判据优先级：**五条原则 > xivanalysis 的诗人裁定 > 本仓现值**。原则与外部裁定冲突以原则为准；原则没覆盖的细节以 xivanalysis（提交 `f532855`，分支 `dawntrail`）为准；与代码冲突时当场改代码或改文档。

指标定义与门槛的唯一定义处是 [`acr/docs/ai-acr/evaluation.md`](../../../acr/docs/ai-acr/evaluation.md)——本技能只给流程，不重抄定义。

## 三步

**① 采数**（本机，训练器已构建）

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll trace --schedule=lindwurm --opener=3g100 --allow-research
powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Diff -Against b5
```

`trace` 的 `-- submissions --` 段是完整动作时间轴（`时刻ms  G|o  动作 key`），五个原则里有四项的近似值都能从它算出来；量谱与快照不在里面（见第 ③ 步的缺口）。

**② 对表**（每条都要给数，不给结论）

| 原则 | 看什么 | 门槛 |
|---|---|---|
| 1 对齐 | 高威力 GCD（爆破/共鸣/返场，威力 ≥ 600）落在队友支援窗、自己 20 秒 buff 窗内的**威力加权**占比 | 越高越好；与基线比非回归 |
| 1 交叠 | 三 buff 交叠窗内 GCD 数；窗内纷乱箭/伶牙俐齿/绝峰箭/爆破箭/返场/共鸣/九天/侧风/碎心各几发 | GCD 7（军神 ≥ 2 发时 8）；逐动作按期望表 |
| 2 空转 | 自由技能「满层等待毫秒 ÷ **有效复唱**」；对齐型技能同口径 | **≤ 同副本 top-20 均值**（`n ≥ 10`）；没有参考样本才退到 < 1 |
| 2 偏移 | 九天连箭每次相对「上次 + 15 秒」的超出 | 诊断线，不单独判红：单次 > 2 秒才计；断档 ≥ 15 秒后重开允许 4 秒 |
| 3 DoT | 覆盖率；每分钟平均裁剪秒数；**刷新净收益** | 覆盖率 ≥ 95 %；裁剪 10/15/20 秒每分只是分档，净收益 < 0 才是缺陷 |
| 4 细节 | 鹰眼被覆盖/过期未用；目标数 ≥ 2 时的 AoE 选择；绝峰箭施放时的灵魂之声；纷乱箭有无接辉煌箭 | 前两项 0；后两项逐项报告 |
| 5 控制 | 违规提交次数；关闭期间「本来会出手」的次数 | 违规 = 0 |

**③ 报缺口**（这一条不能省）

采集器还没落地，所以下面这些**只能标「未测」**，不许用近似值代替结论：

- 每窗的 buff 交叠与逐动作期望（需要逐帧 buff 剩余）
- DoT 刷新净收益（需要施加时刻的快照倍率）
- 鹰眼状态、目标数、量谱类细节（需要逐帧取值）
- 空转的精确值（需要真实充能状态；静态复唱反算会算错——贤者的诗心每 proc 给碎心箭那一组减 7 500 ms）

## 五个容易误判的点

1. **门槛取数据，不取固定值**。空转与对齐的放行线是「同副本 top-20 的均值」（样本 ≥ 10 才出线），xivanalysis 给的数字只作对照线；`< 1` 是没有参考样本时的兜底。
2. **分母**。空转与覆盖率的分母是「可输出时长」（扣除不可选中与锁行动），并且军神/ Muse 段要整段扣除（xivanalysis 的诗人版 `AlwaysBeCasting` 就是这么做的）。用总时长会把「被机制按住」记成「自己空转」。
3. **按发数还是按威力**。对齐类指标必须按威力加权。按发数计时，220 的填充与 700 的爆破箭等权，结论会反。
4. **DoT 裁剪不是缺陷**。每 120 秒裁 ~15 秒是常规；xivanalysis 从 10 秒/分才提示。判缺陷看净收益。
5. **`eval` 默认不设门**。不给 `--fail-below` 时进程恒返回 0，分数变差也会「成功」。要门就显式给，或用 `--against` 配对比较。

## 报告模板

```
改动：<一句话>
等价：bard-baseline -Diff -Against b5 → <18/18 或失败项>
分数：selection aggregate <值>（对基线 <±%>，噪声线 0.3 %）
原则 1：队友窗 <x>% / 自己窗 <y>%；交叠窗 GCD <n>（缺 <m>）；逐动作 <清单>
原则 2：自由技能空转 <n> 个（<技能>: <值>）；九天偏移 <n> 次
原则 3：覆盖率 <x>%；裁剪 <y> 秒/分；净收益 <未测|z>
原则 4：鹰眼浪费 <n>；AoE 违规 <n>；资源浪费 <清单>
原则 5：违规 <n>
结论：<进 / 不进>；未测项：<清单>
```

只写有出处的数：命令 + 日期 + 范围。没有采集器支撑的项写「未测」，不写估计值。

## 不用它的场景

- 只想确认没改坏：用 `tools/bard-baseline.ps1 -Diff`，不需要本表。
- 想调参数：先读 [`acr/docs/ai-acr/negative-results.md`](../../../acr/docs/ai-acr/negative-results.md) §12——十维坐标搜索已被证否，本表不解决「往哪调」。
- 想要单条读数：用 `eval kpi` 现取（读数口径见 [`acr/docs/ai-acr/evaluation.md`](../../../acr/docs/ai-acr/evaluation.md)），本技能不存读数。
