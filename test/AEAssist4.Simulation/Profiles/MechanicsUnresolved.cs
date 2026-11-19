namespace AEAssist4.Simulation;

/// <summary>
/// 一条还没确认的机制。进这份清单的不是"以后再说"，而是"当前模拟器按某个默认值在跑，但这个默认值
/// 没有被真机证实"——所以它必须带上"现在按什么在跑"和"用哪条 probe 去问"。
/// <para>
/// 清单非空的 profile 一律 `deployable=false`（见 `AEAssist4.CombatRoutine.Training.Profiles.MechanicsProfileManifest`）：
/// 未确认项不能静默地变成生产口径。
/// </para>
/// </summary>
/// <param name="Id">稳定的机读 id（kebab-case），测试与报告按它点名。</param>
/// <param name="Question">要回答的问题（一句话，能被一条 probe 回答）。</param>
/// <param name="CurrentDefault">模拟器今天按什么在跑；没有实现就写 `not modeled`。</param>
/// <param name="Probe">回答它需要的 WORLD 行/实验；不可探测的写 `none` 并说明原因。</param>
public sealed record MechanicsUnresolved(string Id, string Question, string CurrentDefault, string Probe);
