## Context

范围确认(用户拍板):只改注释 + 补全对外接口中文文档,**标识符保持英文**。原因:英文标识符是标准 C# 做法;`CombatRoutine.Contracts` 是稳定 ABI(外部 ACR 包依赖);Loader 靠反射调 `CoreEntry.Initialize`;`AEAS0001` 分析器禁止中文字面量(与"中文不进代码"的设计一致)。

当前注释分布(扫描 202 个 `.cs`,排除 `obj/`/`bin/`):

| 类别 | 行数 | 处理 |
|---|---|---|
| 纯中文 | 731 | 不动 |
| 中英混排(含术语) | 1926 | 术语保留,基本不动 |
| 纯英文 | 114 | 约 38 处需翻译(26 分节标题 + 10 句子 + 1 文档 + 1 filler);其余为空 `<summary>` 标签或示例代码 |

## Goals / Non-Goals

**Goals:**

- 消除源码中的英文注释残留,统一为口语化中文
- 让对外接口(尤其 Contracts ABI)每个类型/成员都有中文文档注释
- 修正"名不副实"的英文标识符为准确英文名(不改成中文),中文含义写进注释
- 全程不引入任何行为变更

**Non-Goals:**

- 不改 ABI、不改字符串字面量
- 标识符不改成中文(只修正误导性英文名为准确英文名)
- 不翻译领域术语(GCD / oGCD / DI / MemApi 等)
- 不改 `AGENTS.md` / `openspec` / `docs` 下的既有文档(除非引用了被改注释)

## Decisions

### Decision 1: 保留英文的词

- **领域缩写/术语**:GCD、oGCD、DoT、HoT、AOE、LoS、HP、MP、buff、debuff、weave、frame、tick、proc、snapshot、positional、cast、cooldown、charge、combo、enmity
- **技术/框架术语**:DI、IoC、MemApi、Loader、Simulator、ABI、ALC、IPC、i18n、UI、JSON、CEF、D3D、DX、WndProc、ImGui、Dalamud、Lumina、Serilog、Roslyn
- **代码标识符引用**:注释里出现的类型名/方法名/字段名保持原样(如 `App.Loc`、`IFramework`、`IMemApiXxx`)

### Decision 2: 口语化翻译原则

- 用自然中文表达,避免直译/机翻腔
- 技术语义不因口语化而丢失(如 "Writer failures are state, not unobserved task faults" → "写入失败是有状态记录的,不是未被观察的任务异常")
- 分节标题用简洁动宾/名词短语:`Cast Tracking` → `施法跟踪`、`Readiness` → `就绪判定`、`Cooldown` → `冷却`、`Charges` → `充能次数`、`Combo` → `连击`

### Decision 3: 文档注释补全顺序

- **Tier 1(必须)**:`CombatRoutine.Contracts` 全部 public 类型/成员——这是唯一稳定对外 ABI
- **Tier 2(应做)**:其余项目所有 public/internal 顶层类型的类级注释(79 个)+ public 顶层类型的 public 成员
- **Tier 3(尽量)**:internal 实现类里语义不明显的成员(类已有注释时,成员注释按需补)

### Decision 4: 硬边界

- 字符串字面量一律不碰(`AEAS0001`);英文异常/日志文案保持英文
- 属性用法示例代码注释(如 `// [Service] → services.AddSingleton<Self>()`)保留,不改
- 空 `<summary>` 标签若其内容在相邻行已是中文,则视为已注释,不重复补

### Decision 5: 命名修正原则

- **只改误导性英文名** → 更准确的英文名(名字说了 A、代码实际干的是 B);**不改成中文**
- **不碰**:标准缩写(GCD/oGCD/DoT/HoT/AOE/LoS/HP/DI/IoC/MemApi 等)、领域术语、"其实准确只是还能更好"的名字
- **public ABI 表面**(`CombatRoutine.Contracts` 的 public 类型/成员)默认不改名(二进制兼容破坏);确需改的单独标注,走 ABI 版本升级
- 改名时同步更新该名字的注释,补一句中文含义;宁缺毋滥,只改高置信度的
