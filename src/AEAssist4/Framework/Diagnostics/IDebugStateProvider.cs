using System.Text.Json.Nodes;

namespace AEAssist4.Framework.Diagnostics;

// 一个 section 的数据源。
//
// **接口在 Framework、实现在各 Modules**——与 IFrameworkUpdate 同一个模式。这样传输层不必认识
// 任何具体 section，Framework 层也不必引用 Modules（那会破 Framework/AGENTS.md 的分层）。
internal interface IDebugStateProvider
{
    // 本 provider 拥有的 section。说明给 /where 用。
    IReadOnlyList<DebugSectionInfo> Sections { get; }

    // 把 `section` 投影进 `target`。
    //
    // 返回 false = 这个 section 当前**没有内容**（尚未发布），投影器记成 NotPublished；
    // 抛异常 = provider 故障，投影器记成 ProviderFault。**两种都不会影响别的 section**。
    //
    // 调用发生在**框架线程**上（取值必须在那里），所以实现不许阻塞、不许做磁盘 I/O。
    // 集合类读数请先用传进来的 limits 自己截：投影器还会兜底裁一次，但那时你已经把一大坨拷出来了。
    bool Project(string section, JsonObject target, DebugProjectionLimits limits);
}
