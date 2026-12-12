using System.Reflection;
using AEAssist.ACR.BardAI;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Services;
using AEAssist4.HostTestKit;
using Dalamud.Plugin;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ACR 包自带的 `loc/{lang}.json` 跟着「界面语言」设置走，且切换当场生效：宿主每帧经 `App.Loc`
// （ACR 自绘面板的 `ICustomUiTabContext.Resolve` 走同一条路）查表，`Reload()` 时外部翻译源按新语言
// 重新扫描。这里用真的诗人包程序集当外部源，钉住「设置里选的语言 = ACR 文案的语言」。
public sealed class AcrLanguageSwitchTests
{
    // 诗人调试面板的「战歌」进度条标题；两份表的值不同，正好当判据。
    private const string SongBarKey = "ai.bard.debug.bar_song";

    [Fact]
    public void AcrTablesFollowTheExplicitLanguageOverrideImmediately()
    {
        var world = new LocalizationWorld();
        using var localization = world.CreateLocalization();
        localization.RegisterTranslations("BardAI", typeof(BardAiPackageEntry).Assembly);

        // 没有覆盖时跟随游戏客户端：英文客户端就是英文表。
        Assert.Equal("Song", localization.Translate(SongBarKey));

        // 设置里切中文：`Reload()` 之后同一份 ACR 词条立刻换表，不需要重载包。
        world.Configuration.UiLanguage = "zh-CN";
        localization.Reload();
        Assert.Equal("战歌", localization.Translate(SongBarKey));

        // 切回英文同理；再切回「跟随系统」时按游戏语言走（含语言变化回调的排空）。
        world.Configuration.UiLanguage = "en";
        localization.Reload();
        Assert.Equal("Song", localization.Translate(SongBarKey));

        world.Configuration.UiLanguage = string.Empty;
        world.SwitchGameLanguage("zh-CN");
        Assert.Equal("战歌", localization.Translate(SongBarKey));
    }

    // 显式选过之后，游戏语言变化不再覆盖设置——ACR 文案跟着设置停在所选语言。
    [Fact]
    public void AcrTablesIgnoreGameLanguageChangeOnceTheOverrideIsSet()
    {
        var world = new LocalizationWorld();
        using var localization = world.CreateLocalization();
        localization.RegisterTranslations("BardAI", typeof(BardAiPackageEntry).Assembly);

        world.Configuration.UiLanguage = "zh-CN";
        localization.Reload();
        Assert.Equal("战歌", localization.Translate(SongBarKey));

        world.SwitchGameLanguage("en-US");
        Assert.Equal("战歌", localization.Translate(SongBarKey));
    }

    // 真 `LocalizationService` 需要的东西：宿主接口（只答 UiLanguage 与 LanguageChanged）与实际排空点。
    private sealed class LocalizationWorld
    {
        private readonly IDalamudPluginInterface _pluginInterface;
        private readonly List<IDalamudPluginInterface.LanguageChangedDelegate> _languageChanged = [];
        private string _gameLanguage = "en-US";

        public LocalizationWorld()
        {
            Dispatcher.MarkFrameworkThread();
            _pluginInterface = DispatchProxyStub.Create<IDalamudPluginInterface>((method, args) =>
                method.Name switch
                {
                    "get_UiLanguage" => _gameLanguage,
                    "add_LanguageChanged" => AddLanguageChanged(args![0]),
                    "remove_LanguageChanged" => RemoveLanguageChanged(args![0]),
                    _ => DispatchProxyStub.Default(method.ReturnType)
                });
        }

        public Configuration Configuration { get; } = new();

        public FrameworkDispatcher Dispatcher { get; } = new();

        public LocalizationService CreateLocalization()
        {
            var host = DispatchProxyStub.Create<IDalamudHost>((method, _) =>
                method.Name == "get_PluginInterface"
                    ? _pluginInterface
                    : DispatchProxyStub.Default(method.ReturnType));
            return new LocalizationService(host, Dispatcher, configuration: Configuration);
        }

        // 线上：Dalamud 抬事件 → 服务投递到框架线程 → 下一个每帧排空。这里当场把两步都走完。
        public void SwitchGameLanguage(string language)
        {
            _gameLanguage = language;
            foreach (var handler in _languageChanged.ToArray())
                handler(language);
            Dispatcher.OnFrameworkUpdate();
        }

        private object? AddLanguageChanged(object? handler)
        {
            if (handler is IDalamudPluginInterface.LanguageChangedDelegate typed)
                _languageChanged.Add(typed);
            return null;
        }

        private object? RemoveLanguageChanged(object? handler)
        {
            if (handler is IDalamudPluginInterface.LanguageChangedDelegate typed)
                _languageChanged.Remove(typed);
            return null;
        }
    }
}
