using System.Runtime.CompilerServices;

// 包内的规划类型（起手期望、歌价值、切歌门）不进 ACR 的公开面，但跨层门禁要直接测它们：
// 只给测试工程开一扇窗，宿主与其它包看不到。
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.Tests")]
