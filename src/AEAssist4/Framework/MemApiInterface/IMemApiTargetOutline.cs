using System.Numerics;

namespace AEAssist4.Framework.MemApi;

// 框架线程上的单目标模型描边与屏幕标记。
public interface IMemApiTargetOutline
{
    /// <summary>标记在游戏视口内的坐标；目标不在画面内或未显示提示时为 null。</summary>
    Vector2? MarkerPosition { get; }

    /// <summary>更新指定模型的视觉提示；对象不可用或传入 null 时撤下旧提示。</summary>
    void Update((ulong ObjectId, uint DataId)? target);
}
