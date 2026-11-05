namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>一轮 DAgger 的标签参数：每份 parse 的切点上限、CRN 续跑种子数 M、ε 百分比。</summary>
/// <param name="StatesPerParse">每份探索轨迹的切点上限（与 P2-b 一致，300）。</param>
/// <param name="Seeds">每候选的 CRN 续跑种子数 M。</param>
/// <param name="EpsilonPercent">探索 ε 的整百分比。</param>
public sealed record LearnedDaggerRoundOptions(int StatesPerParse, int Seeds, int EpsilonPercent);
