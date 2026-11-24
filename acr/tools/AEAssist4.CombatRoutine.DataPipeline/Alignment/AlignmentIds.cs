namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>对齐读数使用的 id 与常量，全部来自当前 <see cref="JobProfile"/>；技能 guid = 动作 id，buff/DoT guid = 1_000_000 + 状态 id。</summary>
public static class AlignmentIds
{
    private static readonly JobProfile Profile = JobProfile.Current;

    public static readonly uint Muse = Profile.Statuses.Muse; // 军神的加护
    public static readonly uint ArmysPaeon = Profile.Statuses.ArmysPaeon; // 军神歌
    public static readonly uint MagesBallad = Profile.Statuses.MagesBallad; // 贤者的叙事谣
    public static readonly uint RagingStrikes = Profile.Statuses.RagingStrikes; // 猛者强击
    public static readonly uint RadiantFinale = Profile.Statuses.RadiantFinale; // 光明神
    public static readonly uint BattleLitany = Profile.Statuses.BattleLitany; // 战斗连祷
    public static readonly uint Brotherhood = Profile.Statuses.Brotherhood; // 义结金兰
    public static readonly uint Potion = Profile.Statuses.Potion; // 强化药
    public static readonly uint CausticBiteDot = Profile.Statuses.CausticBiteDot; // 烈毒咬 DoT
    public static readonly uint StormbiteDot = Profile.Statuses.StormbiteDot; // 狂风蚀箭 DoT

    public static readonly uint CausticBiteCast = Profile.Actions.CausticBite; // 烈毒咬箭
    public static readonly uint StormbiteCast = Profile.Actions.Stormbite; // 狂风蚀箭
    public static readonly uint IronJawsCast = Profile.Actions.IronJaws; // 伶牙俐齿

    public static readonly long DotDurationMs = Profile.Timing.DotDurationMs; // DoT 时长
    public static readonly long GlobalTickMs = Profile.Timing.GlobalTickMs; // 全局 DoT 跳伤周期
    public static readonly long TickToleranceMs = Profile.Thresholds.TickToleranceMs; // 跳伤相位容差
    public static readonly long GcdNominalMs = Profile.Timing.GcdNominalMs; // GCD 名义复唱
    public static readonly int MinSamples = Profile.Thresholds.MinSamples; // 每组最少样本数

    /// <summary>是否为两条 DoT 的 guid。</summary>
    public static bool IsDot(uint guid) => guid == CausticBiteDot || guid == StormbiteDot;
}
