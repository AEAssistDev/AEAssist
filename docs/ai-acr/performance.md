> 回答什么问题 / 读者 / 不回答什么：回答「训练与评估的时间花在哪、哪些地方已经并行、为什么不上 GPU、一次改动该拿什么当证据」；读者是要跑长任务或想提速的人。不回答「哪个策略更好」（见 [evaluation.md](evaluation.md)）、不回答命令全集（见 [tools/AEAssist4.BardAI.Trainer/AGENTS.md](../../tools/AEAssist4.BardAI.Trainer/AGENTS.md)）、不回答读数（见 [readings.md](readings.md)）。

# 训练与评估的墙钟账

## 一句话

同一份代码，**Debug 比 Release 慢约 3.2 倍**，这是目前最大的一项；再往下是束搜索本身（占一场 episode 的 ~83%）与 rollout 的堆分配。能并行的只有「场」和「候选」两个维度，两者都已经在用了；**一场战斗内部是串行的**（世界状态机），单次束搜索内部也不值得并行（每个节点几微秒）。GPU 对这个负载不划算，理由见下。

## 实测（2026-10-26，i7-12700K / 20 逻辑核，Release）

命令：`AEAssist4.BardAI.Trainer.exe eval --suite=selection --allow-research`（5 场，合计 888 模拟秒）。

| 配置 | 墙钟 | 说明 |
|---|---|---|
| Debug | 12.1 s | `dotnet run` 的默认配置 |
| Release | 3.6 s | 同一个二进制目录、同一份代码 |
| Release，`--threads=1` | 4.0 s | 关掉场景并行后的对照 |
| Release，场景并行（默认） | 2.4 s | 5 场各占一核；上限由最长的一场（lindwurm 378 秒）决定 |
| Release，+ rollout 内联表 | 2.1–2.5 s | `[InlineArray]` 之后（配对 A/B 约 1.2–1.3×） |
| Release，`--rotation=handwritten` | 0.63 s | **没有束搜索**的地板：世界推进 + 调度 + 记账 |
| Release，`--beam-depth=1 --beam-width=1` | 1.14 s | 搜索的固定开销 |
| Release，`--beam-depth=4 --beam-width=4` | 1.86 s | 搜索随时/宽线性增长 |
| Release，`--gcd-branches=1 --ogcd-per-slot=1` | 2.46 s | 分支数是另一条线性因子 |

**读法**：搜索占 (3.6 − 0.63) / 3.6 ≈ 83%。所以「换更快的搜索实现」比「换更快的世界」值钱；反过来，任何**减少搜索次数或节点数**的改动（改结构、改门）都会直接改行为，属于策略变更，不能当性能优化做。

## 并行已经用在哪，以及它的边界

| 位置 | 开关 | 默认 | 备注 |
|---|---|---|---|
| 训练的候选 | `--threads` | 核数 | `Parallel.For` 逐个候选跑整族场景；这一层已经吃满 20 核 |
| `eval ceiling` / `prices` / `utility` / `structure` | `--workers` | 满核 | 按状态 / 配对样本并行 |
| `eval --suite` | `--threads` | 核数 | 2026-10-26 起按场景并行（每场一份 `BardPolicy`，读数逐位不变） |

**不能并行的**：一场战斗的推进（下一个 100 ms 依赖上一个的结算）、单次束搜索的层内（一层最多几百个节点、每个节点几微秒，同步与拷贝的开销大于收益）、以及 `train` 的世界内并行（候选维度已经满了，再嵌一层只会把线程池撑爆）。

所以「多线程」这条路的余量基本用完了；剩下的只有**每场更快**。

## Debug 与 Release

两个配置写到**同一个** `Output/Tools/BardAI.Trainer/`：最后一个 build 的配置会覆盖前一个。`dotnet run` 默认 Debug，而束搜索是纯标量热循环，Debug 的 JIT 不内联、不做边界消除，慢 3.2 倍。规矩：

- 计时、长跑、任何会写 artifact 的命令一律 `-c Release`；
- 跑之前确认刚 build 的是 Release（同一条命令在 Debug 下只是"慢"，读数不变，所以很容易跑一整夜才发现）；
- `--threads=1` 是给对照用的，不是提速。

## 分配：向内核状态表的三张逐动作表（历史）

> T4 起 `BardRollout` 已随旧搜索链删除，这一节记录的是当时那三张表的做法与读数，结论（用 `[InlineArray]` 而不是堆数组）仍然适用于 `PlannerState` 的同类表。

`BardRollout` 的 `RecastRemainingMs` / `Charges` / `EveryThirdCounter` 原本是三个堆数组，**每次搜索展开都 `Clone()` 一次**（一次 `eval --suite=selection` 约 120 万次）。2026-10-26 改成 `[InlineArray]`（`ActionFloatTable` / `ActionByteTable`，容量 = `BardActions.SlotCapacity = 28`，静态构造器校验枚举成员数），`Clone()` 变成纯值拷贝：

- 读数**逐行不变**（`aggregate objective=29058.59`，15 行输出逐字节相同）；
- 配对 A/B（只换 `AEAssist.ACR.BardAI.dll`，各 4 次）约 **1.2–1.3×**；
- 代价：`BardRollout` 从 224 字节涨到 392 字节（`Marshal.SizeOf`），节点拷贝变贵——所以拿不到「去掉分配」的理论上限（那次实验把 `Clone` 换成 `return this` 得到 2.24 s，但结果也是错的，只能当量级参考）。

`ActionTables.cs` 的两条不可破坏的约定：`SlotCapacity` 必须等于 `BardAction` 的成员数（静态构造器抛），`BardAction` 只能追加。

## 还没做的（按收益排序）

1. **Monte-Carlo / ceiling 的前缀重放**：`CeilingHarness.RunForced` 每个候选都从 t=0 重跑到决策点，而前缀在同一个状态的所有候选之间完全一样。给 `SimulatedCombatWorld` 一份快照/恢复能把这段省掉；均匀分布下大约省一半（状态越晚省得越多）。风险是快照必须逐位等价，否则读数会悄悄漂。
2. **`Expand` 里的 `new BardAction[depth]`**：每个子节点一笔数组分配（还有根的 `new BardAction[depth]`）。用一块按搜索复用的 arena 能消掉；不改变语义。
3. ~~`eval utility` 的并行确定性~~ **已复核（2026-10-26）**：四种配置（MC 20/500、FVI 1/10 轮、workers 1/20）各跑 2–3 次，`utilityHash` 与读数逐位相同——并行采样不是不确定源；D4 历史上 −6.912 % / −5.021 % 的差异原因未定，满轮没有重跑两次。自那以后 `fit.json` 的 `dataset` 块记录采样参数，且 `UtilityTests.TheUtilitySamplerIsBitIdenticalAcrossRuns` 钉住采样器两跑一致。（D4 与其测试已在 R4.3 删除；本段保留为那轮实验的结论记录。）

## GPU 为什么不划算（3070 Ti 也一样）

- **单节点太便宜**：一次展开约 3 µs（120 万次 / 3.6 s）。一次内核启动 5–15 µs，比它要算的东西还贵。
- **并行度不够**：束搜索是层间的——第 k+1 层要等第 k 层排序完才有输入，一层只有几十到几百个节点。GPU 要的是上万条独立lane。
- **分支发散**：每个节点按 GCD 候选 / oGCD 集合 / 歌 / DoT 到期分叉，SIMT 会把同一 warp 里的分支串行化，实际吞吐远低于标称。
- **不是浮点密集**：这是状态机 + 结构体拷贝 + 查表，卡在延迟与分配上，不在 FLOPS 上；显存带宽帮不上。
- **移植成本**：世界 + 策略是几千行 C#（`SimulatedCombatWorld` + `BardPolicy`），搬上 GPU 等于重写，还要重新证明浮点确定性。作为对照，把 Debug 换成 Release 是 3.2 倍，改一天就能拿到。

真要压时间，正确的顺序是：Release → 减少每场开销（分配、前缀重放）→ 加机器（多个进程各跑一组 seed，反正训练本来就可分片）。**不要**为了 GPU 去改搜索结构。

## 怎么自己量

```powershell
dotnet build tools/AEAssist4.BardAI.Trainer -c Release
$exe = "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.exe"
Measure-Command { & $exe eval --suite=selection --allow-research }
# 对照：关掉场景并行
Measure-Command { & $exe eval --suite=selection --allow-research --threads=1 }
# 地板：没有搜索
Measure-Command { & $exe eval --suite=selection --allow-research --rotation=handwritten }
```

计时的唯一用途是**同机、同配置的配对比较**；绝对值受机器负载影响（同一台机器上同一命令能差 10%）。
