# AEAssist4.Planner.Tests — 规划器契约与最优性门

规划器共享内核（`src/AEAssist.ACR.Shared/Planning/`）的跨层门禁：契约语义、状态与时间模型、
约束与义务、三态结果、奖励标签算术、小问题 oracle 的 gap、执行反馈边。内核以 `<Compile Include>`
链接进来，**不是**工程引用——与 ACR 包编同一份源码，保证"包内跑的那份"和"这里跑的那份"没有第二个副本。

契约：[planner-v1.md](../../docs/contracts/planner-v1.md)；验收口径：[planner-acceptance-v1.md](../../docs/contracts/planner-acceptance-v1.md)。

## 目录

- `Oracle/` — 小问题精确 oracle 与其手算基准（常规 ≤ 6 个动作、≤ 30 秒；剪枝可观测性用例会把视界放宽到 40 秒，穷举或 DP）。
- `Feedback/` — 执行反馈夹具：提交 / 生效 / 确认 / 拒绝 / 超时五条边。
- 直属 `*Tests.cs` — 时间与事件全序、状态纯度与置信度、约束冲突政策、三态互斥、标签算术、产物拒载、
  转移结果与事件（推进也计收益、等待与推进同路、事件身份不按内容去重、无 sink 时逐字相同、溢出可判定）、
  共享类型身份（与契约程序集无全限定名重合，且不重名 `PlanTransition`）。
- `PlanTeacherTerminationTests.cs` — **截断不得冒充终局**（R4.1）。`PlanEpisodeTermination` 七档的
  逐条判据：窗口早于战斗终点 / 盖住终点 / 死亡 / 战斗终点未知 / `Combine` 三条合并规则 /
  `Aggregate` 的样本方差与最弱可信度 / `PlanSample.Validate` 的两条新判据 / 滚动教师逐段合并。
- `PlanModelBundleTests.cs` — **模型产物拒载与黄金向量对账**（R4.2）。24 条：`PlanBundleRejection`
  的九档里，八档各有正反两侧断言（版本 / 形状 / 非有限 / 环境哈希 / 黄金缺失 /
  黄金不符 / 归一秒度 / 钉住的哈希 / 空出处），`InputOutOfBounds` 由 `AnOutOfBoundsInputIsRejected` 单独覆盖，
  外加"容差来自装载环境而**不是**产物自报的"、
  "哈希只看内容不看导出时刻"、"非有限值连落盘都做不到"、"往返后内容哈希相同且仍可装载"。
  **这批测试同时是"判据只有一处"的守护者**：校验若被写回 `PlanModelBundle` 的构造器，
  那些 `Inspect` 断言就会变成构造期抛异常而当场红。
- `Jobs/Bard/BardRewardTests.cs` — 收益模型的手算绝对值门。
  `PerTargetSnapshotsAreIndependentAndTheTickPhaseIsGlobal`（R1.1 补测）钉住"逐目标一份快照"
  与"跳伤相位全局"：两个目标倍率 1.25 / 1.0 ⇒ 45（不是 40 或 50）、只刷第二个 ⇒ 53、
  解锁第二个目标 ⇒ 整段 `NaN`（不是 45）、锁定了但倍率读不到 ⇒ `NaN`（不是 20）、
  在 500 ms 挂上仍在 3000 跳第一跳、1000 ms 刷新后 `(0,9000]` 仍是 3 跳 ⇒ 66（不是 46）。

## 一条容易被"看起来更好"带偏的纪律

**证据等级（`PlanEvidenceLevel`）与终止档（`PlanEpisodeTermination`）是两个正交的维度，
不许互相替代。** 一次在 600ms 窗口内穷尽的搜索**确实**证明了"在这个窗口内最优"——把它的
`Proven` 降级成 `HighBudgetTeacher` 会让这个真实事实消失。而"这个窗口早于战斗终点"由
`Termination` 单独承载、由 `IsTerminalSample` 与 `Validate` 消费。我一度用降级等级去表达
"截断不冒充 oracle"，被既有测试 `TheTeacherProducesContractSamples` 当场挡下，那个改动是错的。

## 第二条同类纪律：判据不许写两遍

**校验写在两个地方，其中一处的分支就永远执行不到。** R4.2 第一版把版本/形状/有限性/归一
校验都放进了 `PlanModelBundle` 的构造器，于是 `PlanModelBundleLoader.Inspect` 里对应的分支
全是死的——它们读起来像检查，实际是装饰。正确形状是：数据载体只保存（属性全可空），
唯一判定者是 loader，唯一产物（`LoadedPlanModel`）构造函数私有。判断"这条判据是不是装饰"
的办法很直接：**把它删掉，看有没有测试会红**。删掉不红，说明它本来就没在起作用。

同一个办法在 `BardRewardModel.TryResolveTickWindow` 上又用了一次，结论是相反的：那里原有的两条
判据（`!snapshot.IsLocked` 与 `multiplier == UnknownMilli`）**今天指向同一件事**——
`PlanDotSnapshot.DamageMultiplierMilli` 自己就把未锁定掩成 `UnknownMilli`，所以短路掉
`IsLocked` 那条不会有任何测试转红。这不是"留下一条死判据"，而是把"哪几种状态算未知"
说清楚一次：未锁定、以及锁定了但面板那一刻读不到（真机上"施加看得到、面板读不到"很常见）。
`BardRewardTests.PerTargetSnapshotsAreIndependentAndTheTickPhaseIsGlobal` 的第四段专门钉后者。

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
