namespace AEAssist4.Config;

// 外部时间轴仓库源配置条目：记录用户填写的 GitHub / Gitee 仓库（或 timeline-repo.json 直链）与显示备注。
[Serializable]
public sealed class TimelineRepositorySourceEntry
{
    public string Url { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}
