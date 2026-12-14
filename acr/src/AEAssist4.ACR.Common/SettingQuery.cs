using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>零分配、安全回退的 UI 设置读取原语，缺失键或类型不匹配时返回默认值而不抛出异常。</summary>
public static class SettingQuery
{
    /// <summary>安全读取布尔设置；上下文为空、键未声明或类型不为 <see cref="SettingValueKind.Bool"/> 时返回 <paramref name="fallback"/>。</summary>
    public static bool ReadBoolOrDefault(IResolverContext? context, string key, bool fallback) =>
        context is not null && context.TryGetSetting(key, out var value) && value.Kind == SettingValueKind.Bool
            ? value.Bool
            : fallback;

    /// <summary>安全读取整数设置；上下文为空、键未声明或类型不为 <see cref="SettingValueKind.Int64"/> 时返回 <paramref name="fallback"/>。</summary>
    public static int ReadIntOrDefault(IResolverContext? context, string key, int fallback) =>
        context is not null && context.TryGetSetting(key, out var value) && value.Kind == SettingValueKind.Int64
            ? (int)Math.Clamp(value.Integer, int.MinValue, int.MaxValue)
            : fallback;

    /// <summary>安全读取选项键设置；上下文为空、键未声明、类型不为 <see cref="SettingValueKind.OptionKey"/> 或值为空时返回 <paramref name="fallback"/>。</summary>
    public static string ReadOptionOrDefault(IResolverContext? context, string key, string fallback) =>
        context is not null
        && context.TryGetSetting(key, out var value)
        && value.Kind == SettingValueKind.OptionKey
        && !string.IsNullOrWhiteSpace(value.Text)
            ? value.Text
            : fallback;
}
