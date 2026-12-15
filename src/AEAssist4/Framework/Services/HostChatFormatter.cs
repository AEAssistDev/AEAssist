using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.Services;

/// <summary>
/// 宿主聊天栏输出格式化辅助：统一添加带主题前景色的方块字母 AE 前缀。
/// </summary>
internal static class HostChatFormatter
{
    /// <summary>方块字母 AE 前缀纯文本（BoxedLetterA + BoxedLetterE）。</summary>
    internal const string PrefixGlyphs = "\uE071\uE075";

    /// <summary>前缀使用的游戏内 UIColor 索引（红色，#FF5151）。</summary>
    internal const ushort PrefixColorKey = 539;

    /// <summary>向 <see cref="SeStringBuilder"/> 追加带高亮 AE 方块字母前缀的片段。</summary>
    internal static SeStringBuilder AppendPrefix(SeStringBuilder builder) =>
        builder
            .AddUiForeground(PrefixColorKey)
            .AddText(PrefixGlyphs)
            .AddUiForegroundOff()
            .AddText(" ");

    /// <summary>构造带高亮 AE 方块字母前缀的 <see cref="SeString"/>。</summary>
    internal static SeString Format(string message) =>
        AppendPrefix(new SeStringBuilder())
            .AddText(message ?? string.Empty)
            .Build();

    /// <summary>为已构建好的富文本正文附加高亮 AE 方块字母前缀。</summary>
    internal static SeString Format(SeString body) =>
        AppendPrefix(new SeStringBuilder())
            .Append(body)
            .Build();

    /// <summary>向聊天栏输出带 AE 前缀的普通消息。</summary>
    internal static void Print(IChatGui chatGui, string message) =>
        chatGui.Print(Format(message));

    /// <summary>向聊天栏输出带 AE 前缀的富文本消息。</summary>
    internal static void Print(IChatGui chatGui, SeString body) =>
        chatGui.Print(Format(body));

    /// <summary>向聊天栏输出带 AE 前缀的错误消息。</summary>
    internal static void PrintError(IChatGui chatGui, string message) =>
        chatGui.PrintError(Format(message));
}
