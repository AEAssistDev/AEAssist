> 落地顺序即依赖顺序。这条改动只碰一个文件：`src/AEAssist4/Modules/CombatRoutine/Rotation/RotationManager.cs`。

## 1. 诊断记录表改成整体替换

- [x] 1.1 `RotationManager.cs:38` 的 `private readonly List<RotationLoadRecord> _records = [];` 改成 `private RotationLoadRecord[] _records = [];`，注释写清**为什么不用 List**（`List<T>.ToArray()` 的双读窗口 + 并发写 → `ArgumentException: Destination array was not long enough`），以及"与 `_sessions` 同一套原子发布做法"。
- [x] 1.2 `AddRecord` 改成构造新数组 + `Volatile.Write`：保留最后 `min(现有, 199)` 条，末尾放新记录。上限抽成 `MaxRecords = 200`，"挤掉最旧的"语义保持不变，注释说明这是原 `RemoveAt(0)` 的等价替换。
- [x] 1.3 `Snapshot` 的 `Records = _records.ToArray()` 改成 `Records = Volatile.Read(ref _records)`。注释说明读者拿到的那一份不会再被本类改，所以不必拷。
- [x] 1.4 全仓核对 `_records` 只有本类三处访问（声明 / `Snapshot` / `AddRecord`），类外只经 `RotationManagerSnapshot.Records`（`IReadOnlyList<RotationLoadRecord>`）。

## 2. 补一条确定的兜底断言

- [x] 2.1 `ProductionAcceptanceTests` 新增 `ConcurrentSnapshotReadsNeverThrowDuringReloads`：后台线程持续读 `Snapshot` 并断言自洽（`Records` 非 null 且不超过 200），主线程反复 `ReloadAll`；读线程上任何异常都记下来，末尾断言一条都没有。
- [x] 2.2 **先在未修的状态下确认这条会红**：✔ 连跑 5 次全红。**第一版压不到**（只装一个候选目录、40 轮，3 次全绿）——`AddRecord` 每个候选写一次，候选太少就撞不上写窗口。改成"20 个空目录候选（最便宜的失败候选，不建 ALC）× 30 轮"之后稳定红。
- [x] 2.3 既有的 `ReloadAllCommitsOneCompleteSnapshotAndDropsMissingOrFailedFolders` **一行不改**。

## 3. 文档

- [x] 3.1 `Modules/CombatRoutine/Rotation/AGENTS.md`：`_records` 那条补"和 `_sessions` 一样是整体替换的，不许改回就地增删"，写清两种失败形态与判据（`Snapshot` 读到的每个分区都必须是整体发布的一份），并顺手删掉一处已经漂掉的行号引用。

## 4. 验证

- [x] 4.1 `dotnet build AEAssist4.sln -c Release` 0 错 0 警。
- [x] 4.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64`：**478 通过 / 0 失败，连跑 8 次全绿**——未修时那 8 次里出现过 `ReloadAllCommitsOneCompleteSnapshotAndDropsMissingOrFailedFolders` 的 `Array.CopyImpl` 失败，修后未再出现。
- [x] 4.3 `openspec validate fix-rotation-snapshot-torn-read --strict` 通过。

## 与计划有出入的地方

1. **这条测试稳定抓到的是"另一种表现"**（`Records` 读到 201 条），不是最初那条 `ArgumentException`。同一个根因（读者读到 `Add` 与 `RemoveAt` 之间的中间态 / `List<T>.ToArray()` 的双读窗口）的两种形态，前者窗口宽、后者窗口窄，所以压测先撞上前者。**这不影响这条断言的价值**：`Reload cleans active rotation state` 要求"reader 不得观察中间状态"，201 条正是观察到中间状态；修复对两种形态都成立（发布出去的数组永远是完整且已封顶的一份）。测试注释里把两种形态都写明了。
2. **候选目录数是要害，写进注释了**：第一版只装一个目录，压 40 轮也撞不上。以后有人调这个测试的参数时别把它调回去。
3. **`AddRecord` 从"就地改"变成"整体替换"，代价是每条记录一次数组拷贝**（上限 200 元素，只在加载/重载时发生）。见 design 决定 1 的成本论证。
