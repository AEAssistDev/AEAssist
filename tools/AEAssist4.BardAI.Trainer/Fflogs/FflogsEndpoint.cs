namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs v2 的三个地址。做成值类型而不是散落的常量，是因为**取票口可能被单独覆盖**：
/// 国服站维护时国际站的取票口仍然是通的，排查时要能只换一个地址重试。
/// 用 `with { Token = ... }` 覆盖，不提供第二个构造函数。
/// </summary>
/// <param name="ApiV2Client">`client_credentials` 能读的 GraphQL 端点（报告数据都在这里）。</param>
/// <param name="ApiV2User">走用户授权的 GraphQL 端点（本仓库不用，留着给"私密报告"这类场景）。</param>
/// <param name="Token">OAuth 取票口。</param>
public sealed record FflogsEndpoint(Uri ApiV2Client, Uri ApiV2User, Uri Token)
{
    private const string TokenUrl = "https://www.fflogs.com/oauth/token";

    /// <summary>按站点给一套地址。</summary>
    public static FflogsEndpoint ForRealm(FflogsRealm realm)
    {
        var host = realm == FflogsRealm.Cn ? "https://cn.fflogs.com" : "https://www.fflogs.com";
        return new FflogsEndpoint(
            new Uri(host + "/api/v2/client"),
            new Uri(host + "/api/v2/user"),
            new Uri(TokenUrl));
    }

    /// <summary>给人看的一行（报告与 `--help` 用），不含任何凭据。</summary>
    public string Describe() => $"v2={ApiV2Client} token={Token}";
}
