using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>把特职 rotation 回调整理为基础职业可用的 rotation：帧归一、量谱透传与缺省兜底、只保留 30 级动作。</summary>
internal static class BaseClassRotationWrapper
{
    public static Rotation Wrap(FrozenRotation frozen, JobId job, string rotationId)
    {
        var gauge = BaseClassDefaultGauge.For(job);
        var expectedGaugeKind = JobCatalog.For(job)?.GaugeKind;
        var frameAdapter = new BaseClassFrame(job, expectedGaugeKind, gauge);
        var rotation = Rotation.Create()
            .ActionCatalog(FilterCatalog(frozen.ActionCatalog, job))
            .Ui(BaseClassUi.Build(rotationId))
            .StandalonePanels(new BaseClassDebugPanel($"{rotationId}-debug"));

        if (frozen.Facts.Count > 0)
            rotation.Facts(frozen.Facts.ToArray());
        if (frozen.Enter is { } enter)
            rotation.OnEnter(enter);
        if (frozen.Exit is { } exit)
            rotation.OnExit(exit);
        rotation.OnDispose(() =>
        {
            try
            {
                frozen.Dispose?.Invoke();
            }
            finally
            {
                frozen.ClearDelegates();
            }
        });
        if (frozen.Update is { } update)
            rotation.OnUpdate((frame, context) =>
            {
                if (frame is BaseClassFrame)
                {
                    update(frame, context);
                    return;
                }

                var previous = frameAdapter.Swap(frame);
                try
                {
                    update(frameAdapter, context);
                }
                finally
                {
                    frameAdapter.Restore(previous);
                }
            });
        if (frozen.Events is { } events)
            rotation.Events((executionEvent, frame, context) =>
            {
                if (frame is BaseClassFrame)
                {
                    events(executionEvent, frame, context);
                    return;
                }

                var previous = frameAdapter.Swap(frame);
                try
                {
                    events(executionEvent, frameAdapter, context);
                }
                finally
                {
                    frameAdapter.Restore(previous);
                }
            });
        if (frozen.AoeTargeting is { } aoe)
            rotation.AoeTargeting((frame, context, targets) =>
            {
                if (frame is BaseClassFrame)
                    return aoe(frame, context, targets);

                var previous = frameAdapter.Swap(frame);
                try
                {
                    return aoe(frameAdapter, context, targets);
                }
                finally
                {
                    frameAdapter.Restore(previous);
                }
            });
        if (frozen.Mitigation is { } mitigation)
            rotation.Mitigation((frame, context, request) =>
            {
                if (frame is BaseClassFrame)
                    return mitigation(frame, context, request);

                var previous = frameAdapter.Swap(frame);
                try
                {
                    return mitigation(frameAdapter, context, request);
                }
                finally
                {
                    frameAdapter.Restore(previous);
                }
            });
        if (frozen.TankBusterMitigation is { } tankBuster)
            rotation.TankBusterMitigation(
                (frame, context, request) =>
                {
                    if (frame is BaseClassFrame)
                        return tankBuster(frame, context, request);

                    var previous = frameAdapter.Swap(frame);
                    try
                    {
                        return tankBuster(frameAdapter, context, request);
                    }
                    finally
                    {
                        frameAdapter.Restore(previous);
                    }
                },
                frozen.IncludePartyTankBusterTargets);

        foreach (var registration in frozen.Resolvers)
        {
            if (!frozen.ResolverHandlers.TryGetValue(registration.Key, out var handler))
                continue;
            var separator = registration.Key.IndexOf(':');
            var name = separator >= 0 ? registration.Key[(separator + 1)..] : registration.Key;
            rotation.Resolver(registration.Lane, name, (frame, context) =>
            {
                if (frame is BaseClassFrame)
                    return handler(frame, context);

                var previous = frameAdapter.Swap(frame);
                try
                {
                    return handler(frameAdapter, context);
                }
                finally
                {
                    frameAdapter.Restore(previous);
                }
            });
        }

        return rotation;
    }

    private static ActionCatalog FilterCatalog(ActionCatalog catalog, JobId job)
    {
        var definition = JobCatalog.For(job);
        if (definition is null)
            return catalog;

        var allowed = new HashSet<uint>();
        foreach (var action in definition.World.ActionsForLevel(30))
        {
            if (action.Level > 30)
                continue;
            allowed.Add(action.ActionId);
            if (action.CanonicalId != 0)
                allowed.Add(action.CanonicalId);
            if (action.ReplacementInto != 0 && action.ReplacementMinLevel <= 30)
                allowed.Add(action.ReplacementInto);
        }

        var entries = catalog.Entries
            .Where(entry => entry.Kind == ActionKind.Potion || allowed.Contains(entry.CanonicalId))
            .ToArray();
        return new ActionCatalog(entries);
    }
}

/// <summary>基础职业 rotation 的最小界面：独立窗格与更新日志，不暴露特职专属设置。</summary>
internal static class BaseClassUi
{
    public static RotationUi Build(string rotationId) =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane($"{rotationId}-controls", "ai.bc.overlay.controls_title", 1)
            .ConfigureHotkeysPane($"{rotationId}-hotkeys", "ai.bc.overlay.hotkeys_title", 1)
            .AddChangelog("1.0.0", "2026-12-24", "ai.bc.changelog.1_0_0.title", "ai.bc.changelog.1_0_0.body")
            .Build();
}

/// <summary>基础职业 rotation 的通用调试面板。</summary>
internal sealed class BaseClassDebugPanel(string panelKey) : PriorityDebugPanelBase
{
    public override string PanelKey { get; } = panelKey;
    public override string TitleKey => "ai.bc.debug.title";

    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
    }
}
