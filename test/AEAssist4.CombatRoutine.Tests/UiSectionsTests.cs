using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 分组只做一件事：把控件按段键切段，**保持声明顺序**。
//
// 顺序对用户就是"先看哪个开关"，所以它属于行为而不是排版：实现一旦改成
// GroupBy + 排序，同一段内的顺序会变，而界面上没有任何东西提示"顺序被重排了"。
public sealed class UiSectionsTests
{
    [Fact]
    public void SectionsFollowFirstAppearanceAndKeepDeclarationOrder()
    {
        var controls = new[] { Control("a", "song"), Control("b", "burst"), Control("c", "song"), Control("d", null) };

        var sections = UiSections.Group(controls);

        Assert.Equal(["song", "burst", null], sections.Select(section => section.Key));
        Assert.Equal(["a", "c"], sections[0].Controls.Select(control => control.Key));
        Assert.Equal(["b"], sections[1].Controls.Select(control => control.Key));
        // 没有任何段键的控件归到一个无标题段：既不合并到别的段，也不丢。
        Assert.Equal(["d"], sections[2].Controls.Select(control => control.Key));
        Assert.Null(sections[2].Key);
    }

    [Fact]
    public void AnEmptyListProducesNoSections() => Assert.Empty(UiSections.Group([]));

    [Fact]
    public void AnEmptySectionKeyCountsAsNoSection()
    {
        // 空串与 null 是同一件事：`Section("")` 是"清空段"的写法，不该画出一个空标题。
        Assert.Null(Assert.Single(UiSections.Group([Control("a", "")])).Key);
    }

    private static UiControl Control(string key, string? section)
        => new(key, key, UiControlKind.Toggle, SettingValue.FromBool(true)) { SectionKey = section };
}
