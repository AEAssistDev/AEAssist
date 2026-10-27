# AEAssist4.Planner.Tests — 规划器契约与最优性门

规划器共享内核（`src/AEAssist.ACR.Shared/Planning/`）的跨层门禁：契约语义、状态与时间模型、
约束与义务、三态结果、奖励标签算术、小问题 oracle 的 gap、执行反馈边。内核以 `<Compile Include>`
链接进来，**不是**工程引用——与 ACR 包编同一份源码，保证"包内跑的那份"和"这里跑的那份"没有第二个副本。

契约：[planner-v1.md](../../docs/contracts/planner-v1.md)；验收口径：[planner-acceptance-v1.md](../../docs/contracts/planner-acceptance-v1.md)。

## 目录

- `Oracle/` — 小问题精确 oracle 与其手算基准（≤ 6 个动作、≤ 30 秒，穷举或 DP）。
- `Feedback/` — 执行反馈夹具：提交 / 生效 / 确认 / 拒绝 / 超时五条边。
- 直属 `*Tests.cs` — 时间与事件全序、状态纯度与置信度、约束冲突政策、三态互斥、标签算术、产物拒载。

## 约定

1. **手算预期值，不重写 oracle**：oracle 的测试基准是测试里算出来的数，不是第二个搜索。
2. 本工程名以 `.Tests` 结尾，自动吃到 `Directory.Build.props` 的 xUnit 错误级诊断。
3. `-p:Platform=x64` 不能省：`bin/Release` 与 `bin/x64/Release` 并存。
4. 世界（`AEAssist4.Simulation`）已编入 `BardJobFacts` / `Facts.g.cs`，本工程**不再链这两份源码**（会造出同名类型二义）。

## 验证

```powershell
dotnet build test/AEAssist4.Planner.Tests
dotnet run --project test/AEAssist4.Planner.Tests -c Debug -p:Platform=x64
```

xunit v3 工程本身是可执行文件：本机 `dotnet test` 的 testhost 会以 `Win32Exception (5) 拒绝访问` 中止
（拿不到自身进程句柄），`dotnet run` 走同一批断言、退出码同样是 0/1。CI runner 上两者都可用，
门禁用的是 `dotnet test`。

`TEMP` 必须指向可写目录：默认 `%LOCALAPPDATA%\Temp` 在本机对测试进程拒绝创建子目录，
夹具建临时目录会 `UnauthorizedAccessException`。跑测试前把 `TEMP`/`TMP` 指到 `artifacts/` 下。
