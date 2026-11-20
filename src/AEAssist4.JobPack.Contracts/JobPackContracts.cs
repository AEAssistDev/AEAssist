using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 一个职业包对外暴露的最小面：身份、量谱种类、事实哈希，以及世界与客户端的两个读取口。
// 宿主只经这个接口认包，不认识具体职业类型（诗人/机工的内容都在包内）。
public interface IJobPack
{
    /// <summary>包 id（稳定、可持久化，与程序集名不必相同）。</summary>
    string Id { get; }

    /// <summary>这个包负责的职业。</summary>
    JobId Job { get; }

    /// <summary>这个包的量谱种类（一个职业对应一个分区）。</summary>
    JobGaugeKind GaugeKind { get; }

    /// <summary>职业事实的哈希：宿主用它判断包声明的表与随包发布的事实是否同源。</summary>
    string FactsHash { get; }

    /// <summary>模拟世界里这个职业的动作/规则表（纯数据）。</summary>
    IJobWorld World { get; }

    /// <summary>真机侧的量谱读数与调试面。</summary>
    IJobClient Client { get; }
}
