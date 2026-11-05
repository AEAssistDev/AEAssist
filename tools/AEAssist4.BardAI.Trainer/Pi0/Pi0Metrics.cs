namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>留出指标：决策点数、掩码内 top-1 命中率、平均 NLL。top-1 与 NLL 只是读数，不是验收（计划 §1）。</summary>
public sealed record Pi0Metrics(int Count, double Top1, double MeanNll)
{
    /// <summary>在一组决策点上评估模型。</summary>
    public static Pi0Metrics Evaluate(Pi0Model model, IReadOnlyList<Pi0DecisionPoint> points)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
            return new Pi0Metrics(0, double.NaN, double.NaN);
        var hits = 0;
        var nll = 0d;
        foreach (var point in points)
        {
            if (model.Argmax(point.Features, point.Mask) == point.Label)
                hits++;
            nll += model.Nll(point.Features, point.Mask, point.Label);
        }

        return new Pi0Metrics(points.Count, hits / (double)points.Count, nll / points.Count);
    }
}
