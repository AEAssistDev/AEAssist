using System.Runtime.CompilerServices;

// 测试程序集要直接驱动两个 internal 接缝：`CliOptions.Parse`（命令行解析链，`Bard/ScheduleCliTests`）
// 与 `BardEpisodeRunner.ToTimeline`（世界时间轴 → 策略时间轴）。只放行测试程序集，生产可见面不变。
// B6 的保真度测试还要直接序列化报告对象（逐字节确定性与 schema 断言），所以同样放行。
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.Tests")]
[assembly: InternalsVisibleTo("AEAssist4.CombatRoutine.Fidelity")]
