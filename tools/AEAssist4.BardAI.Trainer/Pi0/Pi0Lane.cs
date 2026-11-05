namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>π₀ 决策所在的车道：GCD 就绪点，或 oGCD 织入槽（其中可选 NONE）。</summary>
public enum Pi0Lane : byte
{
    /// <summary>GCD 车道。</summary>
    Gcd = 0,

    /// <summary>oGCD 车道（织入槽）。</summary>
    Ogcd = 1,
}
