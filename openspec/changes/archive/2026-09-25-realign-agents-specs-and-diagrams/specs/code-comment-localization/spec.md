## MODIFIED Requirements

### Requirement: 源码注释统一使用口语化中文
源码内的行注释、分节标题与 XML 文档注释 SHALL 使用口语化中文表达,SHALL NOT 保留英文句子或英文分节标题。领域缩写与技术术语(GCD、oGCD、DI、MemApi、weave 等)以及代码标识符引用(如 `App.Loc`、`IFramework`)SHALL 保留英文原样。分节标题的豁免规则:标题正文只由一个领域缩写或术语构成时 SHALL 保留英文原样(如 `// ── GCD ──`、`// ── HP ──`);标题里一旦出现缩写/术语之外的英文词,整条标题即属于"英文分节标题",SHALL 改为简洁中文(如 `// ── Cast Tracking ──` 改为 `// ── 施法跟踪 ──`)。注释 SHALL 以自然中文表达而非直译/机翻腔,且 SHALL NOT 改变其所描述代码的语义。本要求靠评审与 `AGENTS.md` 约束,SHALL NOT 声称由 `AEAS0001` 强制——`AEAS0001` 只检查字符串字面量,不检查注释。

#### Scenario: 英文分节标题残留
- **WHEN** 源码中出现 `// ── Cast Tracking ──` 一类的英文分节标题
- **THEN** 改为简洁中文(如 `// ── 施法跟踪 ──`),语义不变

#### Scenario: 英文句子注释残留
- **WHEN** 源码中出现英文句子注释(如 "Writer failures are state, not unobserved task faults")
- **THEN** 改为口语化中文,保留原技术语义

#### Scenario: 术语与标识符保留英文
- **WHEN** 注释中出现领域缩写或代码标识符(GCD、oGCD、DI、`App.Loc`)
- **THEN** 保留英文原样,不翻译

#### Scenario: 领域缩写分节标题豁免
- **WHEN** 源码中出现标题正文只有领域缩写的分节标题(如 `// ── GCD ──`、`// ── HP ──`)
- **THEN** 保留英文原样,不算"英文分节标题残留",不改中文
