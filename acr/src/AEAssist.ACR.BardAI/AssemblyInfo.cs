using System.Runtime.CompilerServices;

// 包内的规划类型（起手期望、歌价值、切歌门）不进 ACR 的公开面，但跨层门禁要直接测它们：
// 只给测试工程开一扇窗，宿主与其它包看不到。
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")]

// 训练器只读地消费同几个内部类型：`EpisodePolicyOptions` 要把 `--opener=` 的 plan key 翻成
// "双团辅落在第几拍"（`BardOpenerExpectation.For`），否则它只能自己抄一份映射，两份会分叉。
[assembly: InternalsVisibleTo("AEAssist4.BardAI.Trainer")]
