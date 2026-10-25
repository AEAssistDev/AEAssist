## Why

i18n 短暂地走过一版"字面量即默认文案"（代码里写 `App.Loc("启用调度")`，`en.json` 的键是那句中文）。实践下来判定回退，理由不是"字面量不方便"，而是**它把"翻译齐不齐"变成了不可机械检查的事**：键是中文句子，改一个标点、加一个空格就等于换了一个键，旧翻译静默失配且没有任何症状；而点分文本 id 让"两份语言表的键集合是否一致""声明的每个键是否都有词条"变成能一次跑完的断言。

回退还有一层一致性收益：ACR 侧 `LabelKey` / `TabNameKey` / `loc/*.json` 本来就是"完整命名空间键"的约定（`combat-routine-acr-i18n` 早就这么写），字面量模型让宿主和 ACR 变成两套规则，解释成本高。

回退过程中暴露出一件一直缺的事：**文本 id 本身不告诉你界面上是哪个词**。`home.verify` 和 `home.confirm` 对 review 的人没区别，值又躺在另一个文件里。仓库里其实一直有这个习惯（`AGENTS.md` 早写着"每个 `App.Loc` 后面跟一行中文注释"），但只写在零散的几处、也没覆盖 ACR 侧的声明点。本 change 把它升成项目级约束。

顺带修掉一个**没人会红**的真实缺陷：Demo 的 `loc/zh-CN.json` 只有两条词条，控件、热键、41 个动作名全部退化成把 `bard.use_burst` 这种裸键直接显示给用户——键查不到时宿主只回退成原样显示，不打日志、不抛异常。

## What Changes

### 回到点分文本 id

`App.Loc("combat.enabled")`，值从 `Config/loc/{lang}.json` 按 id 取；`zh*` → `zh-cn.json`，其余 `{lang}.json`，缺失回退 `en.json`，再缺失原样返回 id（不崩）。文本 id 一律 `{模块}.{功能}[.{项}]`，`.` 分层，同模块共用前缀（`home.*` / `bw.*` / `combat.*` / `config.*` / `module.*`）。

`AEAS0001` 恢复为"字符串字面量不得含中文"；`App.Loc` 不加无参重载、不标 `[LocalizableLiteral]`，`LocCatalog` / `LiteralDefault` 一整套字面量模型的东西删掉。

### Demo 的语言表补齐并钉住

`loc/zh-CN.json` 与 `loc/en.json` 各补到 78 条（控件、候选项、41 个动作名、8 条热键、自定义 tab），并新增 `DemoLocalizationCoverageTests`：走公开声明 `BardSettings.Ui` 收集全部标签键，断言两份表键集合一致、覆盖无缺、没有空值。它走声明而不是源码扫描，所以以后加控件、换动作会自动跟着要求补词条。

### 每个 i18n 调用点跟一行中文释义注释

项目级约束，落到 `code-comment-localization` 能力上（见 spec delta）。覆盖宿主 `App.Loc` 调用点与 ACR 侧的 `LabelKey` / `TabNameKey` 声明点，适用于新写、迁移、改文案三种场合。

### 注释里的英文技术名词不做字面直译

同一轮走查里确认的另一类注释问题：注释把英文名词按字面义翻成中文，读起来是机翻腔。「车道」(lane) 是最典型的一个——它有对应中文词，但中文技术语境里没人这么写。定下来的策略是**拿不准就保留英文原词**，中文只在该词于中文本领域确实通行时用（槽位、幂等、句柄、桶、兜底、档位）。

同批统一了几处不一致：`时间线` → `时间轴`（同一个概念在 `StrategyTimelineContracts.cs` 一个文件里两种写法都有）；目标解析后的固定统称「锁定」，与真的 `Freeze()` / `FrozenRotation` / 采样配置冻结区分开；时间上的 projection 用「推算」，几何投影保留「投影」；`在飞` → `在途`。

## Impact

- **行为回退面**：`App.Loc` 的入参语义、`Config/loc/*.json` 的数据形状、`ILocalization` 接口形状（回到 `CurrentLanguage` / `Translate` / `LanguageChanged` / 注册注销外部源）。
- **不受影响**：ACR 语言表的内嵌（`loc/*.json` EmbeddedResource）与加载时原样注册、卸载时逐 key 注销的机制；`ICustomUiTab` / `UiControl` / `RotationHotkey` 的成员名与形状。
- **新增约束**：每个 i18n 调用点的中文释义注释，靠评审与 `AGENTS.md` 约束，不由分析器强制（`AEAS0001` 只检查字符串字面量，检查不了注释）。
- **无 ABI 变化**：`combat-routine-acr-i18n` 里的声明形状没动，`AbiMajor` 保持 10。
