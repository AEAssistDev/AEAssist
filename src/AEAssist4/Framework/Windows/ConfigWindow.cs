using System.Numerics;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Windows;

// 配置窗口（ImGui）：宿主级用户偏好。本目录只做渲染，职业→属性的解析在 IPotionItemResolver 里。
[Service]
internal sealed class ConfigWindow : Window
{
    // 下拉里单个物品图标与名称的排版尺寸（乘 GlobalScale 适应缩放）。
    private const float IconSize = 24f;
    private const float ComboWidth = 320f;

    private readonly Configuration _configuration;
    private readonly IMemApiData _data;
    private readonly IMemApiIcon _icons;
    private readonly IMemApiTextures _textures;
    private readonly IMemApiClient _client;
    private readonly IPotionItemResolver _potions;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly DebugRpcServer _debugRpc;
    private readonly DebugRpcState _debugRpcState;
    private readonly ILocalization _localization;

    public ConfigWindow(
        Configuration configuration,
        IMemApiData data,
        IMemApiIcon icons,
        IMemApiTextures textures,
        IMemApiClient client,
        IPotionItemResolver potions,
        IDalamudPluginInterface pluginInterface,
        DebugRpcServer debugRpc,
        DebugRpcState debugRpcState,
        ILocalization localization)
        : base($"{localization.Translate("config.window_title")}###ConfigWindow") // AEAssist4 设置
    {
        _configuration = configuration;
        _data = data;
        _icons = icons;
        _textures = textures;
        _client = client;
        _potions = potions;
        _pluginInterface = pluginInterface;
        _debugRpc = debugRpc;
        _debugRpcState = debugRpcState;
        _localization = localization;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360, 200),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
    }

    public override void PreDraw()
    {
        WindowName = $"{_localization.Translate("config.window_title")}###ConfigWindow"; // AEAssist4 设置
    }

    public override void Draw()
    {
        DrawLanguageSection();
        DrawPotionSection();
        DrawDebugRpcSection();
        DrawProbeSection();
    }

    // 界面语言：只改插件自己的文案，不动游戏语言。默认跟随游戏客户端（Dalamud `UiLanguage`）；
    // 显式选过之后写进配置，此后游戏语言变化不再覆盖它。
    private void DrawLanguageSection()
    {
        UiText.Label(App.Loc("config.language_section")); // 界面语言
        UiText.Wrapped(App.Loc("config.language_hint")); // 只影响插件界面文案，不改变游戏语言；默认跟随游戏客户端语言。

        var chosen = _configuration.UiLanguage;
        var changed = false;
        UiLayout.Width(ComboWidth, () =>
        {
            UiSelect.Combo(App.Loc("config.language_section"), LanguageLabel(chosen), () => // 界面语言
            {
                changed |= DrawLanguageOption(string.Empty, chosen); // 跟随系统
                changed |= DrawLanguageOption("zh-CN", chosen); // 中文（简体）
                changed |= DrawLanguageOption("en", chosen); // English
            });
        });

        if (!changed)
            return;

        // 语言是"看得见"的设置：改完立刻重载，等重启才生效会让人以为没生效。
        _configuration.Save(_pluginInterface);
        _localization.Reload();
    }

    private bool DrawLanguageOption(string code, string chosen)
    {
        if (!UiSelect.Selectable(LanguageLabel(code), string.Equals(chosen, code, StringComparison.Ordinal)))
            return false;
        _configuration.UiLanguage = code;
        return true;
    }

    // 世界探针：把 ACR 每帧看到的世界写进日志，用来对照/修正离线模拟环境。
    //
    // 与调试接口分开一节：那个是"现在是多少"的取数端点，这个是"刚才那几秒发生了什么"的落盘记录。
    // 开关改完立刻落盘，**当帧生效**（探针每次调用都重读配置，不需要重启）。
    private void DrawProbeSection()
    {
        // 配置文件可能没有这一段（或被人手动改成 null）：渲染路径不许因此崩，补一份默认值。
        _configuration.Probe ??= new ProbeSettings();
        UiLayout.Divider();
        UiText.Label(App.Loc("config.probe_section")); // 世界探针
        UiText.Wrapped(App.Loc("config.probe_hint")); // 把战斗循环每帧实际看到的复唱、动画锁、射程、量谱与状态写进日志（每行以 WORLD 开头），用于对照离线模拟环境。默认开启。

        ConfigCheckbox.Draw(App.Loc("config.probe_enabled"), _configuration.Probe.Enabled, enabled => // 记录世界探针日志
        {
            _configuration.Probe.Enabled = enabled;
            _configuration.Save(_pluginInterface);
        });
    }

    // 调试接口：一个只读的取数端点，默认关着。
    //
    // 开关改完**当帧**启停，而不是等重启：让"这是调试用的"变成"这是要重启才生效的"，
    // 会让最常见的用法（出问题了才打开）变成最麻烦的那一种。
    private void DrawDebugRpcSection()
    {
        UiLayout.Divider();
        UiText.Label(App.Loc("config.debug_rpc_section")); // 调试接口
        UiText.Wrapped(App.Loc("config.debug_rpc_hint")); // 在回环地址上开一个只读的取数端点，供排障使用。默认关闭；端口与令牌写在日志目录的 debug-rpc.json 里。

        ConfigCheckbox.Draw(App.Loc("config.debug_rpc_enabled"), _configuration.DebugRpc.Enabled, enabled => // 启用调试接口
        {
            _configuration.DebugRpc.Enabled = enabled;
            _configuration.Save(_pluginInterface);
            if (enabled)
                _debugRpc.Start();
            else
                _debugRpc.Stop();
        });

        // 三态：绑失败（有原因）→ 开着且绑上了（给地址）→ 其余（关着）。
        // 绑失败排在前面：那时 `Bound` 也是 false，但它不是"关着"，读的人需要看到原因。
        var status = _debugRpcState.Status;
        if (status.FailureReason is { } reason)
            UiText.Wrapped(App.Loc("config.debug_rpc_failed", reason)); // 未能监听端口：{0}
        else if (status.Bound)
            UiText.Wrapped(App.Loc("config.debug_rpc_running", status.Url ?? string.Empty)); // 监听中：{0}
        else
            UiText.Wrapped(App.Loc("config.debug_rpc_stopped")); // 已关闭
    }

    // 爆发药：四种主属性各选一瓶。选哪瓶是用户偏好，所以放在宿主设置里而不是 ACR 里。
    private void DrawPotionSection()
    {
        UiText.Label(App.Loc("config.potion_section")); // 爆发药
        UiText.Wrapped(App.Loc("config.potion_hint")); // 为每种主属性各选一瓶。你的职业用哪一瓶由职业的主属性决定，ACR 只说「要吃」，不指定具体物品。
        UiLayout.Divider();

        var items = _data.GetPotionItems();
        if (items.Count == 0)
        {
            UiText.Wrapped(App.Loc("config.potion_empty")); // 物品表里没找到
            return;
        }

        // 当前职业用哪一项高亮出来，用户不用自己去查职业主属性。
        var currentJobStat = _potions.StatForJob(_client.CurrentJob);
        var changed = false;
        foreach (var stat in Enum.GetValues<PotionStat>())
            changed |= DrawPotionCombo(stat, items, stat == currentJobStat);

        // 宿主没有自动刷盘，改完立刻写。
        if (changed)
            _configuration.Save(_pluginInterface);
    }

    private bool DrawPotionCombo(PotionStat stat, IReadOnlyList<PotionItemInfo> items, bool isCurrentJobStat)
    {
        var label = App.Loc(StatLabelKey(stat)); // 力量 / 敏捷 / 智力 / 意力
        if (isCurrentJobStat)
            label += App.Loc("config.potion_current_job"); // （当前职业）

        var chosen = _configuration.CombatRoutine.PotionChoices.TryGetValue(stat, out var picked) ? picked : 0u;

        var changed = false;
        UiLayout.Width(ComboWidth, () =>
        {
            UiSelect.Combo(label, PreviewOf(items, chosen), () =>
            {
                foreach (var item in items)
                {
                    if (item.Stat != stat)
                        continue;
                    if (DrawPotionRow(item, chosen))
                    {
                        _configuration.CombatRoutine.PotionChoices[stat] = item.ItemId;
                        changed = true;
                    }
                }
            });
        });

        return changed;
    }

    // 一行选项：有图标就"图标 + 名称"，没图标就只有名称。图标那块**不能**无条件 SameLine——
    // 取不到纹理时 Selectable 会挂在一个空位上，看起来像缩进了一截。
    private bool DrawPotionRow(PotionItemInfo item, uint chosen)
    {
        var picked = item.ItemId == chosen;
        // 显示名后面接 `##{itemId}`：ImGui 按标签文本做 ID，两瓶名字相同的药会撞 ID 互相串选中态。
        var label = $"{ItemLabel(item)}##{item.ItemId}";

        if (TryGetIconHandle(item.ItemId) is { } handle)
        {
            var clicked = false;
            UiLayout.Row(
                () => UiImage.Scaled(handle, IconSize),
                () => clicked = UiSelect.Selectable(label, picked));
            return clicked;
        }

        return UiSelect.Selectable(label, picked);
    }

    // 取图标句柄；取不到返回 null（图标是装饰，没有就不画，名称照样显示）。
    private ImTextureID? TryGetIconHandle(uint itemId)
    {
        var iconId = _icons.GetPotionIconId(itemId);
        if (iconId <= 0 || _textures.GetIcon((uint)iconId) is not { } icon)
            return null;
        return new ImTextureID(icon.ImGuiHandle);
    }

    // 当前选中的药显示物品名；没选过或选中的物品已不在表里（版本变动）就明确说清楚，不留空。
    private static string PreviewOf(IReadOnlyList<PotionItemInfo> items, uint chosen)
    {
        if (chosen == 0)
            return App.Loc("config.potion_none"); // （未设置）
        foreach (var item in items)
            if (item.ItemId == chosen)
                return item.Name;
        return App.Loc("config.potion_unknown"); // （已失效，请重新选择）
    }

    // 物品名 + 品级。品级是排序依据，也让用户能分辨名字相近的新旧两版药。
    private static string ItemLabel(PotionItemInfo item)
        => App.Loc("config.potion_entry", item.Name, item.ItemLevel); // {0}（品级 {1}）

    private static string StatLabelKey(PotionStat stat) => stat switch
    {
        PotionStat.Strength => "config.potion_str",
        PotionStat.Dexterity => "config.potion_dex",
        PotionStat.Intelligence => "config.potion_int",
        _ => "config.potion_mind"
    };

    // 语言名用各自语言显示：中文界面看到「中文（简体）」，英文界面看到「Chinese (Simplified)」。
    // 手工改配置写进来的未知语言码原样显示，不假装它等于「跟随系统」。
    private static string LanguageLabel(string code) => code switch
    {
        "" => App.Loc("config.language_follow_system"), // 跟随系统
        "zh-CN" => App.Loc("config.language_zh"), // 中文（简体）
        "en" => App.Loc("config.language_en"), // English
        _ => code
    };
}
