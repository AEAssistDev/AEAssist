using System.Reflection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// "允许第三插"必须有一句说明它影响什么。
//
// 旧 ACR 把"请在 FuckAnimationLock 中开启三插"钉在面板第一屏（Wotou 的 BardRotationEntry.cs:303）；
// 新框架只剩一个裸勾选框，用户不知道开了会怎样。这条钉两半：loc 表里真有那句话，且真的画出来。
public sealed class SchedulingPolicyHintTests
{
    [Fact]
    public void TheThirdWeaveCheckboxExplainsItself()
    {
        var draw = typeof(AEAssist4.CombatRoutine.RotationPanel)
            .GetMethod("DrawSchedulingPolicy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(draw);

        Assert.Contains("combat.allow_triple_weave_hint", IlReferenceScan.StringLiterals(draw!));
    }
}
