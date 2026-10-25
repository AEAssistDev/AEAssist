using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `data` 信封的公共拆解。**"报告不存在"必须与"报告里没有事件"分开**：前者是 code 打错或站点选错
/// （国服报告在国际站点查不到），后者是正常的空战斗。混成一个的话，选错站点会表现成
/// "这个人整场没打技能"，而那是最难查的一种假数据。
/// </summary>
public static class FflogsPayload
{
    /// <summary>全仓库共用的解码选项：**忽略大小写**（WCL 的键名有 `sourceID` 这种混排）。</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>把 `data` 拆到 `reportData.report`。缺哪一层就说哪一层。</summary>
    public static JsonElement Report(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("reportData", out var reportData)
            || reportData.ValueKind != JsonValueKind.Object)
        {
            throw new FflogsRequestException("FFLogs response has no reportData element.");
        }

        if (!reportData.TryGetProperty("report", out var report) || report.ValueKind != JsonValueKind.Object)
        {
            throw new FflogsQueryException(
                "FFLogs report not found. Check the report code and the realm " +
                "(a CN report does not exist on the global site, and vice versa).");
        }

        return report;
    }

    /// <summary>按共享选项反序列化一个子元素。</summary>
    public static T Deserialize<T>(JsonElement element) =>
        element.Deserialize<T>(JsonOptions)
        ?? throw new FflogsRequestException($"Cannot decode FFLogs payload as {typeof(T).Name}.");
}
