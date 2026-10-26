# AEAssist4.BardAI.Fidelity — 事件级保真度（B0.5 桩，B6 落地）

B6 的重放工程：把日志动作重放进模拟世界、逐事件对账，回答「世界与日志差在哪」。B0.5 只有两条门禁：**Data 的引用边界**与 **Codegen `--verify` 空输入 smoke**；没有重放逻辑。`net10.0-windows`、`Platforms=x64`，xunit v3（版本与 `AEAssist4.CombatRoutine.Tests` 一致）。

## 目录

- 直属 `DataBoundaryTests.cs`：两条边界断言——`AEAssist4.BardAI.Data` 的程序集引用 ⊆ BCL 白名单；csproj 源码无 ProjectReference、`Compile Include` 只指向自己目录。另断言入口类型公开。
- 直属 `CodegenVerifyTests.cs`：`Codegen --verify` 的空输入 → 0、生成物缺失/手改 → 1。
- 直属 `FactsReconciliationTests.cs`：`GeneratedFacts` 与 `SimulatedActionSpecs.BardDefaults` 全字段对账、`BardJobFacts` 常量相等。
- 直属 `FactsDotClockTests.cs`：日志事实的 DoT 全局时钟证据。
- 直属 `AxesConsensusTests.cs`：C1/C2 机器共识轴——可选中状态机、逐秒投票与低置信度、1 秒洞合并、人工轴 ±1000 ms 配对、两跑逐字节相同、`brd-axes-v1` 字段形状。
- 直属 `PartyBuffsTests.cs`：C3 队友 buff 相位——队友 / 自己 / 未知源归类、缺 `removebuff` 的战斗结束收口、nearest-rank 分位、两跑逐字节相同、`brd-party-buffs-v1` 字段形状。不读真实缓存，不重复轴测试。
- 直属 `FidelityGateTests.cs`：B6 对齐器与门的单元测试——DoT 窗口 ±1 跳容差与失败归因、add 窗口排除、buff 刷新不切段与 cast 锚点、阈值文件校验、identity / shift300 控制组、两次测量报告逐字节相同。它引用 Trainer（测量与报告实现），合成数据集只写临时目录。

## 直属类型

`DataBoundaryTests`、`CodegenVerifyTests`、`FactsReconciliationTests`、`FactsDotClockTests`、`AxesConsensusTests`、`PartyBuffsTests`、`FidelityGateTests`。

## 引用

- `test/AEAssist4.Simulation`：B6 重放的对象（B0.5 不调用）。
- `tools/AEAssist4.BardAI.Data`：被边界测试断言的那个程序集。
- `src/AEAssist4.BardAI.Codegen`：只为在进程内调 `Program.Main(["--verify", ...])`；不是数据边界的一部分。
- `tools/AEAssist4.BardAI.Trainer`：B6 的测量/对齐/报告实现；测试直接调它的纯函数与 `BuildReport`（`InternalsVisibleTo`）。
- `src/AEAssist.ACR.BardAI`：只以 `Aliases=bardai` 引用，避开与世界同名的 `AEAssist.ACR.Shared` 生成类型。

## 本地约定

- 测试只碰 `TemporaryDirectory` 风格的临时目录；不读真缓存、不写 `artifacts/`。
- `Codegen --verify` 的输入目录由测试自己建；默认目录 `artifacts/codegen` 是否存在不影响测试。
- B6 的重放断言在这一层：`FidelityGateTests` 用合成数据集跑 `FidelityFightRunner`（不读真实 artifacts），并把报告 JSON 两跑对比。

## 验证

```powershell
dotnet build test/AEAssist4.BardAI.Fidelity
test/AEAssist4.BardAI.Fidelity/bin/x64/Debug/AEAssist4.BardAI.Fidelity.exe -noColor
```

CI 用 `dotnet test test/AEAssist4.BardAI.Fidelity -c Release -p:Platform=x64`；本机 vstest testhost 不可用时用上面的 in-process runner（TMP/TEMP 指到工作区）。
