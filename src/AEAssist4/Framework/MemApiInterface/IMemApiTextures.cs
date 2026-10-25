namespace AEAssist4.Framework.MemApi;
// 纹理集合 MemApi 接口。

public interface IMemApiTextures
{
    /// <summary>获取指定图标 ID 的纹理</summary>
    IMemApiTexture? GetIcon(uint iconId, bool hiRes = true);
}
