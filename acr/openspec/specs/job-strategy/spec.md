# job-strategy Specification

## Purpose

规定 ACR 策略如何使用宿主的内置职业能力，以及策略发布和重载的边界。

## Requirements

### Requirement: 策略共享宿主职业定义

策略 SHALL 复用宿主的 `AEAssist4.Jobs`，SHALL NOT 随包分发该程序集或自行替换职业定义。策略负责决策、设置和界面，职业事实以宿主定义为准。

#### Scenario: 安装外部策略

- **WHEN** 用户只安装目标宿主版本兼容的策略入口和所需私有依赖
- **THEN** 策略可使用宿主提供的职业事实和量谱类型，无需额外安装职业实现

#### Scenario: 同职业使用不同策略

- **WHEN** 用户切换同一职业的两个策略
- **THEN** 决策规则可不同，但动作表、量谱字段及职业事实仍来自同一份内置定义

### Requirement: 策略与模拟验证使用一致的职业事实

ACR 保真校验 SHALL 按职业核对 `FactsHash`，SHALL NOT 将策略私有的数值副本作为职业事实来源。

#### Scenario: 事实哈希被跨层核对

- **WHEN** 对某职业运行事实一致性校验
- **THEN** 内置定义的哈希与根据该职业事实计算的哈希一致，否则校验失败
