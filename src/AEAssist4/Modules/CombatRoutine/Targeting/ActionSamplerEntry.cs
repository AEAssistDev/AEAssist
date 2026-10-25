using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>action sampler 的声明项：candidate prepare 时从 action catalog 冻结出的每动作采样条目（宿主内部，非 ABI）。</summary>
public readonly record struct ActionSamplerEntry(
    // 动作声明键。
    ActionCatalogKey Key,
    // 规范动作 id。
    uint CanonicalId,
    // 动作种类（原始字节值，与 Contracts.ActionKind 对应）。
    byte Kind,
    // 目标兼容性（原始字节值，与 Contracts.ActionTargetCompatibility 对应）。
    byte TargetCompatibility,
    // 是否需要动作替换解析。
    bool RequiresReplacementResolution);
