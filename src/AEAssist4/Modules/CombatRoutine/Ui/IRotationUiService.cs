using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;

namespace AEAssist4.CombatRoutine.Ui;

public interface IRotationUiService
{
    /// <summary>建一次会话。<paramref name="catalog"/> 供浮层把热键绑定解析成动作图标（可缺省：缺省时只按声明里的图标字段画）。</summary>
    IRotationUiSession CreateSession(RotationIdentity identity, PackageSessionKey sessionKey, string directory, RotationUi definition, IReadOnlySet<string> commands, ActionCatalog? catalog = null);
    IRotationUiSession? Current { get; }
    void SetCurrent(IRotationUiSession? session);
}
