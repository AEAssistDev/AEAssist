using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.HostTestKit;

// 合成钳位包：只提供"量谱字段上界 + 两个字段读数"，用来测宿主的"离谱读数只报不拦"。
//
// 上界 4 / 100 就是诗人那两个数曾经写死在宿主里的值。现在它们是包给的（`IJobClient.GaugeBounds`），
// 宿主不再认识 `Repertoire` / `SoulVoice` 这两个名字——所以测这条链路必须有一个包，本地不引 ACR。
// 它不注册进 `JobPackRegistry`：测试自己把它注入 `CombatFramePublisher` 的 resolver，
// 避免全局注册表在并行测试里互相覆盖。
public sealed class GaugeBoundsJobPack : IJobPack
{
    public string Id => "test-gauge-bounds";

    public JobId Job => JobId.Bard;

    public JobGaugeKind GaugeKind => JobGaugeKind.Bard;

    public string FactsHash => string.Empty;

    public IJobWorld World { get; } = new GaugeBoundsJobWorld();

    public IJobClient Client { get; } = new GaugeBoundsJobClient();
}

// 只回答两个量谱字段的读数；动作表沿用 `TestJobWorld`（这条链路不看动作）。
//
// 量谱模型必须与包自报的 `GaugeKind` 同种类：`JobPackCatalog` 装载时会校验
// `World.CreateGaugeModel().Kind == GaugeKind`，不自洽的包拒绝注册。继承来的
// `TestGaugeModel` 是 Monk 种，正好是"包说自己是诗人、造出来的却是僧量谱"的那种错配。
public sealed class GaugeBoundsJobWorld : TestJobWorld
{
    public override JobGaugeModel CreateGaugeModel() => new GaugeBoundsGaugeModel();

    public override bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        if (gauge.Bard is not { } bard)
            return false;

        switch (field)
        {
            case SimulatedGaugeFieldId.Repertoire:
                value = bard.Repertoire;
                return true;
            case SimulatedGaugeFieldId.SoulVoice:
                value = bard.SoulVoice;
                return true;
            default:
                return false;
        }
    }
}

// 字段名与读接口同名（`JobGaugeBound.Field` 按 `SimulatedGaugeFieldId` 解析），顺序即遍历顺序。
public sealed class GaugeBoundsJobClient : TestJobClient
{
    private static readonly JobGaugeBound[] Bounds =
    [
        new("Repertoire", 4),
        new("SoulVoice", 100)
    ];

    public override IReadOnlyList<JobGaugeBound> GaugeBounds => Bounds;
}

// 诗人种的空量谱：把载荷原样存下来、按两个诗人槽位回答字段。
// 只为了让"合成包的 Job/GaugeKind/模型"三者自洽，不模拟任何诗人规则。
public sealed class GaugeBoundsGaugeModel : JobGaugeModel
{
    private JobGaugePayload _payload = Empty;

    // 空量谱也要是合法载荷（恰好一个槽位非空），否则世界默认造出来的帧会被发布器判为非法而丢掉量谱分区。
    private static JobGaugePayload Empty => new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None));

    public override JobGaugeKind Kind => JobGaugeKind.Bard;

    public override void SetPayload(in JobGaugePayload payload) => _payload = payload;

    public override JobGaugePayload GetPayload() => _payload;

    public override void Apply(in SimulatedGaugeEffect effect)
    {
    }

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        if (_payload.Bard is not { } bard)
            return false;

        switch (field)
        {
            case SimulatedGaugeFieldId.Repertoire:
                value = bard.Repertoire;
                return true;
            case SimulatedGaugeFieldId.SoulVoice:
                value = bard.SoulVoice;
                return true;
            default:
                return false;
        }
    }

    public override JobGaugeModel Clone() => new GaugeBoundsGaugeModel { _payload = _payload };
}
