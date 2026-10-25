## ADDED Requirements

### Requirement: 每个 i18n 调用点带中文释义注释
每一个取用户可见文案的位置 SHALL 在紧邻处有一行中文注释写出它显示什么:宿主侧的 `App.Loc(...)` 调用点,以及 ACR 侧的标签声明点(`UiControl.LabelKey` / `UiOption.LabelKey` / `RotationHotkey.LabelKey` / `ICustomUiTab.TabNameKey`,含由 `Kit` builder 从前缀派生标签键的那些声明)。注释 SHALL 写出该处实际显示的中文文案,SHALL NOT 只写"说明""按钮"这类不说明含义的词。

理由:文本 id 只管查表,它不承担"让人看懂"的职责——`home.verify` 与 `home.confirm` 对 review 的人没有区别,而值躺在另一个文件里。没有这行注释,判断"这句文案对不对"就必须在代码与语言表之间来回翻。

本要求适用于新写、迁移与改文案三种场合;文案改了注释 SHALL 一起改(注释与词条不一致本身就是缺陷)。本要求靠评审与 `AGENTS.md` 约束,SHALL NOT 声称由 `AEAS0001` 强制——`AEAS0001` 只检查字符串字面量,不检查注释。

#### Scenario: 新增宿主文案
- **WHEN** 在模块里新写一行 `ImGui.Button(App.Loc("combat.timeline_select"), ...)`
- **THEN** 该行跟上写有"选择时间轴"的注释,review 时不必打开 `Config/loc/zh-cn.json`

#### Scenario: ACR 侧的标签声明
- **WHEN** Demo 用 `UiControls` 链声明一个有前缀派生标签键的控件(如 `bard.use_burst`)
- **THEN** 该条声明后面有一行写出界面上显示什么(如"爆发总开关")

#### Scenario: 文案改了注释没改
- **WHEN** 某条词条的中文从"（未设置）"改成"（未设置，请先选择）",而调用点旁的注释仍是旧的
- **THEN** 视为缺陷并修正注释,避免注释与界面长期不一致后失去可信度

#### Scenario: 不写没有含义的注释
- **WHEN** 调用点旁的注释写成"// 说明"或"// 按钮"
- **THEN** 不算满足本要求,应改为写出实际显示的中文

### Requirement: 注释里的英文技术名词不做字面直译
注释与文档里出现英文技术名词时,SHALL 优先保留英文原词,SHALL NOT 用该词的字面义硬造中文对应词。中文写法 SHALL 只在该词于中文本领域已通行时使用(如"槽位""幂等""句柄""桶""兜底""档位")。判据 SHALL 是"中文读者会不会停下来猜这是什么",SHALL NOT 是"有没有对应的中文词"——`lane` 有字面对应词"车道",但中文技术语境里不这么写,那就 SHALL 写 `lane`。

本要求适用于新写注释、迁移既有注释与修改文档三种场合;同一条改动 SHALL 顺带把同一概念在别处的写法一起统一,SHALL NOT 只改手上这一处。

本要求靠评审与 `AGENTS.md` 约束,SHALL NOT 声称由分析器强制。

已定下来的用法 SHALL 保持一致:`lane` / `epoch` / `generation` / `attempt` / `ledger` 保留英文;**时间轴**(不写"时间线");目标解析后固定住用**锁定**;时间上的 projection 用**推算**;in-flight 用**在途**。

#### Scenario: 拿不准的英文名词
- **WHEN** 注释里要提到 ACR 的 `ActionLane` 概念
- **THEN** 写 "GCD lane""oGCD lane",不写"GCD 车道"

#### Scenario: 中文里确实通行的词
- **WHEN** 注释里要提到哈希表的 bucket 或幂等语义
- **THEN** 用"槽位""桶""幂等"这类中文技术写作里已通行的词,不退回英文

#### Scenario: 同一概念的两种写法
- **WHEN** 审查者发现同一个概念在不同文件里分别写成"时间轴"与"时间线",或同一处用"锁定"另一处用"冻结"
- **THEN** 视为缺陷并统一,而不是各留各的

#### Scenario: 真的冻结与"解析后固定住"
- **WHEN** 注释要描述 `Freeze()` 之后的不可变定义,或候选准备阶段固定的采样配置
- **THEN** 保留"冻结"——那是真的冻结;只有"解析出目标再固定住"才用"锁定"

#### Scenario: 几何投影不是时间推算
- **WHEN** 注释描述把点投到局部坐标这类几何运算
- **THEN** 保留"投影",不改成"推算"
