using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键的显示形态。用户要能一眼看出按什么，而不是看到一个键码数字。
public sealed class HotkeyFormatterTests
{
    [Fact]
    public void ModifiersComeFirstInAFixedOrder()
    {
        Assert.Equal("Ctrl+Shift+J", HotkeyFormatter.Format(new HotkeyChord(VirtualKeys.VK_J, Control: true, Shift: true)));
        Assert.Equal("Alt+F1", HotkeyFormatter.Format(new HotkeyChord(0x70, Alt: true)));
        Assert.Equal("O", HotkeyFormatter.Format(new HotkeyChord(VirtualKeys.VK_O)));
    }

    [Fact]
    public void UnknownKeyCodesStillShowSomethingAMachineCanRead()
    {
        // 不认识的键不许显示成空串：那样用户会以为这个热键没设键。
        Assert.Equal("0x07", HotkeyFormatter.KeyName(0x07));
    }

    [Fact]
    public void AChordWithNoKeyFormatsAsUnbound() => Assert.Equal("(unbound)", HotkeyFormatter.Format(new HotkeyChord(0)));
}
