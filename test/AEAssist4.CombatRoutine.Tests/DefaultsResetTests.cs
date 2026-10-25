using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 恢复默认：把一页的控件与私有设置写回声明值。
//
// 抽成纯函数是因为"按钮点了到底改了什么"在无头环境里没法从 ImGui 观察；
// 这里钉的是行为本身（改了几个、改成什么），面板只负责画一个按钮。
public sealed class DefaultsResetTests
{
    [Fact]
    public async Task ResetWritesEveryDeclaredDefaultBack()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        var definition = new RotationUi(
            [new("toggle", "toggle", UiControlKind.Toggle, SettingValue.FromBool(true))],
            [new("slider", "slider", UiControlKind.Slider, SettingValue.FromFiniteDouble(42.6), Minimum: 10, Maximum: 45, Step: 0.1)],
            []);
        var session = service.CreateSession(new(new("package"), new("rotation")),
            PackageSessionKey.Create("rotation"), directory.Path, definition, new HashSet<string>());
        try
        {
            Assert.True(session.SetControl("toggle", SettingValue.FromBool(false)));
            Assert.True(session.SetSetting("slider", SettingValue.FromFiniteDouble(20)));

            Assert.Equal(2, DefaultsReset.Apply(session));

            session.PublishFrame();
            Assert.True(session.Snapshot.Controls.Read("toggle", SettingValueKind.Bool).Value.Bool);
            Assert.Equal(42.6, session.Snapshot.Settings.Read("slider", SettingValueKind.FiniteDouble).Value.Number, 6);
        }
        finally
        {
            session.Close();
            await session.DisposeAsync();
        }
    }

}
