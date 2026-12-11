using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

/// <summary>职业包契约 ABI 版本常量：用于宿主加载职业包时的显式版本握手。</summary>
public static class JobPackContractVersion
{
    /// <summary>当前职业包契约 ABI 版本。</summary>
    public const int Current = 1;

    /// <summary>宿主支持的最低职业包契约 ABI 版本。</summary>
    public const int MinSupported = 1;
}

/// <summary>职业包对外入口契约，向宿主提供职业身份、量谱类型、事实指纹及模拟/真机读取接口。</summary>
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

    /// <summary>职业包所针对的契约 ABI 版本（默认返回 1 以保持已有职业包源码与二进制兼容）。</summary>
    int ContractVersion => 1;

    /// <summary>模拟世界里这个职业的动作/规则表（纯数据）。</summary>
    IJobWorld World { get; }

    /// <summary>真机侧的量谱读数与调试面。</summary>
    IJobClient Client { get; }
}
