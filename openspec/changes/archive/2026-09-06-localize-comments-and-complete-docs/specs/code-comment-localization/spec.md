## ADDED Requirements

### Requirement: 源码注释统一使用口语化中文
源码内的行注释、分节标题与 XML 文档注释 SHALL 使用口语化中文表达,SHALL NOT 保留英文句子或英文分节标题。领域缩写与技术术语(GCD、oGCD、DI、MemApi、weave 等)以及代码标识符引用(如 `App.Loc`、`IFramework`)SHALL 保留英文原样。注释 SHALL 以自然中文表达而非直译/机翻腔,且 SHALL NOT 改变其所描述代码的语义。

#### Scenario: 英文分节标题残留
- **WHEN** 源码中出现 `// ── Cast Tracking ──` 一类的英文分节标题
- **THEN** 改为简洁中文(如 `// ── 施法跟踪 ──`),语义不变

#### Scenario: 英文句子注释残留
- **WHEN** 源码中出现英文句子注释(如 "Writer failures are state, not unobserved task faults")
- **THEN** 改为口语化中文,保留原技术语义

#### Scenario: 术语与标识符保留英文
- **WHEN** 注释中出现领域缩写或代码标识符(GCD、oGCD、DI、`App.Loc`)
- **THEN** 保留英文原样,不翻译

### Requirement: 对外接口具备中文文档注释
每个 public/internal 顶层类型 SHALL 至少有一行中文注释说明其职责;对外接口(以 `CombatRoutine.Contracts` 稳定 ABI 优先)的 public 成员 SHALL 具备中文文档注释说明其用途。文档注释的文字 SHALL 为中文,其引用的标识符名 SHALL 保持英文。

#### Scenario: 类型缺注释
- **WHEN** 一个 public/internal 顶层类型缺少类级注释
- **THEN** 补一行中文注释说明其职责

#### Scenario: ABI 成员缺注释
- **WHEN** `CombatRoutine.Contracts` 的 public 成员缺少文档注释
- **THEN** 补中文文档注释,使外部 ACR 包作者可据此理解接口用途

### Requirement: 命名修正只改误导性英文名且不碰 ABI
"名不副实"的英文标识符 SHALL 重命名为更准确的英文名,SHALL NOT 改为中文;新名字 SHALL 反映其实际功能。`CombatRoutine.Contracts` 的 public ABI 表面 SHALL NOT 被改名(避免二进制兼容破坏);确需改的 SHALL 单独标注并走 ABI 版本升级。标准缩写与领域术语 SHALL 保留英文。

#### Scenario: 名字与实际功能不符
- **WHEN** 某标识符的名字声称一种行为、代码实际执行另一种行为
- **THEN** 重命名为准确反映实际功能的英文名,并在注释补中文含义

#### Scenario: public ABI 表面
- **WHEN** 候选改名位于 `CombatRoutine.Contracts` 的 public 类型/成员
- **THEN** 默认不改名;确需改则单独标注并按 ABI 版本升级处理

### Requirement: 注释整理不改变行为
注释/文档整理与命名修正 SHALL NOT 修改代码逻辑、ABI 语义或字符串字面量。字符串字面量 SHALL 继续遵守 `AEAS0001`(禁止中文字面量);英文异常/日志文案 SHALL 保持英文。

#### Scenario: 字符串字面量不受影响
- **WHEN** 整理过程中遇到英文异常/日志字符串字面量
- **THEN** 保持英文,不翻译为中文(避免触发 `AEAS0001`)

#### Scenario: 无行为变更
- **WHEN** 注释/文档整理与命名修正完成
- **THEN** 编译产物行为与整理前一致,`dotnet build` 与 `dotnet test` 通过
