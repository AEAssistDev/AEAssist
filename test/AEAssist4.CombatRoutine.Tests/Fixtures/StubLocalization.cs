using System.Reflection;
using AEAssist4.Framework.Localization;

namespace AEAssist4.CombatRoutine.Tests;

// `ILocalization` 的替身（S16）：原样返回 key/格式串，不查任何表、不注册任何资源。
//
// 两处调用点原先各持一份，差别只在 `Translate` 带不带 `string.Format`。合并后**一律格式化**
// （无参调用就是原样返回）：宿主文案里带占位符的那几条要的正是格式化，而不带参数的键走 `string.Format`
// 与直接返回 key 等价。
//
// **要测真 `LocalizationService` 的 overlay/坏资源语义时别用它**——那类断言要真实现，
// 装法见 `ProductionAcceptanceTests.RotationManagerFixture(realLocalization: true)`。
internal sealed class StubLocalization : ILocalization
{
    public string CurrentLanguage => "en";

    public string Translate(string key, params object?[] args) => args.Length > 0 ? string.Format(key, args) : key;

    public event Action? LanguageChanged { add { } remove { } }

    public void RegisterTranslations(string sourceId, Assembly assembly) { }

    public void UnregisterTranslations(string sourceId) { }
}
