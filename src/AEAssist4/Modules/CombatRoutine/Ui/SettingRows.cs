using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

// 设置抽屉与快捷面板共用的纯逻辑：一项设置"改过没有"、搜索是否命中、默认值怎么念给用户听。
// 全部不碰 ImGui，可以无头测试。
internal static class SettingRows
{
    // 快捷面板"起手"一行取的设置键：ACR 把起手做成名为 opener 的下拉项时才出现这一行，没有就不显示。
    internal const string OpenerKey = "opener";

    // 两个设置值是否相同。SettingValue 是带列表字段的结构体，默认相等比较对列表只比引用，所以按 Kind 逐类比。
    public static bool SameValue(in SettingValue left, in SettingValue right)
    {
        if (left.Kind != right.Kind)
            return false;
        return left.Kind switch
        {
            SettingValueKind.Bool => left.Bool == right.Bool,
            SettingValueKind.OptionKey or SettingValueKind.Text => string.Equals(left.Text, right.Text, StringComparison.Ordinal),
            SettingValueKind.FiniteDouble => Math.Abs(left.Number - right.Number) < 1e-9,
            SettingValueKind.Int64 => left.Integer == right.Integer,
            SettingValueKind.OrderedUniqueList => SameSequence(left.Items, right.Items),
            SettingValueKind.CustomOpenerSteps => SameSequence(left.OpenerSteps, right.OpenerSteps),
            _ => true,
        };
    }

    // 这一项是否被用户改离了默认值。按钮没有值；读不到值的项不算改过。
    public static bool IsModified(UiControl definition, in SettingRead read)
        => definition.Kind != UiControlKind.Button
           && read.Kind == SettingReadStatus.Found
           && !SameValue(read.Value, definition.DefaultValue);

    public static int CountModified(IReadOnlyList<UiControl> definitions, SettingSnapshot snapshot)
    {
        var count = 0;
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            if (IsModified(definition, snapshot.Read(definition.Key, AcrComponentRenderer.ExpectedKind(definition.Kind))))
                count++;
        }

        return count;
    }

    // 搜索：空串命中全部；否则标题、说明、所在分段任一处包含关键字即命中（不分大小写，首尾空白不算）。
    public static bool Matches(string? query, string label, string? description, string? section)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        var needle = query.AsSpan().Trim();
        return label.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase)
               || (description is not null && description.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase))
               || (section is not null && section.AsSpan().Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    // 把默认值念成用户看得懂的短语（"开""关"、选项名、数字）；列表这类念不成一句话的返回 null。
    public static string? DescribeDefault(UiControl definition, Func<string, string> localize, string onText, string offText)
    {
        var value = definition.DefaultValue;
        switch (definition.Kind)
        {
            case UiControlKind.Toggle when value.Kind == SettingValueKind.Bool:
                return value.Bool ? onText : offText;
            case UiControlKind.Select when value.Kind == SettingValueKind.OptionKey:
                for (var index = 0; index < definition.Options.Count; index++)
                {
                    if (string.Equals(definition.Options[index].Key, value.Text, StringComparison.Ordinal))
                        return localize(definition.Options[index].LabelKey);
                }

                return value.Text;
            case UiControlKind.Slider when value.Kind == SettingValueKind.FiniteDouble:
                return value.Number.ToString(definition.Step >= 1 ? "0" : definition.Step >= 0.1 ? "0.0" : "0.00", CultureInfo.InvariantCulture);
            case UiControlKind.Integer when value.Kind == SettingValueKind.Int64:
                return value.Integer.ToString(CultureInfo.InvariantCulture);
            case UiControlKind.Text when value.Kind == SettingValueKind.Text && !string.IsNullOrEmpty(value.Text):
                return value.Text;
            default:
                return null;
        }
    }

    // 找"起手"下拉项：先在公开控件里找，再到私有设置里找。
    public static UiControl? FindOpener(RotationUi ui, out bool isSetting)
    {
        isSetting = false;
        if (Find(ui.Controls) is { } control)
            return control;
        isSetting = true;
        return Find(ui.Settings);

        static UiControl? Find(IReadOnlyList<UiControl> definitions)
        {
            for (var index = 0; index < definitions.Count; index++)
            {
                var definition = definitions[index];
                if (definition.Kind == UiControlKind.Select && string.Equals(definition.Key, OpenerKey, StringComparison.Ordinal))
                    return definition;
            }

            return null;
        }
    }

    private static bool SameSequence<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right)
    {
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
            return false;
        for (var index = 0; index < leftCount; index++)
        {
            if (!EqualityComparer<T>.Default.Equals(left![index], right![index]))
                return false;
        }

        return true;
    }
}
