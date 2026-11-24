using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 量谱：`SimulatedCombatWorld` 的这一部分——它自己不认任何职业。
//
// 这里只做三件事：把载荷交给当前职业的模型、把效果/计时转给模型、把模型包好的载荷交出去。
// 这份文件不按职业分支：活动歌、灵魂之声、诗心、那两个钳位、歌到期就结束歌——全部在职业包的
// 量谱模型里。加一个新职业不改这个文件，只加一个包。
//
// 两个刻意的空档，都有既有理由：
//   * 没有注册模型的职业 = 空量谱。效果静默跳过、字段读不到、条件判不满足——与"量谱结构不在"
//     同义，不是错误。
//   * 非活跃职业的槽位一律清空。`GetPayload` 交出去的是"恰好一个槽位非空"的载荷，这是契约的
//     要求，发布器有断言（`CombatFramePublisher.SlotFilledForKind` / `SingleSlot`；不合法时只丢量谱
//     分区、帧照发，但世界本来就不该产出会被自己丢掉的载荷）。
public sealed partial class SimulatedCombatWorld
{
    // 当前职业的模型。它同时是"当前量谱是谁的"这个问题的答案——`null` 表示没有模型管得着这份载荷
    // （未注册的职业、或空量谱），这时世界只当中转站，原样存原样取。
    //
    // 构造器里就要摆上一份：`new SimulatedCombatWorld()` 之后就得有一份可用的量谱（`Reset` 之前
    // 也有人发布帧），只在 `Reset` 里初始化会让构造出来的世界拿着"Kind = 默认职业但槽位是 null"的
    // 载荷，而那份载荷会被发布器的槽位断言判为非法——整帧发不出去。
    //
    // 默认量谱按**当前玩家的职业**查包：有包就是它的初始资源；没注册包（宿主纯机制测试）
    // 就是空量谱（`null`），效果静默跳过、字段读不到。
    private JobGaugeModel? _gaugeModel;

    // 没有模型管得着时原样保存的载荷（未注册职业的量谱：世界不解释它，只负责搬运）。
    private JobGaugePayload _unmanagedGauge;

    // 字段初始化器读不到 `_player`（它也是字段初始化器），所以默认量谱放在构造器里：
    // 到那时所有字段初始化器都已跑完，`_player` 一定是默认玩家。
    public SimulatedCombatWorld() => ResetGaugeModel(CreateDefaultGaugeModel());

    // `Reset` 与构造器用同一个默认：按当前玩家职业查注册表，没包就是空量谱。
    private JobGaugeModel? CreateDefaultGaugeModel() =>
        JobPackRegistry.For(_player.Job)?.World.CreateGaugeModel();

    /// <summary>
    /// setup：装一份量谱。载荷的 <see cref="JobGaugeKind"/> 决定它归哪个职业的模型管；
    /// 没有注册模型的职业原样存下来（世界不解释它），于是"模拟器举着别的职业的量谱"这件事照旧成立。
    /// </summary>
    public void SetGauge(JobGaugePayload gauge)
    {
        _gaugeModel = JobPackRegistry.ForGauge(gauge.Kind)?.World.CreateGaugeModel();
        if (_gaugeModel is null)
        {
            _unmanagedGauge = gauge;
            RefreshGaugeEvents();
            return;
        }

        _gaugeModel.SetPayload(gauge);
        RefreshGaugeEvents();
    }

    // 测试与面板要读的那一份。模型在时由模型包（恰好一个槽位非空），不在时原样还回去。
    private JobGaugePayload CurrentGauge => _gaugeModel?.GetPayload() ?? _unmanagedGauge;

    // 换个模型（`Reset` 与 `SetGauge` 用它）。换的时候把旧模型里那份量谱丢掉——同一时刻只有一个
    // 职业的量谱是"当前的"，留着旧的就是同一批事实两个出处。
    private void ResetGaugeModel(JobGaugeModel? model)
    {
        _gaugeModel = model;
        _unmanagedGauge = default;
    }

    // 死亡把量谱打回空：模型自己定义的资源全部归零。不是换成 `CreateDefault()`——
    // 那是训练跑道的初始资源（包里声明的那份），不是死亡后的空量谱。
    private void ResetGaugeToStart()
    {
        _gaugeModel?.ResetToEmpty();
    }

    /// <summary>
    /// 读一个量谱字段；读不到（没模型、字段不属于这个职业）返回 false，由条件判定判"不满足"。
    /// 中立的读口：世界只回答"这个字段是多少"，字段名与取值域的解释归调用侧（例如 ACR 侧把
    /// `ActiveSong` 的数值当 `BardSong` 用）。
    /// </summary>
    public bool TryReadGaugeField(SimulatedGaugeFieldId field, out int value)
    {
        if (_gaugeModel is null)
        {
            value = 0;
            return false;
        }

        return _gaugeModel.TryReadField(field, out value);
    }

    // 从一份指定载荷里读字段（条件与威力表用）：查载荷那个职业的包，由包读自己的槽位。
    // 不碰任何模型实例——并行的世界只该读自己那份载荷。没包/字段不属于那个职业都返回 false。
    private static bool TryReadGaugeFieldOf(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        if (JobPackRegistry.ForGauge(gauge.Kind) is not { } pack)
        {
            value = 0;
            return false;
        }

        return pack.World.TryReadGaugeField(gauge, field, out value);
    }

    /// <summary>照着一条效果改量谱。没有模型时静默跳过（效果是内容，量谱结构不在）。</summary>
    private void ApplyGaugeEffect(in SimulatedGaugeEffect effect)
    {
        if (_gaugeModel is not { } model)
            return;
        model.Apply(effect);
        // 动作触发的即时复唱效果不能滞留到下一次 Advance（例如九天连箭的贤者诗心）。
        while (model.TryTakeRecastAdvance(out var recastGroup, out var advanceMs))
            AdvanceRecastGroup(recastGroup, advanceMs);
        // 换歌/打药可能改掉下一跳诗心判定与歌结束的时刻：重排量谱边界。
        RefreshGaugeEvents();
    }

    /// <summary>让会到期的量谱字段递减。模型说它的量谱不随时间变时不做任何事。</summary>
    /// <param name="deltaMs">这一段推进的毫秒数。</param>
    /// <param name="nowMs">推进之后的世界时钟读数：随机判定的语义键要落在绝对时刻上。</param>
    private void AdvanceGauge(long deltaMs, long nowMs)
    {
        if (_gaugeModel is not { TimeScope: GaugeTimeScope.Timers } model || !CanAdvanceGauge(model))
            return;

        model.AdvanceTime(deltaMs, nowMs, ProcSeed, _procScript);
        // 量谱模型只说"该把某个复唱组往前推多少"，复唱表在世界手里——这里取走并施加。
        while (model.TryTakeRecastAdvance(out var recastGroup, out var advanceMs))
            AdvanceRecastGroup(recastGroup, advanceMs);
        RefreshGaugeEvents();
    }

    private bool CanAdvanceGauge(JobGaugeModel model) =>
        EffectivePlayerLevel >= model.MinimumTimerLevel && (!model.TimersRequireCombat || (IsInCombat && !IsPlayerDead));

    // ── 量谱的标量读数（驱动器与面板用）────────────────────────────
    //
    // 它们是模型的转发，不是世界自己读槽位：世界不知道"SoulVoice"是哪个字段，也不该知道。
    // 名字保留成既有那两个，是因为驱动（`CombatRunCheck`）与测试用的是这两个词；
    // 换个职业跑时，驱动那一侧要跟着换读数，而世界这一侧只是把同一个问题的答案转出去。
    // 活动歌没有专属属性：读它走中立的 `TryReadGaugeField(SimulatedGaugeFieldId.ActiveSong, …)`，
    // 枚举解释留在调用侧（ACR 侧 helper 仍叫 `ReadActiveSong`）。

    /// <summary>当前灵魂之声；读不到时报 0。</summary>
    public byte SoulVoice =>
        TryReadGaugeField(SimulatedGaugeFieldId.SoulVoice, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>当前诗心层数；读不到时报 0。</summary>
    public byte Repertoire =>
        TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>
    /// 歌生效以来「每 3 秒一次」的资源判定了几次；换歌/死亡归零。对应真机探针的 `WORLD songProc.checkIndex`，
    /// 证据等级待探针。
    /// 这是模拟侧探针量，不是宿主契约；不进 `CombatFrame`。
    /// </summary>
    public int SongProcCount => _gaugeModel?.SongProcCount ?? 0;

    // ── Army's Muse / Army's Ethos 的四个只读读数 ─────────────────────────────
    //
    // 形状与上面那四个完全一样：世界不认识"军神的加护"，只把同一个问题的答案从模型转出去。
    // 这四个量从前没有任何读取口，于是推演侧算出来的 Muse/Ethos 无法与世界对账，
    // 两边"看起来一致"只是因为没人比。
    //
    // 只读：没有对应的方法能改它们。改它们的唯一路径仍是 `Advance`/`Apply` → 职业包量谱模型
    // 的私有写入点（换歌那一刻、军神自然到期那一刻、计时递减），也就是说这四条路读不到也写不进。

    /// <summary>Army's Muse 的层数（0..4）；读不到时报 0。</summary>
    public byte MuseStacks =>
        TryReadGaugeField(SimulatedGaugeFieldId.MuseStacks, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>Army's Muse 的剩余毫秒（0 = 没有）；读不到时报 0。</summary>
    public long MuseRemainingMs =>
        TryReadGaugeField(SimulatedGaugeFieldId.MuseRemainingMs, out var value) ? Math.Max(0, value) : 0L;

    /// <summary>Army's Ethos 存下来的层数（0..4）；读不到时报 0。</summary>
    public byte EthosStacks =>
        TryReadGaugeField(SimulatedGaugeFieldId.EthosStacks, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>Army's Ethos 的剩余毫秒（0 = 没有）；读不到时报 0。</summary>
    public long EthosRemainingMs =>
        TryReadGaugeField(SimulatedGaugeFieldId.EthosRemainingMs, out var value) ? Math.Max(0, value) : 0L;
}
