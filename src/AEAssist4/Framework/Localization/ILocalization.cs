using System.Reflection;

namespace AEAssist4.Framework.Localization;

// 国际化服务。按 Dalamud UiLanguage 加载对应 JSON 文案，缺失时回退到英文再回退到 key 本身。
// 语言切换时重新加载并触发 LanguageChanged 事件。
public interface ILocalization
{
    string CurrentLanguage { get; }

    // 翻译 key。带格式参数时对文案做 string.Format；缺失 key 返回 key 本身。
    string Translate(string key, params object?[] args);

    event Action? LanguageChanged;

    // 注册外部翻译源（如 ACR package）。扫描 assembly 内嵌的 loc.{lang}.json 资源，补入全局翻译字典（内置表优先，外部源只补缺失的 key）。
    // sourceId 用于后续注销，通常为 package id。
    void RegisterTranslations(string sourceId, Assembly assembly);

    // 注销外部翻译源并整体重建 overlay（该源贡献的 key 一并消失）。
    void UnregisterTranslations(string sourceId);
}
