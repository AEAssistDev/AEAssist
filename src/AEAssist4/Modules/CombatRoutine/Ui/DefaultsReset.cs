namespace AEAssist4.CombatRoutine.Ui;

// 把一页的控件与私有设置写回声明里的默认值。
//
// 走 `SetControl`/`SetSetting` 而不是直接改字典：那条路才会校验、才会排队落盘。
// 按钮类控件没有值，跳过；返回真正写成功的条数，供面板判断"是不是一条都没写进去"。
internal static class DefaultsReset
{
    public static int Apply(IRotationUiSession ui)
    {
        var applied = 0;
        foreach (var control in ui.Definition.Controls)
            if (control.Kind != Contracts.UiControlKind.Button && ui.SetControl(control.Key, control.DefaultValue))
                applied++;
        foreach (var control in ui.Definition.Settings)
            if (ui.SetSetting(control.Key, control.DefaultValue))
                applied++;
        return applied;
    }
}
