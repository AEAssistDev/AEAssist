namespace AEAssist4.CombatRoutine;

/// <summary>
/// 热键的显示形态：把「键码 + 修饰键」拼成用户能一眼读出来的字符串。
/// </summary>
///
/// <remarks>
/// 这两个字符串是**给机器读的显示文本，不是界面文案**：`C` / `F1` 是键的代号，没有第二种叫法，
/// 所以它们不进 i18n 表、允许英文（`(unbound)` 也是同理）。这与 AEAS0001 无关——那条禁的是中文字面量。
///
/// **两种形态各有一个读者，不能合并**：
/// <list type="bullet">
/// <item><see cref="Format"/> 是缩写（`C+B` / `C+S+G`）。它的读者是**角标**——浮层图标底下那条、
/// 面板热键页图标角上那块、设置行贴行的那几枚。角标只有一行字的高度，`Ctrl+Shift+B` 会把格子撑到
/// 比图标还宽，而格子宽度是整列取最大值量出来的，一条长键位就压坏一列。</item>
/// <item><see cref="Describe"/> 是全称（`Ctrl+B` / `Ctrl+Shift+G`）。它的读者是**悬停说明**——
/// 那里没有宽度约束，而"这个 C 是 Control 还是 C 键"正是新手最需要的一句。</item>
/// </list>
/// 顺序在两处都固定 Ctrl → Shift → Alt：顺序一变，同一次按键会显示成两种写法。
/// </remarks>
internal static class HotkeyFormatter
{
    // 没有主键时的形态。不返回空串：空串会让用户以为这个热键"没设键"，而它其实是设了但为空。
    private const string Unbound = "(unbound)";

    /// <summary>拼一个热键的**缩写**角标文本（`C+B`）；没有主键时返回 "(unbound)"。</summary>
    public static string Format(Contracts.HotkeyChord chord) => Compose(chord, "C", "S", "A");

    /// <summary>拼一个热键的**全称**文本（`Ctrl+B`），给悬停说明用。</summary>
    public static string Describe(Contracts.HotkeyChord chord) => Compose(chord, "Ctrl", "Shift", "Alt");

    private static string Compose(Contracts.HotkeyChord chord, string control, string shift, string alt)
    {
        if (chord.KeyCode <= 0)
            return Unbound;

        var parts = new List<string>(4);
        if (chord.Control) parts.Add(control);
        if (chord.Shift) parts.Add(shift);
        if (chord.Alt) parts.Add(alt);
        parts.Add(KeyName(chord.KeyCode));
        return string.Join("+", parts);
    }

    /// <summary>键码 → 键名；表里没有的键码返回 "0xNN"（不是空串）。</summary>
    public static string KeyName(int keyCode) => keyCode switch
    {
        >= 0x30 and <= 0x39 => ((char)keyCode).ToString(),        // 0-9
        >= 0x41 and <= 0x5A => ((char)keyCode).ToString(),        // A-Z
        >= 0x70 and <= 0x7B => $"F{keyCode - 0x6F}",              // F1-F12
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        // 不认识的键码照写十六进制：这是"人读的名字"表，不是 Enum 名、也不是游戏动作表。
        // 猜一个名字比显示数字更糟——用户会以为自己按的是另一个键。
        _ => "0x" + keyCode.ToString("X2"),
    };
}
