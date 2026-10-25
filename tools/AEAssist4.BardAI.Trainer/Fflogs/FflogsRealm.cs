namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs 的两个部署。**只有 API 地址不同**：`cn.fflogs.com` 是国服站，`www.fflogs.com` 是国际站；
/// OAuth 的取票口两边共用一个（`www`），这是 ffreplay 的做法，也是它能在国服报告上跑通的原因。
///
/// 默认国服：仓库里所有参考数据都来自 CN 报告，猜错站点不会报错、只会返回"报告不存在"。
/// </summary>
public enum FflogsRealm
{
    /// <summary>国服：`https://cn.fflogs.com`。</summary>
    Cn,

    /// <summary>国际服：`https://www.fflogs.com`。</summary>
    Global
}
