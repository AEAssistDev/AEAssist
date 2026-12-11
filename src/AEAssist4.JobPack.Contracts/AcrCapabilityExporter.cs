using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

/// <summary>
/// ACR 能力清单导出器：从 <see cref="RotationInfo"/>、<see cref="Rotation"/> 与可选职业包 <see cref="IJobPack"/>
/// 提取动作键、设置变更键（含框架爆发开关）、命名命令、热键、命名事实与量谱字段。
/// </summary>
public static class AcrCapabilityExporter
{
    /// <summary>导出给定循环与可选职业包的完整能力清单。</summary>
    public static AcrCapabilityManifest FromRotation(
        RotationInfo info,
        Rotation rotation,
        IJobPack? jobPack = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);

        if (jobPack is null)
            return AcrCapabilityManifest.FromRotation(info, rotation);

        var fields = CollectGaugeFields(jobPack);
        return AcrCapabilityManifest.FromRotation(info, rotation, fields);
    }

    /// <summary>从已冻结的循环与可选职业包导出完整能力清单。</summary>
    public static AcrCapabilityManifest FromFrozenRotation(
        RotationInfo info,
        FrozenRotation rotation,
        IJobPack? jobPack = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);

        if (jobPack is null)
            return AcrCapabilityManifest.FromFrozenRotation(info, rotation);

        var fields = CollectGaugeFields(jobPack);
        return AcrCapabilityManifest.FromFrozenRotation(info, rotation, fields);
    }

    /// <summary>导出给定循环与可选职业包的编译期时间轴 API 文档。</summary>
    public static AcrTimelineApiDocument ApiDocumentFromRotation(
        PackageId packageId,
        RotationInfo info,
        Rotation rotation,
        IJobPack? jobPack = null,
        int contractVersion = CombatRoutineContractVersion.Current)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);

        if (jobPack is null)
            return AcrTimelineApiDocument.FromRotation(packageId, info, rotation, contractVersion: contractVersion);

        var fields = CollectGaugeFields(jobPack);
        return AcrTimelineApiDocument.FromRotation(packageId, info, rotation, fields, contractVersion);
    }

    /// <summary>从已冻结的循环与可选职业包导出编译期时间轴 API 文档。</summary>
    public static AcrTimelineApiDocument ApiDocumentFromFrozenRotation(
        PackageId packageId,
        RotationInfo info,
        FrozenRotation rotation,
        IJobPack? jobPack = null,
        int contractVersion = CombatRoutineContractVersion.Current)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);

        if (jobPack is null)
            return AcrTimelineApiDocument.FromFrozenRotation(packageId, info, rotation, contractVersion: contractVersion);

        var fields = CollectGaugeFields(jobPack);
        return AcrTimelineApiDocument.FromFrozenRotation(packageId, info, rotation, fields, contractVersion);
    }

    private static string[] CollectGaugeFields(IJobPack jobPack)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in jobPack.Client.TimelineGaugeFields)
        {
            if (!string.IsNullOrWhiteSpace(field))
                set.Add(field);
        }

        foreach (var bound in jobPack.Client.GaugeBounds)
        {
            if (!string.IsNullOrWhiteSpace(bound.Field))
                set.Add(bound.Field);
        }

        foreach (var custom in jobPack.World.CustomGaugeFields)
        {
            if (!string.IsNullOrWhiteSpace(custom.Name))
                set.Add(custom.Name);
        }

        return set.ToArray();
    }
}
