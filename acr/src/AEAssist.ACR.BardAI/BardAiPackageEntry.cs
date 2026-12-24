using AEAssist.ACR.BardAI.Core;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.BardAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 诗人/弓箭手 ACR 包入口：诗人覆盖 1–100 级，弓箭手覆盖 1–30 级；控制状态保存在包入口实例上，
/// 确保 rotation 重建后玩家按下的限时开关仍然有效。
/// </summary>
public sealed class BardAiPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private readonly BardControl _control = new();
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.BardAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(
            new RotationId(BardAiRotationEntry.RotationId),
            "AI Bard",
            "AEAssist4",
            [JobId.Bard],
            MinLevel: 1,
            MaxLevel: 100),
        new(
            new RotationId("ai.arc"),
            "Archer",
            "AEAssist4",
            [JobId.Archer],
            MinLevel: 1,
            MaxLevel: 30)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value == "ai.arc")
            return new BardAiRotationEntry().Create(_control, _host, JobId.Archer, 30);
        if (rotationId.Value != BardAiRotationEntry.RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        return new BardAiRotationEntry().Create(_control, _host);
    }

    /// <summary>会话启动：保存宿主门面用于热键聊天提示与时间轴读取。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：释放宿主门面引用。</summary>
    public void Stop() => _host = null;
}
