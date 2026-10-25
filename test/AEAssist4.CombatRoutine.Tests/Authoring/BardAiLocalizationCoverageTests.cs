using System.Text.Json;
using AEAssist.ACR.BardAI;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// BardAI 声明的每个标签键，包内两份语言表里都得有值。
//
// 与 `DemoLocalizationCoverageTests` 同一条判据，补的也是同一种真空：宿主查不到键时只把裸键
// 原样显示（`ai.bard.overlay.hotkeys_title` 这种），既不报错也不打日志。浮层窗格标题是整格唯一
// 可见的文字，漏翻时用户看到的就是一行裸键。
public sealed class BardAiLocalizationCoverageTests
{
    [Fact]
    public void EveryDeclaredLabelKeyHasBothTranslations()
    {
        var declared = DeclaredLabelKeys().Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(declared);

        var zh = LoadLocale("zh-cn.json");
        var en = LoadLocale("en.json");

        // 两份表的键集合必须一致：只往一边加键的症状是"某种语言下少显示几个词"。
        Assert.Equal(Sorted(zh.Keys), Sorted(en.Keys));
        Assert.Empty(Sorted(declared.Where(key => !zh.ContainsKey(key))));
        Assert.Empty(Sorted(declared.Where(key => !en.ContainsKey(key))));
        Assert.All(zh, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"zh-cn.json: {pair.Key} 是空值"));
        Assert.All(en, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"en.json: {pair.Key} 是空值"));
    }

    // 声明表里所有最终会经过 `App.Loc` 的键：控件标签/说明/分段、候选项、热键标签、浮层窗格标题。
    // 走的是公开声明（`BardAiSettings.Ui`），声明改了它就跟着变。
    private static IEnumerable<string> DeclaredLabelKeys()
    {
        var ui = BardAiSettings.Ui;
        foreach (var control in ui.Controls.Concat(ui.Settings))
        {
            yield return control.LabelKey;
            if (!string.IsNullOrEmpty(control.DescriptionKey))
                yield return control.DescriptionKey;
            if (!string.IsNullOrEmpty(control.SectionKey))
                yield return control.SectionKey;
            foreach (var option in control.Options)
                yield return option.LabelKey;
        }

        foreach (var hotkey in ui.Hotkeys)
            yield return hotkey.LabelKey;

        foreach (var pane in ui.Panes)
            if (!string.IsNullOrEmpty(pane.TitleKey))
                yield return pane.TitleKey;
    }

    private static Dictionary<string, string> LoadLocale(string fileName)
    {
        var assembly = typeof(BardAiSettings).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith($".loc.{fileName}", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateObject()
            .ToDictionary(pair => pair.Name, pair => pair.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
    }

    private static string[] Sorted(IEnumerable<string> values) => values.OrderBy(value => value, StringComparer.Ordinal).ToArray();
}
