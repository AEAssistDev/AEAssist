namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs v2 的三个地址：`ApiV2Client` 读报告数据，`ApiV2User` 走用户授权（本仓库不用），
/// `Token` 是取票口。国服站维护时国际站取票口仍通，排查要能只换一个地址重试。
/// 用 `with { Token = ... }` 覆盖，不提供第二个构造函数。
/// </summary>
public sealed record FflogsEndpoint(Uri ApiV2Client, Uri ApiV2User, Uri Token)
{
    private const string TokenUrl = "https://www.fflogs.com/oauth/token";

    /// <summary>按站点给一套地址（token 共用 www）。</summary>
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
