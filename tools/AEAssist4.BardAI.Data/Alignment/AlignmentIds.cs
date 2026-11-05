namespace AEAssist4.BardAI.Data.Alignment;

/// <summary>
/// 对齐读数用的 id 与常量。技能 guid = 动作 id；buff/DoT guid = 1_000_000 + 状态 id（与 `FactsDotClockAnalyzer` 同约定）。
/// 只 BCL，不引用世界；数值与 `BardStatusIds` / `BardJobFacts` 逐个对过（见 `LearnedFactAlignmentTests`）。
/// </summary>
public static class AlignmentIds
{
    /// <summary>军神的加护 Army's Muse（切歌发放，10 s）。</summary>
    public const uint Muse = 1_001_932;

    /// <summary>军神歌 2218。</summary>
    public const uint ArmysPaeon = 1_002_218;

    /// <summary>贤者的叙事谣 2217（伤害 ×1.01）。</summary>
    public const uint MagesBallad = 1_002_217;

    /// <summary>猛者强击（×1.15）。</summary>
    public const uint RagingStrikes = 1_000_125;

    /// <summary>光明神 2964（每层 +2%；层数不在 applybuff 事件里）。</summary>
    public const uint RadiantFinale = 1_002_964;

    /// <summary>战斗连祷（队友 buff，作分层控制）。</summary>
    public const uint BattleLitany = 1_000_786;

    /// <summary>义结金兰：攻击（队友 buff，作分层控制）。</summary>
    public const uint Brotherhood = 1_001_185;

    /// <summary>强化药（作分层控制）。</summary>
    public const uint Potion = 1_000_049;

    /// <summary>烈毒咬 DoT（状态 1200）。</summary>
    public const uint CausticBiteDot = 1_001_200;

    /// <summary>狂风蚀箭 DoT（状态 1201）。</summary>
    public const uint StormbiteDot = 1_001_201;

    /// <summary>烈毒咬箭（7406，施加 1200）。</summary>
    public const uint CausticBiteCast = 7_406;

    /// <summary>狂风蚀箭（7407，施加 1201）。</summary>
    public const uint StormbiteCast = 7_407;

    /// <summary>伶牙俐齿（3560，RefreshOnly）。</summary>
    public const uint IronJawsCast = 3_560;

    /// <summary>DoT 时长 45 s。</summary>
    public const long DotDurationMs = 45_000;

    /// <summary>全局 DoT 跳伤周期 3 s。</summary>
    public const long GlobalTickMs = 3_000;

    /// <summary>判定容差 ±50 ms（节拍抖动）。</summary>
    public const long TickToleranceMs = 50;

    /// <summary>GCD 复唱名义值 2500 ms（brief §1.1）。</summary>
    public const long GcdNominalMs = 2_500;

    /// <summary>每组最少样本数；不足则该组判"无法判定"。</summary>
    public const int MinSamples = 30;

    /// <summary>是否为两条 DoT 的 guid。</summary>
    public static bool IsDot(uint guid) => guid is CausticBiteDot or StormbiteDot;
}
