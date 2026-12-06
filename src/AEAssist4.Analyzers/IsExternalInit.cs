using System.ComponentModel;

namespace System.Runtime.CompilerServices;

/// <summary>
/// netstandard2.0 下支持 init 访问器与位置 readonly record struct 的编译器兼容占位类型。
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
internal static class IsExternalInit
{
}
