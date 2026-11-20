using System.Text.Json;

using AEAssist.ACR.BardAI.Policy;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一次排班解析的结果：用哪份排班、命中与否、为什么。
///
/// <para>
/// `Applied == false` 是**正常状态**（没有应对轴、哈希对不上、翻不成排班），此时
/// <see cref="Plan"/> 与 <see cref="Parameters"/> 是出厂默认；`Miss` 与 `Reason` 说明落空原因，
/// 报告与测试据此区分"没接"与"接错了"。
/// </para>
/// </summary>
/// <param name="Plan">生效的排班。</param>
/// <param name="Parameters">生效的两个排班容差。</param>
/// <param name="Applied">是否真的用了应对轴翻出来的那一份。</param>
/// <param name="Miss">store 的落空原因；`None` 表示 store 命中。</param>
/// <param name="Reason">翻排班失败的原因（`unknown action '...'` 这类）；null = 没有额外原因。</param>
public readonly record struct ResponsePlanResolution(
    SchedulePlan Plan,
    BardPolicyParameters Parameters,
    bool Applied,
    BardResponseMiss Miss,
    string? Reason)
{
    /// <summary>出厂缺省：`SchedulePlan.Default` + `BardPolicyParameters.Default`，不声称命中。</summary>
    public static ResponsePlanResolution Default { get; } = new(
        SchedulePlan.Default, BardPolicyParameters.Default, false, BardResponseMiss.NoResponse, null);
}

/// <summary>
/// 训练器侧的排班来源：与生产装配同一条 <see cref="BardResponseStore"/> 判据
/// （按**副本轴内容哈希**查，不按副本 id 查），缺省退回 <see cref="SchedulePlan.Default"/>。
///
/// <para>
/// 为什么必须与生产同一条判据：求解与验证要回答的是"这份应对轴在实战里会不会被用上"。
/// 训练器若自己按 id 找文件、或直接吃排班字面量，哈希对不上的那份在训练器里是冠军、
/// 在线上却退回出厂——读数就成了另一条路径的读数。
/// </para>
/// <para>
/// 传给 store 的必须是**副本轴本体**（schema 3、不含 `burstWindows`）：应对轴的哈希是在窗口
/// 摘出去之后算的，拿贴回窗口的完整时间轴去比会恒落 `HashMismatch`。
/// </para>
/// </summary>
public static class ResponsePlanSource
{
    /// <summary>用应对轴全文解析排班；没有应对轴或对不上都返回出厂默认。</summary>
    /// <param name="schedule">副本轴本体（不含爆发时段）；null = 没有轴，直接出厂默认。</param>
    /// <param name="responseJson">应对轴 JSON 全文；null = 这份轴没有应对轴。</param>
    /// <param name="origin">错误信息里的来源（文件路径或 `&lt;inline&gt;`）。</param>
    public static ResponsePlanResolution Resolve(TimelineSchedule? schedule, string? responseJson, string origin)
    {
        if (schedule is null || responseJson is null)
            return ResponsePlanResolution.Default;

        BardResponse response;
        try
        {
            using var document = JsonDocument.Parse(responseJson);
            response = BardResponseReader.Read(document.RootElement, origin);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Bard response {origin} is not valid JSON: {exception.Message}", exception);
        }

        var store = new BardResponseStore([response]);
        if (!store.TryResolve(schedule, out var resolved, out var miss))
            return new ResponsePlanResolution(SchedulePlan.Default, BardPolicyParameters.Default, false, miss, null);

        if (!BardResponseMapper.TryMap(resolved!, out var plan, out var parameters, out var reason))
            return new ResponsePlanResolution(SchedulePlan.Default, BardPolicyParameters.Default, false, miss, reason);

        return new ResponsePlanResolution(plan, parameters, true, BardResponseMiss.None, null);
    }
}
