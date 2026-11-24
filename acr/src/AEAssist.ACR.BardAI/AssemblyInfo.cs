using System.Runtime.CompilerServices;

// 包内规划类型不进 ACR 公开面，只给测试工程与训练器开窗。
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")]

// 训练器要把 `--opener=` 的 plan key 翻成拍点（`BardOpenerExpectation.For`），不能自抄一份映射。
[assembly: InternalsVisibleTo("AEAssist4.BardAI.Trainer")]
