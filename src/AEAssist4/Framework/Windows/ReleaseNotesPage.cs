using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Localization;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using PageBlock = AEAssist4.Framework.Windows.PageBlock;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Windows;

// 主窗口内的宿主更新日志。首次进入只看增量；手动进入可回看全部版本。
[Service]
internal sealed class ReleaseNotesPage
{
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ILocalization _localization;
    private readonly string _current;
    private readonly string? _previous;
    private readonly PageBlock[] _cards = [];
    private readonly int _unreadCount;
    private string? _headingLanguage;
    private string? _heading;

    internal bool Pending { get; private set; }

    public ReleaseNotesPage(Configuration configuration, IDalamudPluginInterface pluginInterface,
        ILocalization localization, CoreVersionInfo version)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _localization = localization;
        _current = version.VersionNumber;
        if (ReleaseNotes.Parse(_current) is not { } current) return;
        var history = ReleaseNotes.Load(current);
        _cards = history.Select(CreateCard).ToArray();
        if (version.IsDebug || history.Length == 0 || history[0].Version != current) return;

        var previous = ReleaseNotes.Parse(configuration.LastSeenReleaseVersion);
        if (previous == null)
        {
            previous = ReleaseNotes.PreviousInstallation(pluginInterface.GetPluginConfigDirectory(), current) ?? current;
            // 新装从当前版本开始；老用户先保存旧基线，即使主窗口从未打开也不会丢掉这次升级。
            configuration.LastSeenReleaseVersion = previous.ToString();
            configuration.Save(pluginInterface);
        }
        _previous = previous.ToString();
        _unreadCount = history.Count(entry => entry.Version > previous);
        Pending = _unreadCount > 0;
    }

    private PageBlock CreateCard(ReleaseNotes release) => new()
    {
        Id = $"release-notes-{release.Version}",
        Label = $"v{release.Version}",
        ContentsAction = () =>
        {
            if (release.Items.Length == 0)
                PageUi.Wrapped(App.Loc("main.release_notes_maintenance")); // 此版本没有单独列出的功能变更。
            var chinese = _localization.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            // 生成器已按分类排序，不在每帧重新分组；旧日志没有分类时仍可直接展示。
            string? lastCategory = null;
            foreach (var item in release.Items)
            {
                if (item.Category != lastCategory)
                {
                    lastCategory = item.Category;
                    var heading = item.Category switch
                    {
                        "feature" => App.Loc("main.release_notes_feature"), // 新增功能
                        "improvement" => App.Loc("main.release_notes_improvement"), // 功能优化
                        "job" => App.Loc("main.release_notes_job"), // 职业调整
                        "fix" => App.Loc("main.release_notes_fix"), // 问题修复
                        _ => null,
                    };
                    if (heading != null)
                    {
                        using var color = PageUi.Accent();
                        PageUi.Label(heading);
                    }
                }
                PageUi.Bullet(chinese ? item.Zh : item.En);
            }
        },
    };

    internal void Draw(bool recentOnly)
    {
        if (recentOnly && _headingLanguage != _localization.CurrentLanguage)
        {
            _headingLanguage = _localization.CurrentLanguage;
            _heading = App.Loc("main.release_notes_since", _previous, _current); // 从旧版升级到新版
        }
        PageUi.Wrapped(recentOnly ? _heading! : App.Loc("main.release_notes")); // 更新日志
        if (_cards.Length == 0)
            PageUi.Muted(App.Loc("main.release_notes_empty")); // 暂无可显示的更新日志。
        var count = recentOnly ? _unreadCount : _cards.Length;
        for (var i = 0; i < count; i++)
        {
            var card = _cards[i];
            card.AccentColor = UiColors.Accent();
            card.BackgroundColor = UiColors.SurfaceCard();
            card.Draw();
        }

        // 只有主窗口真正绘制日志后才记已读，不能在启动、打开设置或仅显示悬浮图标时消费。
        if (!Pending) return;
        Pending = false;
        _configuration.LastSeenReleaseVersion = _current;
        _configuration.Save(_pluginInterface);
    }
}
