namespace AEAssist4.Config;

// 外部 ACR 仓库源配置条目：记录用户填写的 GitHub / Gitee / 直链清单地址与显示备注。
[Serializable]
public sealed class ExternalAcrSourceEntry
{
    public string Url { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}
