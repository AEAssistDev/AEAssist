namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 一份应对轴：**角色行为**的纯值——爆发出窗、歌轴、窗头槽位、绝峰箭/碎心箭暂缓、DoT 相位禁刷与两个容差。
///
/// <para>
/// 与 <see cref="TimelineSchedule"/> 的分工是一条判据：**换个队伍、换个打法会不会变**。
/// 会变的是应对轴，不变的是副本轴。爆发窗口取决于队伍增益与自己什么时候唱歌，所以它在应对轴里；
/// 副本轴只留 Boss 与怪物的事实（长度、窗口、目标表、DoT 单位黑名单、阶段）。
/// </para>
/// <para>
/// <see cref="ScheduleHash"/> 把这份应对轴绑到一份具体的副本轴上：哈希不等就拒绝加载，
/// 免得"改了副本轴、应对轴还按老节奏开爆发"这种静默错配。
/// </para>
/// </summary>
public sealed class BardResponse
{
    /// <summary>构造一份应对轴；列表会被复制，调用方之后改自己的列表不影响这里。</summary>
    public BardResponse(
        int schemaVersion,
        string fightId,
        string scheduleHash,
        long lengthMs,
        IReadOnlyList<BardResponseWindow> burstWindows,
        IReadOnlyList<BardResponseSongStep> songAxis,
        IReadOnlyList<BardResponseBurstHeadStep> burstHead,
        BardResponseApexHold? apexHold,
        IReadOnlyList<int> burstHeadHold,
        IReadOnlyList<BardResponseDotBlackout> dotPhaseBlacklist,
        BardResponseParameters parameters,
        BardResponseSolver solver)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lengthMs);
        ArgumentNullException.ThrowIfNull(burstWindows);
        ArgumentNullException.ThrowIfNull(songAxis);
        ArgumentNullException.ThrowIfNull(burstHead);
        ArgumentNullException.ThrowIfNull(burstHeadHold);
        ArgumentNullException.ThrowIfNull(dotPhaseBlacklist);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(solver);

        SchemaVersion = schemaVersion;
        FightId = fightId;
        ScheduleHash = scheduleHash;
        LengthMs = lengthMs;
        BurstWindows = burstWindows.ToArray();
        SongAxis = songAxis.ToArray();
        BurstHead = burstHead.ToArray();
        ApexHold = apexHold;
        BurstHeadHold = burstHeadHold.ToArray();
        DotPhaseBlacklist = dotPhaseBlacklist.ToArray();
        Parameters = parameters;
        Solver = solver;
    }

    /// <summary>契约版本；只认 <see cref="BardResponseReader.SchemaVersion"/>。</summary>
    public int SchemaVersion { get; }

    /// <summary>对应的副本轴 id；只用于索引，不参与任何判据。</summary>
    public string FightId { get; }

    /// <summary>对应副本轴的内容哈希（见 <see cref="BardResponseHash"/>）。</summary>
    public string ScheduleHash { get; }

    /// <summary>战斗总长；与副本轴不一致时按不匹配处理。</summary>
    public long LengthMs { get; }

    /// <summary>自主求解出的爆发出窗（升序、互不重叠，全在 <see cref="LengthMs"/> 内）。</summary>
    public IReadOnlyList<BardResponseWindow> BurstWindows { get; }

    /// <summary>歌轴顺序与切歌提前量。</summary>
    public IReadOnlyList<BardResponseSongStep> SongAxis { get; }

    /// <summary>窗头槽位：谁排在爆发窗的第一格。</summary>
    public IReadOnlyList<BardResponseBurstHeadStep> BurstHead { get; }

    /// <summary>绝峰箭暂缓门槛；null = 不暂缓。</summary>
    public BardResponseApexHold? ApexHold { get; }

    /// <summary>窗头未交齐前扣住的动作 id。</summary>
    public IReadOnlyList<int> BurstHeadHold { get; }

    /// <summary>DoT 相位禁刷（时间维度）；与副本轴的**单位**黑名单不是一回事。</summary>
    public IReadOnlyList<BardResponseDotBlackout> DotPhaseBlacklist { get; }

    /// <summary>两个容差参数。</summary>
    public BardResponseParameters Parameters { get; }

    /// <summary>求解器自述：谁解的、什么时候、花了多少预算、用了哪几集。</summary>
    public BardResponseSolver Solver { get; }
}

/// <summary>应对轴里的一段爆发出窗。</summary>
/// <param name="StartMs">窗起点。</param>
/// <param name="EndMs">窗终点（不含）。</param>
public readonly record struct BardResponseWindow(long StartMs, long EndMs);

/// <summary>应对轴里的一步歌轴：唱哪首、提前多少毫秒切。</summary>
/// <param name="Song">歌名（`mages-ballad` / `armys-paeon` / `wanderers-minuet`）。</param>
/// <param name="CutLeadMs">切歌提前量。</param>
public readonly record struct BardResponseSongStep(string Song, int CutLeadMs);

/// <summary>应对轴里的一步窗头槽位。</summary>
/// <param name="Action">动作名。</param>
/// <param name="GcdOffset">排在窗头第几格（0 = 第一格）。</param>
/// <param name="GcdOffsetWhenHeadUnweavable">窗头无法织入时退到的格位；null = 不退。</param>
public readonly record struct BardResponseBurstHeadStep(string Action, int GcdOffset, int? GcdOffsetWhenHeadUnweavable);

/// <summary>绝峰箭暂缓门槛。</summary>
/// <param name="RagingRemainingAtLeastMs">猛者剩余至少这么多才交。</param>
/// <param name="RagingCooldownBelowMs">猛者冷却低于这么多才等。</param>
/// <param name="RagingRemainingAtLeastMsWhenHeadUnweavable">窗头无法织入时的退让门槛；null = 不退。</param>
/// <param name="RagingCooldownBelowMsWhenHeadUnweavable">同上，冷却侧；null = 不退。</param>
public readonly record struct BardResponseApexHold(
    long RagingRemainingAtLeastMs,
    long RagingCooldownBelowMs,
    long? RagingRemainingAtLeastMsWhenHeadUnweavable = null,
    long? RagingCooldownBelowMsWhenHeadUnweavable = null);

/// <summary>应对轴里的一段时间禁刷（DoT 相位维度）。</summary>
/// <param name="StartMs">禁刷起点。</param>
/// <param name="EndMs">禁刷终点（不含）。</param>
/// <param name="Reason">为什么禁刷；人读，不参与判据。</param>
public readonly record struct BardResponseDotBlackout(long StartMs, long EndMs, string Reason);

/// <summary>两个容差参数。</summary>
/// <param name="SongCutWeaveLeadMs">换歌允许织入的提前量。</param>
/// <param name="BurstStepSkipGraceMs">窗内某步过期多少毫秒仍算这一轮。</param>
public readonly record struct BardResponseParameters(int SongCutWeaveLeadMs, int BurstStepSkipGraceMs);

/// <summary>求解器自述。</summary>
/// <param name="Name">求解器名（如 `bard-response-solve-v1`）。</param>
/// <param name="GeneratedOn">生成日期（`yyyy-MM-dd`，不读墙钟）。</param>
/// <param name="Budget">允许的候选评估次数。</param>
/// <param name="FitSet">选优用的数据集。</param>
/// <param name="SelectSet">确认用的数据集。</param>
/// <param name="VerifySet">只读核对的数据集。</param>
public readonly record struct BardResponseSolver(
    string Name,
    string GeneratedOn,
    int Budget,
    string FitSet,
    string SelectSet,
    string VerifySet);
