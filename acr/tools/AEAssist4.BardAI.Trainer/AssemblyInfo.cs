using System.Runtime.CompilerServices;

// 测试程序集直接驱动两个 internal 接缝：CliOptions.Parse（命令行解析链）与 BardEpisodeRunner.ToTimeline，
// 并直接序列化报告对象（逐字节确定性与 schema 断言）。只放行测试程序集，生产可见面不变。
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")]
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.Fidelity")]
