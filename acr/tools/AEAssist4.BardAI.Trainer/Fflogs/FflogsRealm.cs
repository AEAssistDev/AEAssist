namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs 的两个部署：只有 API 地址不同，OAuth 取票口共用 `www`（国服报告也走它）。
/// 默认国服：猜错站点不会报错，只会返回"报告不存在"。
/// </summary>
public enum FflogsRealm
{
    Cn,

    Global
}
