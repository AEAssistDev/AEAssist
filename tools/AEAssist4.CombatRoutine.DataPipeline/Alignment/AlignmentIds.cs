namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 对齐读数使用的 id 与常量，全部来自当前 <see cref="JobProfile"/>。
/// 技能 guid = 动作 id；buff/DoT guid = 1_000_000 + 状态 id。
/// </summary>
public static class AlignmentIds
{
    private static readonly JobProfile Profile = JobProfile.Current;

    /// <summary>军神的加护。</summary>
    public static readonly uint Muse = Profile.Statuses.Muse;

    /// <summary>军神歌。</summary>
    public static readonly uint ArmysPaeon = Profile.Statuses.ArmysPaeon;

    /// <summary>贤者的叙事谣。</summary>
    public static readonly uint MagesBallad = Profile.Statuses.MagesBallad;

    /// <summary>猛者强击。</summary>
    public static readonly uint RagingStrikes = Profile.Statuses.RagingStrikes;

    /// <summary>光明神。</summary>
    public static readonly uint RadiantFinale = Profile.Statuses.RadiantFinale;

    /// <summary>战斗连祷。</summary>
    public static readonly uint BattleLitany = Profile.Statuses.BattleLitany;

    /// <summary>义结金兰。</summary>
    public static readonly uint Brotherhood = Profile.Statuses.Brotherhood;

    /// <summary>强化药。</summary>
    public static readonly uint Potion = Profile.Statuses.Potion;

    /// <summary>烈毒咬 DoT。</summary>
    public static readonly uint CausticBiteDot = Profile.Statuses.CausticBiteDot;

    /// <summary>狂风蚀箭 DoT。</summary>
    public static readonly uint StormbiteDot = Profile.Statuses.StormbiteDot;

    /// <summary>烈毒咬箭。</summary>
    public static readonly uint CausticBiteCast = Profile.Actions.CausticBite;

    /// <summary>狂风蚀箭。</summary>
    public static readonly uint StormbiteCast = Profile.Actions.Stormbite;

    /// <summary>伶牙俐齿。</summary>
    public static readonly uint IronJawsCast = Profile.Actions.IronJaws;

    /// <summary>DoT 时长。</summary>
    public static readonly long DotDurationMs = Profile.Timing.DotDurationMs;

    /// <summary>全局 DoT 跳伤周期。</summary>
    public static readonly long GlobalTickMs = Profile.Timing.GlobalTickMs;

    /// <summary>跳伤相位容差。</summary>
    public static readonly long TickToleranceMs = Profile.Thresholds.TickToleranceMs;

    /// <summary>GCD 名义复唱。</summary>
    public static readonly long GcdNominalMs = Profile.Timing.GcdNominalMs;

    /// <summary>每组最少样本数。</summary>
    public static readonly int MinSamples = Profile.Thresholds.MinSamples;

    /// <summary>是否为两条 DoT 的 guid。</summary>
    public static bool IsDot(uint guid) => guid == CausticBiteDot || guid == StormbiteDot;
}
