using System.Numerics;
using AEAssist4.Mechanics;
using AEAssist4.Scripting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AEAssist4.DutyDataGen;

/// <summary>
/// 危险原语几何/时间窗常量与 <c>ActionId</c>/<c>RegisterOwnedActionId</c> 归属静态防退化护栏检查器：
/// 1. 检查 <c>HazardSpec</c>（静态工厂与对象初始化器）、<c>SimpleAoeComponent</c> 与 <c>DutyEcsBuilder.SimpleAoe</c> 的常量非有限/非正几何尺寸、内径 &gt;= 外径、扇形半角越界及 <c>EndSec &lt; StartSec</c>（Error）；
/// 2. 检查 <c>RegisterOwnedActionId(0u)</c>（含 Headmarker/Tether 零常量）、读条/技能驱动组件的常量 <c>ActionId = 0</c>（Error）；
/// 3. 检查 <c>RegisterOwnedIds</c> 内的重复常量注册，以及读条驱动组件中 <c>HazardSpec.ActionId</c> 与 <c>RegisterOwnedActionId</c> 的漏注册失配（Warning）。
/// </summary>
internal static class HazardAndActionGuardrailChecker
{
    private const double ConeHalfAnglePiTolerance = 1e-4d;
    private const int MaxConstEvalDepth = 8;
    private const double RollingShortEndSecMaxDelta = 2.5d;

    /// <summary>历史包存量豁免清单（按副本键/相对路径/规则码精确匹配，禁止扩写宽泛豁免）。</summary>
    internal static readonly HashSet<LegacyAllowlistEntry> LegacyBaselineAllowlist = [];

    /// <summary>
    /// 暂挂豁免清单（当前已随 Batch 2 修复清空，保持与 <see cref="LegacyBaselineAllowlist"/> 同为空）。
    /// </summary>
    internal static readonly HashSet<LegacyAllowlistEntry> PendingRemediationAllowlist = [];

    internal readonly record struct LegacyAllowlistEntry(string GroupKey, string RelativePath, string RuleCode);

    private static void EmitPromoted(
        string groupKey,
        string relPath,
        string ruleCode,
        string message,
        Action<string> addError,
        Action<string> addWarning)
    {
        var entry = new LegacyAllowlistEntry(groupKey, relPath, ruleCode);
        if (LegacyBaselineAllowlist.Contains(entry) || PendingRemediationAllowlist.Contains(entry))
            addWarning(message);
        else
            addError(message);
    }

    /// <summary>对一组副本脚本源码执行全部危险原语几何与 ActionId 归属护栏检查。</summary>
    public static void CheckSyntaxTrees(
        string groupKey,
        ScriptSource[] sources,
        Action<string> addError,
        Action<string> addWarning)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(addError);
        ArgumentNullException.ThrowIfNull(addWarning);

        for (var i = 0; i < sources.Length; i++)
        {
            var src = sources[i];
            if (string.IsNullOrEmpty(src.SourceText))
                continue;

            var tree = CSharpSyntaxTree.ParseText(src.SourceText, path: src.RelativePath);
            var root = tree.GetRoot();
            var constTable = ConstSymbolTable.Build(root);

            CheckRegisterOwnedCalls(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckHazardFactoryAndBuilderInvocations(groupKey, src.RelativePath, root, constTable, addError);
            CheckObjectCreations(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckOnUntetheredZeroTolerance(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckZeroIdWipeLoops(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckComponentActionIdCrossChecks(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckComponentIconAndTetherCrossChecks(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckLoopConstantHazardIds(groupKey, src.RelativePath, root, constTable, addError, addWarning);
            CheckUnclampedEndSecWithMaxNow(groupKey, src.RelativePath, root, addError, addWarning);
            CheckRollingShortPersistentEndSec(groupKey, src.RelativePath, root, constTable, addWarning);
            CheckMultiSlotCastFinishWithoutCaster(groupKey, src.RelativePath, root, constTable, addWarning);
            CheckMissingCastHazardActionId(groupKey, src.RelativePath, root, addError, addWarning);
        }
    }

    private static void CheckRegisterOwnedCalls(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var methodName = GetInvokedMethodName(inv);
            if (methodName is not ("RegisterOwnedActionId" or "RegisterOwnedHeadmarkerId" or "RegisterOwnedTetherId"))
                continue;

            var args = inv.ArgumentList.Arguments;
            if (args.Count != 1)
                continue;

            var expr = args[0].Expression;
            if (constTable.TryEvaluateLong(expr, inv, out var idVal))
            {
                if (idVal <= 0L)
                {
                    var line = GetLine(inv);
                    addError($"[script:{groupKey}] {relPath}:{line} {methodName} must not register constant zero/non-positive ID ({expr}).");
                }
                else if (methodName == "RegisterOwnedTetherId" && idVal > 1000L)
                {
                    var line = GetLine(inv);
                    EmitPromoted(
                        groupKey,
                        relPath,
                        "DG_TETHER_ID_RANGE",
                        $"[script:{groupKey}] {relPath}:{line} [DG_TETHER_ID_RANGE] RegisterOwnedTetherId({idVal}u) exceeds typical FFXIV TetherId range (<=1000); verify this is not an ActionId.",
                        addError,
                        addWarning);
                }
            }
        }

        // Duplicate redundant constant registrations within the same RegisterOwnedIds method scope.
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Identifier.ValueText != "RegisterOwnedIds")
                continue;

            SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
            if (body is null)
                continue;

            var seenByBucketAndBranch = new Dictionary<(string Method, SyntaxNode BranchScope), HashSet<long>>();
            foreach (var inv in body.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                var methodName = GetInvokedMethodName(inv);
                if (methodName is not ("RegisterOwnedActionId" or "RegisterOwnedHeadmarkerId" or "RegisterOwnedTetherId"))
                    continue;
                if (inv.ArgumentList.Arguments.Count != 1)
                    continue;

                var argExpr = inv.ArgumentList.Arguments[0].Expression;
                if (!constTable.TryEvaluateLong(argExpr, inv, out var idVal) || idVal <= 0L)
                    continue;

                var branchScope = GetEnclosingBranchScope(inv, body);
                var rootKey = (methodName, body);
                var scopedKey = (methodName, branchScope);

                var alreadyAtRoot = seenByBucketAndBranch.TryGetValue(rootKey, out var rootSet) && rootSet.Contains(idVal);
                if (!seenByBucketAndBranch.TryGetValue(scopedKey, out var branchSet))
                {
                    branchSet = [];
                    seenByBucketAndBranch[scopedKey] = branchSet;
                }

                if (alreadyAtRoot || !branchSet.Add(idVal))
                {
                    var line = GetLine(inv);
                    addWarning(
                        $"[script:{groupKey}] {relPath}:{line} Duplicate redundant {methodName}({idVal}u) registration in RegisterOwnedIds.");
                }
            }
        }
    }

    private static SyntaxNode GetEnclosingBranchScope(SyntaxNode node, SyntaxNode methodBody)
    {
        var cur = node.Parent;
        while (cur is not null && cur != methodBody)
        {
            if (cur.Parent is IfStatementSyntax ifStmt)
            {
                if (cur == ifStmt.Statement || (ifStmt.Else is not null && cur == ifStmt.Else))
                    return cur;
            }
            else if (cur is ElseClauseSyntax or SwitchSectionSyntax or ConditionalExpressionSyntax)
            {
                return cur;
            }
            cur = cur.Parent;
        }
        return methodBody;
    }

    private static void CheckHazardFactoryAndBuilderInvocations(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Expression is not MemberAccessExpressionSyntax ma)
                continue;

            var receiverName = GetSimpleTypeName(ma.Expression);
            var methodName = ma.Name.Identifier.ValueText;
            var args = inv.ArgumentList.Arguments;
            var line = GetLine(inv);

            if (receiverName == "HazardSpec")
            {
                CheckHazardSpecFactoryCall(groupKey, relPath, line, inv, methodName, args, constTable, addError);
                continue;
            }

            if (methodName == "SimpleAoe" && args.Count >= 3)
            {
                CheckDutyEcsSimpleAoeCall(groupKey, relPath, line, inv, args, constTable, addError);
            }
            else if (methodName == "Action" && args.Count >= 2 && IsDutyEcsBuilderCall(inv, ma))
            {
                var aidArg = FindArgument(args, 0, "actionId");
                if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, inv, out var aidVal) && aidVal <= 0L)
                    addError($"[script:{groupKey}] {relPath}:{line} DutyEcsBuilder.Action must not use constant zero/non-positive actionId ({aidArg.Expression}).");
            }
        }
    }

    private static bool IsDutyEcsBuilderCall(InvocationExpressionSyntax inv, MemberAccessExpressionSyntax ma)
    {
        var enclosingMethod = inv.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (enclosingMethod is null)
            return false;

        var receiverId = ma.Expression is IdentifierNameSyntax id ? id.Identifier.ValueText : null;
        if (receiverId is null)
            return false;

        foreach (var p in enclosingMethod.ParameterList.Parameters)
        {
            if (p.Identifier.ValueText == receiverId && p.Type is not null && GetSimpleTypeName(p.Type) == "DutyEcsBuilder")
                return true;
        }
        return false;
    }

    private static void CheckHazardSpecFactoryCall(
        string groupKey,
        string relPath,
        int line,
        SyntaxNode contextNode,
        string methodName,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var target = $"HazardSpec.{methodName}";
        switch (methodName)
        {
            case "Circle":
                CheckFiniteVector2Arg(groupKey, relPath, line, target, args, 0, "originXZ", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 1, "radiusYalms", contextNode, constTable, addError);
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 2, "startSec", 3, "endSec", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 7, "dangerWeight", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 11, "actionId", contextNode, constTable, addError);
                break;

            case "Donut":
            {
                CheckFiniteVector2Arg(groupKey, relPath, line, target, args, 0, "originXZ", contextNode, constTable, addError);
                var hasInner = TryCheckNonNegativeArg(groupKey, relPath, line, target, args, 1, "innerRadiusYalms", contextNode, constTable, addError, out var innerVal);
                var hasOuter = TryCheckPositiveArg(groupKey, relPath, line, target, args, 2, "outerRadiusYalms", contextNode, constTable, addError, out var outerVal);
                if (hasInner && hasOuter && double.IsFinite(innerVal) && double.IsFinite(outerVal) && outerVal <= innerVal)
                {
                    addError($"[script:{groupKey}] {relPath}:{line} {target} requires outerRadiusYalms ({outerVal}) > innerRadiusYalms ({innerVal}).");
                }
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 3, "startSec", 4, "endSec", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 8, "dangerWeight", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 10, "actionId", contextNode, constTable, addError);
                break;
            }

            case "Cone":
                CheckFiniteVector2Arg(groupKey, relPath, line, target, args, 0, "originXZ", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 1, "facingRad", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 2, "radiusYalms", contextNode, constTable, addError);
                CheckConeHalfAngleArg(groupKey, relPath, line, target, args, 3, "halfAngleRad", contextNode, constTable, addError);
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 4, "startSec", 5, "endSec", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 9, "dangerWeight", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 11, "angularVelocityRadPerSec", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 12, "motionRefSec", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 14, "actionId", contextNode, constTable, addError);
                break;

            case "Rect":
                CheckFiniteVector2Arg(groupKey, relPath, line, target, args, 0, "originXZ", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 1, "facingRad", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 2, "lengthYalms", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 3, "halfWidthYalms", contextNode, constTable, addError);
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 4, "startSec", 5, "endSec", contextNode, constTable, addError);
                CheckNonNegativeArg(groupKey, relPath, line, target, args, 6, "backLengthYalms", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 10, "dangerWeight", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 12, "angularVelocityRadPerSec", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 13, "motionRefSec", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 15, "actionId", contextNode, constTable, addError);
                break;

            case "Cross":
                CheckFiniteVector2Arg(groupKey, relPath, line, target, args, 0, "originXZ", contextNode, constTable, addError);
                CheckFiniteArg(groupKey, relPath, line, target, args, 1, "facingRad", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 2, "lengthYalms", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 3, "halfWidthYalms", contextNode, constTable, addError);
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 4, "startSec", 5, "endSec", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 9, "dangerWeight", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 11, "actionId", contextNode, constTable, addError);
                break;

            case "Polygon":
            {
                var vertsArg = FindArgument(args, 0, "vertices");
                if (vertsArg is not null && TryGetCollectionElementCount(vertsArg.Expression, out var count) && (count < 3 || count > 8))
                    addError($"[script:{groupKey}] {relPath}:{line} {target} requires 3..8 vertices (got {count}).");
                CheckTimeWindowArgs(groupKey, relPath, line, target, args, 1, "startSec", 2, "endSec", contextNode, constTable, addError);
                CheckPositiveArg(groupKey, relPath, line, target, args, 6, "dangerWeight", contextNode, constTable, addError);
                CheckExplicitCastDrivenZeroActionIdArg(groupKey, relPath, line, target, args, 8, "actionId", contextNode, constTable, addError);
                break;
            }
        }
    }

    private static void CheckDutyEcsSimpleAoeCall(
        string groupKey,
        string relPath,
        int line,
        SyntaxNode contextNode,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        const string target = "DutyEcsBuilder.SimpleAoe";
        var aidArg = FindArgument(args, 0, "actionId");
        if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, contextNode, out var aidVal) && aidVal <= 0L)
            addError($"[script:{groupKey}] {relPath}:{line} {target} must not use constant zero/non-positive actionId ({aidArg.Expression}).");

        var isChargeArg = FindArgument(args, 6, "isCharge");
        var isCharge = isChargeArg is not null && TryEvaluateConstantBool(isChargeArg.Expression, out var bVal) && bVal;
        if (isCharge)
        {
            var originArg = FindArgument(args, 5, "originSource");
            if (originArg is not null && IsExplicitCastLocationOrigin(originArg.Expression))
            {
                addError(
                    $"[script:{groupKey}] {relPath}:{line} [DG_CHARGE_RECT_CAST_LOCATION] {target} sets isCharge=true with explicit AoeOriginSource.CastLocation; charge rectangles must originate at SourceActor.");
            }
        }

        var shapeArg = FindArgument(args, 1, "shape");
        if (shapeArg is not null && TryEvaluateHazardShape(shapeArg.Expression, out var shape))
        {
            var effectiveShape = isCharge ? HazardShape.Rect : shape;
            ValidateParameterizedShapeArgs(
                groupKey, relPath, line, target, effectiveShape, isCharge,
                FindArgument(args, 2, "param1"),
                FindArgument(args, 3, "param2"),
                FindArgument(args, 4, "param3"),
                contextNode, constTable, addError);
        }

        CheckPositiveArg(groupKey, relPath, line, target, args, 7, "defaultDurationSec", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 8, "dangerWeight", contextNode, constTable, addError);
    }

    private static void CheckObjectCreations(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var creation in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            var typeName = ResolveCreatedTypeName(creation);
            var line = GetLine(creation);

            if (typeName == "SimpleAoeComponent" && creation.ArgumentList is { Arguments: var aoeArgs })
            {
                CheckSimpleAoeComponentCtor(groupKey, relPath, line, creation, aoeArgs, constTable, addError);
                continue;
            }

            if (typeName is "VoidzoneComponent" or "Voidzone" && creation.ArgumentList is { Arguments: var vzArgs })
            {
                CheckVoidzoneComponentCtor(groupKey, relPath, line, typeName, creation, vzArgs, constTable, addError);
                continue;
            }

            if (typeName is "KnockbackComponent" or "Knockback" && creation.ArgumentList is { Arguments: var kbArgs })
            {
                CheckKnockbackComponentCtor(groupKey, relPath, line, typeName, creation, kbArgs, constTable, addError);
                continue;
            }

            if (typeName == "TetherComponent" && creation.ArgumentList is { Arguments: var tetherArgs })
            {
                CheckTetherComponentCtor(groupKey, relPath, line, creation, tetherArgs, constTable, addError, addWarning);
                continue;
            }

            if (typeName == "HazardSpec" && creation.Initializer is not null)
            {
                CheckHazardSpecInitializer(groupKey, relPath, line, creation, creation.Initializer, constTable, addError);
            }
        }
    }

    private static void CheckVoidzoneComponentCtor(
        string groupKey,
        string relPath,
        int line,
        string target,
        SyntaxNode contextNode,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        CheckPositiveArg(groupKey, relPath, line, target, args, 1, "radiusYalms", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 4, "dropDurationSec", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 5, "dangerWeight", contextNode, constTable, addError);
        CheckNonNegativeArg(groupKey, relPath, line, target, args, 8, "moveHintLength", contextNode, constTable, addError);
        CheckNoZeroConstantIdArrayArg(groupKey, relPath, line, target, args, 10, "entityDataIds", contextNode, constTable, addError);
        CheckNoZeroConstantIdArrayArg(groupKey, relPath, line, target, args, 11, "dropActionIds", contextNode, constTable, addError);
    }

    private static void CheckKnockbackComponentCtor(
        string groupKey,
        string relPath,
        int line,
        string target,
        SyntaxNode contextNode,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var aidArg = FindArgument(args, 1, "actionId");
        if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, contextNode, out var aidVal) && aidVal <= 0L)
            addError($"[script:{groupKey}] {relPath}:{line} {target} must not use constant zero/non-positive actionId ({aidArg.Expression}).");

        var distArg = FindArgument(args, 2, "distanceYalms");
        if (distArg is not null && constTable.TryEvaluateDouble(distArg.Expression, contextNode, out var distVal)
            && (!double.IsFinite(distVal) || Math.Abs(distVal) <= 1e-6d))
        {
            addError($"[script:{groupKey}] {relPath}:{line} {target} argument 'distanceYalms' must be finite and non-zero (got {distArg.Expression}).");
        }

        CheckPositiveArg(groupKey, relPath, line, target, args, 6, "durationSec", contextNode, constTable, addError);
        CheckNonNegativeArg(groupKey, relPath, line, target, args, 11, "minDistanceYalms", contextNode, constTable, addError);
    }

    private static void CheckTetherComponentCtor(
        string groupKey,
        string relPath,
        int line,
        SyntaxNode contextNode,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        const string target = "TetherComponent";
        CheckNonNegativeArg(groupKey, relPath, line, target, args, 3, "distanceYalms", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 4, "durationSec", contextNode, constTable, addError);

        var tetherIdArg = FindArgument(args, 1, "tetherId");
        if (tetherIdArg is not null
            && constTable.TryEvaluateLong(tetherIdArg.Expression, contextNode, out var tidVal)
            && tidVal > 1000L)
        {
            EmitPromoted(
                groupKey,
                relPath,
                "DG_TETHER_ID_RANGE",
                $"[script:{groupKey}] {relPath}:{line} [DG_TETHER_ID_RANGE] {target} tetherId {tidVal}u exceeds typical FFXIV TetherId range (<=1000); verify this is not an ActionId.",
                addError,
                addWarning);
        }

        var badTetherIdArg = FindArgument(args, 10, "badTetherId");
        if (badTetherIdArg is not null
            && constTable.TryEvaluateLong(badTetherIdArg.Expression, contextNode, out var badTidVal)
            && badTidVal > 1000L)
        {
            EmitPromoted(
                groupKey,
                relPath,
                "DG_TETHER_ID_RANGE",
                $"[script:{groupKey}] {relPath}:{line} [DG_TETHER_ID_RANGE] {target} badTetherId {badTidVal}u exceeds typical FFXIV TetherId range (<=1000); verify this is not an ActionId.",
                addError,
                addWarning);
        }

        var aoeShapeArg = FindArgument(args, 12, "aoeShape");
        if (aoeShapeArg is not null
            && !aoeShapeArg.Expression.IsKind(SyntaxKind.NullLiteralExpression)
            && !aoeShapeArg.Expression.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            var graceArg = FindArgument(args, 15, "untetherGraceSec");
            var missingOrZeroGrace = graceArg is null
                || (constTable.TryEvaluateDouble(graceArg.Expression, contextNode, out var graceVal) && graceVal <= 0d);
            if (missingOrZeroGrace)
            {
                EmitPromoted(
                    groupKey,
                    relPath,
                    "DG_TETHER_AOE_ZERO_GRACE",
                    $"[script:{groupKey}] {relPath}:{line} [DG_TETHER_AOE_ZERO_GRACE] {target} emits AoE ({aoeShapeArg.Expression}) without positive untetherGraceSec; TetherBroken may arrive 100-300ms before ActionEffect.",
                    addError,
                    addWarning);
            }
        }
    }

    private static void CheckNoZeroConstantIdArrayArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int posIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var arg = FindArgument(args, posIndex, paramName);
        if (arg is null)
            return;

        foreach (var elem in EnumerateCollectionElements(arg.Expression))
        {
            if (constTable.TryEvaluateLong(elem, contextNode, out var idVal) && idVal <= 0L)
            {
                addError($"[script:{groupKey}] {relPath}:{line} {target} argument '{paramName}' must not contain constant zero/non-positive ID ({elem}).");
            }
        }
    }

    private static IEnumerable<ExpressionSyntax> EnumerateCollectionElements(ExpressionSyntax expr)
    {
        switch (expr)
        {
            case CollectionExpressionSyntax col:
                foreach (var e in col.Elements)
                {
                    if (e is ExpressionElementSyntax ee)
                        yield return ee.Expression;
                }
                break;

            case ArrayCreationExpressionSyntax arr when arr.Initializer is not null:
                foreach (var e in arr.Initializer.Expressions)
                    yield return e;
                break;

            case ImplicitArrayCreationExpressionSyntax iarr:
                foreach (var e in iarr.Initializer.Expressions)
                    yield return e;
                break;
        }
    }

    private static void CheckOnUntetheredZeroTolerance(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Identifier.ValueText != "OnUntethered")
                continue;
            if (!method.Modifiers.Any(static m => m.IsKind(SyntaxKind.OverrideKeyword)))
                continue;
            if (method.ParameterList.Parameters.Count < 2)
                continue;

            SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
            if (body is null)
                continue;

            var sourceParamName = method.ParameterList.Parameters[0].Identifier.ValueText;
            var tetherParamName = method.ParameterList.Parameters[1].Identifier.ValueText;
            var tetherIdAliases = CollectTetherIdAliases(body, tetherParamName);

            // Distinguish an early-return filter guard (`if (tid != 0 && tid != A) return;`)
            // from an actual zero-handling branch (`if (tid == 0 || tid == A) { ... }`).
            var methodHasZeroHandlingBranch = MethodHasZeroHandlingBranch(body, tetherParamName, tetherIdAliases, constTable);
            var methodHasZeroFilterGuard = MethodHasZeroFilterGuard(body, tetherParamName, tetherIdAliases, constTable);

            foreach (var ifStmt in body.DescendantNodesAndSelf().OfType<IfStatementSyntax>())
            {
                // Skip nested else-if chains whose outer if already checked TetherId == 0u.
                if (ifStmt.Parent is ElseClauseSyntax)
                    continue;

                if (!ReferencesTetherId(ifStmt.Condition, tetherParamName, tetherIdAliases))
                    continue;

                var zeroEval = TryEvaluateTetherIdConditionForZero(
                    ifStmt.Condition, tetherParamName, tetherIdAliases, ifStmt, constTable);

                if (IsSkipOrReturnStatement(ifStmt.Statement) && ifStmt.Else is null)
                {
                    if (zeroEval == true)
                    {
                        var line = GetLine(ifStmt);
                        addError(
                            $"[script:{groupKey}] {relPath}:{line} [DG_UNTETHERED_MISSING_ZERO] OnUntethered drops TetherBroken events with TetherId == 0u (guard '{ifStmt.Condition}' exits when TetherId == 0u; allow 0u explicitly).");
                    }
                }
                else if (zeroEval == false
                    && !methodHasZeroHandlingBranch
                    && !ElseChainAcceptsZeroTetherId(ifStmt.Else, tetherParamName, tetherIdAliases, constTable))
                {
                    var line = GetLine(ifStmt);
                    var msg = $"[script:{groupKey}] {relPath}:{line} [DG_UNTETHERED_MISSING_ZERO] OnUntethered filters TetherId ('{ifStmt.Condition}') without allowing TetherId == 0u.";
                    if (methodHasZeroFilterGuard)
                        EmitPromoted(groupKey, relPath, "DG_UNTETHERED_MISSING_ZERO", msg, addError, addWarning);
                    else
                        addError(msg);
                }
            }

            foreach (var sw in body.DescendantNodesAndSelf().OfType<SwitchStatementSyntax>())
            {
                if (!IsTetherIdAccess(sw.Expression, tetherParamName, tetherIdAliases))
                    continue;
                if (!SwitchStatementAcceptsZero(sw, constTable))
                {
                    var line = GetLine(sw);
                    EmitPromoted(
                        groupKey,
                        relPath,
                        "DG_UNTETHERED_MISSING_ZERO",
                        $"[script:{groupKey}] {relPath}:{line} [DG_UNTETHERED_MISSING_ZERO] OnUntethered switch on '{sw.Expression}' lacks a 0u case or non-empty default section.",
                        addError,
                        addWarning);
                }
            }

            foreach (var swExpr in body.DescendantNodesAndSelf().OfType<SwitchExpressionSyntax>())
            {
                if (!IsTetherIdAccess(swExpr.GoverningExpression, tetherParamName, tetherIdAliases))
                    continue;
                if (!SwitchExpressionAcceptsZero(swExpr, constTable))
                {
                    var line = GetLine(swExpr);
                    EmitPromoted(
                        groupKey,
                        relPath,
                        "DG_UNTETHERED_MISSING_ZERO",
                        $"[script:{groupKey}] {relPath}:{line} [DG_UNTETHERED_MISSING_ZERO] OnUntethered switch expression on '{swExpr.GoverningExpression}' lacks a 0u or discard arm.",
                        addError,
                        addWarning);
                }
            }

            CheckOnUntetheredTargetZero(groupKey, relPath, method, body, sourceParamName, tetherParamName, constTable, addError, addWarning);
        }
    }

    private static bool MethodHasZeroHandlingBranch(
        SyntaxNode body,
        string tetherParamName,
        HashSet<string> aliases,
        ConstSymbolTable constTable)
    {
        foreach (var ifStmt in body.DescendantNodesAndSelf().OfType<IfStatementSyntax>())
        {
            if (!ReferencesTetherId(ifStmt.Condition, tetherParamName, aliases))
                continue;
            var zeroEval = TryEvaluateTetherIdConditionForZero(
                ifStmt.Condition, tetherParamName, aliases, ifStmt, constTable);
            if (!IsSkipOrReturnStatement(ifStmt.Statement) && zeroEval == true)
                return true;
        }
        return false;
    }

    private static bool MethodHasZeroFilterGuard(
        SyntaxNode body,
        string tetherParamName,
        HashSet<string> aliases,
        ConstSymbolTable constTable)
    {
        foreach (var ifStmt in body.DescendantNodesAndSelf().OfType<IfStatementSyntax>())
        {
            if (!ReferencesTetherId(ifStmt.Condition, tetherParamName, aliases))
                continue;
            var zeroEval = TryEvaluateTetherIdConditionForZero(
                ifStmt.Condition, tetherParamName, aliases, ifStmt, constTable);
            if (IsSkipOrReturnStatement(ifStmt.Statement) && zeroEval == false)
                return true;
        }
        return false;
    }

    private static bool SwitchStatementAcceptsZero(SwitchStatementSyntax sw, ConstSymbolTable constTable)
    {
        foreach (var section in sw.Sections)
        {
            var matchesZero = false;
            foreach (var label in section.Labels)
            {
                if (label is DefaultSwitchLabelSyntax)
                {
                    matchesZero = true;
                    break;
                }
                if (label is CaseSwitchLabelSyntax caseLabel
                    && constTable.TryEvaluateLong(caseLabel.Value, caseLabel, out var v)
                    && v == 0L)
                {
                    matchesZero = true;
                    break;
                }
                if (label is CasePatternSwitchLabelSyntax patLabel
                    && PatternMatchesZero(patLabel.Pattern, patLabel, constTable))
                {
                    matchesZero = true;
                    break;
                }
            }
            if (!matchesZero)
                continue;

            var hasNonBreakWork = section.Statements.Any(static s =>
                s is not BreakStatementSyntax and not ReturnStatementSyntax and not ContinueStatementSyntax);
            if (hasNonBreakWork)
                return true;
        }
        return false;
    }

    private static bool SwitchExpressionAcceptsZero(SwitchExpressionSyntax sw, ConstSymbolTable constTable)
    {
        foreach (var arm in sw.Arms)
        {
            if (arm.Pattern is DiscardPatternSyntax || PatternMatchesZero(arm.Pattern, arm, constTable))
                return true;
        }
        return false;
    }

    private static bool PatternMatchesZero(PatternSyntax pattern, SyntaxNode contextNode, ConstSymbolTable constTable) =>
        pattern switch
        {
            DiscardPatternSyntax => true,
            ConstantPatternSyntax cp => constTable.TryEvaluateLong(cp.Expression, contextNode, out var v) && v == 0L,
            BinaryPatternSyntax bp when bp.IsKind(SyntaxKind.OrPattern) =>
                PatternMatchesZero(bp.Left, contextNode, constTable) || PatternMatchesZero(bp.Right, contextNode, constTable),
            ParenthesizedPatternSyntax pp => PatternMatchesZero(pp.Pattern, contextNode, constTable),
            _ => false
        };

    private static void CheckOnUntetheredTargetZero(
        string groupKey,
        string relPath,
        MethodDeclarationSyntax method,
        SyntaxNode body,
        string sourceParamName,
        string tetherParamName,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        var comparesTargetEntityId = false;
        var checksTargetZero = false;
        var referencesSourceEntityId = false;

        foreach (var node in body.DescendantNodesAndSelf())
        {
            if (node is MemberAccessExpressionSyntax ma
                && ma.Expression is IdentifierNameSyntax recv)
            {
                if (recv.Identifier.ValueText == sourceParamName && ma.Name.Identifier.ValueText == "EntityId")
                    referencesSourceEntityId = true;
            }
            else if (node is BinaryExpressionSyntax bin
                && (bin.IsKind(SyntaxKind.EqualsExpression) || bin.IsKind(SyntaxKind.NotEqualsExpression)))
            {
                var leftIsTarget = IsTargetEntityIdAccess(bin.Left, tetherParamName);
                var rightIsTarget = IsTargetEntityIdAccess(bin.Right, tetherParamName);
                if (!leftIsTarget && !rightIsTarget)
                    continue;

                var other = leftIsTarget ? bin.Right : bin.Left;
                if (constTable.TryEvaluateLong(other, bin, out var v) && v == 0L)
                    checksTargetZero = true;
                else
                    comparesTargetEntityId = true;
            }
        }

        if (comparesTargetEntityId && !checksTargetZero && !referencesSourceEntityId)
        {
            var line = GetLine(method);
            EmitPromoted(
                groupKey,
                relPath,
                "DG_UNTETHERED_TARGET_ZERO",
                $"[script:{groupKey}] {relPath}:{line} [DG_UNTETHERED_TARGET_ZERO] OnUntethered matches '{tetherParamName}.TargetEntityId' without handling TargetEntityId == 0UL or matching '{sourceParamName}.EntityId'.",
                addError,
                addWarning);
        }
    }

    private static bool IsTargetEntityIdAccess(ExpressionSyntax expr, string tetherParamName)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        return expr is MemberAccessExpressionSyntax ma
            && ma.Name.Identifier.ValueText == "TargetEntityId"
            && ma.Expression is IdentifierNameSyntax recv
            && recv.Identifier.ValueText == tetherParamName;
    }

    private static HashSet<string> CollectTetherIdAliases(SyntaxNode body, string tetherParamName)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var decl in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (decl.Initializer is not null && IsTetherIdAccess(decl.Initializer.Value, tetherParamName, aliases))
                aliases.Add(decl.Identifier.ValueText);
        }
        return aliases;
    }

    private static bool IsTetherIdAccess(ExpressionSyntax expr, string tetherParamName, HashSet<string> aliases)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;

        if (expr is IdentifierNameSyntax id && aliases.Contains(id.Identifier.ValueText))
            return true;

        return expr is MemberAccessExpressionSyntax ma
            && ma.Name.Identifier.ValueText == "TetherId"
            && ma.Expression is IdentifierNameSyntax recv
            && recv.Identifier.ValueText == tetherParamName;
    }

    private static bool ReferencesTetherId(ExpressionSyntax expr, string tetherParamName, HashSet<string> aliases)
    {
        foreach (var node in expr.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
        {
            if (IsTetherIdAccess(node, tetherParamName, aliases))
                return true;
        }
        return false;
    }

    private static bool IsSkipOrReturnStatement(StatementSyntax stmt) =>
        stmt is ReturnStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax
        || (stmt is BlockSyntax block && block.Statements.Count == 1
            && block.Statements[0] is ReturnStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax);

    private static bool ElseChainAcceptsZeroTetherId(
        ElseClauseSyntax? elseClause,
        string tetherParamName,
        HashSet<string> aliases,
        ConstSymbolTable constTable)
    {
        if (elseClause is null)
            return false;

        if (elseClause.Statement is IfStatementSyntax elseIf)
        {
            if (!ReferencesTetherId(elseIf.Condition, tetherParamName, aliases))
                return true;
            var zeroEval = TryEvaluateTetherIdConditionForZero(
                elseIf.Condition, tetherParamName, aliases, elseIf, constTable);
            if (zeroEval == true)
                return !IsSkipOrReturnStatement(elseIf.Statement);
            return ElseChainAcceptsZeroTetherId(elseIf.Else, tetherParamName, aliases, constTable);
        }

        // Unconditional else block handles TetherId == 0u unless it immediately exits without work.
        return !IsSkipOrReturnStatement(elseClause.Statement);
    }

    private static bool? TryEvaluateTetherIdConditionForZero(
        ExpressionSyntax expr,
        string tetherParamName,
        HashSet<string> aliases,
        SyntaxNode contextNode,
        ConstSymbolTable constTable)
    {
        switch (expr)
        {
            case ParenthesizedExpressionSyntax paren:
                return TryEvaluateTetherIdConditionForZero(paren.Expression, tetherParamName, aliases, contextNode, constTable);

            case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.LogicalNotExpression):
            {
                var inner = TryEvaluateTetherIdConditionForZero(unary.Operand, tetherParamName, aliases, contextNode, constTable);
                return inner.HasValue ? !inner.Value : null;
            }

            case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.LogicalAndExpression):
            {
                var l = TryEvaluateTetherIdConditionForZero(bin.Left, tetherParamName, aliases, contextNode, constTable);
                if (l == false)
                    return false;
                var r = TryEvaluateTetherIdConditionForZero(bin.Right, tetherParamName, aliases, contextNode, constTable);
                if (r == false)
                    return false;
                return l == true && r == true ? true : null;
            }

            case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.LogicalOrExpression):
            {
                var l = TryEvaluateTetherIdConditionForZero(bin.Left, tetherParamName, aliases, contextNode, constTable);
                if (l == true)
                    return true;
                var r = TryEvaluateTetherIdConditionForZero(bin.Right, tetherParamName, aliases, contextNode, constTable);
                if (r == true)
                    return true;
                return l == false && r == false ? false : null;
            }

            case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.EqualsExpression) || bin.IsKind(SyntaxKind.NotEqualsExpression):
            {
                var isEq = bin.IsKind(SyntaxKind.EqualsExpression);
                if (IsTetherIdAccess(bin.Left, tetherParamName, aliases)
                    && constTable.TryEvaluateLong(bin.Right, contextNode, out var rhsVal))
                {
                    return isEq ? rhsVal == 0L : rhsVal != 0L;
                }
                if (IsTetherIdAccess(bin.Right, tetherParamName, aliases)
                    && constTable.TryEvaluateLong(bin.Left, contextNode, out var lhsVal))
                {
                    return isEq ? lhsVal == 0L : lhsVal != 0L;
                }
                return null;
            }

            case IsPatternExpressionSyntax isPat when IsTetherIdAccess(isPat.Expression, tetherParamName, aliases):
                return TryEvaluateTetherIdPatternForZero(isPat.Pattern, contextNode, constTable);

            default:
                return null;
        }
    }

    private static bool? TryEvaluateTetherIdPatternForZero(
        PatternSyntax pattern,
        SyntaxNode contextNode,
        ConstSymbolTable constTable)
    {
        switch (pattern)
        {
            case ParenthesizedPatternSyntax paren:
                return TryEvaluateTetherIdPatternForZero(paren.Pattern, contextNode, constTable);

            case DiscardPatternSyntax:
                return true;

            case ConstantPatternSyntax cp:
                return constTable.TryEvaluateLong(cp.Expression, contextNode, out var val) ? val == 0L : null;

            case UnaryPatternSyntax up when up.OperatorToken.IsKind(SyntaxKind.NotKeyword):
            {
                var inner = TryEvaluateTetherIdPatternForZero(up.Pattern, contextNode, constTable);
                return inner.HasValue ? !inner.Value : null;
            }

            case BinaryPatternSyntax bp when bp.IsKind(SyntaxKind.OrPattern):
            {
                var l = TryEvaluateTetherIdPatternForZero(bp.Left, contextNode, constTable);
                if (l == true)
                    return true;
                var r = TryEvaluateTetherIdPatternForZero(bp.Right, contextNode, constTable);
                if (r == true)
                    return true;
                return l == false && r == false ? false : null;
            }

            case BinaryPatternSyntax bp when bp.IsKind(SyntaxKind.AndPattern):
            {
                var l = TryEvaluateTetherIdPatternForZero(bp.Left, contextNode, constTable);
                if (l == false)
                    return false;
                var r = TryEvaluateTetherIdPatternForZero(bp.Right, contextNode, constTable);
                if (r == false)
                    return false;
                return l == true && r == true ? true : null;
            }

            case RelationalPatternSyntax rp:
                if (!constTable.TryEvaluateLong(rp.Expression, contextNode, out var rval))
                    return null;
                return rp.OperatorToken.Kind() switch
                {
                    SyntaxKind.GreaterThanToken => 0L > rval,
                    SyntaxKind.GreaterThanEqualsToken => 0L >= rval,
                    SyntaxKind.LessThanToken => 0L < rval,
                    SyntaxKind.LessThanEqualsToken => 0L <= rval,
                    _ => null
                };

            default:
                return null;
        }
    }

    private static void CheckSimpleAoeComponentCtor(
        string groupKey,
        string relPath,
        int line,
        SyntaxNode contextNode,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        const string target = "SimpleAoeComponent";
        var aidArg = FindArgument(args, 1, "actionId");
        if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, contextNode, out var aidVal) && aidVal <= 0L)
            addError($"[script:{groupKey}] {relPath}:{line} {target} must not use constant zero/non-positive actionId ({aidArg.Expression}).");

        var isChargeArg = FindArgument(args, 7, "isChargeRect");
        var isCharge = isChargeArg is not null && TryEvaluateConstantBool(isChargeArg.Expression, out var bVal) && bVal;
        if (isCharge)
        {
            var originArg = FindArgument(args, 6, "originSource");
            if (originArg is not null && IsExplicitCastLocationOrigin(originArg.Expression))
            {
                addError(
                    $"[script:{groupKey}] {relPath}:{line} [DG_CHARGE_RECT_CAST_LOCATION] {target} sets isChargeRect=true with explicit AoeOriginSource.CastLocation; charge rectangles must originate at SourceActor.");
            }
        }

        var shapeArg = FindArgument(args, 2, "shape");
        if (shapeArg is not null && TryEvaluateHazardShape(shapeArg.Expression, out var shape))
        {
            var effectiveShape = isCharge ? HazardShape.Rect : shape;
            ValidateParameterizedShapeArgs(
                groupKey, relPath, line, target, effectiveShape, isCharge,
                FindArgument(args, 3, "param1"),
                FindArgument(args, 4, "param2"),
                FindArgument(args, 5, "param3"),
                contextNode, constTable, addError);
        }

        CheckFiniteArg(groupKey, relPath, line, target, args, 8, "facingOffsetRad", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 9, "defaultDurationSec", contextNode, constTable, addError);
        CheckPositiveArg(groupKey, relPath, line, target, args, 10, "dangerWeight", contextNode, constTable, addError);
    }

    private static bool IsExplicitCastLocationOrigin(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        return expr is MemberAccessExpressionSyntax ma
            && ma.Name.Identifier.ValueText == "CastLocation"
            && GetSimpleTypeName(ma.Expression) == "AoeOriginSource";
    }

    private static void CheckHazardSpecInitializer(
        string groupKey,
        string relPath,
        int line,
        SyntaxNode contextNode,
        InitializerExpressionSyntax initializer,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        const string target = "HazardSpec";
        ExpressionSyntax? shapeExpr = null;
        ExpressionSyntax? p1Expr = null;
        ExpressionSyntax? p2Expr = null;
        ExpressionSyntax? p3Expr = null;
        ExpressionSyntax? vertexCountExpr = null;
        ExpressionSyntax? startExpr = null;
        ExpressionSyntax? endExpr = null;
        ExpressionSyntax? actionIdExpr = null;

        foreach (var assign in initializer.Expressions.OfType<AssignmentExpressionSyntax>())
        {
            var prop = GetSimpleTypeName(assign.Left);
            var rhs = assign.Right;
            switch (prop)
            {
                case "Shape": shapeExpr = rhs; break;
                case "Param1": p1Expr = rhs; break;
                case "Param2": p2Expr = rhs; break;
                case "Param3": p3Expr = rhs; break;
                case "VertexCount": vertexCountExpr = rhs; break;
                case "StartSec": startExpr = rhs; break;
                case "EndSec": endExpr = rhs; break;
                case "ActionId": actionIdExpr = rhs; break;
                case "OriginXZ":
                case "SecondaryXZ":
                case "LinearVelocity":
                    if (TryEvaluateVector2(rhs, contextNode, constTable, out var vec) && (!float.IsFinite(vec.X) || !float.IsFinite(vec.Y)))
                        addError($"[script:{groupKey}] {relPath}:{line} {target}.{prop} has non-finite constant coordinates ({rhs}).");
                    break;
                case "FacingRad":
                case "AngularVelocityRadPerSec":
                case "MotionRefSec":
                    if (constTable.TryEvaluateDouble(rhs, contextNode, out var fVal) && !double.IsFinite(fVal))
                        addError($"[script:{groupKey}] {relPath}:{line} {target}.{prop} must be finite (got {rhs}).");
                    break;
                case "DangerWeight":
                    if (constTable.TryEvaluateDouble(rhs, contextNode, out var dwVal) && (!double.IsFinite(dwVal) || dwVal <= 0d))
                        addError($"[script:{groupKey}] {relPath}:{line} {target}.DangerWeight must be positive and finite (got {rhs}).");
                    break;
            }
        }

        CheckTimeWindowExpressions(groupKey, relPath, line, target, startExpr, "StartSec", endExpr, "EndSec", contextNode, constTable, addError);

        if (actionIdExpr is not null
            && constTable.TryEvaluateLong(actionIdExpr, contextNode, out var aidVal)
            && aidVal <= 0L
            && IsInsideCastOrActionDrivenContext(contextNode))
        {
            addError($"[script:{groupKey}] {relPath}:{line} Cast/action-driven HazardSpec initializer must not assign constant zero/non-positive ActionId ({actionIdExpr}).");
        }

        // Default HazardShape is Circle (0) when Shape is omitted; if Shape is assigned dynamically, still check finiteness of Param1/2/3.
        HazardShape resolvedShape = HazardShape.Circle;
        var hasKnownShape = shapeExpr is null || TryEvaluateHazardShape(shapeExpr, out resolvedShape);

        if (!hasKnownShape)
        {
            CheckFiniteExpr(groupKey, relPath, line, $"{target}.Param1", p1Expr, contextNode, constTable, addError);
            CheckFiniteExpr(groupKey, relPath, line, $"{target}.Param2", p2Expr, contextNode, constTable, addError);
            CheckFiniteExpr(groupKey, relPath, line, $"{target}.Param3", p3Expr, contextNode, constTable, addError);
            return;
        }

        switch (resolvedShape)
        {
            case HazardShape.Circle:
            case HazardShape.Capsule:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}({resolvedShape}).Param1(Radius)", p1Expr, contextNode, constTable, addError);
                break;

            case HazardShape.Donut:
            {
                var hasOuter = TryCheckPositiveExpr(groupKey, relPath, line, $"{target}(Donut).Param1(OuterRadius)", p1Expr, contextNode, constTable, addError, out var outerVal);
                var hasInner = TryCheckNonNegativeExpr(groupKey, relPath, line, $"{target}(Donut).Param2(InnerRadius)", p2Expr, contextNode, constTable, addError, out var innerVal);
                if (hasOuter && hasInner && double.IsFinite(outerVal) && double.IsFinite(innerVal) && outerVal <= innerVal)
                    addError($"[script:{groupKey}] {relPath}:{line} {target}(Donut) requires OuterRadius ({outerVal}) > InnerRadius ({innerVal}).");
                break;
            }

            case HazardShape.Cone:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cone).Param1(Radius)", p1Expr, contextNode, constTable, addError);
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(Cone).Param2(ConeHalfAngleRad)", p2Expr, contextNode, constTable, addError);
                break;

            case HazardShape.DonutSector:
            {
                var hasOuter = TryCheckPositiveExpr(groupKey, relPath, line, $"{target}(DonutSector).Param1(OuterRadius)", p1Expr, contextNode, constTable, addError, out var outerVal);
                var hasInner = TryCheckNonNegativeExpr(groupKey, relPath, line, $"{target}(DonutSector).Param2(InnerRadius)", p2Expr, contextNode, constTable, addError, out var innerVal);
                if (hasOuter && hasInner && double.IsFinite(outerVal) && double.IsFinite(innerVal) && outerVal <= innerVal)
                    addError($"[script:{groupKey}] {relPath}:{line} {target}(DonutSector) requires OuterRadius ({outerVal}) > InnerRadius ({innerVal}).");
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(DonutSector).Param3(ConeHalfAngleRad)", p3Expr, contextNode, constTable, addError);
                break;
            }

            case HazardShape.Rect:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Rect).Param1(Length)", p1Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Rect).Param2(HalfWidth)", p2Expr, contextNode, constTable, addError);
                CheckNonNegativeExpr(groupKey, relPath, line, $"{target}(Rect).Param3(BackLength)", p3Expr, contextNode, constTable, addError);
                break;

            case HazardShape.Cross:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cross).Param1(Length)", p1Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cross).Param2(HalfWidth)", p2Expr, contextNode, constTable, addError);
                break;

            case HazardShape.Polygon:
                if (vertexCountExpr is not null && constTable.TryEvaluateLong(vertexCountExpr, contextNode, out var vCount) && (vCount < 3L || vCount > 8L))
                    addError($"[script:{groupKey}] {relPath}:{line} {target}(Polygon).VertexCount must be in 3..8 (got {vCount}).");
                break;

            case HazardShape.ArcCapsule:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(ArcCapsule).Param1(ArcRadius)", p1Expr, contextNode, constTable, addError);
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(ArcCapsule).Param2(ConeHalfAngleRad)", p2Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(ArcCapsule).Param3(HalfWidth)", p3Expr, contextNode, constTable, addError);
                break;
        }
    }

    private static void ValidateParameterizedShapeArgs(
        string groupKey,
        string relPath,
        int line,
        string target,
        HazardShape shape,
        bool isCharge,
        ArgumentSyntax? p1Arg,
        ArgumentSyntax? p2Arg,
        ArgumentSyntax? p3Arg,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var p1Expr = p1Arg?.Expression;
        var p2Expr = p2Arg?.Expression;
        var p3Expr = p3Arg?.Expression;

        switch (shape)
        {
            case HazardShape.Circle:
            case HazardShape.Capsule:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}({shape}) param1(Radius)", p1Expr, contextNode, constTable, addError);
                break;

            case HazardShape.Donut:
            {
                var hasOuter = TryCheckPositiveExpr(groupKey, relPath, line, $"{target}(Donut) param1(OuterRadius)", p1Expr, contextNode, constTable, addError, out var outerVal);
                var hasInner = TryCheckNonNegativeExpr(groupKey, relPath, line, $"{target}(Donut) param2(InnerRadius)", p2Expr, contextNode, constTable, addError, out var innerVal);
                if (hasOuter && hasInner && double.IsFinite(outerVal) && double.IsFinite(innerVal) && outerVal <= innerVal)
                    addError($"[script:{groupKey}] {relPath}:{line} {target}(Donut) requires OuterRadius ({outerVal}) > InnerRadius ({innerVal}).");
                break;
            }

            case HazardShape.Cone:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cone) param1(Radius)", p1Expr, contextNode, constTable, addError);
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(Cone) param2(ConeHalfAngleRad)", p2Expr, contextNode, constTable, addError);
                break;

            case HazardShape.DonutSector:
            {
                var hasOuter = TryCheckPositiveExpr(groupKey, relPath, line, $"{target}(DonutSector) param1(OuterRadius)", p1Expr, contextNode, constTable, addError, out var outerVal);
                var hasInner = TryCheckNonNegativeExpr(groupKey, relPath, line, $"{target}(DonutSector) param2(InnerRadius)", p2Expr, contextNode, constTable, addError, out var innerVal);
                if (hasOuter && hasInner && double.IsFinite(outerVal) && double.IsFinite(innerVal) && outerVal <= innerVal)
                    addError($"[script:{groupKey}] {relPath}:{line} {target}(DonutSector) requires OuterRadius ({outerVal}) > InnerRadius ({innerVal}).");
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(DonutSector) param3(ConeHalfAngleRad)", p3Expr, contextNode, constTable, addError);
                break;
            }

            case HazardShape.Rect:
                if (isCharge)
                    CheckNonNegativeExpr(groupKey, relPath, line, $"{target}(ChargeRect) param1(Length)", p1Expr, contextNode, constTable, addError);
                else
                    CheckPositiveExpr(groupKey, relPath, line, $"{target}(Rect) param1(Length)", p1Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Rect) param2(HalfWidth)", p2Expr, contextNode, constTable, addError);
                CheckNonNegativeExpr(groupKey, relPath, line, $"{target}(Rect) param3(BackLength)", p3Expr, contextNode, constTable, addError);
                break;

            case HazardShape.Cross:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cross) param1(Length)", p1Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(Cross) param2(HalfWidth)", p2Expr, contextNode, constTable, addError);
                break;

            case HazardShape.ArcCapsule:
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(ArcCapsule) param1(ArcRadius)", p1Expr, contextNode, constTable, addError);
                CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target}(ArcCapsule) param2(ConeHalfAngleRad)", p2Expr, contextNode, constTable, addError);
                CheckPositiveExpr(groupKey, relPath, line, $"{target}(ArcCapsule) param3(HalfWidth)", p3Expr, contextNode, constTable, addError);
                break;
        }
    }

    private static void CheckComponentActionIdCrossChecks(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
            // Collect all ActionIds already owned/declared across the entire module/file (sibling components,
            // SimpleAoeComponent, DutyEcsBuilder.Action/SimpleAoe/CombatHint, etc.) so predictor/arena-trim
            // helper components that piggyback on a module-owned or raidwide cast are not false-flagged.
            var fileOwnedActionIds = CollectFileWideOwnedOrDeclaredActionIds(root, constTable);

            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (!DirectlyInheritsEncounterComponent(cls))
                    continue;

                MethodDeclarationSyntax? onCastStarted = null;
                MethodDeclarationSyntax? registerOwned = null;

                foreach (var m in cls.Members.OfType<MethodDeclarationSyntax>())
                {
                    if (!HasOverrideModifier(m.Modifiers))
                        continue;
                    if (m.Identifier.ValueText == "OnCastStarted")
                        onCastStarted = m;
                    else if (m.Identifier.ValueText == "RegisterOwnedIds")
                        registerOwned = m;
                }

                // Only cross-check components that explicitly override RegisterOwnedIds (declaring action ownership)
                // and override OnCastStarted, where a static RegisterOwnedIds body forgot one of its own cast ActionIds.
                if (onCastStarted is null || registerOwned is null)
                    continue;

                var castMatchedActionIds = CollectConstantUIntsInMethod(onCastStarted, constTable);
                if (castMatchedActionIds.Count == 0)
                    continue;

                var registeredIds = new HashSet<long>();
                if (!TryCollectPureStaticRegisteredActionIds(registerOwned, constTable, registeredIds) || registeredIds.Count == 0)
                    continue;

                var reportedForComponent = new HashSet<long>();
                foreach (var node in cls.DescendantNodes(n => n == cls || n is not TypeDeclarationSyntax))
                {
                    ExpressionSyntax? aidExpr = null;
                    int line = 0;

                    if (node is InvocationExpressionSyntax inv
                        && inv.Expression is MemberAccessExpressionSyntax ma
                        && GetSimpleTypeName(ma.Expression) == "HazardSpec")
                    {
                        var aidArg = FindNamedArgument(inv.ArgumentList.Arguments, "actionId");
                        if (aidArg is not null)
                        {
                            aidExpr = aidArg.Expression;
                            line = GetLine(inv);
                        }
                    }
                    else if (node is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation
                        && ResolveCreatedTypeName(creation) == "HazardSpec")
                    {
                        foreach (var assign in init.Expressions.OfType<AssignmentExpressionSyntax>())
                        {
                            if (GetSimpleTypeName(assign.Left) == "ActionId")
                            {
                                aidExpr = assign.Right;
                                line = GetLine(creation);
                                break;
                            }
                        }
                    }

                    if (aidExpr is null)
                        continue;

                    if (!constTable.TryEvaluateLong(aidExpr, node, out var hazardAid) || hazardAid <= 0L)
                        continue;

                    if (castMatchedActionIds.Contains(hazardAid)
                        && !registeredIds.Contains(hazardAid)
                        && !fileOwnedActionIds.Contains(hazardAid)
                        && reportedForComponent.Add(hazardAid))
                    {
                        EmitPromoted(
                            groupKey,
                            relPath,
                            "DG_UNREGISTERED_ACTION_ID",
                            $"[script:{groupKey}] {relPath}:{line} [DG_UNREGISTERED_ACTION_ID] Component '{cls.Identifier.ValueText}' handles cast ActionId {hazardAid}u in OnCastStarted and emits HazardSpec(actionId: {hazardAid}u), but omits {hazardAid}u from its RegisterOwnedIds override.",
                            addError,
                            addWarning);
                    }
                }
            }
    }

    private static HashSet<long> CollectConstantUIntsInMethod(MethodDeclarationSyntax method, ConstSymbolTable constTable)
    {
        var set = new HashSet<long>();
        SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
        if (body is null)
            return set;

        foreach (var node in body.DescendantNodes(n => n is not TypeDeclarationSyntax))
        {
            switch (node)
            {
                case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.EqualsExpression) || bin.IsKind(SyntaxKind.NotEqualsExpression):
                    if (ReferencesActionId(bin.Left) && constTable.TryEvaluateLong(bin.Right, bin, out var rVal) && rVal > 0L)
                        set.Add(rVal);
                    else if (ReferencesActionId(bin.Right) && constTable.TryEvaluateLong(bin.Left, bin, out var lVal) && lVal > 0L)
                        set.Add(lVal);
                    break;

                case CaseSwitchLabelSyntax caseLabel:
                    if (constTable.TryEvaluateLong(caseLabel.Value, caseLabel, out var cVal) && cVal > 0L)
                        set.Add(cVal);
                    break;

                case ConstantPatternSyntax constPat:
                    if (constTable.TryEvaluateLong(constPat.Expression, constPat, out var pVal) && pVal > 0L)
                        set.Add(pVal);
                    break;
            }
        }

        return set;
    }

    private static bool ReferencesActionId(ExpressionSyntax expr) =>
        expr switch
        {
            ParenthesizedExpressionSyntax p => ReferencesActionId(p.Expression),
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == "ActionId",
            IdentifierNameSyntax id => id.Identifier.ValueText.Contains("ActionId", StringComparison.OrdinalIgnoreCase)
                || id.Identifier.ValueText.Equals("aid", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

    private static bool TryCollectPureStaticRegisteredActionIds(
        MethodDeclarationSyntax registerOwned,
        ConstSymbolTable constTable,
        HashSet<long> registeredIds)
    {
        SyntaxNode? body = (SyntaxNode?)registerOwned.Body ?? registerOwned.ExpressionBody;
        if (body is null)
            return true;

        foreach (var inv in body.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedMethodName(inv);
            if (name is "RegisterOwnedHeadmarkerId" or "RegisterOwnedTetherId")
                continue;

            if (name != "RegisterOwnedActionId")
                return false; // Calls base.RegisterOwnedIds or a custom registration helper; do not guess heuristically.

            if (inv.ArgumentList.Arguments.Count != 1)
                return false;

            if (!constTable.TryEvaluateLong(inv.ArgumentList.Arguments[0].Expression, inv, out var val) || val <= 0L)
                return false; // Dynamic field/array/loop variable registration.

            registeredIds.Add(val);
        }

        return true;
    }

    private static bool DirectlyInheritsEncounterComponent(ClassDeclarationSyntax cls)
    {
        if (cls.BaseList is null)
            return false;

        foreach (var bt in cls.BaseList.Types)
        {
            if (GetSimpleTypeName(bt.Type) == "EncounterComponent")
                return true;
        }
        return false;
    }

    private static HashSet<long> CollectFileWideOwnedOrDeclaredActionIds(SyntaxNode root, ConstSymbolTable constTable)
    {
        var owned = new HashSet<long>();
        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedMethodName(inv);
            var args = inv.ArgumentList.Arguments;
            if (name == "RegisterOwnedActionId" && args.Count == 1)
            {
                if (constTable.TryEvaluateLong(args[0].Expression, inv, out var id) && id > 0L)
                    owned.Add(id);
            }
            else if (name is "SimpleAoe" or "Action" && args.Count >= 2)
            {
                var aidArg = FindArgument(args, 0, "actionId");
                if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, inv, out var id) && id > 0L)
                    owned.Add(id);
            }
            else if (name == "CombatHint")
            {
                var aidArg = FindArgument(args, 1, "actionId");
                if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, inv, out var id) && id > 0L)
                    owned.Add(id);
            }
        }

        foreach (var creation in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            var typeName = ResolveCreatedTypeName(creation);
            if (typeName == "SimpleAoeComponent" && creation.ArgumentList is { Arguments: var aArgs })
            {
                var aidArg = FindArgument(aArgs, 1, "actionId");
                if (aidArg is not null && constTable.TryEvaluateLong(aidArg.Expression, creation, out var id) && id > 0L)
                    owned.Add(id);
            }
            else if (typeName == "CombatHintRule" && creation.Initializer is not null)
            {
                foreach (var assign in creation.Initializer.Expressions.OfType<AssignmentExpressionSyntax>())
                {
                    if (GetSimpleTypeName(assign.Left) == "ActionId"
                        && constTable.TryEvaluateLong(assign.Right, creation, out var id)
                        && id > 0L)
                    {
                        owned.Add(id);
                    }
                }
            }
        }

        return owned;
    }

    private static void CheckComponentIconAndTetherCrossChecks(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        CollectFileWideOwnedIconAndTetherIds(root, constTable, out var fileOwnedIcons, out var fileOwnedTethers);

        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (!DirectlyInheritsEncounterComponent(cls))
                continue;

            MethodDeclarationSyntax? onEventIcon = null;
            MethodDeclarationSyntax? onTethered = null;
            MethodDeclarationSyntax? registerOwned = null;

            foreach (var m in cls.Members.OfType<MethodDeclarationSyntax>())
            {
                if (!HasOverrideModifier(m.Modifiers))
                    continue;
                if (m.Identifier.ValueText == "OnEventIcon")
                    onEventIcon = m;
                else if (m.Identifier.ValueText == "OnTethered")
                    onTethered = m;
                else if (m.Identifier.ValueText == "RegisterOwnedIds")
                    registerOwned = m;
            }

            if (registerOwned is null)
                continue;

            if (onEventIcon is not null && onEventIcon.ParameterList.Parameters.Count >= 2)
            {
                var iconParam = onEventIcon.ParameterList.Parameters[1].Identifier.ValueText;
                var matchedIcons = CollectConstantMatchedIdsForParam(onEventIcon, iconParam, null, constTable);
                foreach (var (iconId, line) in matchedIcons)
                {
                    if (!fileOwnedIcons.Contains(iconId))
                    {
                        EmitPromoted(
                            groupKey,
                            relPath,
                            "DG_UNREGISTERED_ICON_ID",
                            $"[script:{groupKey}] {relPath}:{line} [DG_UNREGISTERED_ICON_ID] Component '{cls.Identifier.ValueText}' handles headmarker {iconId}u in OnEventIcon, but {iconId}u is never registered via RegisterOwnedHeadmarkerId.",
                            addError,
                            addWarning);
                    }
                }
            }

            if (onTethered is not null && onTethered.ParameterList.Parameters.Count >= 2)
            {
                var tetherParam = onTethered.ParameterList.Parameters[1].Identifier.ValueText;
                var matchedTethers = CollectConstantMatchedIdsForParam(onTethered, tetherParam, "TetherId", constTable);
                foreach (var (tetherId, line) in matchedTethers)
                {
                    if (!fileOwnedTethers.Contains(tetherId))
                    {
                        EmitPromoted(
                            groupKey,
                            relPath,
                            "DG_UNREGISTERED_TETHER_ID",
                            $"[script:{groupKey}] {relPath}:{line} [DG_UNREGISTERED_TETHER_ID] Component '{cls.Identifier.ValueText}' handles tether {tetherId}u in OnTethered, but {tetherId}u is never registered via RegisterOwnedTetherId.",
                            addError,
                            addWarning);
                    }
                }
            }
        }
    }

    private static void CollectFileWideOwnedIconAndTetherIds(
        SyntaxNode root,
        ConstSymbolTable constTable,
        out HashSet<long> ownedIcons,
        out HashSet<long> ownedTethers)
    {
        ownedIcons = [];
        ownedTethers = [];

        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedMethodName(inv);
            var args = inv.ArgumentList.Arguments;
            if (name == "RegisterOwnedHeadmarkerId" && args.Count == 1)
            {
                if (constTable.TryEvaluateLong(args[0].Expression, inv, out var id) && id > 0L)
                    ownedIcons.Add(id);
            }
            else if (name == "RegisterOwnedTetherId" && args.Count == 1)
            {
                if (constTable.TryEvaluateLong(args[0].Expression, inv, out var id) && id > 0L)
                    ownedTethers.Add(id);
            }
        }

        foreach (var creation in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            if (creation.ArgumentList is not { Arguments: var args })
                continue;
            var typeName = ResolveCreatedTypeName(creation);
            switch (typeName)
            {
                case "SpreadFromIconComponent" or "StackWithIconComponent" or "StackTogetherComponent":
                    AddConstArgId(FindArgument(args, 1, "iconId"), creation, constTable, ownedIcons);
                    break;
                case "BaitAwayComponent":
                    AddConstArgId(FindArgument(args, 5, "iconId"), creation, constTable, ownedIcons);
                    AddConstCollectionArgIds(FindArgument(args, 17, "iconIds"), creation, constTable, ownedIcons);
                    AddConstArgId(FindArgument(args, 6, "tetherId"), creation, constTable, ownedTethers);
                    break;
                case "LineStackComponent":
                    AddConstArgId(FindArgument(args, 1, "iconId"), creation, constTable, ownedIcons);
                    break;
                case "WildChargeComponent":
                    AddConstArgId(FindArgument(args, 2, "iconId"), creation, constTable, ownedIcons);
                    break;
                case "ChasingAoeComponent":
                    AddConstArgId(FindArgument(args, 7, "iconId"), creation, constTable, ownedIcons);
                    AddConstArgId(FindArgument(args, 8, "tetherId"), creation, constTable, ownedTethers);
                    break;
                case "TetherComponent":
                    AddConstArgId(FindArgument(args, 1, "tetherId"), creation, constTable, ownedTethers);
                    AddConstArgId(FindArgument(args, 10, "badTetherId"), creation, constTable, ownedTethers);
                    break;
                case "Chains":
                    AddConstArgId(FindArgument(args, 1, "tetherId"), creation, constTable, ownedTethers);
                    break;
            }
        }
    }

    private static void AddConstArgId(ArgumentSyntax? arg, SyntaxNode contextNode, ConstSymbolTable constTable, HashSet<long> dest)
    {
        if (arg is not null && constTable.TryEvaluateLong(arg.Expression, contextNode, out var id) && id > 0L)
            dest.Add(id);
    }

    private static void AddConstCollectionArgIds(ArgumentSyntax? arg, SyntaxNode contextNode, ConstSymbolTable constTable, HashSet<long> dest)
    {
        if (arg is null)
            return;
        foreach (var elem in EnumerateCollectionElements(arg.Expression))
        {
            if (constTable.TryEvaluateLong(elem, contextNode, out var id) && id > 0L)
                dest.Add(id);
        }
    }

    private static Dictionary<long, int> CollectConstantMatchedIdsForParam(
        MethodDeclarationSyntax method,
        string paramName,
        string? memberName,
        ConstSymbolTable constTable)
    {
        var result = new Dictionary<long, int>();
        SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
        if (body is null)
            return result;

        var aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var decl in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (decl.Initializer is not null && IsParamOrMemberAccess(decl.Initializer.Value, paramName, memberName, aliases))
                aliases.Add(decl.Identifier.ValueText);
        }

        foreach (var node in body.DescendantNodes(n => n is not TypeDeclarationSyntax))
        {
            if (node is BinaryExpressionSyntax bin
                && (bin.IsKind(SyntaxKind.EqualsExpression) || bin.IsKind(SyntaxKind.NotEqualsExpression)))
            {
                if (IsParamOrMemberAccess(bin.Left, paramName, memberName, aliases)
                    && constTable.TryEvaluateLong(bin.Right, bin, out var rv) && rv > 0L)
                {
                    result.TryAdd(rv, GetLine(bin));
                }
                else if (IsParamOrMemberAccess(bin.Right, paramName, memberName, aliases)
                    && constTable.TryEvaluateLong(bin.Left, bin, out var lv) && lv > 0L)
                {
                    result.TryAdd(lv, GetLine(bin));
                }
            }
            else if (node is SwitchStatementSyntax sw
                && IsParamOrMemberAccess(sw.Expression, paramName, memberName, aliases))
            {
                foreach (var section in sw.Sections)
                {
                    foreach (var label in section.Labels.OfType<CaseSwitchLabelSyntax>())
                    {
                        if (constTable.TryEvaluateLong(label.Value, label, out var cv) && cv > 0L)
                            result.TryAdd(cv, GetLine(label));
                    }
                }
            }
            else if (node is IsPatternExpressionSyntax isPat
                && IsParamOrMemberAccess(isPat.Expression, paramName, memberName, aliases))
            {
                CollectPositiveConstPatternIds(isPat.Pattern, isPat, constTable, result);
            }
        }

        return result;
    }

    private static void CollectPositiveConstPatternIds(
        PatternSyntax pattern,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Dictionary<long, int> dest)
    {
        switch (pattern)
        {
            case ConstantPatternSyntax cp when constTable.TryEvaluateLong(cp.Expression, contextNode, out var v) && v > 0L:
                dest.TryAdd(v, GetLine(cp));
                break;
            case BinaryPatternSyntax bp:
                CollectPositiveConstPatternIds(bp.Left, contextNode, constTable, dest);
                CollectPositiveConstPatternIds(bp.Right, contextNode, constTable, dest);
                break;
            case UnaryPatternSyntax up:
                CollectPositiveConstPatternIds(up.Pattern, contextNode, constTable, dest);
                break;
            case ParenthesizedPatternSyntax pp:
                CollectPositiveConstPatternIds(pp.Pattern, contextNode, constTable, dest);
                break;
        }
    }

    private static bool IsParamOrMemberAccess(
        ExpressionSyntax expr,
        string paramName,
        string? memberName,
        HashSet<string> aliases)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;

        if (expr is IdentifierNameSyntax id)
        {
            var name = id.Identifier.ValueText;
            if (aliases.Contains(name))
                return true;
            return memberName is null && name == paramName;
        }

        if (memberName is not null
            && expr is MemberAccessExpressionSyntax ma
            && ma.Name.Identifier.ValueText == memberName
            && ma.Expression is IdentifierNameSyntax recv
            && recv.Identifier.ValueText == paramName)
        {
            return true;
        }

        return false;
    }

    private static void CheckLoopConstantHazardIds(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var node in root.DescendantNodes())
        {
            ExpressionSyntax? idExpr = null;
            if (node is InvocationExpressionSyntax inv
                && inv.Expression is MemberAccessExpressionSyntax ma
                && GetSimpleTypeName(ma.Expression) == "HazardSpec")
            {
                idExpr = FindNamedArgument(inv.ArgumentList.Arguments, "id")?.Expression;
            }
            else if (node is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation
                && ResolveCreatedTypeName(creation) == "HazardSpec")
            {
                foreach (var assign in init.Expressions.OfType<AssignmentExpressionSyntax>())
                {
                    if (GetSimpleTypeName(assign.Left) == "Id")
                    {
                        idExpr = assign.Right;
                        break;
                    }
                }
            }

            if (idExpr is null)
                continue;

            var enclosingLoop = FindEnclosingLoopInSameMethod(node);
            if (enclosingLoop is null)
                continue;

            if (constTable.TryEvaluateLong(idExpr, node, out var constId) && constId > 0L)
            {
                var line = GetLine(node);
                EmitPromoted(
                    groupKey,
                    relPath,
                    "DG_LOOP_CONST_HAZARD_ID",
                    $"[script:{groupKey}] {relPath}:{line} [DG_LOOP_CONST_HAZARD_ID] HazardSpec inside loop uses loop-invariant constant id ({idExpr} = {constId}u); MultiWaveLookahead may deduplicate distinct loop hazards.",
                    addError,
                    addWarning);
                continue;
            }

            var resolvedIdExpr = ResolveSingleHopLocalInLoop(idExpr, enclosingLoop);
            if (!ContainsInstanceIdInvocation(resolvedIdExpr))
            {
                var loopVars = CollectEnclosingLoopVariables(node);
                if (loopVars.Count > 0 && UsesLoopVariableArithmetic(resolvedIdExpr, loopVars))
                {
                    var line = GetLine(node);
                    EmitPromoted(
                        groupKey,
                        relPath,
                        "DG_LOOP_INDEX_HAZARD_ID",
                        $"[script:{groupKey}] {relPath}:{line} [DG_LOOP_INDEX_HAZARD_ID] HazardSpec inside loop computes id via loop index arithmetic ('{idExpr}'); prefer HazardSpec.InstanceId(...) for collision-free hazard IDs.",
                        addError,
                        addWarning);
                }
            }
        }
    }

    private static ExpressionSyntax ResolveSingleHopLocalInLoop(ExpressionSyntax expr, SyntaxNode enclosingLoop)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        if (expr is not IdentifierNameSyntax id)
            return expr;

        var name = id.Identifier.ValueText;
        foreach (var decl in enclosingLoop.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (decl.Identifier.ValueText == name && decl.Initializer is not null && decl.SpanStart < expr.SpanStart)
                return decl.Initializer.Value;
        }
        return expr;
    }

    private static bool ContainsInstanceIdInvocation(ExpressionSyntax expr)
    {
        foreach (var inv in expr.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedMethodName(inv);
            if (name is not null && name.Contains("InstanceId", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static HashSet<string> CollectEnclosingLoopVariables(SyntaxNode node)
    {
        var vars = new HashSet<string>(StringComparer.Ordinal);
        for (var cur = node.Parent; cur is not null; cur = cur.Parent)
        {
            if (cur is MethodDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax)
                break;

            if (cur is ForStatementSyntax forStmt)
            {
                if (forStmt.Declaration is not null)
                {
                    foreach (var v in forStmt.Declaration.Variables)
                        vars.Add(v.Identifier.ValueText);
                }
                foreach (var init in forStmt.Initializers)
                {
                    if (init is AssignmentExpressionSyntax { Left: IdentifierNameSyntax lhs })
                        vars.Add(lhs.Identifier.ValueText);
                }
            }
            else if (cur is ForEachStatementSyntax forEachStmt)
            {
                vars.Add(forEachStmt.Identifier.ValueText);
            }
        }
        return vars;
    }

    private static bool UsesLoopVariableArithmetic(ExpressionSyntax expr, HashSet<string> loopVars)
    {
        foreach (var bin in expr.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>())
        {
            var kind = bin.Kind();
            if (kind is not (SyntaxKind.AddExpression
                or SyntaxKind.SubtractExpression
                or SyntaxKind.MultiplyExpression
                or SyntaxKind.ExclusiveOrExpression
                or SyntaxKind.BitwiseOrExpression
                or SyntaxKind.LeftShiftExpression))
            {
                continue;
            }

            if (ReferencesAnyIdentifier(bin, loopVars))
                return true;
        }
        return false;
    }

    private static bool ReferencesAnyIdentifier(SyntaxNode node, HashSet<string> names)
    {
        foreach (var id in node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (id.Parent is MemberAccessExpressionSyntax ma && ma.Name == id)
                continue;
            if (id.Parent is NameColonSyntax)
                continue;
            if (names.Contains(id.Identifier.ValueText))
                return true;
        }
        return false;
    }

    private static void CheckZeroIdWipeLoops(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var ifStmt in root.DescendantNodes().OfType<IfStatementSyntax>())
        {
            var enclosingLoop = FindEnclosingAnyLoopInSameMethod(ifStmt);
            if (enclosingLoop is null)
                continue;

            var enclosingMethod = ifStmt.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            if (enclosingMethod is not null && enclosingMethod.Identifier.ValueText == "OnUntethered")
                continue;

            if (IsSkipOrExitBranch(ifStmt.Statement) || BranchUnconditionallyExitsLoop(ifStmt.Statement))
                continue;

            if (!BranchPerformsCollectionRemovalOrClear(ifStmt.Statement))
                continue;

            var disjuncts = new List<ExpressionSyntax>();
            FlattenLogicalOr(ifStmt.Condition, disjuncts);
            if (disjuncts.Count < 2)
                continue;

            ExpressionSyntax? zeroCheckedId = null;
            for (var i = 0; i < disjuncts.Count; i++)
            {
                if (TryExtractZeroCheckedNonElementId(disjuncts[i], ifStmt, constTable, out var candidate))
                {
                    if (HasElementComparisonAgainst(disjuncts, i, candidate))
                    {
                        zeroCheckedId = candidate;
                        break;
                    }
                }
            }

            if (zeroCheckedId is null)
                continue;

            var line = GetLine(ifStmt);
            EmitPromoted(
                groupKey,
                relPath,
                "DG_ZERO_ID_WIPE_GUARD",
                $"[script:{groupKey}] {relPath}:{line} [DG_ZERO_ID_WIPE_GUARD] Removal loop tests '{zeroCheckedId} == 0UL || ...' before removing/clearing array elements; a zero ID event will wipe the entire tracking array.",
                addError,
                addWarning);
        }
    }

    private static SyntaxNode? FindEnclosingAnyLoopInSameMethod(SyntaxNode node)
    {
        for (var cur = node.Parent; cur is not null; cur = cur.Parent)
        {
            if (cur is MethodDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax)
                return null;
            if (cur is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax)
                return cur;
        }
        return null;
    }

    private static void FlattenLogicalOr(ExpressionSyntax expr, List<ExpressionSyntax> dest)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;

        if (expr is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.LogicalOrExpression))
        {
            FlattenLogicalOr(bin.Left, dest);
            FlattenLogicalOr(bin.Right, dest);
            return;
        }

        dest.Add(expr);
    }

    private static bool TryExtractZeroCheckedNonElementId(
        ExpressionSyntax expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        out ExpressionSyntax idExpr)
    {
        idExpr = null!;
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;

        if (expr is not BinaryExpressionSyntax bin || !bin.IsKind(SyntaxKind.EqualsExpression))
            return false;

        ExpressionSyntax? candidate = null;
        if (constTable.TryEvaluateLong(bin.Right, contextNode, out var rv) && rv == 0L)
            candidate = bin.Left;
        else if (constTable.TryEvaluateLong(bin.Left, contextNode, out var lv) && lv == 0L)
            candidate = bin.Right;

        if (candidate is null)
            return false;

        while (candidate is ParenthesizedExpressionSyntax cp)
            candidate = cp.Expression;

        if (!IsNonElementInputIdExpression(candidate))
            return false;

        idExpr = candidate;
        return true;
    }

    private static bool IsNonElementInputIdExpression(ExpressionSyntax expr)
    {
        if (expr is IdentifierNameSyntax id)
            return !id.Identifier.ValueText.StartsWith('_');

        if (expr is MemberAccessExpressionSyntax ma)
        {
            // Disallow element accesses (e.g. _baits[i].SourceId) or instance fields (_field.Id).
            ExpressionSyntax cur = ma.Expression;
            while (cur is MemberAccessExpressionSyntax inner)
                cur = inner.Expression;
            return cur is IdentifierNameSyntax rootId && !rootId.Identifier.ValueText.StartsWith('_');
        }

        return false;
    }

    private static bool HasElementComparisonAgainst(
        List<ExpressionSyntax> disjuncts,
        int skipIndex,
        ExpressionSyntax targetExpr)
    {
        for (var i = 0; i < disjuncts.Count; i++)
        {
            if (i == skipIndex)
                continue;

            var d = disjuncts[i];
            while (d is ParenthesizedExpressionSyntax p)
                d = p.Expression;

            if (d is not BinaryExpressionSyntax bin || !bin.IsKind(SyntaxKind.EqualsExpression))
                continue;

            var left = UnwrapParens(bin.Left);
            var right = UnwrapParens(bin.Right);
            if (ContainsElementAccess(left) && SyntaxFactory.AreEquivalent(right, targetExpr, topLevel: false))
                return true;
            if (ContainsElementAccess(right) && SyntaxFactory.AreEquivalent(left, targetExpr, topLevel: false))
                return true;
        }
        return false;
    }

    private static bool ContainsElementAccess(SyntaxNode node) =>
        node.DescendantNodesAndSelf().OfType<ElementAccessExpressionSyntax>().Any();

    private static ExpressionSyntax UnwrapParens(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        return expr;
    }

    private static bool IsSkipOrExitBranch(StatementSyntax stmt) =>
        stmt switch
        {
            ContinueStatementSyntax or ReturnStatementSyntax or BreakStatementSyntax => true,
            BlockSyntax { Statements.Count: 1 } b => IsSkipOrExitBranch(b.Statements[0]),
            _ => false
        };

    private static bool BranchUnconditionallyExitsLoop(StatementSyntax stmt) =>
        stmt switch
        {
            ReturnStatementSyntax or BreakStatementSyntax => true,
            BlockSyntax { Statements.Count: > 0 } b => b.Statements[^1] is ReturnStatementSyntax or BreakStatementSyntax,
            _ => false
        };

    private static bool BranchPerformsCollectionRemovalOrClear(StatementSyntax stmt)
    {
        foreach (var node in stmt.DescendantNodesAndSelf(n => n is not LocalFunctionStatementSyntax and not LambdaExpressionSyntax))
        {
            if (node is InvocationExpressionSyntax inv)
            {
                var name = GetInvokedMethodName(inv);
                if (name is not null
                    && (name.Contains("Remove", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Clear", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            else if (node is PrefixUnaryExpressionSyntax pre && pre.IsKind(SyntaxKind.PreDecrementExpression))
            {
                return true;
            }
            else if (node is PostfixUnaryExpressionSyntax post && post.IsKind(SyntaxKind.PostDecrementExpression))
            {
                return true;
            }
            else if (node is AssignmentExpressionSyntax assign)
            {
                if (assign.IsKind(SyntaxKind.SubtractAssignmentExpression))
                    return true;
                if (assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && ContainsElementAccess(assign.Left)
                    && IsZeroDefaultOrFalseLiteral(assign.Right))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool IsZeroDefaultOrFalseLiteral(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        if (expr is DefaultExpressionSyntax)
            return true;
        if (expr is LiteralExpressionSyntax lit)
        {
            if (lit.IsKind(SyntaxKind.DefaultLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                return true;
            if (lit.IsKind(SyntaxKind.NumericLiteralExpression))
            {
                return lit.Token.Value switch
                {
                    int i => i == 0,
                    uint u => u == 0u,
                    long l => l == 0L,
                    ulong ul => ul == 0UL,
                    _ => false
                };
            }
        }
        return false;
    }

    private static void CheckRollingShortPersistentEndSec(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addWarning)
    {
        foreach (var emitMethod in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (emitMethod.Identifier.ValueText != "Emit")
                continue;

            SyntaxNode? body = (SyntaxNode?)emitMethod.Body ?? emitMethod.ExpressionBody;
            if (body is null)
                continue;

            var nowAliases = CollectNowAliases(body);
            var livePosLocals = CollectLiveActorPosLocals(body);

            foreach (var node in body.DescendantNodes(n => n is not TypeDeclarationSyntax and not LambdaExpressionSyntax))
            {
                ExpressionSyntax? originExpr = null;
                ExpressionSyntax? startExpr = null;
                ExpressionSyntax? endExpr = null;
                ExpressionSyntax? certaintyExpr = null;
                ExpressionSyntax? isRotatingExpr = null;
                ExpressionSyntax? angVelExpr = null;

                if (node is InvocationExpressionSyntax inv
                    && inv.Expression is MemberAccessExpressionSyntax ma
                    && GetSimpleTypeName(ma.Expression) == "HazardSpec")
                {
                    var args = inv.ArgumentList.Arguments;
                    var factory = ma.Name.Identifier.ValueText;
                    switch (factory)
                    {
                        case "Circle":
                            originExpr = FindArgument(args, 0, "originXZ")?.Expression;
                            startExpr = FindArgument(args, 2, "startSec")?.Expression;
                            endExpr = FindArgument(args, 3, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 4, "certainty")?.Expression;
                            break;
                        case "Donut":
                            originExpr = FindArgument(args, 0, "originXZ")?.Expression;
                            startExpr = FindArgument(args, 3, "startSec")?.Expression;
                            endExpr = FindArgument(args, 4, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 5, "certainty")?.Expression;
                            break;
                        case "Cone":
                            originExpr = FindArgument(args, 0, "originXZ")?.Expression;
                            startExpr = FindArgument(args, 4, "startSec")?.Expression;
                            endExpr = FindArgument(args, 5, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 6, "certainty")?.Expression;
                            isRotatingExpr = FindArgument(args, 10, "isRotating")?.Expression;
                            angVelExpr = FindArgument(args, 11, "angularVelocityRadPerSec")?.Expression;
                            break;
                        case "Rect":
                            originExpr = FindArgument(args, 0, "originXZ")?.Expression;
                            startExpr = FindArgument(args, 4, "startSec")?.Expression;
                            endExpr = FindArgument(args, 5, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 7, "certainty")?.Expression;
                            isRotatingExpr = FindArgument(args, 11, "isRotating")?.Expression;
                            angVelExpr = FindArgument(args, 12, "angularVelocityRadPerSec")?.Expression;
                            break;
                        case "Cross":
                            originExpr = FindArgument(args, 0, "originXZ")?.Expression;
                            startExpr = FindArgument(args, 4, "startSec")?.Expression;
                            endExpr = FindArgument(args, 5, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 6, "certainty")?.Expression;
                            break;
                        case "Polygon":
                            startExpr = FindArgument(args, 1, "startSec")?.Expression;
                            endExpr = FindArgument(args, 2, "endSec")?.Expression;
                            certaintyExpr = FindArgument(args, 3, "certainty")?.Expression;
                            break;
                        default:
                            continue;
                    }
                }
                else if (node is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation
                    && ResolveCreatedTypeName(creation) == "HazardSpec")
                {
                    foreach (var assign in init.Expressions.OfType<AssignmentExpressionSyntax>())
                    {
                        switch (GetSimpleTypeName(assign.Left))
                        {
                            case "OriginXZ": originExpr = assign.Right; break;
                            case "StartSec": startExpr = assign.Right; break;
                            case "EndSec": endExpr = assign.Right; break;
                            case "Certainty": certaintyExpr = assign.Right; break;
                            case "IsMovingOrRotating": isRotatingExpr = assign.Right; break;
                            case "AngularVelocityRadPerSec": angVelExpr = assign.Right; break;
                        }
                    }
                }
                else
                {
                    continue;
                }

                if (startExpr is null || endExpr is null)
                    continue;

                // Only flag DeterministicStatic (default when omitted). Exclude AllyOwnedDynamic/SelfOwnedDynamic/ProbableDynamic/dynamic vars.
                if (certaintyExpr is not null && !IsExplicitDeterministicStaticCertainty(certaintyExpr))
                    continue;

                // Exclude rotating/sweeping hazards.
                if (isRotatingExpr is not null && !(TryEvaluateConstantBool(isRotatingExpr, out var isRot) && !isRot))
                    continue;
                if (angVelExpr is not null && !(constTable.TryEvaluateDouble(angVelExpr, node, out var av) && Math.Abs(av) <= 1e-6d))
                    continue;

                // Exclude moving-entity origins driven by live actor.PosXZ.
                if (originExpr is not null && IsLiveActorPosOrigin(originExpr, livePosLocals))
                    continue;

                if (!IsBareNowExpression(startExpr, nowAliases))
                    continue;

                if (!TryExtractNowPlusConstant(endExpr, nowAliases, node, constTable, out var deltaSec))
                    continue;

                if (!double.IsFinite(deltaSec) || deltaSec <= 0d || deltaSec > RollingShortEndSecMaxDelta)
                    continue;

                var line = GetLine(node);
                addWarning(
                    $"[script:{groupKey}] {relPath}:{line} [DG_ROLLING_SHORT_PERSISTENT_ENDSEC] DeterministicStatic HazardSpec in Emit uses rolling short window ({startExpr}, {endExpr} = +{deltaSec:G4}s <= 2.5s); if persistent/stationary, use a long horizon (e.g. now + 3600f) to avoid SIPP infinite Wait.");
            }
        }
    }

    private static HashSet<string> CollectNowAliases(SyntaxNode body)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var decl in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (decl.Initializer is null)
                continue;
            var init = UnwrapParens(decl.Initializer.Value);
            if (init is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "NowSec")
                aliases.Add(decl.Identifier.ValueText);
        }
        return aliases;
    }

    private static HashSet<string> CollectLiveActorPosLocals(SyntaxNode body)
    {
        var locals = new HashSet<string>(StringComparer.Ordinal);
        foreach (var decl in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (decl.Initializer is null)
                continue;
            if (IsDirectLiveActorPosAccess(decl.Initializer.Value))
                locals.Add(decl.Identifier.ValueText);
        }

        foreach (var inv in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedMethodName(inv);
            if (name is not ("TryFindActorPosition" or "TryGetPartyMemberPosition"))
                continue;
            foreach (var arg in inv.ArgumentList.Arguments)
            {
                if (arg.Expression is DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax svd })
                    locals.Add(svd.Identifier.ValueText);
                else if (arg.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && arg.Expression is IdentifierNameSyntax outId)
                    locals.Add(outId.Identifier.ValueText);
            }
        }

        return locals;
    }

    private static bool IsDirectLiveActorPosAccess(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        if (expr is not MemberAccessExpressionSyntax ma)
            return false;
        if (ma.Name.Identifier.ValueText is not ("PosXZ" or "PositionXZ"))
            return false;

        // Distinguish live actor.PosXZ / world.PrimaryBoss.PosXZ from stored array/field snapshots (_zones[i].PosXZ).
        var recv = UnwrapParens(ma.Expression);
        if (recv is ElementAccessExpressionSyntax)
            return false;
        if (recv is IdentifierNameSyntax id)
            return !id.Identifier.ValueText.StartsWith('_');
        if (recv is MemberAccessExpressionSyntax inner)
        {
            var memberName = inner.Name.Identifier.ValueText;
            return memberName is "Player" or "PrimaryBoss";
        }
        return false;
    }

    private static bool IsLiveActorPosOrigin(ExpressionSyntax originExpr, HashSet<string> livePosLocals)
    {
        originExpr = UnwrapParens(originExpr);
        if (IsDirectLiveActorPosAccess(originExpr))
            return true;
        if (originExpr is IdentifierNameSyntax id && livePosLocals.Contains(id.Identifier.ValueText))
            return true;
        return false;
    }

    private static bool IsExplicitDeterministicStaticCertainty(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        return expr switch
        {
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == "DeterministicStatic",
            IdentifierNameSyntax id => id.Identifier.ValueText == "DeterministicStatic",
            _ => false
        };
    }

    private static bool IsBareNowExpression(ExpressionSyntax expr, HashSet<string> nowAliases)
    {
        expr = UnwrapParens(expr);
        if (expr is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "NowSec")
            return true;
        if (expr is IdentifierNameSyntax id && nowAliases.Contains(id.Identifier.ValueText))
            return true;
        return false;
    }

    private static bool TryExtractNowPlusConstant(
        ExpressionSyntax expr,
        HashSet<string> nowAliases,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        out double deltaSec)
    {
        deltaSec = 0d;
        expr = UnwrapParens(expr);
        if (expr is not BinaryExpressionSyntax bin || !bin.IsKind(SyntaxKind.AddExpression))
            return false;

        if (IsBareNowExpression(bin.Left, nowAliases)
            && constTable.TryEvaluateDouble(bin.Right, contextNode, out deltaSec))
        {
            return true;
        }

        if (IsBareNowExpression(bin.Right, nowAliases)
            && constTable.TryEvaluateDouble(bin.Left, contextNode, out deltaSec))
        {
            return true;
        }

        return false;
    }

    private static void CheckMultiSlotCastFinishWithoutCaster(
        string groupKey,
        string relPath,
        SyntaxNode root,
        ConstSymbolTable constTable,
        Action<string> addWarning)
    {
        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (!DirectlyInheritsEncounterComponent(cls))
                continue;

            var arrayFields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in cls.Members.OfType<FieldDeclarationSyntax>())
            {
                if (field.Modifiers.Any(static m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword)))
                    continue;
                if (field.Declaration.Type is not ArrayTypeSyntax)
                    continue;
                foreach (var v in field.Declaration.Variables)
                    arrayFields.Add(v.Identifier.ValueText);
            }

            if (arrayFields.Count == 0)
                continue;

            MethodDeclarationSyntax? onCastStarted = null;
            MethodDeclarationSyntax? onCastFinished = null;
            var helpersByName = new Dictionary<string, List<MethodDeclarationSyntax>>(StringComparer.Ordinal);

            foreach (var m in cls.Members.OfType<MethodDeclarationSyntax>())
            {
                if (HasOverrideModifier(m.Modifiers))
                {
                    if (m.Identifier.ValueText == "OnCastStarted")
                        onCastStarted = m;
                    else if (m.Identifier.ValueText == "OnCastFinished")
                        onCastFinished = m;
                }
                else
                {
                    var name = m.Identifier.ValueText;
                    if (!helpersByName.TryGetValue(name, out var list))
                    {
                        list = [];
                        helpersByName[name] = list;
                    }
                    list.Add(m);
                }
            }

            if (onCastStarted is null || onCastFinished is null)
                continue;

            if (!MethodOrHelpersWriteArrayFields(onCastStarted, arrayFields, helpersByName))
                continue;

            var casterParam = onCastFinished.ParameterList.Parameters.Count > 0
                ? onCastFinished.ParameterList.Parameters[0].Identifier.ValueText
                : "caster";

            if (MethodOrHelpersReferenceCasterEntityId(onCastFinished, casterParam, helpersByName))
                continue;

            if (!MethodClearsWholeArray(onCastFinished, arrayFields, constTable))
                continue;

            var line = GetLine(onCastFinished);
            addWarning(
                $"[script:{groupKey}] {relPath}:{line} [DG_MULTISLOT_CAST_FINISH_NO_CASTER] Component '{cls.Identifier.ValueText}' writes array field(s) in OnCastStarted, but OnCastFinished clears the whole array without referencing '{casterParam}.EntityId'.");
        }
    }

    private static bool MethodOrHelpersWriteArrayFields(
        MethodDeclarationSyntax entry,
        HashSet<string> arrayFields,
        Dictionary<string, List<MethodDeclarationSyntax>> helpersByName)
    {
        var visited = new HashSet<MethodDeclarationSyntax> { entry };
        var queue = new Queue<(MethodDeclarationSyntax Method, int Depth)>();
        queue.Enqueue((entry, 0));

        while (queue.Count > 0)
        {
            var (method, depth) = queue.Dequeue();
            SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
            if (body is null)
                continue;

            foreach (var node in body.DescendantNodesAndSelf(n => n is not TypeDeclarationSyntax))
            {
                if (node is AssignmentExpressionSyntax assign && LeftTargetsArrayField(assign.Left, arrayFields))
                    return true;

                if (node is InvocationExpressionSyntax inv)
                {
                    if (inv.Expression is MemberAccessExpressionSyntax ma
                        && GetSimpleTypeName(ma.Expression) == "Array"
                        && ma.Name.Identifier.ValueText == "Copy"
                        && inv.ArgumentList.Arguments.Any(a => a.Expression is IdentifierNameSyntax id && arrayFields.Contains(id.Identifier.ValueText)))
                    {
                        return true;
                    }

                    if (depth < 2)
                    {
                        var calledName = GetLocalHelperCallName(inv);
                        if (calledName is not null && helpersByName.TryGetValue(calledName, out var targets))
                        {
                            for (var t = 0; t < targets.Count; t++)
                            {
                                if (visited.Add(targets[t]))
                                    queue.Enqueue((targets[t], depth + 1));
                            }
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool LeftTargetsArrayField(ExpressionSyntax left, HashSet<string> arrayFields)
    {
        foreach (var elem in left.DescendantNodesAndSelf().OfType<ElementAccessExpressionSyntax>())
        {
            var recv = UnwrapParens(elem.Expression);
            var fieldName = recv switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } ma => ma.Name.Identifier.ValueText,
                _ => null
            };
            if (fieldName is not null && arrayFields.Contains(fieldName))
                return true;
        }
        return false;
    }

    private static bool MethodOrHelpersReferenceCasterEntityId(
        MethodDeclarationSyntax onCastFinished,
        string casterParam,
        Dictionary<string, List<MethodDeclarationSyntax>> helpersByName)
    {
        SyntaxNode? body = (SyntaxNode?)onCastFinished.Body ?? onCastFinished.ExpressionBody;
        if (body is null)
            return false;

        foreach (var node in body.DescendantNodesAndSelf(n => n is not TypeDeclarationSyntax))
        {
            if (node is MemberAccessExpressionSyntax ma
                && ma.Name.Identifier.ValueText == "EntityId"
                && UnwrapParens(ma.Expression) is IdentifierNameSyntax recv
                && recv.Identifier.ValueText == casterParam)
            {
                return true;
            }

            // If caster itself is passed to a helper method on the same class, check if that helper reads .EntityId.
            if (node is InvocationExpressionSyntax inv)
            {
                var calledName = GetLocalHelperCallName(inv);
                if (calledName is null || !helpersByName.TryGetValue(calledName, out var targets))
                    continue;

                var passesCaster = false;
                foreach (var arg in inv.ArgumentList.Arguments)
                {
                    if (UnwrapParens(arg.Expression) is IdentifierNameSyntax argId && argId.Identifier.ValueText == casterParam)
                    {
                        passesCaster = true;
                        break;
                    }
                }
                if (!passesCaster)
                    continue;

                for (var t = 0; t < targets.Count; t++)
                {
                    SyntaxNode? helperBody = (SyntaxNode?)targets[t].Body ?? targets[t].ExpressionBody;
                    if (helperBody is null)
                        continue;
                    foreach (var ma2 in helperBody.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    {
                        if (ma2.Name.Identifier.ValueText == "EntityId")
                            return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool MethodClearsWholeArray(
        MethodDeclarationSyntax onCastFinished,
        HashSet<string> arrayFields,
        ConstSymbolTable constTable)
    {
        SyntaxNode? body = (SyntaxNode?)onCastFinished.Body ?? onCastFinished.ExpressionBody;
        if (body is null)
            return false;

        foreach (var node in body.DescendantNodesAndSelf(n => n is not TypeDeclarationSyntax))
        {
            if (node is InvocationExpressionSyntax inv)
            {
                var localName = GetLocalHelperCallName(inv);
                if (localName == "Reset" && inv.ArgumentList.Arguments.Count == 0)
                    return true;

                if (inv.Expression is MemberAccessExpressionSyntax ma
                    && GetSimpleTypeName(ma.Expression) == "Array"
                    && ma.Name.Identifier.ValueText == "Clear"
                    && inv.ArgumentList.Arguments.Count >= 1)
                {
                    var firstArg = UnwrapParens(inv.ArgumentList.Arguments[0].Expression);
                    var arrName = firstArg switch
                    {
                        IdentifierNameSyntax id => id.Identifier.ValueText,
                        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } tma => tma.Name.Identifier.ValueText,
                        _ => null
                    };
                    if (arrName is not null && arrayFields.Contains(arrName))
                        return true;
                }
            }
            else if (node is AssignmentExpressionSyntax assign && assign.IsKind(SyntaxKind.SimpleAssignmentExpression))
            {
                var targetName = UnwrapParens(assign.Left) switch
                {
                    IdentifierNameSyntax id => id.Identifier.ValueText,
                    MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } tma => tma.Name.Identifier.ValueText,
                    _ => null
                };
                if (targetName is not null
                    && targetName.StartsWith('_')
                    && targetName.Contains("count", StringComparison.OrdinalIgnoreCase)
                    && constTable.TryEvaluateLong(assign.Right, assign, out var val)
                    && val == 0L)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? GetLocalHelperCallName(InvocationExpressionSyntax inv) =>
        inv.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } ma => ma.Name.Identifier.ValueText,
            _ => null
        };

    private static void CheckMissingCastHazardActionId(
        string groupKey,
        string relPath,
        SyntaxNode root,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (!DirectlyInheritsEncounterComponent(cls))
                continue;

            var hasCastOrEventCast = false;
            var hasNonCastEventHandler = false;
            foreach (var m in cls.Members.OfType<MethodDeclarationSyntax>())
            {
                if (!HasOverrideModifier(m.Modifiers))
                    continue;
                var mName = m.Identifier.ValueText;
                if (mName is "OnCastStarted" or "OnEventCast")
                    hasCastOrEventCast = true;
                else if (mName is "OnCastFinished" or "OnCastCancelled")
                    continue;
                else if (mName.StartsWith("On", StringComparison.Ordinal)
                    && mName is not ("OnActivated" or "OnDeactivated" or "OnPhaseChanged"))
                {
                    hasNonCastEventHandler = true;
                }
            }

            if (!hasCastOrEventCast || hasNonCastEventHandler)
                continue;

            foreach (var node in cls.DescendantNodes(n => n == cls || n is not TypeDeclarationSyntax))
            {
                if (HasWithActionIdOverride(node))
                    continue;

                if (node is InvocationExpressionSyntax inv
                    && inv.Expression is MemberAccessExpressionSyntax ma
                    && GetSimpleTypeName(ma.Expression) == "HazardSpec")
                {
                    var factory = ma.Name.Identifier.ValueText;
                    var actionIdPos = factory switch
                    {
                        "Circle" => 11,
                        "Donut" => 10,
                        "Cone" => 14,
                        "Rect" => 15,
                        "Cross" => 11,
                        "Polygon" => 8,
                        _ => -1
                    };
                    if (actionIdPos < 0)
                        continue;

                    if (FindArgument(inv.ArgumentList.Arguments, actionIdPos, "actionId") is null)
                    {
                        var line = GetLine(inv);
                        EmitPromoted(
                            groupKey,
                            relPath,
                            "DG_MISSING_HAZARD_ACTION_ID",
                            $"[script:{groupKey}] {relPath}:{line} [DG_MISSING_HAZARD_ACTION_ID] Cast-driven HazardSpec.{factory} in component '{cls.Identifier.ValueText}' omits explicit 'actionId:'; pass actionId for combat-log attribution.",
                            addError,
                            addWarning);
                    }
                }
                else if (node is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation
                    && ResolveCreatedTypeName(creation) == "HazardSpec")
                {
                    var hasActionId = false;
                    foreach (var assign in init.Expressions.OfType<AssignmentExpressionSyntax>())
                    {
                        if (GetSimpleTypeName(assign.Left) == "ActionId")
                        {
                            hasActionId = true;
                            break;
                        }
                    }

                    if (!hasActionId)
                    {
                        var line = GetLine(creation);
                        EmitPromoted(
                            groupKey,
                            relPath,
                            "DG_MISSING_HAZARD_ACTION_ID",
                            $"[script:{groupKey}] {relPath}:{line} [DG_MISSING_HAZARD_ACTION_ID] Cast-driven HazardSpec initializer in component '{cls.Identifier.ValueText}' omits explicit 'ActionId'; set ActionId for combat-log attribution.",
                            addError,
                            addWarning);
                    }
                }
            }
        }
    }

    private static bool HasWithActionIdOverride(SyntaxNode node)
    {
        if (node.Parent is WithExpressionSyntax withExpr)
        {
            foreach (var assign in withExpr.Initializer.Expressions.OfType<AssignmentExpressionSyntax>())
            {
                if (GetSimpleTypeName(assign.Left) == "ActionId")
                    return true;
            }
        }
        return false;
    }

    private static SyntaxNode? FindEnclosingLoopInSameMethod(SyntaxNode node)
    {
        for (var cur = node.Parent; cur is not null; cur = cur.Parent)
        {
            if (cur is MethodDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax)
                return null;
            if (cur is ForStatementSyntax or ForEachStatementSyntax)
                return cur;
        }
        return null;
    }

    private static void CheckUnclampedEndSecWithMaxNow(
        string groupKey,
        string relPath,
        SyntaxNode root,
        Action<string> addError,
        Action<string> addWarning)
    {
        foreach (var node in root.DescendantNodes())
        {
            ExpressionSyntax? startExpr = null;
            ExpressionSyntax? endExpr = null;

            if (node is InvocationExpressionSyntax inv
                && inv.Expression is MemberAccessExpressionSyntax ma
                && GetSimpleTypeName(ma.Expression) == "HazardSpec")
            {
                var args = inv.ArgumentList.Arguments;
                var factory = ma.Name.Identifier.ValueText;
                (var startPos, var endPos) = factory switch
                {
                    "Circle" => (2, 3),
                    "Donut" => (3, 4),
                    "Cone" => (4, 5),
                    "DonutSector" => (5, 6),
                    "Rect" => (4, 5),
                    "Cross" => (4, 5),
                    "Capsule" => (3, 4),
                    "Polygon" => (1, 2),
                    _ => (-1, -1)
                };
                if (startPos >= 0)
                {
                    startExpr = FindArgument(args, startPos, "startSec")?.Expression;
                    endExpr = FindArgument(args, endPos, "endSec")?.Expression;
                }
            }
            else if (node is BaseObjectCreationExpressionSyntax { Initializer: { } init } creation
                && ResolveCreatedTypeName(creation) is "HazardSpec" or "LineOfSightShelterSpec")
            {
                foreach (var assign in init.Expressions.OfType<AssignmentExpressionSyntax>())
                {
                    var prop = GetSimpleTypeName(assign.Left);
                    if (prop == "StartSec")
                        startExpr = assign.Right;
                    else if (prop == "EndSec")
                        endExpr = assign.Right;
                }
            }

            if (startExpr is null || endExpr is null)
                continue;

            if (IsMathMaxWithNow(startExpr) && IsUnclampedStoredEndSec(endExpr))
            {
                var line = GetLine(node);
                EmitPromoted(
                    groupKey,
                    relPath,
                    "DG_UNCLAMPED_ENDSEC_WITH_MAX_NOW",
                    $"[script:{groupKey}] {relPath}:{line} [DG_UNCLAMPED_ENDSEC_WITH_MAX_NOW] StartSec clamps against now ('{startExpr}') while EndSec ('{endExpr}') is unclamped; if now > EndSec, StartSec > EndSec.",
                    addError,
                    addWarning);
            }
        }
    }

    private static bool IsMathMaxWithNow(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        if (expr is not InvocationExpressionSyntax inv)
            return false;
        var name = GetInvokedMethodName(inv);
        if (name != "Max" || inv.ArgumentList.Arguments.Count != 2)
            return false;
        return ContainsNowReference(inv.ArgumentList.Arguments[0].Expression)
            || ContainsNowReference(inv.ArgumentList.Arguments[1].Expression);
    }

    private static bool ContainsNowReference(ExpressionSyntax expr)
    {
        foreach (var id in expr.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            var text = id.Identifier.ValueText;
            if (text is "NowSec" or "nowSec" or "now")
                return true;
        }
        return false;
    }

    private static bool IsUnclampedStoredEndSec(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        // Flag raw field/element reads like `_endSec` or `_entries[i].EndSec` where StartSec used MathF.Max(now, ...)
        // (not local variables that may already have been clamped via `var endSec = MathF.Max(now + 0.1f, _endSec)`).
        return expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText.StartsWith('_'),
            MemberAccessExpressionSyntax ma => ma.Expression is ElementAccessExpressionSyntax or ThisExpressionSyntax
                || (ma.Expression is IdentifierNameSyntax recv && recv.Identifier.ValueText.StartsWith('_')),
            ElementAccessExpressionSyntax => true,
            _ => false
        };
    }

    private static bool IsInsideCastOrActionDrivenContext(SyntaxNode node)
    {
        var enclosingMethod = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (enclosingMethod is not null
            && enclosingMethod.Identifier.ValueText is "OnCastStarted" or "OnCastFinished" or "OnEventCast")
        {
            return true;
        }

        var enclosingClass = node.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (enclosingClass is null)
            return false;

        var hasCastHandler = false;
        foreach (var m in enclosingClass.Members.OfType<MethodDeclarationSyntax>())
        {
            if (!HasOverrideModifier(m.Modifiers))
                continue;

            var mName = m.Identifier.ValueText;
            if (mName is "OnCastStarted" or "OnCastFinished" or "OnCastCancelled" or "OnEventCast")
            {
                hasCastHandler = true;
            }
            else if (mName.StartsWith("On", StringComparison.Ordinal)
                && mName is not ("OnActivated" or "OnDeactivated" or "OnPhaseChanged"))
            {
                // Mixed components that also track non-action events (MapEffect/ActorEState/Status/Tether/Icon/etc.)
                // legitimately emit non-action floor/status hazards with actionId: 0u inside Emit(...).
                return false;
            }
        }

        return hasCastHandler;
    }

    private static void CheckExplicitCastDrivenZeroActionIdArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var arg = FindArgument(args, positionalIndex, paramName);
        if (arg is null)
            return;

        if (constTable.TryEvaluateLong(arg.Expression, contextNode, out var aidVal)
            && aidVal <= 0L
            && IsInsideCastOrActionDrivenContext(contextNode))
        {
            addError($"[script:{groupKey}] {relPath}:{line} Cast/action-driven {target} must not explicitly pass constant zero/non-positive '{paramName}' ({arg.Expression}).");
        }
    }

    private static void CheckTimeWindowArgs(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int startIndex,
        string startName,
        int endIndex,
        string endName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var startArg = FindArgument(args, startIndex, startName);
        var endArg = FindArgument(args, endIndex, endName);
        CheckTimeWindowExpressions(groupKey, relPath, line, target, startArg?.Expression, startName, endArg?.Expression, endName, contextNode, constTable, addError);
    }

    private static void CheckTimeWindowExpressions(
        string groupKey,
        string relPath,
        int line,
        string target,
        ExpressionSyntax? startExpr,
        string startName,
        ExpressionSyntax? endExpr,
        string endName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var hasStart = false;
        var hasEnd = false;
        var startVal = 0d;
        var endVal = 0d;

        if (startExpr is not null && constTable.TryEvaluateDouble(startExpr, contextNode, out startVal))
        {
            hasStart = true;
            if (!double.IsFinite(startVal))
                addError($"[script:{groupKey}] {relPath}:{line} {target} '{startName}' must be finite (got {startExpr}).");
        }

        if (endExpr is not null && constTable.TryEvaluateDouble(endExpr, contextNode, out endVal))
        {
            hasEnd = true;
            if (double.IsNaN(endVal) || double.IsNegativeInfinity(endVal))
                addError($"[script:{groupKey}] {relPath}:{line} {target} '{endName}' must not be NaN or NegativeInfinity (got {endExpr}).");
        }

        if (hasStart && hasEnd && double.IsFinite(startVal) && !double.IsNaN(endVal) && endVal < startVal)
        {
            addError($"[script:{groupKey}] {relPath}:{line} {target} has constant {endName} ({endVal}) < {startName} ({startVal}).");
        }
    }

    private static void CheckFiniteVector2Arg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var arg = FindArgument(args, positionalIndex, paramName);
        if (arg is null || !TryEvaluateVector2(arg.Expression, contextNode, constTable, out var vec))
            return;

        if (!float.IsFinite(vec.X) || !float.IsFinite(vec.Y))
            addError($"[script:{groupKey}] {relPath}:{line} {target} argument '{paramName}' has non-finite constant coordinates ({arg.Expression}).");
    }

    private static void CheckPositiveArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError) =>
        _ = TryCheckPositiveArg(groupKey, relPath, line, target, args, positionalIndex, paramName, contextNode, constTable, addError, out _);

    private static bool TryCheckPositiveArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError,
        out double value)
    {
        value = 0d;
        var arg = FindArgument(args, positionalIndex, paramName);
        return TryCheckPositiveExpr(groupKey, relPath, line, $"{target} argument '{paramName}'", arg?.Expression, contextNode, constTable, addError, out value);
    }

    private static void CheckNonNegativeArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError) =>
        _ = TryCheckNonNegativeArg(groupKey, relPath, line, target, args, positionalIndex, paramName, contextNode, constTable, addError, out _);

    private static bool TryCheckNonNegativeArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError,
        out double value)
    {
        value = 0d;
        var arg = FindArgument(args, positionalIndex, paramName);
        return TryCheckNonNegativeExpr(groupKey, relPath, line, $"{target} argument '{paramName}'", arg?.Expression, contextNode, constTable, addError, out value);
    }

    private static void CheckFiniteArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var arg = FindArgument(args, positionalIndex, paramName);
        CheckFiniteExpr(groupKey, relPath, line, $"{target} argument '{paramName}'", arg?.Expression, contextNode, constTable, addError);
    }

    private static void CheckConeHalfAngleArg(
        string groupKey,
        string relPath,
        int line,
        string target,
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        string paramName,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        var arg = FindArgument(args, positionalIndex, paramName);
        CheckConeHalfAngleExpr(groupKey, relPath, line, $"{target} argument '{paramName}'", arg?.Expression, contextNode, constTable, addError);
    }

    private static void CheckPositiveExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError) =>
        _ = TryCheckPositiveExpr(groupKey, relPath, line, label, expr, contextNode, constTable, addError, out _);

    private static bool TryCheckPositiveExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError,
        out double value)
    {
        value = 0d;
        if (expr is null || !constTable.TryEvaluateDouble(expr, contextNode, out value))
            return false;

        if (!double.IsFinite(value) || value <= 0d)
            addError($"[script:{groupKey}] {relPath}:{line} {label} must be positive and finite (got {expr}).");
        return true;
    }

    private static void CheckNonNegativeExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError) =>
        _ = TryCheckNonNegativeExpr(groupKey, relPath, line, label, expr, contextNode, constTable, addError, out _);

    private static bool TryCheckNonNegativeExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError,
        out double value)
    {
        value = 0d;
        if (expr is null || !constTable.TryEvaluateDouble(expr, contextNode, out value))
            return false;

        if (!double.IsFinite(value) || value < 0d)
            addError($"[script:{groupKey}] {relPath}:{line} {label} must be non-negative and finite (got {expr}).");
        return true;
    }

    private static void CheckFiniteExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        if (expr is null || !constTable.TryEvaluateDouble(expr, contextNode, out var value))
            return;

        if (!double.IsFinite(value))
            addError($"[script:{groupKey}] {relPath}:{line} {label} must be finite (got {expr}).");
    }

    private static void CheckConeHalfAngleExpr(
        string groupKey,
        string relPath,
        int line,
        string label,
        ExpressionSyntax? expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        Action<string> addError)
    {
        if (expr is null || !constTable.TryEvaluateDouble(expr, contextNode, out var value))
            return;

        if (!double.IsFinite(value) || value <= 0d || value > Math.PI + ConeHalfAnglePiTolerance)
            addError($"[script:{groupKey}] {relPath}:{line} {label} must be in (0, pi] and finite (got {expr} = {value:G6}).");
    }

    private static string ResolveCreatedTypeName(BaseObjectCreationExpressionSyntax creation)
    {
        if (creation is ObjectCreationExpressionSyntax oc)
            return GetSimpleTypeName(oc.Type);

        if (creation.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax inv } }
            && GetInvokedMethodName(inv) is "SubmitHazard" or "SubmitFutureHazard")
        {
            return "HazardSpec";
        }

        if (creation.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax decl } })
            return GetSimpleTypeName(decl.Type);

        if (creation.Parent is ReturnStatementSyntax ret)
        {
            var m = ret.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            if (m is not null)
                return GetSimpleTypeName(m.ReturnType);
        }

        if (creation.Parent is ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax arrowMethod })
            return GetSimpleTypeName(arrowMethod.ReturnType);

        return string.Empty;
    }

    private static bool TryEvaluateHazardShape(ExpressionSyntax expr, out HazardShape shape)
    {
        shape = HazardShape.Circle;
        if (expr is ParenthesizedExpressionSyntax paren)
            return TryEvaluateHazardShape(paren.Expression, out shape);

        if (expr is MemberAccessExpressionSyntax ma && GetSimpleTypeName(ma.Expression) == "HazardShape")
            return Enum.TryParse(ma.Name.Identifier.ValueText, ignoreCase: false, out shape);

        return false;
    }

    private static bool TryEvaluateConstantBool(ExpressionSyntax expr, out bool value)
    {
        value = false;
        if (expr is ParenthesizedExpressionSyntax paren)
            return TryEvaluateConstantBool(paren.Expression, out value);

        if (expr.IsKind(SyntaxKind.TrueLiteralExpression))
        {
            value = true;
            return true;
        }
        if (expr.IsKind(SyntaxKind.FalseLiteralExpression))
        {
            value = false;
            return true;
        }
        return false;
    }

    private static bool TryEvaluateVector2(
        ExpressionSyntax expr,
        SyntaxNode contextNode,
        ConstSymbolTable constTable,
        out Vector2 value)
    {
        value = Vector2.Zero;
        if (expr is ParenthesizedExpressionSyntax paren)
            return TryEvaluateVector2(paren.Expression, contextNode, constTable, out value);

        if (expr is MemberAccessExpressionSyntax ma
            && GetSimpleTypeName(ma.Expression) == "Vector2"
            && ma.Name.Identifier.ValueText == "Zero")
        {
            value = Vector2.Zero;
            return true;
        }

        if (expr is BaseObjectCreationExpressionSyntax oc && oc.ArgumentList is not null)
        {
            if (oc is ObjectCreationExpressionSyntax explicitOc && GetSimpleTypeName(explicitOc.Type) != "Vector2")
                return false;

            var args = oc.ArgumentList.Arguments;
            if (args.Count == 2
                && constTable.TryEvaluateDouble(args[0].Expression, contextNode, out var x)
                && constTable.TryEvaluateDouble(args[1].Expression, contextNode, out var y))
            {
                value = new Vector2((float)x, (float)y);
                return true;
            }
            if (args.Count == 1 && constTable.TryEvaluateDouble(args[0].Expression, contextNode, out var s))
            {
                value = new Vector2((float)s, (float)s);
                return true;
            }
        }

        return false;
    }

    private static bool TryGetCollectionElementCount(ExpressionSyntax expr, out int count)
    {
        count = 0;
        switch (expr)
        {
            case ParenthesizedExpressionSyntax paren:
                return TryGetCollectionElementCount(paren.Expression, out count);

            case CollectionExpressionSyntax col:
                if (col.Elements.Any(static e => e is SpreadElementSyntax))
                    return false;
                count = col.Elements.Count;
                return true;

            case ArrayCreationExpressionSyntax arr when arr.Initializer is not null:
                count = arr.Initializer.Expressions.Count;
                return true;

            case ImplicitArrayCreationExpressionSyntax iarr:
                count = iarr.Initializer.Expressions.Count;
                return true;

            default:
                return false;
        }
    }

    private static ArgumentSyntax? FindNamedArgument(SeparatedSyntaxList<ArgumentSyntax> args, string paramName)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.NameColon is not null && string.Equals(a.NameColon.Name.Identifier.ValueText, paramName, StringComparison.Ordinal))
                return a;
        }
        return null;
    }

    private static ArgumentSyntax? FindArgument(SeparatedSyntaxList<ArgumentSyntax> args, int positionalIndex, string paramName)
    {
        var named = FindNamedArgument(args, paramName);
        if (named is not null)
            return named;

        if (positionalIndex < args.Count && args[positionalIndex].NameColon is null)
            return args[positionalIndex];

        return null;
    }

    private static bool HasOverrideModifier(SyntaxTokenList modifiers)
    {
        for (var i = 0; i < modifiers.Count; i++)
        {
            if (modifiers[i].IsKind(SyntaxKind.OverrideKeyword))
                return true;
        }
        return false;
    }

    private static string? GetInvokedMethodName(InvocationExpressionSyntax inv) =>
        inv.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
            _ => null
        };

    private static string GetSimpleTypeName(SyntaxNode node) =>
        node switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            QualifiedNameSyntax qn => qn.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax aqn => aqn.Name.Identifier.ValueText,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
            PredefinedTypeSyntax pt => pt.Keyword.ValueText,
            GenericNameSyntax gn => gn.Identifier.ValueText,
            _ => string.Empty
        };

    private static int GetLine(SyntaxNode node) =>
        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private sealed class ConstSymbolTable
    {
        private readonly Dictionary<TypeDeclarationSyntax, Dictionary<string, ExpressionSyntax>> _typeConsts = new();
        private readonly Dictionary<SyntaxNode, Dictionary<string, ExpressionSyntax>> _methodConsts = new();

        public static ConstSymbolTable Build(SyntaxNode root)
        {
            var table = new ConstSymbolTable();

            foreach (var typeDecl in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                Dictionary<string, ExpressionSyntax>? map = null;
                foreach (var field in typeDecl.Members.OfType<FieldDeclarationSyntax>())
                {
                    if (!field.Modifiers.Any(static m => m.IsKind(SyntaxKind.ConstKeyword)))
                        continue;

                    foreach (var v in field.Declaration.Variables)
                    {
                        if (v.Initializer is null)
                            continue;
                        map ??= new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
                        map.TryAdd(v.Identifier.ValueText, v.Initializer.Value);
                    }
                }

                if (map is not null)
                    table._typeConsts[typeDecl] = map;
            }

            foreach (var localDecl in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
            {
                if (!localDecl.Modifiers.Any(static m => m.IsKind(SyntaxKind.ConstKeyword)))
                    continue;

                var owner = localDecl.Ancestors().FirstOrDefault(static n => n is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
                if (owner is null)
                    continue;

                if (!table._methodConsts.TryGetValue(owner, out var map))
                {
                    map = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
                    table._methodConsts[owner] = map;
                }

                foreach (var v in localDecl.Declaration.Variables)
                {
                    if (v.Initializer is not null)
                        map.TryAdd(v.Identifier.ValueText, v.Initializer.Value);
                }
            }

            return table;
        }

        public bool TryEvaluateDouble(ExpressionSyntax expr, SyntaxNode contextNode, out double value, int depth = 0)
        {
            value = 0d;
            if (depth > MaxConstEvalDepth)
                return false;

            switch (expr)
            {
                case ParenthesizedExpressionSyntax paren:
                    return TryEvaluateDouble(paren.Expression, contextNode, out value, depth + 1);

                case CastExpressionSyntax cast:
                    return TryEvaluateDouble(cast.Expression, contextNode, out value, depth + 1);

                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryMinusExpression):
                    if (TryEvaluateDouble(unary.Operand, contextNode, out var neg, depth + 1))
                    {
                        value = -neg;
                        return true;
                    }
                    return false;

                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryPlusExpression):
                    return TryEvaluateDouble(unary.Operand, contextNode, out value, depth + 1);

                case BinaryExpressionSyntax bin:
                    if (!TryEvaluateDouble(bin.Left, contextNode, out var left, depth + 1)
                        || !TryEvaluateDouble(bin.Right, contextNode, out var right, depth + 1))
                    {
                        return false;
                    }
                    switch (bin.Kind())
                    {
                        case SyntaxKind.AddExpression: value = left + right; return true;
                        case SyntaxKind.SubtractExpression: value = left - right; return true;
                        case SyntaxKind.MultiplyExpression: value = left * right; return true;
                        case SyntaxKind.DivideExpression: value = left / right; return true;
                        default: return false;
                    }

                case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.NumericLiteralExpression):
                    switch (lit.Token.Value)
                    {
                        case float f: value = f; return true;
                        case double d: value = d; return true;
                        case decimal dec: value = (double)dec; return true;
                        case byte b: value = b; return true;
                        case sbyte sb: value = sb; return true;
                        case short s: value = s; return true;
                        case ushort us: value = us; return true;
                        case int i: value = i; return true;
                        case uint ui: value = ui; return true;
                        case long l: value = l; return true;
                        case ulong ul: value = ul; return true;
                        default: return false;
                    }

                case IdentifierNameSyntax id:
                    if (TryResolveConst(id.Identifier.ValueText, contextNode, out var constExpr, out var declScope))
                        return TryEvaluateDouble(constExpr, declScope, out value, depth + 1);
                    return false;

                case MemberAccessExpressionSyntax ma:
                {
                    var owner = GetSimpleTypeName(ma.Expression);
                    var member = ma.Name.Identifier.ValueText;
                    if (owner is "float" or "Single" or "double" or "Double")
                    {
                        if (member == "NaN") { value = double.NaN; return true; }
                        if (member == "PositiveInfinity") { value = double.PositiveInfinity; return true; }
                        if (member == "NegativeInfinity") { value = double.NegativeInfinity; return true; }
                        if (member == "Epsilon") { value = owner is "float" or "Single" ? float.Epsilon : double.Epsilon; return true; }
                        return false;
                    }
                    if (owner is "MathF" or "Math")
                    {
                        if (member == "PI") { value = owner == "MathF" ? MathF.PI : Math.PI; return true; }
                        if (member == "Tau") { value = owner == "MathF" ? MathF.Tau : Math.Tau; return true; }
                        return false;
                    }
                    if (TryResolveQualifiedTypeConst(owner, member, contextNode, out var qExpr, out var qScope))
                        return TryEvaluateDouble(qExpr, qScope, out value, depth + 1);
                    return false;
                }

                default:
                    return false;
            }
        }

        public bool TryEvaluateLong(ExpressionSyntax expr, SyntaxNode contextNode, out long value, int depth = 0)
        {
            value = 0L;
            if (depth > MaxConstEvalDepth)
                return false;

            switch (expr)
            {
                case ParenthesizedExpressionSyntax paren:
                    return TryEvaluateLong(paren.Expression, contextNode, out value, depth + 1);

                case CastExpressionSyntax cast:
                    return TryEvaluateLong(cast.Expression, contextNode, out value, depth + 1);

                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryMinusExpression):
                    if (TryEvaluateLong(unary.Operand, contextNode, out var neg, depth + 1))
                    {
                        value = -neg;
                        return true;
                    }
                    return false;

                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryPlusExpression):
                    return TryEvaluateLong(unary.Operand, contextNode, out value, depth + 1);

                case BinaryExpressionSyntax bin:
                    if (!TryEvaluateLong(bin.Left, contextNode, out var left, depth + 1)
                        || !TryEvaluateLong(bin.Right, contextNode, out var right, depth + 1))
                    {
                        return false;
                    }
                    switch (bin.Kind())
                    {
                        case SyntaxKind.AddExpression: value = unchecked(left + right); return true;
                        case SyntaxKind.SubtractExpression: value = unchecked(left - right); return true;
                        case SyntaxKind.MultiplyExpression: value = unchecked(left * right); return true;
                        case SyntaxKind.BitwiseOrExpression: value = left | right; return true;
                        case SyntaxKind.BitwiseAndExpression: value = left & right; return true;
                        case SyntaxKind.ExclusiveOrExpression: value = left ^ right; return true;
                        default: return false;
                    }

                case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.NumericLiteralExpression):
                    switch (lit.Token.Value)
                    {
                        case byte b: value = b; return true;
                        case sbyte sb: value = sb; return true;
                        case short s: value = s; return true;
                        case ushort us: value = us; return true;
                        case int i: value = i; return true;
                        case uint ui: value = ui; return true;
                        case long l: value = l; return true;
                        case ulong ul when ul <= long.MaxValue: value = (long)ul; return true;
                        default: return false;
                    }

                case LiteralExpressionSyntax defLit when defLit.IsKind(SyntaxKind.DefaultLiteralExpression):
                    value = 0L;
                    return true;

                case DefaultExpressionSyntax:
                    value = 0L;
                    return true;

                case IdentifierNameSyntax id:
                    if (TryResolveConst(id.Identifier.ValueText, contextNode, out var constExpr, out var declScope))
                        return TryEvaluateLong(constExpr, declScope, out value, depth + 1);
                    return false;

                case MemberAccessExpressionSyntax ma:
                {
                    var owner = GetSimpleTypeName(ma.Expression);
                    var member = ma.Name.Identifier.ValueText;
                    if (TryResolveQualifiedTypeConst(owner, member, contextNode, out var qExpr, out var qScope))
                        return TryEvaluateLong(qExpr, qScope, out value, depth + 1);
                    return false;
                }

                default:
                    return false;
            }
        }

        private bool TryResolveConst(string name, SyntaxNode contextNode, out ExpressionSyntax expr, out SyntaxNode declScope)
        {
            var methodOwner = contextNode.AncestorsAndSelf().FirstOrDefault(static n => n is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
            if (methodOwner is not null
                && _methodConsts.TryGetValue(methodOwner, out var localMap)
                && localMap.TryGetValue(name, out var localExpr))
            {
                expr = localExpr;
                declScope = methodOwner;
                return true;
            }

            foreach (var typeDecl in contextNode.AncestorsAndSelf().OfType<TypeDeclarationSyntax>())
            {
                if (_typeConsts.TryGetValue(typeDecl, out var typeMap) && typeMap.TryGetValue(name, out var fieldExpr))
                {
                    expr = fieldExpr;
                    declScope = typeDecl;
                    return true;
                }
            }

            expr = null!;
            declScope = null!;
            return false;
        }

        private bool TryResolveQualifiedTypeConst(
            string typeName,
            string memberName,
            SyntaxNode contextNode,
            out ExpressionSyntax expr,
            out SyntaxNode declScope)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                expr = null!;
                declScope = null!;
                return false;
            }

            var root = contextNode.SyntaxTree.GetRoot();
            foreach (var kv in _typeConsts)
            {
                if (kv.Key.Identifier.ValueText == typeName && kv.Value.TryGetValue(memberName, out var found))
                {
                    expr = found;
                    declScope = kv.Key;
                    _ = root;
                    return true;
                }
            }

            expr = null!;
            declScope = null!;
            return false;
        }
    }
}
