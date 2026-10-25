using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键 → 它控制的控件。这条 join 是"旧 QT 那一行"的全部内容：
// 只有 Mutation 档查得出来（它写的是一个设置），Command / PriorityRequest 是动作与代码。
public sealed class HotkeyBindingIndexTests
{
    [Fact]
    public void OnlyMutationBindingsResolveToAControl()
    {
        var definition = new RotationUi(
            [new("dots", "dots", UiControlKind.Toggle, SettingValue.FromBool(true))],
            [],
            [
                new("on", "on", new(VirtualKeys.VK_D, Control: true), new(BindingKind.Mutation, "dots.on")),
                new("off", "off", new(VirtualKeys.VK_D, Control: true, Shift: true), new(BindingKind.Mutation, "dots.off")),
                new("fire", "fire", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "Fire")),
            ],
            [new("dots.on", "dots", SettingValue.FromBool(true)), new("dots.off", "dots", SettingValue.FromBool(false))]);

        var chords = HotkeyBindingIndex.ChordsByControl(definition, _ => "K");

        // 两个热键控制同一个开关：那一行显示两段，顺序即 Hotkeys 的声明顺序。
        Assert.Equal(["K", "K"], chords["dots"]);
        // 动作档（Command）没有对应控件，所以它不出现在任何一行上。
        Assert.Single(chords);
        // 反过来查：`fire` 不该被算成某行的热键。
        Assert.False(HotkeyBindingIndex.ControlsByHotkey(definition).ContainsKey("fire"));
    }
}
