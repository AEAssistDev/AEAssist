## 1. 回退到点分文本 id

- [x] 1.1 恢复 `NoChineseInStringLiteralsAnalyzer`（AEAS0001 = 禁止中文字面量）、`ILocalization`（`CurrentLanguage` / `Translate(key, args)` / `LanguageChanged` / 注册注销外部源）、`LocalizationService`（`_strings` 内置表 + `_overlay` 外部来源，内置优先）。
- [x] 1.2 删掉字面量模型的一整套：`Contracts/Authoring/LocalizableLiteralAttribute.cs`、`Framework/Localization/LocCatalog.cs`、`App.Loc` 的无参重载与 `[LocalizableLiteral]` 标注（`App.Loc` / `ILocalization.Translate` / `UiControl.LabelKey` / `UiOption.LabelKey` / `RotationHotkey.LabelKey` / `ICustomUiTab.TabNameKey` / `ModuleInfo.LocKey` / `RotationInfo.Name`）。
- [x] 1.3 恢复 57 处 Core 调用点与 `RotationManager` / `ConfigWindow` / `HomeModule` / `MainWindow` / `Browsingway` 的 key 写法；`ConfigWindow.StatLabelKey` 回到返回 key 的分支写法。
- [x] 1.4 恢复 `Config/loc/zh-cn.json` 与 `en.json`（各 99 条），仅补工作流 3 新增的 `combat.timeline_current` / `combat.timeline_select` 两条。
- [x] 1.5 恢复 `Rotation.CustomUi` 的 tab key 唯一性校验，`CombatRoutineModule` 的 `BeginTabItem(tabLabel)` 与 `LocalizeLabel`（`[key]` 占位 + 32 条有界去重告警）。注意 `DrawTimelineSelector`（工作流 3 的新代码）必须留住。
- [x] 1.6 恢复 Demo 侧：`Kit/UiControls` 的标签前缀机制（`Start("bard")` + 设置键 → `bard.use_burst`）、`BardSettings` 两条声明链、`BardSongs` 的歌名映射、`BardActions`、`BardRequests`、`BardDebugTab.TabNameKey`。

## 2. Demo 语言表补齐

- [x] 2.1 `loc/zh-CN.json` 从 2 条补到 78 条：控件标签、候选项（`bard.auto` / `bard.wanderer` / `bard.1g100` 一族）、41 个 `bard.action.*`、8 条 `bard.hotkey.*`、`acr.demo.bard.tab.debug`。
- [x] 2.2 新增 `loc/en.json` 78 条，键集合与 zh-CN 完全一致（此前包内根本没有英文表）。
- [x] 2.3 新增 `DemoLocalizationCoverageTests`：走公开声明 `BardSettings.Ui` 收集标签键，断言两表键集合一致、声明键全覆盖、没有空值；**验证过它不是空断言**（从 `en.json` 抽掉一条 `bard.use_burst` 立刻红）。

## 3. 中文释义注释（项目级约束）

- [x] 3.1 补齐缺席的调用点：`RotationManager` 的 `combat.acr_setting_fault`、`ConfigWindow` 的 `StatLabelKey(stat)` 展开点。
- [x] 3.2 修两条与词条对不上的旧注释：`combat.queue_counts`（写的是"尝试/编织预算/已预留"，实际是"队列：ForcedQueue/高优先级 GCD/高优先级能力技"）、`config.potion_unknown`（写的是"（已失效）"，实际是"（已失效，请重新选择）"）；`config.potion_hint` 的注释从"说明"改成写出实际文案。
- [x] 3.3 Demo 侧声明点补注释：8 条热键 `bard.hotkey.*`、`BardDebugTab.TabNameKey`。

## 3b. 术语：不做字面直译

- [x] 3b.1 `lane` 保留英文（`车道` 29 处）；`epoch`（`纪元` 7 处）、`generation`（`代际` 12 处）同理。
- [x] 3b.2 统一 `时间线` → `时间轴`（22 处，含 `StrategyTimelineContracts.cs` 一个文件里混用两种写法的 17:1）。
- [x] 3b.3 目标解析后固定住统一用「锁定」（~30 处，含 `Targeting/AGENTS.md`、`PriorityRequestQueue.cs`、`combat-routine-targeting` 等 spec）；`Freeze()` / `FrozenRotation` / 采样配置冻结仍保留「冻结」。
- [x] 3b.4 时间上的 projection 改「推算」，几何投影（`AoeShapes.cs:218`）保留「投影」；`在飞` → `在途`、`落点` → `结果`、`裸字符串` → `硬编码字符串`、`漂移` → 「对不上 / 变了」、`外观` → `视图`、`锚定` → `校准`、`收紧` → `前移`、`回绕` → `绕回`、`白烧` → `白费`、`终态` → `最终时刻`、`词表` → `声明名单`。
- [x] 3b.5 `docs/diagrams/*.mmd` 里的标签同步改并重出 `.svg`，再把新 SVG 内联回 `docs/*.html`（两份 HTML 的 `<div class="diagram">` 都是单行内联）。
- [x] 3b.6 根 `AGENTS.md` 加"注释里的技术名词：拿不准就保留英文原词"条目，并把已定下来的几个（`lane`/`epoch`/`generation`/`attempt`/`ledger` 保留英文、时间轴、锁定、推算、在途）点名写死。

## 4. 文档

- [x] 4.1 根 `AGENTS.md`：i18n 条目改回"点分文本 id + 按语言查表"，并新增"每个调用点跟一行中文注释"的项目级约束条目。
- [x] 4.2 `Framework/Localization/AGENTS.md`：约定加"文本 id 只管查表、不承担让人看懂的职责"，独立成条写清理由与适用范围。
- [x] 4.3 `src/AEAssist4/AGENTS.md`、`Config/AGENTS.md`、`Modules/AGENTS.md`、`Modules/Home/AGENTS.md`、`Modules/CombatRoutine/AGENTS.md` 同步。
- [x] 4.4 `AEAssist.ACR.Demo/AGENTS.md`、`Kit/AGENTS.md`：恢复前缀与完整命名空间键的写法，并把"两份表键集合一致"改指向新测试（不再是"改声明表时顺手核对"）。
- [x] 4.5 `test/.../AGENTS.md` 登记 `DemoLocalizationCoverageTests`。

## 5. 收尾

- [x] 5.1 删除上一轮的 `2026-09-26-literal-default-localization` change（它从未归档，主规格里没有它的痕迹）。
- [x] 5.2 `dotnet build AEAssist4.sln -c Release` 0 错误；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 348 通过（原 356 减去被删的 10 条 `LocCatalogTests`、加上新增的 2 条）。连跑两次均 348/348。
- [x] 5.3 `npx openspec validate --all --strict` 通过。
