using System.Text.Json;
using AEAssist4.Config;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Services;
using AEAssist4.HostTestKit;
using Dalamud.Plugin;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 界面语言设置：显式覆盖优先于游戏客户端语言，覆盖后忽略系统语言变化，改完 Reload 立即生效。
public sealed class LocalizationOverrideTests
{
    [Fact]
    public void ExplicitOverrideWinsOverSystemLanguage()
    {
        using var fixture = new Fixture(systemLanguage: "zh-CN", overrideLanguage: "en");

        Assert.Equal("en", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("en.json"), fixture.Localization.Translate("config.potion_section"));
    }

    [Fact]
    public void EmptyOverrideFollowsSystemLanguage()
    {
        using var fixture = new Fixture(systemLanguage: "zh-CN");

        Assert.Equal("zh-CN", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("zh-cn.json"), fixture.Localization.Translate("config.potion_section"));
    }

    [Fact]
    public void ExplicitOverrideIgnoresSystemLanguageChange()
    {
        using var fixture = new Fixture(systemLanguage: "zh-CN", overrideLanguage: "en");

        fixture.RaiseLanguageChanged("ja");
        fixture.DrainDispatcher();

        Assert.Equal("en", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("en.json"), fixture.Localization.Translate("config.potion_section"));
    }

    [Fact]
    public void FollowSystemAppliesSystemLanguageChange()
    {
        using var fixture = new Fixture(systemLanguage: "zh-CN");

        fixture.RaiseLanguageChanged("en");
        fixture.DrainDispatcher();

        Assert.Equal("en", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("en.json"), fixture.Localization.Translate("config.potion_section"));
    }

    [Fact]
    public void ReloadAppliesNewOverrideImmediately()
    {
        using var fixture = new Fixture(systemLanguage: "en");
        Assert.Equal(ExpectedText("en.json"), fixture.Localization.Translate("config.potion_section"));

        fixture.Config.UiLanguage = "zh-CN";
        fixture.Localization.Reload();

        Assert.Equal("zh-CN", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("zh-cn.json"), fixture.Localization.Translate("config.potion_section"));
    }

    [Fact]
    public void UnknownSystemLanguageFallsBackToEnglishTable()
    {
        using var fixture = new Fixture(systemLanguage: "ja");

        // 没有 ja 表：当前语言仍记作 ja，但文案整表回退英文。
        Assert.Equal("ja", fixture.Localization.CurrentLanguage);
        Assert.Equal(ExpectedText("en.json"), fixture.Localization.Translate("config.potion_section"));
    }

    // 期望文案直接读嵌入资源，不在测试里硬编码中文（字面量禁含中文）。
    private static string ExpectedText(string languageFile, string key = "config.potion_section")
    {
        var assembly = typeof(LocalizationService).Assembly;
        var stream = assembly.GetManifestResourceStream(ResourcePaths.LocPrefix + languageFile)
            ?? throw new InvalidOperationException($"Missing embedded localization resource '{languageFile}'.");
        using (stream)
        using (var document = JsonDocument.Parse(stream))
            return document.RootElement.GetProperty(key).GetString()!;
    }

    // 夹具：`UiLanguage` 可读、`LanguageChanged` 可手动触发的 `IDalamudPluginInterface` 代理。
    // 真实 Dalamud 只在游戏语言变化时回调，测试里由 `RaiseLanguageChanged` 模拟。
    private sealed class Fixture : IDisposable
    {
        private IDalamudPluginInterface.LanguageChangedDelegate? _languageChanged;

        public Configuration Config { get; }

        public LocalizationService Localization { get; }

        public FrameworkDispatcher Dispatcher { get; }

        public Fixture(string systemLanguage, string overrideLanguage = "")
        {
            var pluginInterface = DispatchProxyStub.Create<IDalamudPluginInterface>((method, args) =>
            {
                switch (method.Name)
                {
                    case "get_UiLanguage":
                        return systemLanguage;
                    case "add_LanguageChanged":
                        _languageChanged = (IDalamudPluginInterface.LanguageChangedDelegate?)args![0];
                        return null;
                    case "remove_LanguageChanged":
                        _languageChanged = null;
                        return null;
                    default:
                        return DispatchProxyStub.Default(method.ReturnType);
                }
            });
            var host = DispatchProxyStub.Create<IDalamudHost>((method, _) =>
                method.Name == "get_PluginInterface" ? pluginInterface : DispatchProxyStub.Default(method.ReturnType));

            Dispatcher = new FrameworkDispatcher();
            Dispatcher.MarkFrameworkThread();
            Config = new Configuration { UiLanguage = overrideLanguage }.Normalize();
            Localization = new LocalizationService(host, Dispatcher, configuration: Config);
        }

        public void RaiseLanguageChanged(string language) => _languageChanged?.Invoke(language);

        public void DrainDispatcher() => Dispatcher.OnFrameworkUpdate();

        public void Dispose() => Localization.Dispose();
    }
}
