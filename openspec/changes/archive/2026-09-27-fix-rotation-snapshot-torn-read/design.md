## Context

`RotationManager` 同时被两类线程访问：重载线程（`ReloadAll`/`Reload`，从 UI 或热键来）与读者线程（设置界面、`CombatRoutineModule` 的帧路径、测试里的并发读线程）。它的快照语义写得很清楚——"reader 不得观察逐目录中间状态"，三分语义（完整旧一代 / 空 / 完整新一代）——会话字典也确实是照这个做的：`Interlocked.Exchange` 摘空、`Volatile.Write` 换新。

诊断记录表 `_records`（`RotationManager.cs:38`）没跟上：一个普通 `List<RotationLoadRecord>`，读侧 `Snapshot` 里 `.ToArray()`，写侧 `AddRecord` 里 `Add`/`RemoveAt`。`List<T>.ToArray()` 会在分配之后**再读一次 `_size`**，于是"分配时的长度"与"拷贝时的长度"可以不同，报出来的就是 `Destination array was not long enough`。

发现路径是一次测试套件的偶发红（8 次全量运行 1 次），而那条测试的并发读线程本来就是为抓这类问题写的。

## Goals / Non-Goals

**Goals:**

- 并发读 `Snapshot` 在任何时刻都不抛异常，且每次都返回完整的一代。
- 补一条确定的兜底断言，让这条不再靠运气被发现。

**Non-Goals:**

- 不改 break-before-make 的三分语义（空窗口是设计的一部分）。
- 不把 `Snapshot` 变成一个"整份对象原子换"的单一快照对象。那能把跨分区的一致性也一并解决（读者不会看到"新会话配旧记录"），但它要改 `Snapshot` 的构造方式与所有调用方，而**当前规格没有要求跨分区属于同一代**——跨分区一致是随 `_sessions` 与 `_records` 两次读之间的先后自然形成的，一次重载里两者都在变，规格只要求"不撕裂、不抛"。留给将来真需要时再做。
- 不动 `_sessions`（它已经是对的）。
- 不改那条 acceptance 测试。它是受害者，不是问题；改了它等于把门禁拆掉。

## Decisions

### 1. 用"不可变数组 + volatile 发布"，不用锁

**选择**：`_records` 的类型从 `List<RotationLoadRecord>` 换成 `RotationLoadRecord[]`；`AddRecord` 构造新数组后 `Volatile.Write`，`Snapshot` 用 `Volatile.Read` 取整份。

**理由**：

- **与既有做法一致**。这个类的答案早就在 `_sessions` 上给过了——用原子发布而不是锁。再引入一个锁会让这个类出现两套并发约定。
- **读侧零成本**。`Volatile.Read` 就是一次带屏障的读；读者拿到的数组不会再被本类改（契约上不可变），所以 `Snapshot` 直接把它当 `Records` 用，连拷贝都省了。
- **写侧代价可忽略**。`AddRecord` 只在加载/重载时被调，一轮几个到几十个候选；记录上限 200 条，整体拷贝一个 ≤200 元素的数组在这个频率上不是问题。它不是帧路径。

**备选与否决**：加一把 `lock`。正确但把一个"读者永远不该被阻塞"的路径变成会阻塞的路径，而且与 `_sessions` 的无锁风格打架。**再一个备选**是 `ImmutableArray<T>` + `Interlocked.Exchange`：也行，但要多引一个包，而 `RotationLoadRecord[]` + `Volatile` 已经够表达"整体替换"。

### 2. 环形上限的语义照旧

原实现是"超过 200 条就 `RemoveAt(0)` 挤掉最旧的一条"。换成数组之后等价地表达为：保留最后 `min(现有, 200-1)` 条再加新的一条。**上限值不变**（200），**被挤掉的是最旧的**，调用顺序与条数语义逐字保持——只是不就地改，而是构造一份新的。

不用 `Queue<T>` 之类的环形容器：它同样是就地改的可变容器，同一类问题会以另一种形式回来（`Queue<T>.ToArray()` 也要遍历，遍历期间被改同样抛）。

### 3. 兜底断言写成"反复重载 + 持续读"

**选择**：新增一条测试，在一条后台线程上持续读 `Snapshot` 的每个分区，主线程反复 `ReloadAll` 若干轮，断言读线程全程不抛、且每次读到的分区都自洽（`LoadedRotations` 的条数与 `LoadedRotationCount` 相符、`Records` 非 null）。

**理由**：现在的覆盖依赖那条 acceptance 测试里顺带起的读线程——它是为另一个断言写的，抓到这个纯属运气（约 1/8）。专门写一条能确定地压到这个窗口，也就确定了"修好了"这件事。

**为什么断言"自洽"而不是"等于某一代"**：重载期间允许读到旧一代、空、或新一代（三分语义），所以不能断言具体内容；能断言的是"每一次读出来的一份快照自身不矛盾、且没抛"。

### 4. 不顺手把 `Snapshot` 做成单一快照对象

见 Non-Goals。它看起来是"更彻底"的修法，但会把这次改动从"修一个撕裂读"扩大到"重新定义快照的构造与所有调用方"，而规格没有要求跨分区同代。**把边界写在这里，是为了让下一个人不必重新判断一次。**

## Risks / Trade-offs

- **写侧多了一次数组拷贝**。见决定 1 的成本论证；`AddRecord` 不在帧路径上，且一轮加载的调用次数是候选目录数量级。
- **`_records` 的类型换了**，若有代码依赖它是 `List<>`（比如按索引改）会编译不过。已核对：`_records` 只在本类被访问三处（声明、`Snapshot`、`AddRecord`），类外读的是 `RotationManagerSnapshot.Records`（`IReadOnlyList<RotationLoadRecord>`，`RotationLoadModels.cs:115`），数组满足它。
- **修复的正确性无法靠"跑几次不红"证明**。所以配决定 3 那条确定的压测；除此之外，改动的性质是"把一个会撕裂的读换成不会撕裂的读"，属于构造上消除而不是概率上缓解。
