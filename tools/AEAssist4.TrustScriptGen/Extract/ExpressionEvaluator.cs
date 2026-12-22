using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// Roslyn 语法级表达式求值器：在无需编译外部依赖的前提下，
/// 精确求值枚举成员、十六进制/十进制常量、角度弧度转换、AOEShape 与 ArenaBounds 构造参数。
/// </summary>
public sealed class ExpressionEvaluator
{
    private const int MaxEvalDepth = 16;

    private readonly Dictionary<string, Dictionary<string, uint>> _enums;
    private readonly Dictionary<string, ExpressionSyntax> _symbolExpressions;
    private int _depth;

    /// <summary>构造表达式求值器。</summary>
    public ExpressionEvaluator(
        Dictionary<string, Dictionary<string, uint>> enums,
        Dictionary<string, ExpressionSyntax> symbolExpressions)
    {
        _enums = enums;
        _symbolExpressions = symbolExpressions;
    }

    /// <summary>求值枚举声明内全部成员的精确 uint 数值。</summary>
    public static Dictionary<string, uint> EvaluateEnumMembers(
        EnumDeclarationSyntax enumDecl,
        Dictionary<string, Dictionary<string, uint>>? knownEnums = null)
    {
        var result = new Dictionary<string, uint>(StringComparer.Ordinal);
        uint nextValue = 0u;

        foreach (var member in enumDecl.Members)
        {
            var name = member.Identifier.ValueText;
            uint value = nextValue;
            if (member.EqualsValue?.Value is not null)
            {
                if (TryEvalEnumExpr(member.EqualsValue.Value, result, knownEnums, out var evaluated))
                    value = evaluated;
            }

            result[name] = value;
            nextValue = unchecked(value + 1u);
        }

        return result;
    }

    /// <summary>尝试将表达式求值为 uint（支持枚举成员、强转、十六进制与二元运算）。</summary>
    public bool TryEvalUInt(ExpressionSyntax? expr, out uint value)
    {
        value = 0u;
        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            return TryEvalUIntCore(expr, out value);
        }
        finally
        {
            _depth--;
        }
    }

    private bool TryEvalUIntCore(ExpressionSyntax expr, out uint value)
    {
        value = 0u;

        switch (expr)
        {
            case ParenthesizedExpressionSyntax paren:
                return TryEvalUInt(paren.Expression, out value);

            case CastExpressionSyntax cast:
                return TryEvalUInt(cast.Expression, out value);

            case LiteralExpressionSyntax lit:
                return TryParseUIntLiteral(lit, out value);

            case DefaultExpressionSyntax:
                value = 0u;
                return true;

            case PrefixUnaryExpressionSyntax prefix:
                if (!TryEvalUInt(prefix.Operand, out var operand))
                    return false;
                if (prefix.IsKind(SyntaxKind.UnaryMinusExpression))
                {
                    value = unchecked((uint)(-(int)operand));
                    return true;
                }
                if (prefix.IsKind(SyntaxKind.BitwiseNotExpression))
                {
                    value = ~operand;
                    return true;
                }
                value = operand;
                return true;

            case MemberAccessExpressionSyntax ma:
                {
                    var enumType = ExtractShortTypeName(ma.Expression);
                    var memberName = ma.Name.Identifier.ValueText;
                    if (_enums.TryGetValue(enumType, out var map) && map.TryGetValue(memberName, out value))
                        return true;

                    // 跨类常量访问 ClassName.FieldName
                    var fullKey = $"{enumType}.{memberName}";
                    if (TryEvalSymbol(fullKey, out var symExpr))
                        return TryEvalUInt(symExpr, out value);
                    if (TryEvalSymbol(memberName, out var shortExpr))
                        return TryEvalUInt(shortExpr, out value);
                    return false;
                }

            case IdentifierNameSyntax id:
                {
                    var name = id.Identifier.ValueText;
                    if (TryEvalSymbol(name, out var symExpr))
                        return TryEvalUInt(symExpr, out value);

                    // 兜底：在所有已知枚举中查找唯一匹配项
                    foreach (var dict in _enums.Values)
                    {
                        if (dict.TryGetValue(name, out value))
                            return true;
                    }
                    return false;
                }

            case BinaryExpressionSyntax bin:
                if (TryEvalUInt(bin.Left, out var l) && TryEvalUInt(bin.Right, out var r))
                {
                    value = bin.Kind() switch
                    {
                        SyntaxKind.AddExpression => unchecked(l + r),
                        SyntaxKind.SubtractExpression => unchecked(l - r),
                        SyntaxKind.MultiplyExpression => unchecked(l * r),
                        SyntaxKind.DivideExpression when r != 0 => l / r,
                        SyntaxKind.BitwiseOrExpression => l | r,
                        SyntaxKind.BitwiseAndExpression => l & r,
                        SyntaxKind.LeftShiftExpression => l << (int)(r & 31),
                        SyntaxKind.RightShiftExpression => l >> (int)(r & 31),
                        _ => 0u
                    };
                    return true;
                }
                return false;
        }

        return false;
    }

    /// <summary>尝试将表达式求值为 float（支持 .Degrees()、MathF.PI、符号常量与四则运算）。</summary>
    public bool TryEvalFloat(ExpressionSyntax? expr, out float value)
    {
        value = 0f;
        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            return TryEvalFloatCore(expr, out value);
        }
        finally
        {
            _depth--;
        }
    }

    private bool TryEvalFloatCore(ExpressionSyntax expr, out float value)
    {
        value = 0f;

        switch (expr)
        {
            case ParenthesizedExpressionSyntax paren:
                return TryEvalFloat(paren.Expression, out value);

            case CastExpressionSyntax cast:
                return TryEvalFloat(cast.Expression, out value);

            case LiteralExpressionSyntax lit:
                return TryParseFloatLiteral(lit, out value);

            case DefaultExpressionSyntax:
                value = 0f;
                return true;

            case PrefixUnaryExpressionSyntax prefix:
                if (!TryEvalFloat(prefix.Operand, out var op))
                    return false;
                value = prefix.IsKind(SyntaxKind.UnaryMinusExpression) ? -op : op;
                return true;

            case InvocationExpressionSyntax inv:
                return TryEvalFloatInvocation(inv, out value);

            case MemberAccessExpressionSyntax ma:
                {
                    var right = ma.Name.Identifier.ValueText;
                    var left = ExtractShortTypeName(ma.Expression);
                    if ((left is "MathF" or "Math") && right == "PI")
                    {
                        value = MathF.PI;
                        return true;
                    }
                    if (right == "Rad")
                        return TryEvalFloat(ma.Expression, out value);
                    if (right == "Deg" && TryEvalFloat(ma.Expression, out var radVal))
                    {
                        value = radVal * (180f / MathF.PI);
                        return true;
                    }
                    if (left == "Angle" && right == "HalfPi")
                    {
                        value = MathF.PI * 0.5f;
                        return true;
                    }
                    if (right == "MaxValue")
                    {
                        value = 999f;
                        return true;
                    }

                    var fullKey = $"{left}.{right}";
                    if (TryEvalSymbol(fullKey, out var symExpr))
                        return TryEvalFloat(symExpr, out value);
                    if (TryEvalSymbol(right, out var shortExpr))
                        return TryEvalFloat(shortExpr, out value);
                    if (TryEvalUInt(ma, out var u))
                    {
                        value = u;
                        return true;
                    }
                    return false;
                }

            case IdentifierNameSyntax id:
                {
                    var name = id.Identifier.ValueText;
                    if (TryEvalSymbol(name, out var symExpr))
                        return TryEvalFloat(symExpr, out value);
                    if (TryEvalUInt(id, out var u))
                    {
                        value = u;
                        return true;
                    }
                    return false;
                }

            case BinaryExpressionSyntax bin:
                if (TryEvalFloat(bin.Left, out var l) && TryEvalFloat(bin.Right, out var r))
                {
                    value = bin.Kind() switch
                    {
                        SyntaxKind.AddExpression => l + r,
                        SyntaxKind.SubtractExpression => l - r,
                        SyntaxKind.MultiplyExpression => l * r,
                        SyntaxKind.DivideExpression when MathF.Abs(r) > 1e-6f => l / r,
                        _ => float.NaN
                    };
                    return float.IsFinite(value);
                }
                return false;
        }

        return false;
    }

    /// <summary>尝试将表达式求值为 bool。</summary>
    public bool TryEvalBool(ExpressionSyntax? expr, out bool value)
    {
        value = false;
        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            if (expr is LiteralExpressionSyntax lit)
            {
                if (lit.IsKind(SyntaxKind.TrueLiteralExpression))
                {
                    value = true;
                    return true;
                }
                if (lit.IsKind(SyntaxKind.FalseLiteralExpression))
                {
                    value = false;
                    return true;
                }
            }

            if (expr is IdentifierNameSyntax id && TryEvalSymbol(id.Identifier.ValueText, out var sym))
                return TryEvalBool(sym, out value);

            return false;
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>尝试从数组或集合表达式中提取全部 uint 数值（例如 [(uint)AID.A, (uint)AID.B]）。</summary>
    public List<uint> EvalUIntArray(ExpressionSyntax? expr)
    {
        var list = new List<uint>();
        if (expr is null)
            return list;

        if (expr is IdentifierNameSyntax id && TryEvalSymbol(id.Identifier.ValueText, out var sym))
            expr = sym;
        else if (expr is MemberAccessExpressionSyntax ma &&
                 TryEvalSymbol($"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}", out var mSym))
            expr = mSym;
        else if (expr is MemberAccessExpressionSyntax ma2 &&
                 TryEvalSymbol(ma2.Name.Identifier.ValueText, out var mSym2))
            expr = mSym2;

        if (expr is CollectionExpressionSyntax col)
        {
            foreach (var elem in col.Elements)
            {
                if (elem is ExpressionElementSyntax ee && TryEvalUInt(ee.Expression, out var v) && v != 0u)
                    list.Add(v);
            }
        }
        else if (expr is ArrayCreationExpressionSyntax arr && arr.Initializer is not null)
        {
            foreach (var item in arr.Initializer.Expressions)
            {
                if (TryEvalUInt(item, out var v) && v != 0u)
                    list.Add(v);
            }
        }
        else if (expr is ImplicitArrayCreationExpressionSyntax imp && imp.Initializer is not null)
        {
            foreach (var item in imp.Initializer.Expressions)
            {
                if (TryEvalUInt(item, out var v) && v != 0u)
                    list.Add(v);
            }
        }
        else if (TryEvalUInt(expr, out var single) && single != 0u)
        {
            list.Add(single);
        }

        return list;
    }

    /// <summary>尝试求值二维坐标表达式（WPos / WDir / Vector2 / new(x, z) / default）。</summary>
    public bool TryEvalVec2(ExpressionSyntax? expr, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            return TryEvalVec2Core(expr, out x, out z);
        }
        finally
        {
            _depth--;
        }
    }

    private bool TryEvalVec2Core(ExpressionSyntax expr, out float x, out float z)
    {
        x = 0f;
        z = 0f;

        switch (expr)
        {
            case ParenthesizedExpressionSyntax p:
                return TryEvalVec2(p.Expression, out x, out z);

            case DefaultExpressionSyntax:
                return true;

            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.DefaultLiteralExpression):
                return true;

            case ObjectCreationExpressionSyntax oc when oc.ArgumentList is { Arguments.Count: >= 2 }:
                if (TryEvalFloat(oc.ArgumentList.Arguments[0].Expression, out x) &&
                    TryEvalFloat(oc.ArgumentList.Arguments[1].Expression, out z))
                    return true;
                return false;

            case ImplicitObjectCreationExpressionSyntax ioc when ioc.ArgumentList is { Arguments.Count: >= 2 }:
                if (TryEvalFloat(ioc.ArgumentList.Arguments[0].Expression, out x) &&
                    TryEvalFloat(ioc.ArgumentList.Arguments[1].Expression, out z))
                    return true;
                return false;

            case IdentifierNameSyntax id:
                if (TryEvalSymbol(id.Identifier.ValueText, out var sym))
                    return TryEvalVec2(sym, out x, out z);
                return false;

            case MemberAccessExpressionSyntax ma:
                {
                    var right = ma.Name.Identifier.ValueText;
                    if (right == "Center" && TryEvalArenaBounds(ma.Expression, out var ab))
                    {
                        x = ab.CenterX;
                        z = ab.CenterZ;
                        return true;
                    }
                    var fullKey = $"{ExtractShortTypeName(ma.Expression)}.{right}";
                    if (TryEvalSymbol(fullKey, out var sym1))
                        return TryEvalVec2(sym1, out x, out z);
                    if (TryEvalSymbol(right, out var sym2))
                        return TryEvalVec2(sym2, out x, out z);
                    return false;
                }

            case BinaryExpressionSyntax bin:
                if (TryEvalVec2(bin.Left, out var lx, out var lz) && TryEvalVec2(bin.Right, out var rx, out var rz))
                {
                    if (bin.IsKind(SyntaxKind.AddExpression))
                    {
                        x = lx + rx;
                        z = lz + rz;
                        return true;
                    }
                    if (bin.IsKind(SyntaxKind.SubtractExpression))
                    {
                        x = lx - rx;
                        z = lz - rz;
                        return true;
                    }
                }
                return false;
        }

        return false;
    }

    /// <summary>尝试解析 AOEShape* 构造表达式并返回标准形状与尺寸参数。</summary>
    public bool TryEvalAoeShape(
        ExpressionSyntax? expr,
        out string shapeKind,
        out float param1,
        out float param2,
        out float param3,
        out bool invert)
    {
        shapeKind = "Circle";
        param1 = 0f;
        param2 = 0f;
        param3 = 0f;
        invert = false;

        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            return TryEvalAoeShapeCore(expr, out shapeKind, out param1, out param2, out param3, out invert);
        }
        finally
        {
            _depth--;
        }
    }

    private bool TryEvalAoeShapeCore(
        ExpressionSyntax expr,
        out string shapeKind,
        out float param1,
        out float param2,
        out float param3,
        out bool invert)
    {
        shapeKind = "Circle";
        param1 = 0f;
        param2 = 0f;
        param3 = 0f;
        invert = false;

        if (expr is IdentifierNameSyntax id && TryEvalSymbol(id.Identifier.ValueText, out var sym))
            return TryEvalAoeShape(sym, out shapeKind, out param1, out param2, out param3, out invert);

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (TryEvalSymbol(full, out var sym1))
                return TryEvalAoeShape(sym1, out shapeKind, out param1, out param2, out param3, out invert);
            if (TryEvalSymbol(ma.Name.Identifier.ValueText, out var sym2))
                return TryEvalAoeShape(sym2, out shapeKind, out param1, out param2, out param3, out invert);
        }

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = ExtractShortTypeName(oc.Type);
            var args = oc.ArgumentList?.Arguments ?? default;

            // 检查命名参数 invertForbiddenZone
            foreach (var arg in args)
            {
                if (arg.NameColon?.Name.Identifier.ValueText == "invertForbiddenZone")
                    TryEvalBool(arg.Expression, out invert);
            }

            switch (typeName)
            {
                case "AOEShapeCircle":
                    shapeKind = "Circle";
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param1);
                    if (args.Count >= 2 && args[1].NameColon is null) TryEvalBool(args[1].Expression, out invert);
                    return param1 > 0f;

                case "AOEShapeDonut":
                    shapeKind = "Donut";
                    // BossModReborn: AOEShapeDonut(float innerRadius, float outerRadius)
                    // EncounterSdk: Param1 = outerRadius, Param2 = innerRadius
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param2);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param1);
                    if (param1 <= 0f && param2 > 0f) param1 = param2 + 5f;
                    return param1 > 0f;

                case "AOEShapeCone":
                case "AOEShapeTriCone":
                    shapeKind = "Cone";
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param1);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param2);
                    if (param2 <= 0f) param2 = MathF.PI / 4f;
                    return param1 > 0f;

                case "AOEShapeDonutSector":
                    shapeKind = "DonutSector";
                    // innerRadius, outerRadius, halfAngle
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param2);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param1);
                    if (args.Count >= 3) TryEvalFloat(args[2].Expression, out param3);
                    return param1 > 0f;

                case "AOEShapeRect":
                    shapeKind = "Rect";
                    // lengthFront, halfWidth, lengthBack
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param1);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param2);
                    if (args.Count >= 3 && args[2].NameColon is null) TryEvalFloat(args[2].Expression, out param3);
                    foreach (var arg in args)
                    {
                        if (arg.NameColon?.Name.Identifier.ValueText == "lengthBack")
                            TryEvalFloat(arg.Expression, out param3);
                    }
                    return param1 > 0f || param2 > 0f;

                case "AOEShapeCross":
                    shapeKind = "Cross";
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param1);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param2);
                    return param1 > 0f;

                case "AOEShapeCapsule":
                case "AOEShapeArcCapsule":
                    shapeKind = "Capsule";
                    if (args.Count >= 1) TryEvalFloat(args[0].Expression, out param2);
                    if (args.Count >= 2) TryEvalFloat(args[1].Expression, out param1);
                    return param1 > 0f || param2 > 0f;
            }
        }

        // 若直接传单个半径浮点值（例如 SimpleAOEs(module, aid, 6f)）
        if (TryEvalFloat(expr, out var radius) && radius > 0f)
        {
            shapeKind = "Circle";
            param1 = radius;
            return true;
        }

        return false;
    }

    /// <summary>尝试解析 ArenaBounds* 构造表达式（Circle / Square / Rect / Custom）。</summary>
    public bool TryEvalArenaBounds(ExpressionSyntax? expr, out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();
        if (expr is null || _depth >= MaxEvalDepth)
            return false;

        _depth++;
        try
        {
            return TryEvalArenaBoundsCore(expr, out bounds);
        }
        finally
        {
            _depth--;
        }
    }

    private bool TryEvalArenaBoundsCore(ExpressionSyntax expr, out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();

        if (expr is IdentifierNameSyntax id && TryEvalSymbol(id.Identifier.ValueText, out var sym))
            return TryEvalArenaBounds(sym, out bounds);

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (TryEvalSymbol(full, out var sym1))
                return TryEvalArenaBounds(sym1, out bounds);
            if (TryEvalSymbol(ma.Name.Identifier.ValueText, out var sym2))
                return TryEvalArenaBounds(sym2, out bounds);
        }

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = ExtractShortTypeName(oc.Type);
            var args = oc.ArgumentList?.Arguments ?? default;
            return TryEvalArenaBoundsByName(typeName, args, out bounds);
        }

        if (expr is ImplicitObjectCreationExpressionSyntax ioc)
        {
            var args = ioc.ArgumentList.Arguments;
            // 目标类型推导：由父变量声明类型推断
            var declaredType = FindEnclosingVariableTypeName(ioc);
            if (!string.IsNullOrEmpty(declaredType))
                return TryEvalArenaBoundsByName(declaredType, args, out bounds);
        }

        return false;
    }

    private bool TryEvalArenaBoundsByName(
        string typeName,
        Microsoft.CodeAnalysis.SeparatedSyntaxList<ArgumentSyntax> args,
        out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();
        switch (typeName)
        {
            case "ArenaBoundsCircle":
                bounds.Shape = "Circle";
                if (args.Count >= 1 && TryEvalFloat(args[0].Expression, out var r) && r > 0f)
                    bounds.HalfWidthOrRadius = r;
                else
                    bounds.HalfWidthOrRadius = 20f;
                return true;

            case "ArenaBoundsSquare":
                bounds.Shape = "Rect";
                if (args.Count >= 1 && TryEvalFloat(args[0].Expression, out var hw) && hw > 0f)
                {
                    bounds.HalfWidthOrRadius = hw;
                    bounds.HalfLength = hw;
                }
                else
                {
                    bounds.HalfWidthOrRadius = 20f;
                    bounds.HalfLength = 20f;
                }
                if (args.Count >= 2 && args[1].NameColon is null && TryEvalFloat(args[1].Expression, out var rotSq))
                    bounds.RotationRad = rotSq;
                return true;

            case "ArenaBoundsRect":
                bounds.Shape = "Rect";
                if (args.Count >= 1 && TryEvalFloat(args[0].Expression, out var rw) && rw > 0f)
                    bounds.HalfWidthOrRadius = rw;
                else
                    bounds.HalfWidthOrRadius = 20f;
                if (args.Count >= 2 && TryEvalFloat(args[1].Expression, out var rl) && rl > 0f)
                    bounds.HalfLength = rl;
                else
                    bounds.HalfLength = bounds.HalfWidthOrRadius;
                if (args.Count >= 3 && args[2].NameColon is null && TryEvalFloat(args[2].Expression, out var rotR))
                    bounds.RotationRad = rotR;
                return true;

            case "ArenaBoundsCustom":
                return TryEvalCustomArenaBounds(args, out bounds);
        }

        return false;
    }

    private bool TryEvalCustomArenaBounds(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<ArgumentSyntax> args,
        out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr { Shape = "Circle", HalfWidthOrRadius = 20f };
        if (args.Count == 0)
            return true;

        var unionExpr = ResolveSymbolExpression(args[0].Expression);
        var pts = new List<(float X, float Z)>();
        float inferredRadius = 0f;
        float inferredHalfW = 0f;
        float inferredHalfL = 0f;
        float centerX = 0f;
        float centerZ = 0f;
        bool hasExplicitCenter = false;
        string detectedPrimitive = string.Empty;

        CollectCustomShapes(
            unionExpr,
            pts,
            ref inferredRadius,
            ref inferredHalfW,
            ref inferredHalfL,
            ref centerX,
            ref centerZ,
            ref hasExplicitCenter,
            ref detectedPrimitive);

        if (pts.Count >= 3)
        {
            var minX = pts.Min(p => p.X);
            var maxX = pts.Max(p => p.X);
            var minZ = pts.Min(p => p.Z);
            var maxZ = pts.Max(p => p.Z);
            bounds.CenterX = (minX + maxX) * 0.5f;
            bounds.CenterZ = (minZ + maxZ) * 0.5f;
            bounds.HalfWidthOrRadius = MathF.Max(2f, (maxX - minX) * 0.5f);
            bounds.HalfLength = MathF.Max(2f, (maxZ - minZ) * 0.5f);

            var hull = ComputeConvexHull(pts);
            if (hull.Count is >= 3 and <= 8)
            {
                bounds.Shape = "ConvexPolygon";
                bounds.PolygonVertices = hull.Select(p => new Vec2Ir { X = p.X, Z = p.Z }).ToList();
            }
            else
            {
                bounds.Shape = "Rect";
            }
        }
        else if (detectedPrimitive == "Square" || detectedPrimitive == "Rectangle")
        {
            bounds.Shape = "Rect";
            bounds.CenterX = hasExplicitCenter ? centerX : 0f;
            bounds.CenterZ = hasExplicitCenter ? centerZ : 0f;
            bounds.HalfWidthOrRadius = inferredHalfW > 0f ? inferredHalfW : 20f;
            bounds.HalfLength = inferredHalfL > 0f ? inferredHalfL : bounds.HalfWidthOrRadius;
        }
        else if (detectedPrimitive == "Circle" && inferredRadius > 0f)
        {
            bounds.Shape = "Circle";
            bounds.CenterX = hasExplicitCenter ? centerX : 0f;
            bounds.CenterZ = hasExplicitCenter ? centerZ : 0f;
            bounds.HalfWidthOrRadius = inferredRadius;
        }

        // 检查 DifferenceShapes（若有挖空洞，转 CustomDiff）
        if (args.Count >= 2 && args[1].Expression is not LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression })
        {
            var diffExpr = ResolveSymbolExpression(args[1].Expression);
            var diffPts = new List<(float X, float Z)>();
            float dr = 0f, dw = 0f, dl = 0f, dcx = 0f, dcz = 0f;
            bool dHasC = false;
            string dPrim = string.Empty;
            CollectCustomShapes(diffExpr, diffPts, ref dr, ref dw, ref dl, ref dcx, ref dcz, ref dHasC, ref dPrim);
            if (dr > 0f || dw > 0f)
            {
                bounds.Shape = "CustomDiff";
                bounds.CutoutCenterX = dHasC ? dcx : bounds.CenterX;
                bounds.CutoutCenterZ = dHasC ? dcz : bounds.CenterZ;
                bounds.CutoutRadiusOrHalfWidth = dr > 0f ? dr : dw;
                bounds.CutoutHalfLength = dl;
            }
        }

        return true;
    }

    private void CollectCustomShapes(
        ExpressionSyntax? expr,
        List<(float X, float Z)> pts,
        ref float inferredRadius,
        ref float inferredHalfW,
        ref float inferredHalfL,
        ref float centerX,
        ref float centerZ,
        ref bool hasExplicitCenter,
        ref string detectedPrimitive)
    {
        if (expr is null)
            return;

        foreach (var node in expr.DescendantNodesAndSelf())
        {
            if (node is ObjectCreationExpressionSyntax oc)
            {
                var name = ExtractShortTypeName(oc.Type);
                var args = oc.ArgumentList?.Arguments ?? default;
                if (name == "Circle" && args.Count >= 2)
                {
                    if (TryEvalVec2(args[0].Expression, out var cx, out var cz))
                    {
                        centerX = cx;
                        centerZ = cz;
                        hasExplicitCenter = true;
                    }
                    if (TryEvalFloat(args[1].Expression, out var r) && r > inferredRadius)
                    {
                        inferredRadius = r;
                        detectedPrimitive = "Circle";
                    }
                }
                else if (name == "Square" && args.Count >= 2)
                {
                    if (TryEvalVec2(args[0].Expression, out var cx, out var cz))
                    {
                        centerX = cx;
                        centerZ = cz;
                        hasExplicitCenter = true;
                    }
                    if (TryEvalFloat(args[1].Expression, out var hw) && hw > inferredHalfW)
                    {
                        inferredHalfW = hw;
                        inferredHalfL = hw;
                        detectedPrimitive = "Square";
                    }
                }
                else if (name == "Rectangle" && args.Count >= 3)
                {
                    if (TryEvalVec2(args[0].Expression, out var cx, out var cz))
                    {
                        centerX = cx;
                        centerZ = cz;
                        hasExplicitCenter = true;
                    }
                    if (TryEvalFloat(args[1].Expression, out var hw) &&
                        TryEvalFloat(args[2].Expression, out var hl))
                    {
                        inferredHalfW = MathF.Max(inferredHalfW, hw);
                        inferredHalfL = MathF.Max(inferredHalfL, hl);
                        detectedPrimitive = "Rectangle";
                    }
                }
                else if (name is "WPos" or "Vector2" && args.Count == 2)
                {
                    if (TryEvalFloat(args[0].Expression, out var px) && TryEvalFloat(args[1].Expression, out var pz))
                        pts.Add((px, pz));
                }
            }
            else if (node is ImplicitObjectCreationExpressionSyntax ioc && ioc.ArgumentList.Arguments.Count == 2)
            {
                if (TryEvalFloat(ioc.ArgumentList.Arguments[0].Expression, out var px) &&
                    TryEvalFloat(ioc.ArgumentList.Arguments[1].Expression, out var pz))
                {
                    // 仅在位于集合表达式内作为坐标点时收集
                    if (ioc.Parent is ExpressionElementSyntax or InitializerExpressionSyntax)
                        pts.Add((px, pz));
                }
            }
        }
    }

    private ExpressionSyntax? ResolveSymbolExpression(ExpressionSyntax? expr)
    {
        if (expr is IdentifierNameSyntax id && TryEvalSymbol(id.Identifier.ValueText, out var sym))
            return sym;
        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (TryEvalSymbol(full, out var sym1))
                return sym1;
            if (TryEvalSymbol(ma.Name.Identifier.ValueText, out var sym2))
                return sym2;
        }
        return expr;
    }

    private bool TryEvalFloatInvocation(InvocationExpressionSyntax inv, out float value)
    {
        value = 0f;
        if (inv.Expression is MemberAccessExpressionSyntax ma)
        {
            var method = ma.Name.Identifier.ValueText;
            if (method == "Degrees" && TryEvalFloat(ma.Expression, out var deg))
            {
                value = deg * (MathF.PI / 180f);
                return true;
            }
            if (method == "Radians" && TryEvalFloat(ma.Expression, out var rad))
            {
                value = rad;
                return true;
            }
            if (method == "Sqrt" && inv.ArgumentList.Arguments.Count == 1 &&
                TryEvalFloat(inv.ArgumentList.Arguments[0].Expression, out var s) && s >= 0f)
            {
                value = MathF.Sqrt(s);
                return true;
            }
            if (method == "Abs" && inv.ArgumentList.Arguments.Count == 1 &&
                TryEvalFloat(inv.ArgumentList.Arguments[0].Expression, out var a))
            {
                value = MathF.Abs(a);
                return true;
            }
        }
        return false;
    }

    private bool TryEvalSymbol(string key, out ExpressionSyntax expr)
    {
        if (_depth >= MaxEvalDepth)
        {
            expr = null!;
            return false;
        }
        return _symbolExpressions.TryGetValue(key, out expr!);
    }

    private static bool TryEvalEnumExpr(
        ExpressionSyntax expr,
        Dictionary<string, uint> currentEnum,
        Dictionary<string, Dictionary<string, uint>>? knownEnums,
        out uint value)
    {
        value = 0u;
        switch (expr)
        {
            case ParenthesizedExpressionSyntax p:
                return TryEvalEnumExpr(p.Expression, currentEnum, knownEnums, out value);
            case CastExpressionSyntax c:
                return TryEvalEnumExpr(c.Expression, currentEnum, knownEnums, out value);
            case LiteralExpressionSyntax lit:
                return TryParseUIntLiteral(lit, out value);
            case IdentifierNameSyntax id:
                return currentEnum.TryGetValue(id.Identifier.ValueText, out value);
            case MemberAccessExpressionSyntax ma when knownEnums is not null:
                var left = ExtractShortTypeName(ma.Expression);
                return knownEnums.TryGetValue(left, out var dict) &&
                       dict.TryGetValue(ma.Name.Identifier.ValueText, out value);
            case BinaryExpressionSyntax bin:
                if (TryEvalEnumExpr(bin.Left, currentEnum, knownEnums, out var l) &&
                    TryEvalEnumExpr(bin.Right, currentEnum, knownEnums, out var r))
                {
                    value = bin.Kind() switch
                    {
                        SyntaxKind.AddExpression => unchecked(l + r),
                        SyntaxKind.SubtractExpression => unchecked(l - r),
                        SyntaxKind.BitwiseOrExpression => l | r,
                        SyntaxKind.BitwiseAndExpression => l & r,
                        SyntaxKind.LeftShiftExpression => l << (int)(r & 31),
                        _ => 0u
                    };
                    return true;
                }
                return false;
        }
        return false;
    }

    /// <summary>提取类型的末段短名称（去除泛型与命名空间前缀）。</summary>
    public static string ExtractShortTypeName(SyntaxNode node) => node switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax gn => gn.Identifier.ValueText,
        QualifiedNameSyntax qn => ExtractShortTypeName(qn.Right),
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
        AliasQualifiedNameSyntax aqn => ExtractShortTypeName(aqn.Name),
        PredefinedTypeSyntax pt => pt.Keyword.ValueText,
        _ => node.ToString()
    };

    private static string FindEnclosingVariableTypeName(SyntaxNode node)
    {
        var cur = node.Parent;
        while (cur is not null)
        {
            if (cur is VariableDeclarationSyntax vd)
                return ExtractShortTypeName(vd.Type);
            if (cur is PropertyDeclarationSyntax pd)
                return ExtractShortTypeName(pd.Type);
            cur = cur.Parent;
        }
        return string.Empty;
    }

    private static bool TryParseUIntLiteral(LiteralExpressionSyntax lit, out uint value)
    {
        value = 0u;
        if (lit.Token.Value is uint u) { value = u; return true; }
        if (lit.Token.Value is int i) { value = unchecked((uint)i); return true; }
        if (lit.Token.Value is ulong ul) { value = unchecked((uint)ul); return true; }
        if (lit.Token.Value is long l) { value = unchecked((uint)l); return true; }

        var raw = lit.Token.Text.Replace("_", string.Empty).TrimEnd('u', 'U', 'l', 'L');
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseFloatLiteral(LiteralExpressionSyntax lit, out float value)
    {
        value = 0f;
        switch (lit.Token.Value)
        {
            case float f: value = f; return float.IsFinite(f);
            case double d: value = (float)d; return float.IsFinite(value);
            case int i: value = i; return true;
            case uint u: value = u; return true;
            case long l: value = l; return true;
            case ulong ul: value = ul; return true;
            case decimal dec: value = (float)dec; return true;
        }

        var raw = lit.Token.Text.Replace("_", string.Empty).TrimEnd('f', 'F', 'd', 'D', 'm', 'M', 'u', 'U', 'l', 'L');
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
        {
            value = hex;
            return true;
        }
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    private static List<(float X, float Z)> ComputeConvexHull(List<(float X, float Z)> raw)
    {
        var pts = raw
            .Distinct()
            .OrderBy(p => p.X)
            .ThenBy(p => p.Z)
            .ToList();

        if (pts.Count <= 3)
            return pts;

        var lower = new List<(float X, float Z)>();
        foreach (var p in pts)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0f)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }

        var upper = new List<(float X, float Z)>();
        for (var i = pts.Count - 1; i >= 0; i--)
        {
            var p = pts[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0f)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }

        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static float Cross((float X, float Z) o, (float X, float Z) a, (float X, float Z) b) =>
        ((a.X - o.X) * (b.Z - o.Z)) - ((a.Z - o.Z) * (b.X - o.X));
}
