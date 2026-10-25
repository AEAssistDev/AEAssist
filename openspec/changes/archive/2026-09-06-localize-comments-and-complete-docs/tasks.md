## 1. 翻译英文分节标题(26 处)

- [x] 1.1 `MemApiAction.cs`:Cast Tracking / Readiness / GCD / Cooldown / Charges / Combo / Type·Range·LoS / Resources / Cast Info·Queue / Lumina → 中文(GCD/Lumina 保留术语)
- [x] 1.2 `MemApiChat.cs`:Text Hint / Toast / Chat Message / Send → 中文
- [x] 1.3 `MemApiCombat.cs`:GCD / Positional / Movement / HP / Target·Role·Classification → 中文(GCD/HP 保留术语)
- [x] 1.4 `IMemApiAction.cs`、`IMemApiCombat.cs`:GCD / HP → 保留术语
- [x] 1.5 `BardPlans.cs`:Sequence definitions / Plan construction / Step execution / Helpers → 中文
- [x] 1.6 `Messages.cs`:Plugin -> Renderer / Renderer -> Plugin → 中文

## 2. 翻译英文句子注释与文档注释(11 处)

- [x] 2.1 `AtomicJsonStore.cs:112`、`:161` 两条英文注释 → 口语化中文
- [x] 2.2 `RotationUiService.cs:309` → 中文
- [x] 2.3 `CombatRoutineService.cs:288` → 中文
- [x] 2.4 `TimelineRuntime.cs:398` → 中文
- [x] 2.5 `CoreLogger.cs` `<summary>` 文档注释 → 中文
- [x] 2.6 `OgcdRuleTable.cs` 的 `// filler。` → 中文

## 3. 补全类型级文档注释

- [x] 3.1 Core `public`/`internal` 类型(21 个)
- [x] 3.2 `CombatRoutine.Contracts` 类型(CombatRoutineContracts / Rotation / FrozenRotation / JobGaugePayload / 2 delegate)
- [x] 3.3 Overlay 类型(6 个)+ Renderer 类型(2 个)
- [x] 3.4 每个补一行中文注释说明职责/用途,风格对齐既有注释;清理了被替换的残留错位注释(RotationUiService / NativeMethods)

## 4. 补全对外接口成员文档注释

- [x] 4.1(Tier 1)Contracts 全部 public 成员(Geometry 7 个静态方法、CombatRoutineHostAbilities 2 个 Dispose、Rotation 6 个 fluent builder)
- [ ] 4.2(Tier 2)其余项目 public 顶层类型的 public 成员(代码库已有较好覆盖,未逐一补齐)
- [ ] 4.3(Tier 3)internal 实现类中语义不明显的成员(按需,未逐一补齐)

## 5. 修正名不副实的英文命名(已定稿)

internal(不碰 ABI):

- [x] 5.1 `MemApiCombat.cs` + `IMemApiCombat.cs`:`LastGcdElapsedMs` → `LastGcdRemainingMs`(实际返回剩余时间,注释同步改为"剩余时间")
- [x] 5.2 `ImGuiCombatHotkeyInput.cs`:`ImGui.IsKeyPressed(key, false)` → `ImGui.IsKeyDown(key)`(生产者改 level 触发,让 `PressedKeys` 名副其实;`IsPressEdge` → `IsKeyHeld`,类型注释"按边沿判定"→"按住判定")
- [x] 5.3 `TimelineRuntime.cs`:`PendingNamed`/`DrainNamed`/`_pendingNamed` → `PendingDispatched`/`DrainDispatched`/`_pendingDispatched`(含局部变量 `named`→`dispatched`、`namedQueueCapacity`→`dispatchedQueueCapacity`)

public ABI(改名 + 版本升级,已确认):

- [x] 5.4 `RotationValues.cs`:`ActionTarget.Hostile` → `LastSelectedHostile`
- [x] 5.5 `FrameQuery.cs`:`HasStatus` → `HasOwnedStatus`
- [x] 5.6 `PackageIdentity.cs`:`AbiMinor` 2 → 3;更新 `AbiVersionTests` 断言
- [x] 5.7 ABI 版本升级 v7.2 → v7.3,记录两处改名(`ActionTarget.Hostile`→`LastSelectedHostile`、`FrameQuery.HasStatus`→`HasOwnedStatus`)

低置信度(可选):

- [ ] 5.8 `MemApiCountdown.cs`:`Timer()` 语义冗余,与 `TimeRemaining()` 合并或改名
- [x] 5.9 `MemApiTarget.cs` + `IMemApiTarget.cs`:`Instoryline` → `InStoryline`(大小写)

收尾:

- [x] 5.10 全局搜索改名引用点,确保编译通过;同步补中文含义注释(含 `openspec/specs` 当前 spec 文本同步)

## 6. 验证

- [x] 6.1 `dotnet build AEAssist4.sln`(0 error)
- [x] 6.2 `dotnet test test/AEAssist4.CombatRoutine.Tests`(252 passed)
- [x] 6.3 无新增 `AEAS0001` 告警(仅注释/标识符改动,未触碰字符串字面量)、无行为变更
- [x] 6.4 复查翻译口径一致(术语/缩写统一保留英文)
- [x] 6.5 `openspec validate` 通过
