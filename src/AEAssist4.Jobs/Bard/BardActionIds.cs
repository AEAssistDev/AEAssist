namespace AEAssist4.Jobs.Bard;

/// <summary>诗人全部动作的规范/等级形态 ID 唯一事实源（1-100 级含低级替换形态与通用职能技）。</summary>
public static class BardActionIds
{
    // ── 低级替换前形态 ──────────────────────────────────────────────

    /// <summary>强力射击（76 级升级为爆发射击）。</summary>
    public const uint HeavyShot = 97;

    /// <summary>直线射击（70 级升级为辉煌箭）。</summary>
    public const uint StraightShot = 98;

    /// <summary>毒咬箭（64 级升级为烈毒咬箭）。</summary>
    public const uint VenomousBite = 100;

    /// <summary>连珠箭（82 级升级为百首龙牙箭）。</summary>
    public const uint QuickNock = 106;

    /// <summary>失血箭（92 级升级为碎心箭）。</summary>
    public const uint Bloodletter = 110;

    /// <summary>风蚀箭（64 级升级为狂风蚀箭）。</summary>
    public const uint Windbite = 113;

    /// <summary>广域齐射（72 级升级为影噬箭）。</summary>
    public const uint WideVolley = 36_974;

    // ── 满级 GCD 动作 ──────────────────────────────────────────────

    /// <summary>爆发射击。</summary>
    public const uint BurstShot = 16_495;

    /// <summary>辉煌箭。</summary>
    public const uint RefulgentArrow = 7_409;

    /// <summary>烈毒咬箭。</summary>
    public const uint CausticBite = 7_406;

    /// <summary>狂风蚀箭。</summary>
    public const uint Stormbite = 7_407;

    /// <summary>伶牙俐齿。</summary>
    public const uint IronJaws = 3_560;

    /// <summary>绝峰箭。</summary>
    public const uint ApexArrow = 16_496;

    /// <summary>爆裂箭。</summary>
    public const uint BlastArrow = 25_784;

    /// <summary>共鸣箭。</summary>
    public const uint ResonantArrow = 36_976;

    /// <summary>返场余音。</summary>
    public const uint RadiantEncore = 36_977;

    /// <summary>百首龙牙箭。</summary>
    public const uint Ladonsbite = 25_783;

    /// <summary>影噬箭。</summary>
    public const uint Shadowbite = 16_494;

    // ── oGCD 与职能技 ──────────────────────────────────────────────

    /// <summary>猛者强击。</summary>
    public const uint RagingStrikes = 101;

    /// <summary>纷乱箭。</summary>
    public const uint Barrage = 107;

    /// <summary>后跃射击。</summary>
    public const uint RepellingShot = 112;

    /// <summary>贤者的叙事谣。</summary>
    public const uint MagesBallad = 114;

    /// <summary>军神的赞美歌。</summary>
    public const uint ArmysPaeon = 116;

    /// <summary>死亡箭雨。</summary>
    public const uint RainOfDeath = 117;

    /// <summary>战斗之声。</summary>
    public const uint BattleVoice = 118;

    /// <summary>九天连箭。</summary>
    public const uint EmpyrealArrow = 3_558;

    /// <summary>放浪神的小步舞曲。</summary>
    public const uint WanderersMinuet = 3_559;

    /// <summary>光阴神的礼赞凯歌。</summary>
    public const uint WardensPaean = 3_561;

    /// <summary>侧风诱导箭。</summary>
    public const uint Sidewinder = 3_562;

    /// <summary>完美音调。</summary>
    public const uint PitchPerfect = 7_404;

    /// <summary>行吟。</summary>
    public const uint Troubadour = 7_405;

    /// <summary>大地神的抒情恋歌。</summary>
    public const uint NaturesMinne = 7_408;

    /// <summary>内丹。</summary>
    public const uint SecondWind = 7_541;

    /// <summary>亲疏自行。</summary>
    public const uint ArmsLength = 7_548;

    /// <summary>伤头。</summary>
    public const uint HeadGraze = 7_551;

    /// <summary>伤脚。</summary>
    public const uint FootGraze = 7_553;

    /// <summary>伤腿。</summary>
    public const uint LegGraze = 7_554;

    /// <summary>速行。</summary>
    public const uint Peloton = 7_557;

    /// <summary>光明神的最终乐章。</summary>
    public const uint RadiantFinale = 25_785;

    /// <summary>碎心箭。</summary>
    public const uint HeartbreakShot = 36_975;
}
