namespace AEAssist4.CombatRoutine.Ui;

// 热键 → 控件 的两条查询，服务于"热键贴在被它控制的开关上"。
//
// 只有 `Mutation` 档查得出来：它写的是一个设置（NamedSettingMutation.SettingKey），
// 而 `Command` / `PriorityRequest` 指向代码与动作，没有对应控件——那两档走单独的列表。
internal static class HotkeyBindingIndex
{
    // 热键键 → 它写的那条设置的控件键。查不出来的热键不出现在结果里（不是映射到空串）。
    public static IReadOnlyDictionary<string, string> ControlsByHotkey(Contracts.RotationUi definition)
    {
        var mutations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var mutation in definition.Mutations)
            mutations[mutation.Key] = mutation.SettingKey;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var hotkey in definition.Hotkeys)
            if (hotkey.Binding.Kind == Contracts.BindingKind.Mutation && mutations.TryGetValue(hotkey.Binding.Name, out var settingKey))
                result[hotkey.Key] = settingKey;
        return result;
    }

    // 控件键 → 贴在它后面的那几段热键文本（已由调用方格式化好）。
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ChordsByControl(Contracts.RotationUi definition, Func<string, string> format)
    {
        var controls = ControlsByHotkey(definition);
        var grouped = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        // 顺序走定义的声明序：同一个开关的两个热键谁先显示，跟着 Hotkeys 的声明顺序。
        foreach (var hotkey in definition.Hotkeys)
        {
            if (!controls.TryGetValue(hotkey.Key, out var controlKey))
                continue;
            if (!grouped.TryGetValue(controlKey, out var list))
                grouped[controlKey] = list = [];
            list.Add(format(hotkey.Key));
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in grouped)
            result[pair.Key] = pair.Value.ToArray();
        return result;
    }
}
