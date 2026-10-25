# combat-routine-preference-settings Specification

## Purpose


规定宿主强类型偏好与 rotation 私有设置，以及它们带迁移的安全持久化。读者应能据此判断一个设置值从声明、持久化到被读取的整条路上，哪一段归宿主、哪一段归 rotation。
## Requirements

### Requirement: 宿主偏好目录是封闭且强类型的

V1 的偏好目录 SHALL 为每一项定义明确的键、类型、默认值、取值范围与消费点。未知的键 SHALL 返回 `UnknownPreference`，SHALL NOT 提供字符串属性包，也 SHALL NOT 提供任意对象值。

#### Scenario: 请求一个未知偏好
- **WHEN** ACR 读一个不在目录里的键
- **THEN** 返回 `UnknownPreference`

### Requirement: 偏好修改由用户或宿主发起

宿主偏好 SHALL 经宿主界面或宿主策略修改，并 SHALL 在改动时执行取值范围与能力校验。公开契约 SHALL NOT 提供推荐回调、适用性回调，也 SHALL NOT 提供 package 的委托。

#### Scenario: 值超出安全范围
- **WHEN** 用户提交一个越界的值
- **THEN** 该值被钳到范围内或被拒绝，当前生效的值仍然可用

### Requirement: 私有设置复用共享的 UI 组件 schema

ACR SHALL 使用与控制面板、作者页相同的那套封闭宿主组件 schema 来定义 bool、select、slider 与 text 设置。schema SHALL 只含宿主纯值，SHALL NOT 含 formatter、renderer、predicate 或任意对象。宿主 SHALL 发布按帧绑定的强类型快照。

#### Scenario: 界面上改了一个设置
- **WHEN** 第 N 帧接受了一次有效修改
- **THEN** 第 N 帧读到的仍是旧值，第 N+1 帧读到新值

### Requirement: 设置迁移是纯函数

偏好与私有设置 SHALL 按稳定的归属、键、类型与版本做对齐。旧载荷的迁移 SHALL 是纯函数；迁移失败时 SHALL 使用备份或默认值，SHALL NOT 维护 ledger、指纹或隔离区。

#### Scenario: 旧设置转换不出来
- **WHEN** 迁移无法产出一个有效的强类型值
- **THEN** 该键使用当前默认值
