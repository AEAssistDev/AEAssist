# 战士 PvE 循环

循环键为 `AEAssist.ACR.WarriorAI::ai.war`。装备战士灵魂水晶后在 ACR 面板选用 **Warrior**。等级同步后的技能按有效等级和游戏就绪状态选择。

- 单体优先暴风斩获取兽魂，按 GCD 时长在战场风暴接近到期时切换暴风碎。若原初的解放转好且可及时续期，会利用它的 10 秒延长。满级时三目标用范围连击和群山隆起，四目标起改用范围兽魂消耗。
- 按下一段连击的实际收益防止兽魂溢出。解放前若战嚎可能满充能，会先消耗一次兽魂腾出空间。开场可先用满充能的战嚎，原初的混沌留到战场风暴生效。
- 用自己身上的团辅和当前目标的易伤、受暴击率提高状态确认实际爆发窗。猛攻、战嚎和兽魂尽量在窗内使用。对 Boss 或木桩，队伍有团辅职业时，可在双数分钟预计窗前最多留 15 秒的混沌、蛮荒崩裂和尽毁。猛攻防溢出与动乱最多等待两个 GCD。超过预计时点后恢复常规优先级，触发时限和兽魂溢出优先处理。
- 宿主的「自动减伤」统一控制按自身血量触发的自保（含危急时的死斗）、指向自己的坦克死刑减伤，以及副本 AoE 团减。团减优先使用能覆盖施法者的雪仇，其次使用摆脱。副本专用减伤轴可手动配置。
- 倒计时飞斧开怪和双数分钟爆发力量药默认关闭。飞斧在宿主预拉窗口的最后 500 毫秒内提交。力量药取宿主为力量属性配置的物品，在首轮或双数分钟的原初解放中使用。
- 战斗中自动开启守护和远距离突进默认关闭。

动作、威力和状态核对国服游戏数据与[官方职业指南](https://na.finalfantasyxiv.com/jobguide/warrior/)。开场和资源优先级参考 The Balance 的[开场指南](https://www.thebalanceffxiv.com/jobs/tanks/warrior/openers/)、[基础指南](https://www.thebalanceffxiv.com/jobs/tanks/warrior/basic-guide/)和[进阶指南](https://www.thebalanceffxiv.com/jobs/tanks/warrior/intermediate-guide/)。兽魂在时间轴 `jobGauge` 中使用 `beast` 字段。

Debug 和 Release 包分别生成在 `Output/<配置>/ACR/WarriorAI/`。目录含 `WarriorAI.dll` 和 `WarriorAI.jobpack.dll`，由对应配置的宿主加载。离线验证可通过 `WarriorCombatRunTests` 运行。
