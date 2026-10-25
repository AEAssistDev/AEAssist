# AEAssist4.BardAI.Fidelity — 事件级保真度（B0.5 桩，B6 落地）

B6 的重放工程：把日志动作重放进模拟世界、逐事件对账，回答「世界与日志差在哪」。B0.5 只有两条门禁：**Data 的引用边界**与 **Codegen `--verify` 空输入 smoke**；没有重放逻辑。`net10.0-windows`、`Platforms=x64`，xunit v3（版本与 `AEAssist4.CombatRoutine.Tests` 一致）。

## 目录

- 直属 `DataBoundaryTests.cs`：两条边界断言——`AEAssist4.BardAI.Data` 的程序集引用 ⊆ BCL 白名单；csproj 源码无 ProjectReference、`Compile Include` 只指向自己目录。另断言入口类型公开。
- 直属 `CodegenVerifyTests.cs`：`Codegen --verify` 的空输入 → 0、生成物缺失/手改 → 1。
- 直属 `FactsReconciliationTests.cs`：`GeneratedFacts` 与 `SimulatedActionSpecs.BardDefaults` 全字段对账、`BardJobFacts` 常量相等。
- 直属 `FactsDotClockTests.cs`：日志事实的 DoT 全局时钟证据。

## 直属类型

`DataBoundaryTests`、`CodegenVerifyTests`、`FactsReconciliationTests`、`FactsDotClockTests`。

## 引用

- `test/AEAssist4.Simulation`：B6 重放的对象（B0.5 不调用）。
- `tools/AEAssist4.BardAI.Data`：被边界测试断言的那个程序集。
- `src/AEAssist4.BardAI.Codegen`：只为在进程内调 `Program.Main(["--verify", ...])`；不是数据边界的一部分。

## 本地约定

- 测试只碰 `TemporaryDirectory` 风格的临时目录；不读真缓存、不写 `artifacts/`。
- `Codegen --verify` 的输入目录由测试自己建；默认目录 `artifacts/codegen` 是否存在不影响测试。
- B0.5 不引入任何世界重放调用；B6 的重放断言不在这一层提前写。

## 验证

```powershell
dotnet build test/AEAssist4.BardAI.Fidelity
test/AEAssist4.BardAI.Fidelity/bin/x64/Debug/AEAssist4.BardAI.Fidelity.exe -noColor
```

CI 用 `dotnet test test/AEAssist4.BardAI.Fidelity -c Release -p:Platform=x64`；本机 vstest testhost 不可用时用上面的 in-process runner（TMP/TEMP 指到工作区）。
