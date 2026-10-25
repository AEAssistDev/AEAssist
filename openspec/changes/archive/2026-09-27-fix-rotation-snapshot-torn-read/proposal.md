# 修掉快照里那处撕裂读：诊断记录也整体替换，不留就地改的容器

## Why

**`RotationManager.Snapshot` 会在并发读下抛异常。** `ProductionAcceptanceTests.ReloadAllCommitsOneCompleteSnapshotAndDropsMissingOrFailedFolders` 里有一个故意的并发读线程（`:203-208`，一边 `ReloadAll` 一边不停读 `Snapshot`），它在测试套件里偶发红——实测 8 次全量运行红 1 次：

```
System.ArgumentException : Destination array was not long enough. Check the destination index,
length, and the array's lower bounds. (Parameter 'destinationArray')
   at System.Array.CopyImpl(...)
   at ProductionAcceptanceTests.<>c__DisplayClass10_0.<ReloadAllCommits...>b__0()
```

**根因是同一份快照里两个分区的发布方式不一致。** 会话字典是原子发布的：`_sessions` 走 `Volatile.Read` / `Volatile.Write` / `Interlocked.Exchange`（`RotationManager.cs:120`、`:133`、`:543`），读者拿到的永远是完整的一代。而诊断记录表是个**就地改的 `List<>`**：

- `Snapshot`（`RotationManager.cs:64`）在读者线程上做 `Records = _records.ToArray()`；
- `AddRecord`（`:547`）在重载线程上做 `_records.Add(...)` / `_records.RemoveAt(0)`；
- 两者之间**没有任何同步**。

`List<T>.ToArray()` 的实现是：

```csharp
T[] array = new T[_size];          // 第一次读 _size
Array.Copy(_items, array, _size);  // 第二次读 _size
```

两个读之间只要有一次 `AddRecord`，第二次读到的 `_size` 就比第一次大，拷贝长度超过刚分配的数组长度——抛的正是上面那个 `ArgumentException`。这不是理论窗口：那条测试的并发读线程就是专门抓它的。

**这条已经写在规格里了，只是没被满足。** `combat-routine-rotation-loading` 的 `Reload cleans active rotation state` 要求"宿主 SHALL 只执行一次原子 snapshot swap，**reader 不得观察逐目录中间状态**"，它的 scenario `ReloadAll 提交期间读取` 更进一步："reader 只观察完整旧 snapshot、空 snapshot 或完整新 snapshot"。今天会话那半条做到了，诊断记录这半条没有——而记录表是快照的一部分。

**它跟"每帧链"那一条无关，所以独立成一份 change。** 它属于 ACR 重载的原子性，与模拟环境、与环境面都不搭界。

## What Changes

**A. 诊断记录表改成整体替换**

`_records` 从 `List<RotationLoadRecord>` 改成不可变数组 + volatile 发布（与 `_sessions` 同一套做法）：`AddRecord` 构造一份新的、`Volatile.Write` 换上去；`Snapshot` 用 `Volatile.Read` 取整份。读者拿到的永远是完整的一代，`List<T>.ToArray()` 那个双读窗口就不存在了。

保留既有的环形上限（满 200 条挤掉最旧的一条）与调用顺序语义。

**B. 补一条治本的断言**

现在只有那条 acceptance 测试在偶然抓它。补一条**专门**的并发读测试：一边反复重载、一边持续读快照的每个分区，断言"不抛异常且每次读到的都是完整的一代"，让这条规格义务有确定的兜底。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-routine-rotation-loading`：`ADDED` 一条新要求"快照的每个分区都原子发布"。它是对既有的 `Reload cleans active rotation state`(**只加一条新 requirement，不碰那一条的标题与正文**——`Reload` 那条讲的是会话与目录的事务边界，这条讲的是"快照里每个分区都不得撕裂"，两者互补而不是覆盖)。

## Impact

- **生产代码**：`Modules/CombatRoutine/Rotation/RotationManager.cs` 一处字段的类型与两处访问（`Snapshot`、`AddRecord`）。行为差异只有一处：并发读**不再可能抛异常**；`Records` 的类型从 `IReadOnlyList` 的具体实现换成了数组（调用方读的是接口，不动）。
- **测试**：新增一条并发读快照的测试；既有的 `ReloadAllCommitsOneCompleteSnapshotAndDropsMissingOrFailedFolders` 不改（它是受害者，不是问题）。
- **文档**：`Modules/CombatRoutine/Rotation/AGENTS.md`（若提到 `_records` 的存法）。
- **不受影响**：`_sessions` 的原子性、break-before-make 语义、加载/重载流程、ACR 契约面一行不改。
