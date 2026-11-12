namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// v2 的 OAuth 凭据（client id + client secret）。不实现"猜站点"：给什么用什么，
/// 因为用错站点的症状是"报告不存在"，不是认证失败，猜不出来。
///
/// 来源只有两个，顺序固定（显式文件 → 环境变量）：环境变量是"这台机器的设置"，
/// 文件是"这次调用的输入"，显式的那个必须赢。
/// </summary>
public sealed class FflogsCredentials
{
    /// <summary>客户端 id 的环境变量名（`--help` 与错误消息里逐字引用它）。</summary>
    public const string ClientIdVariable = "FFLOGS_CLIENT_ID";

    /// <summary>客户端密钥的环境变量名。</summary>
    public const string ClientSecretVariable = "FFLOGS_CLIENT_SECRET";

    private FflogsCredentials(string clientId, string clientSecret)
    {
        ClientId = clientId;
        ClientSecret = clientSecret;
    }

    /// <summary>FFLogs 上那个 Web API 客户端的 id（不是用户 id）。</summary>
    public string ClientId { get; }

    /// <summary>与 <see cref="ClientId"/> 配对的密钥。</summary>
    public string ClientSecret { get; }

    /// <summary>
    /// 读凭据。`filePath` 非空时只读那个文件（缺文件当场抛，不静默回落到环境变量——
    /// 否则"我明明给了文件"会被一个旧的环境变量悄悄盖掉）；为空时读两个环境变量。
    /// </summary>
    public static FflogsCredentials Load(string? filePath = null)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
            return FromFile(filePath);

        var clientId = Environment.GetEnvironmentVariable(ClientIdVariable);
        var clientSecret = Environment.GetEnvironmentVariable(ClientSecretVariable);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new FflogsCredentialsException(MissingMessage);

        return new FflogsCredentials(clientId.Trim(), clientSecret.Trim());
    }

    /// <summary>报告/日志里能安全打印的一行。长度也不打：长度是字节数的信息。</summary>
    public override string ToString() => "FflogsCredentials(clientId=<redacted>, clientSecret=<redacted>)";

    /// <summary>
    /// 直接给两个值（命令行开关与测试用）。与 <see cref="Load"/> 走同一份非空校验，
    /// 空值在这里就挡住，别让一个空密钥跑到取票口去换一个 401。
    /// </summary>
    public static FflogsCredentials FromValues(string clientId, string clientSecret)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new FflogsCredentialsException("FFLogs client id is empty.");
        if (string.IsNullOrWhiteSpace(clientSecret))
            throw new FflogsCredentialsException("FFLogs client secret is empty.");

        return new FflogsCredentials(clientId.Trim(), clientSecret.Trim());
    }

    private static FflogsCredentials FromFile(string filePath)
    {
        var full = Path.GetFullPath(filePath);
        if (!File.Exists(full))
            throw new FflogsCredentialsException($"Credentials file not found: {full}{Environment.NewLine}{MissingMessage}");

        string text;
        try
        {
            text = File.ReadAllText(full);
        }
        catch (IOException exception)
        {
            throw new FflogsCredentialsException($"Cannot read credentials file {full}: {exception.Message}");
        }

        string? clientId = null;
        string? clientSecret = null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (root.TryGetProperty("clientId", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String)
                    clientId = id.GetString();
                if (root.TryGetProperty("clientSecret", out var secret) && secret.ValueKind == System.Text.Json.JsonValueKind.String)
                    clientSecret = secret.GetString();
            }
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new FflogsCredentialsException(
                $"Credentials file {full} is not valid JSON: {exception.Message}");
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new FflogsCredentialsException(
                $"Credentials file {full} must contain both \"clientId\" and \"clientSecret\" string fields.");
        }

        return new FflogsCredentials(clientId.Trim(), clientSecret.Trim());
    }

    private const string MissingMessage =
        "FFLogs v2 credentials are missing. Create a Web API client (client credentials flow) at " +
        "https://www.fflogs.com/profile, then either set the environment variables " +
        "FFLOGS_CLIENT_ID and FFLOGS_CLIENT_SECRET, or pass --credentials=<path> to a JSON file " +
        "like {\"clientId\":\"...\",\"clientSecret\":\"...\"}. Only an OAuth client-credentials app can read buff, " +
        "damage or gauge events, which is exactly what the replay needs.";
}
