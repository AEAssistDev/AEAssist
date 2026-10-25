using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Tests;

// 用户面的页签装配：固定三页（设置 / 浮层 / 热键）在前，每个 ACR 自定义 tab 按声明顺序排在后面。
//
// 这条装配是纯字符串列表，所以它能被无头测试钉住；页签正文（ImGui 调用）钉不了——没有 context
// 时那是一次进程级访问违例，连 catch 都走不到。钉装配的意思是：`DrawUser` 按**位置**分派正文，
// 第 i 个位置画的就是这里第 i 项那页，所以"三页的顺序"与"三页分别是哪三页"只有这一份声明。
public sealed class RotationPanelTabsTests
{
    // 三页固定在前。顺序本身是信息：设置在前（用户最常改的）、浮层与热键在后。
    // 没有 custom tab 时恰好三项——以前这里只有一页"标准"，两套分支（有/没有 custom tab）
    // 各写一遍正文，任一支漏一行都是静默的界面缺失。
    [Fact]
    public void TheUserFaceDeclaresThreeFixedPagesPlusCustomTabs()
    {
        Assert.Equal(
            ["combat.tab_settings", "combat.tab_overlay", "combat.tab_hotkeys"],
            RotationPanel.UserPageKeys([]));

        var keys = RotationPanel.UserPageKeys([new TestTab("acr.test.tab1"), new TestTab("acr.test.tab2")]);
        Assert.Equal(
            [
                "combat.tab_settings",
                "combat.tab_overlay",
                "combat.tab_hotkeys",
                "acr.test.tab1",
                "acr.test.tab2",
            ],
            keys);
    }

    // 每个页标题都得在**两份**内置表里。`App.Loc` 查不到 key 时原样返回 key，所以只加 en 会让
    // 中文界面把 `combat.tab_settings` 这串裸键画成页签标题——不抛异常、不打日志。
    //
    // 只用固定三页（custom tab 的标题键属于 ACR 自己的表，由 `DemoLocalizationCoverageTests` 那类
    // 包内一致性网管）：喂空 custom tab 列表，断言面就是面板自己能保证的那三条。
    [Fact]
    public void EveryUserPageKeyExistsInBothLanguageTables()
    {
        var assembly = typeof(RotationUiService).Assembly;
        var pageKeys = RotationPanel.UserPageKeys([]);
        Assert.NotEmpty(pageKeys);

        foreach (var file in new[] { "en.json", "zh-cn.json" })
        {
            using var stream = assembly.GetManifestResourceStream(ResourcePaths.LocPrefix + file);
            Assert.NotNull(stream);
            using var table = JsonDocument.Parse(stream);
            foreach (var key in pageKeys)
            {
                Assert.True(table.RootElement.TryGetProperty(key, out var value), $"{file} 里没有 {key}");
                Assert.False(string.IsNullOrWhiteSpace(value.GetString()), $"{file}: {key} 是空值");
            }
        }
    }

    private sealed class TestTab(string tabNameKey) : ICustomUiTab
    {
        public string TabNameKey { get; } = tabNameKey;
        public void Draw(ICustomUiTabContext context) { }
    }
}
