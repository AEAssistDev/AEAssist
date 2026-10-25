namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// A7 门的一行输入：一个场景的 KPI 报告 + 这一场是否关了 DoT（<c>dot-locked</c>）。
/// 纯值：不读世界、不读文件；<see cref="BardKpiGate"/> 只吃这些。
/// </summary>
/// <param name="Name">场景名（与阈值文件的 <c>fights[].fight</c> 同名才比）。</param>
/// <param name="Report">这一场的 KPI 报告（<see cref="BardKpiCalculator"/> 的产物）。</param>
/// <param name="DotBlocked">这一场是否被控制关掉 DoT（关掉时 <c>dot-uptime</c> 硬项不判）。</param>
internal readonly record struct BardKpiGateScenario(
    string Name,
    BardKpiReport Report,
    bool DotBlocked);
