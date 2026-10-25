namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 作者读设置用的 typed reader 家族。一个方法对应一种 SettingValueKind，类型由方法名决定，
/// 作者不需要（也不能）自己传 kind。
/// </summary>
/// <remarks>
/// 读错一律抛 <see cref="SettingAccessException"/>，不静默回退成 fallback：宿主对每个声明过的 key
/// 都保证有值（控件声明自带 DefaultValue，配置文件缺失或损坏时回落到它），所以"这个 key 没声明过"
/// 和"类型对不上"只可能是作者自己写错了，应该立刻看见而不是拿到一个看着正常的默认值。
/// </remarks>
public static class CallbackContextSettingsExtensions
{
    /// <summary>读 Bool 设置（Toggle 控件）。</summary>
    public static bool ReadBool(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.Bool).Bool;

    /// <summary>读 Int64 设置（Integer 控件）。</summary>
    public static long ReadInt(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.Int64).Integer;

    /// <summary>读 FiniteDouble 设置（Slider 控件）。</summary>
    public static double ReadFloat(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.FiniteDouble).Number;

    /// <summary>读 Text 设置（文本输入控件）。Select 控件用 <see cref="ReadOption"/>。</summary>
    public static string ReadString(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.Text).Text!;

    /// <summary>读 OptionKey 设置（Select 控件）。</summary>
    public static string ReadOption(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.OptionKey).Text!;

    /// <summary>读 OrderedUniqueList 设置（有序去重列表控件）。</summary>
    public static IReadOnlyList<string> ReadStringList(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.OrderedUniqueList).Items!;

    /// <summary>读 CustomOpenerSteps 设置（结构化列表控件）。</summary>
    public static IReadOnlyList<CustomOpenerStep> ReadSteps(this ICallbackContext context, string key) => Require(context, key, SettingValueKind.CustomOpenerSteps).OpenerSteps!;

    private static SettingValue Require(ICallbackContext context, string key, SettingValueKind kind)
    {
        if (!context.TryGetSetting(key, out var value))
            throw new SettingAccessException(key, kind, null);
        if (value.Kind != kind)
            throw new SettingAccessException(key, kind, value.Kind);
        return value;
    }
}

/// <summary>作者读了没声明过的设置 key，或用错了 reader（类型对不上）。</summary>
public sealed class SettingAccessException : Exception
{
    // 消息用英文：它是给作者看的技术诊断，而且会被拼进本地化的聊天提示里——中文的话会漏进
    // en 界面的 UI 文案。键名 / 期望类型 / 实际类型这些可操作信息都在消息里。
    public SettingAccessException(string key, SettingValueKind expected, SettingValueKind? actual)
        : base(actual is null
            ? $"Setting key \"{key}\" is not declared."
            : $"Setting \"{key}\" is declared as {actual}, which cannot be read with the {expected} reader.")
    {
        Key = key;
        Expected = expected;
        Actual = actual;
    }

    /// <summary>出错的设置 key。</summary>
    public string Key { get; }
    /// <summary>调用方使用的 reader 对应的类型。</summary>
    public SettingValueKind Expected { get; }
    /// <summary>实际声明的类型；key 根本不存在时为 null。</summary>
    public SettingValueKind? Actual { get; }
}
