using AEAssist4.ImGuiEx.Automation;

namespace AEAssist4.Simulator.Automation;

// UI 自动化测试执行报告模型：记录套件/步骤断言结果、布局审计异常与截图验收摘要，导出为 JSON 与 HTML。
internal sealed class UiTestRunReport
{
    public required string Language { get; init; }
    public required string SuiteFilter { get; init; }
    public required int ViewportWidth { get; init; }
    public required int ViewportHeight { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset FinishedAtUtc { get; set; }
    public List<UiTestSuiteReport> Suites { get; } = [];
    public List<UiScreenshotRecord> Screenshots { get; } = [];
    public List<UiLayoutAuditFinding> LayoutFindings { get; } = [];

    public int TotalSteps => Suites.Sum(s => s.Steps.Count);
    public int PassedSteps => Suites.Sum(s => s.Steps.Count(st => st.Passed));
    public int FailedSteps => Suites.Sum(s => s.Steps.Count(st => !st.Passed));
    public int ErrorFindings => LayoutFindings.Count(f => f.IsError);
    public bool AllPassed => FailedSteps == 0 && ErrorFindings == 0 && Screenshots.All(s => s.SanityPassed && s.BaselinePassed);
}

// 单个 UI 测试套件的报告节点（包含步骤列表与整套通过状态）。
internal sealed class UiTestSuiteReport
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public List<UiTestStepReport> Steps { get; } = [];
    public bool Passed => Steps.All(s => s.Passed);
}

// 单个 UI 测试步骤的执行记录（耗时、通过状态与错误信息）。
internal sealed class UiTestStepReport
{
    public required string Name { get; init; }
    public bool Passed { get; set; }
    public long ElapsedMs { get; set; }
    public string? ErrorMessage { get; set; }
}

// 单张截图的像素校验、布局审计与视觉基准对比记录。
internal sealed class UiScreenshotRecord
{
    public required string Name { get; init; }
    public required string RelativePath { get; init; }
    public string? AnnotatedRelativePath { get; init; }
    public string? DiffRelativePath { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required double NonBackgroundRatio { get; init; }
    public required int ColorBuckets { get; init; }
    public required bool SanityPassed { get; init; }
    public required bool BaselinePassed { get; init; }
    public double BaselineDiffRatio { get; init; }
    public string? Note { get; init; }
}
