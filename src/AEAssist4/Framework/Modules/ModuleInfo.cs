namespace AEAssist4.Framework.Modules;

/// <summary>模块显示元数据（id、本地化 key、排序与图标）。</summary>
public record ModuleInfo(
    // 模块 id（小写，类型名去 Module 后缀）。
    string Id,
    // 本地化显示 key。
    string LocKey,
    // 排序权重。
    int Order,
    // 图标键；空为无图标。
    string Icon = "");
