> 回答什么问题 / 读者 / 不回答什么：回答「训练与评估的时间花在哪、哪些地方已经并行、为什么不上 GPU、一次改动该拿什么当证据」；读者是要跑长任务或想提速的人。不回答「哪个策略更好」（见 [evaluation.md](evaluation.md)）、不回答命令全集（见 [tools/AEAssist4.BardAI.Trainer/AGENTS.md](../../tools/AEAssist4.BardAI.Trainer/AGENTS.md)）、不回答读数（见 [readings.md](readings.md)）。

# 训练与评估的墙钟账

## 一句话

同一份代码，**Debug 比 Release 慢约 3.2 倍**，这是目前最大的一项；再往下是 rollout 与状态表的堆分配。能并行的只有「场」和「候选」两个维度，两者都已经在用了；**一场战斗内部是串行的**（世界状态机）。GPU 对这个负载不划算，理由见下。

## 实测（i7-12700K / 20 逻辑核，Release）

命令：`AEAssist4.BardAI.Trainer.exe eval --suite=selection --allow-research`（5 场，合计 888 模拟秒）。

| 配置 | 墙钟 | 说明 |
|---|---|---|
| Debug | 12.1 s | `dotnet run` 的默认配置 |
| Release | 3.6 s | 同一个二进制目录、同一份代码 |
| Release，`--threads=1` | 4.0 s | 关掉场景并行后的对照 |
| Release，场景并行（默认） | 2.4 s | 5 场各占一核；上限由最长的一场（lindwurm 378 秒）决定 |
| Release，`--rotation=handwritten` | 0.63 s | 地板：世界推进 + 调度 + 记账 |

**读法**：`--rotation=handwritten` 是地板（世界推进 + 调度 + 记账）；两层执行面的决策成本在这之上。任何**改变候选数**的改动都会直接改行为，属于策略变更，不能当性能优化做。

## 并行已经用在哪，以及它的边界

| 位置 | 开关 | 默认 | 备注 |
|---|---|---|---|
| 训练的候选 | `--threads` | 核数 | `Parallel.For` 逐个候选跑整族场景；这一层已经吃满 20 核 |
| `eval --suite` | `--threads` | 核数 | 按场景并行（每场一份 `BardPolicy`，读数逐位不变） |

**不能并行的**：一场战斗的推进（下一个 100 ms 依赖上一个的结算）、以及 `train` 的世界内并行（候选维度已经满了，再嵌一层只会把线程池撑爆）。

所以「多线程」这条路的余量基本用完了；剩下的只有**每场更快**。

## Debug 与 Release

两个配置写到**同一个** `Output/Tools/BardAI.Trainer/`：最后一个 build 的配置会覆盖前一个。`dotnet run` 默认 Debug，而两层决策与内核是纯标量热循环，Debug 的 JIT 不内联、不做边界消除，慢 3.2 倍。规矩：

- 计时、长跑、任何会写 artifact 的命令一律 `-c Release`；
- 跑之前确认刚 build 的是 Release（同一条命令在 Debug 下只是"慢"，读数不变，所以很容易跑一整夜才发现）；
- `--threads=1` 是给对照用的，不是提速。

## 分配：状态表用 `[InlineArray]`

`PlannerState` 的逐动作 / 状态表（`PlanInlineTables.cs`）是定长内联数组：`[InlineArray]` 把缓冲区直接放进结构体，因此状态复制是一次纯值拷贝、不分配堆数组。容量由 `PlanCapacity` 的常量给定；`BardActions.SlotCapacity = 28` 必须等于 `BardAction` 的成员数（静态构造器校验），且枚举值必须稠密递增。`[InlineArray]` 的生成 `Equals`/`GetHashCode` 会抛 `NotSupportedException`，需要逐字段比较。

## GPU 为什么不划算（3070 Ti 也一样）

- **不是浮点密集**：负载是状态机 + 结构体拷贝 + 查表，卡在延迟与分配上，不在 FLOPS 上；显存带宽帮不上。
- **并行度不够**：被学的对象是 10 位二值策略的 34 维线性模型，每帧几百次乘加；世界推进在一场战斗内又是串行的。GPU 要的是上万条独立 lane。
- **移植成本**：世界 + 策略是几千行 C#（`SimulatedCombatWorld` + `BardPolicy`），搬上 GPU 等于重写，还要重新证明浮点确定性。作为对照，把 Debug 换成 Release 是 3.2 倍，改一天就能拿到。

真要压时间，正确的顺序是：Release → 减少每场开销（分配、前缀重放）→ 加机器（多个进程各跑一组 seed，反正训练本来就可分片）。**不要**为了 GPU 去改执行结构。

## 怎么自己量

```powershell
dotnet build tools/AEAssist4.BardAI.Trainer -c Release
$exe = "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.exe"
Measure-Command { & $exe eval --suite=selection --allow-research }
# 对照：关掉场景并行
Measure-Command { & $exe eval --suite=selection --allow-research --threads=1 }
# 地板：手工循环
Measure-Command { & $exe eval --suite=selection --allow-research --rotation=handwritten }
```

计时的唯一用途是**同机、同配置的配对比较**；绝对值受机器负载影响（同一台机器上同一命令能差 10%）。
