using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// Roslyn 语法级表达式求值器：在无需编译外部依赖的前提下，
/// 跨类/跨文件递归求值枚举成员、static readonly / const 常量字段、静态辅助方法（如 BuildArena）、
/// 角度弧度转换、WPos/WDir 向量运算、AOEShape 与 ArenaBounds 构造参数。
/// </summary>
public sealed class ExpressionEvaluator
{
    private const int MaxEvalDepth = 24;

    private readonly Dictionary<string, Dictionary<string, uint>> _enums;
    private readonly Dictionary<string, ExpressionSyntax> _symbolExpressions;
    private readonly Dictionary<string, MethodDeclarationSyntax> _methods;
    private readonly HashSet<string> _activeSymbols = new(StringComparer.Ordinal);
    private int _depth;

    /// <summary>构造表达式求值器。</summary>
    public ExpressionEvaluator(
        Dictionary<string, Dictionary<string, uint>> enums,
        Dictionary<string, ExpressionSyntax> symbolExpressions,
        Dictionary<string, MethodDeclarationSyntax>? methods = null)
    {
        _enums = enums;
        _symbolExpressions = symbolExpressions;
        _methods = methods ?? new Dictionary<string, MethodDeclarationSyntax>(StringComparer.Ordinal);
    }

    /// <summary>
    /// 在保留当前全部模块/目录级符号与方法表的前提下，叠加组件级局部符号覆盖，返回子求值器。
    /// </summary>
    public ExpressionEvaluator WithOverlaySymbols(
        Dictionary<string, ExpressionSyntax> overlaySymbols,
        Dictionary<string, MethodDeclarationSyntax>? overlayMethods = null)
    {
        var mergedSymbols = new Dictionary<string, ExpressionSyntax>(_symbolExpressions, StringComparer.Ordinal);
        foreach (var kv in overlaySymbols)
            mergedSymbols[kv.Key] = kv.Value;

        Dictionary<string, MethodDeclarationSyntax> mergedMethods;
        if (overlayMethods is { Count: > 0 })
        {
            mergedMethods = new Dictionary<string, MethodDeclarationSyntax>(_methods, StringComparer.Ordinal);
            foreach (var kv in overlayMethods)
                mergedMethods[kv.Key] = kv.Value;
        }
        else
        {
            mergedMethods = _methods;
        }

        return new ExpressionEvaluator(_enums, mergedSymbols, mergedMethods);
    }

    /// <summary>查询符号表中是否存在指定键。</summary>
    public bool TryGetSymbol(string key, out ExpressionSyntax expr) =>
        _symbolExpressions.TryGetValue(key, out expr!);

    /// <summary>查询方法表中是否存在指定辅助方法。</summary>
    public bool TryGetMethod(string key, out MethodDeclarationSyntax method) =>
        _methods.TryGetValue(key, out method!);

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

            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.DefaultLiteralExpression):
                value = 0u;
                return true;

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
                    if (TryEvalSymbolGuarded(fullKey, out var symExpr, e => TryEvalUInt(e, out var v) ? (true, v) : (false, 0u), out value))
                        return true;
                    if (TryEvalSymbolGuarded(memberName, out _, e => TryEvalUInt(e, out var v) ? (true, v) : (false, 0u), out value))
                        return true;
                    return false;
                }

            case IdentifierNameSyntax id:
                {
                    var name = id.Identifier.ValueText;
                    if (TryEvalSymbolGuarded(name, out _, e => TryEvalUInt(e, out var v) ? (true, v) : (false, 0u), out value))
                        return true;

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

            case ConditionalExpressionSyntax cond:
                return TryEvalUInt(cond.WhenTrue, out value) || TryEvalUInt(cond.WhenFalse, out value);
        }

        return false;
    }

    /// <summary>尝试将表达式求值为 float（支持 .Degrees()、MathF.PI、default、符号常量与四则运算）。</summary>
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

            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.DefaultLiteralExpression):
                value = 0f;
                return true;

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

            case ObjectCreationExpressionSyntax oc when ExtractShortTypeName(oc.Type) == "Angle" && oc.ArgumentList is { Arguments.Count: >= 1 }:
                return TryEvalFloat(oc.ArgumentList.Arguments[0].Expression, out value);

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
                    if (left is "CosPI" or "SinPI" && TryEvalPiFractionTrig(left == "CosPI", right, out value))
                        return true;
                    if (right == "MaxValue")
                    {
                        value = 999f;
                        return true;
                    }
                    if (right is "X" or "Z" && TryEvalVec2(ma.Expression, out var vx, out var vz))
                    {
                        value = right == "X" ? vx : vz;
                        return true;
                    }
                    if (right == "Radius" && TryEvalArenaBounds(ma.Expression, out var ab))
                    {
                        value = ab.HalfWidthOrRadius;
                        return true;
                    }

                    var fullKey = $"{left}.{right}";
                    if (TryEvalSymbolGuarded(fullKey, out _, e => TryEvalFloat(e, out var v) ? (true, v) : (false, 0f), out value))
                        return true;
                    if (TryEvalSymbolGuarded(right, out _, e => TryEvalFloat(e, out var v) ? (true, v) : (false, 0f), out value))
                        return true;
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
                    if (TryEvalSymbolGuarded(name, out _, e => TryEvalFloat(e, out var v) ? (true, v) : (false, 0f), out value))
                        return true;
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

            case ConditionalExpressionSyntax cond:
                return TryEvalFloat(cond.WhenTrue, out value) || TryEvalFloat(cond.WhenFalse, out value);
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

            if (expr is IdentifierNameSyntax id)
                return TryEvalSymbolGuarded(id.Identifier.ValueText, out _, e => TryEvalBool(e, out var v) ? (true, v) : (false, false), out value);

            if (expr is MemberAccessExpressionSyntax ma)
            {
                var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
                if (TryEvalSymbolGuarded(full, out _, e => TryEvalBool(e, out var v) ? (true, v) : (false, false), out value))
                    return true;
                return TryEvalSymbolGuarded(ma.Name.Identifier.ValueText, out _, e => TryEvalBool(e, out var v) ? (true, v) : (false, false), out value);
            }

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
        if (expr is null || _depth >= MaxEvalDepth)
            return list;

        _depth++;
        try
        {
            var resolved = ResolveSymbolExpression(expr);
            if (resolved is null)
                return list;

            if (resolved is CollectionExpressionSyntax col)
            {
                foreach (var elem in col.Elements)
                {
                    if (elem is ExpressionElementSyntax ee && TryEvalUInt(ee.Expression, out var v) && v != 0u)
                        list.Add(v);
                    else if (elem is SpreadElementSyntax spread)
                        list.AddRange(EvalUIntArray(spread.Expression));
                }
            }
            else if (resolved is ArrayCreationExpressionSyntax arr && arr.Initializer is not null)
            {
                foreach (var item in arr.Initializer.Expressions)
                {
                    if (TryEvalUInt(item, out var v) && v != 0u)
                        list.Add(v);
                }
            }
            else if (resolved is ImplicitArrayCreationExpressionSyntax imp && imp.Initializer is not null)
            {
                foreach (var item in imp.Initializer.Expressions)
                {
                    if (TryEvalUInt(item, out var v) && v != 0u)
                        list.Add(v);
                }
            }
            else if (TryEvalUInt(resolved, out var single) && single != 0u)
            {
                list.Add(single);
            }

            return list;
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>尝试求值二维坐标表达式（WPos / WDir / Vector2 / new(x, z) / Quantized() / ToDirection() / default）。</summary>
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

            case PrefixUnaryExpressionSyntax prefix:
                if (!TryEvalVec2(prefix.Operand, out var ux, out var uz))
                    return false;
                if (prefix.IsKind(SyntaxKind.UnaryMinusExpression))
                {
                    x = -ux;
                    z = -uz;
                }
                else
                {
                    x = ux;
                    z = uz;
                }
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

            case InvocationExpressionSyntax inv:
                return TryEvalVec2Invocation(inv, out x, out z);

            case IdentifierNameSyntax id:
                return TryEvalVec2BySymbol(id.Identifier.ValueText, out x, out z);

            case MemberAccessExpressionSyntax ma:
                {
                    var right = ma.Name.Identifier.ValueText;
                    if (right == "Center" && TryEvalArenaBounds(ma.Expression, out var ab))
                    {
                        x = ab.CenterX;
                        z = ab.CenterZ;
                        return true;
                    }
                    if (right is "Zero" && ExtractShortTypeName(ma.Expression) is "Vector2" or "WPos" or "WDir")
                    {
                        x = 0f;
                        z = 0f;
                        return true;
                    }
                    var fullKey = $"{ExtractShortTypeName(ma.Expression)}.{right}";
                    if (TryEvalVec2BySymbol(fullKey, out x, out z))
                        return true;
                    if (TryEvalVec2BySymbol(right, out x, out z))
                        return true;
                    return false;
                }

            case BinaryExpressionSyntax bin:
                {
                    if (bin.IsKind(SyntaxKind.AddExpression) || bin.IsKind(SyntaxKind.SubtractExpression))
                    {
                        if (TryEvalVec2(bin.Left, out var lx, out var lz) && TryEvalVec2(bin.Right, out var rx, out var rz))
                        {
                            x = bin.IsKind(SyntaxKind.AddExpression) ? lx + rx : lx - rx;
                            z = bin.IsKind(SyntaxKind.AddExpression) ? lz + rz : lz - rz;
                            return true;
                        }
                    }
                    else if (bin.IsKind(SyntaxKind.MultiplyExpression))
                    {
                        if (TryEvalFloat(bin.Left, out var s1) && TryEvalVec2(bin.Right, out var vx1, out var vz1))
                        {
                            x = s1 * vx1;
                            z = s1 * vz1;
                            return true;
                        }
                        if (TryEvalVec2(bin.Left, out var vx2, out var vz2) && TryEvalFloat(bin.Right, out var s2))
                        {
                            x = vx2 * s2;
                            z = vz2 * s2;
                            return true;
                        }
                    }
                    else if (bin.IsKind(SyntaxKind.DivideExpression))
                    {
                        if (TryEvalVec2(bin.Left, out var vx3, out var vz3) && TryEvalFloat(bin.Right, out var d) && MathF.Abs(d) > 1e-6f)
                        {
                            x = vx3 / d;
                            z = vz3 / d;
                            return true;
                        }
                    }
                    return false;
                }

            case ConditionalExpressionSyntax cond:
                if (TryEvalVec2(cond.WhenTrue, out x, out z) && (x != 0f || z != 0f))
                    return true;
                if (TryEvalVec2(cond.WhenFalse, out x, out z))
                    return true;
                return TryEvalVec2(cond.WhenTrue, out x, out z);
        }

        return false;
    }

    private bool TryEvalVec2Invocation(InvocationExpressionSyntax inv, out float x, out float z)
    {
        x = 0f;
        z = 0f;

        if (inv.Expression is MemberAccessExpressionSyntax ma)
        {
            var method = ma.Name.Identifier.ValueText;
            if (method is "Quantized" or "Rounded")
                return TryEvalVec2(ma.Expression, out x, out z);

            if (method == "ToDirection" && TryEvalFloat(ma.Expression, out var rad))
            {
                // BossModReborn 约定：Angle.ToDirection() = new WDir(MathF.Sin(Rad), MathF.Cos(Rad))
                x = MathF.Sin(rad);
                z = MathF.Cos(rad);
                return true;
            }

            if (method == "Rotate" && inv.ArgumentList.Arguments.Count == 1 &&
                TryEvalVec2(ma.Expression, out var ox, out var oz) &&
                TryEvalFloat(inv.ArgumentList.Arguments[0].Expression, out var rot))
            {
                var c = MathF.Cos(rot);
                var s = MathF.Sin(rot);
                x = (ox * c) + (oz * s);
                z = (-ox * s) + (oz * c);
                return true;
            }

            var fullKey = $"{ExtractShortTypeName(ma.Expression)}.{method}";
            if (TryEvalMethodReturnVec2(fullKey, out x, out z) || TryEvalMethodReturnVec2(method, out x, out z))
                return true;
        }
        else if (inv.Expression is IdentifierNameSyntax id)
        {
            if (TryEvalMethodReturnVec2(id.Identifier.ValueText, out x, out z))
                return true;
        }

        return false;
    }

    private bool TryEvalVec2BySymbol(string key, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (!_symbolExpressions.TryGetValue(key, out var sym) || !_activeSymbols.Add(key))
            return false;
        try
        {
            return TryEvalVec2(sym, out x, out z);
        }
        finally
        {
            _activeSymbols.Remove(key);
        }
    }

    /// <summary>尝试求值静态辅助方法（如 BuildArena()）返回的场地边界（支持单返回或 (WPos, ArenaBounds) 元组）。</summary>
    public bool TryEvalArenaMethodCall(InvocationExpressionSyntax inv, out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();
        if (_depth >= MaxEvalDepth)
            return false;

        string? fullKey = null;
        string shortKey;
        if (inv.Expression is MemberAccessExpressionSyntax ma)
        {
            shortKey = ma.Name.Identifier.ValueText;
            fullKey = $"{ExtractShortTypeName(ma.Expression)}.{shortKey}";
        }
        else if (inv.Expression is IdentifierNameSyntax id)
        {
            shortKey = id.Identifier.ValueText;
        }
        else
        {
            return false;
        }

        MethodDeclarationSyntax? method = null;
        if (fullKey is not null)
            _methods.TryGetValue(fullKey, out method);
        if (method is null)
            _methods.TryGetValue(shortKey, out method);
        if (method is null)
            return false;

        return TryEvalArenaFromMethod(method, out bounds);
    }

    /// <summary>尝试从辅助方法声明中求值返回的 ArenaBounds（支持局部变量、表达式体和元组返回）。</summary>
    public bool TryEvalArenaFromMethod(MethodDeclarationSyntax method, out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();
        if (_depth >= MaxEvalDepth)
            return false;

        var guardKey = $"__method__:{method.Identifier.ValueText}";
        if (!_activeSymbols.Add(guardKey))
            return false;

        _depth++;
        try
        {
            var localSymbols = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
            if (method.Body is not null)
            {
                foreach (var localDecl in method.Body.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
                {
                    foreach (var v in localDecl.Declaration.Variables)
                    {
                        if (v.Initializer?.Value is not null)
                            localSymbols[v.Identifier.ValueText] = v.Initializer.Value;
                    }
                }
            }

            var subEval = localSymbols.Count > 0 ? WithOverlaySymbols(localSymbols) : this;
            subEval._depth = _depth;

            ExpressionSyntax? returnExpr = method.ExpressionBody?.Expression;
            if (returnExpr is null && method.Body is not null)
            {
                var ret = method.Body.DescendantNodes().OfType<ReturnStatementSyntax>().FirstOrDefault(r => r.Expression is not null);
                returnExpr = ret?.Expression;
            }

            if (returnExpr is null)
                return false;

            if (returnExpr is TupleExpressionSyntax tuple && tuple.Arguments.Count >= 2)
            {
                var gotBounds = false;
                var gotCenter = false;
                float cx = 0f, cz = 0f;

                foreach (var targ in tuple.Arguments)
                {
                    if (!gotBounds && subEval.TryEvalArenaBounds(targ.Expression, out var parsed))
                    {
                        bounds = parsed;
                        gotBounds = true;
                    }
                    else if (!gotCenter && subEval.TryEvalVec2(targ.Expression, out var tx, out var tz))
                    {
                        cx = tx;
                        cz = tz;
                        gotCenter = true;
                    }
                }

                if (gotBounds)
                {
                    if (gotCenter && !(cx == 0f && cz == 0f && (bounds.CenterX != 0f || bounds.CenterZ != 0f)))
                    {
                        bounds.CenterX = cx;
                        bounds.CenterZ = cz;
                    }
                    return true;
                }
                return false;
            }

            return subEval.TryEvalArenaBounds(returnExpr, out bounds);
        }
        finally
        {
            _depth--;
            _activeSymbols.Remove(guardKey);
        }
    }

    private bool TryEvalMethodReturnVec2(string key, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (!_methods.TryGetValue(key, out var method))
            return false;

        var guardKey = $"__v2method__:{key}";
        if (!_activeSymbols.Add(guardKey))
            return false;
        try
        {
            var localSymbols = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
            if (method.Body is not null)
            {
                foreach (var localDecl in method.Body.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
                {
                    foreach (var v in localDecl.Declaration.Variables)
                    {
                        if (v.Initializer?.Value is not null)
                            localSymbols[v.Identifier.ValueText] = v.Initializer.Value;
                    }
                }
            }

            var subEval = localSymbols.Count > 0 ? WithOverlaySymbols(localSymbols) : this;
            subEval._depth = _depth + 1;

            var retExpr = method.ExpressionBody?.Expression
                ?? method.Body?.DescendantNodes().OfType<ReturnStatementSyntax>().FirstOrDefault(r => r.Expression is not null)?.Expression;
            if (retExpr is null)
                return false;

            return subEval.TryEvalVec2(retExpr, out x, out z);
        }
        finally
        {
            _activeSymbols.Remove(guardKey);
        }
    }

    /// <summary>尝试解析 AOEShape* 构造表达式（支持显式构造、隐式 new(...) 与命名参数）并返回标准形状与尺寸参数。</summary>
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

        if (expr is ParenthesizedExpressionSyntax paren)
            return TryEvalAoeShape(paren.Expression, out shapeKind, out param1, out param2, out param3, out invert);

        if (expr is IdentifierNameSyntax id)
        {
            var key = id.Identifier.ValueText;
            if (_symbolExpressions.TryGetValue(key, out var sym) && _activeSymbols.Add(key))
            {
                try
                {
                    return TryEvalAoeShape(sym, out shapeKind, out param1, out param2, out param3, out invert);
                }
                finally
                {
                    _activeSymbols.Remove(key);
                }
            }
        }

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (_symbolExpressions.TryGetValue(full, out var sym1) && _activeSymbols.Add(full))
            {
                try
                {
                    return TryEvalAoeShape(sym1, out shapeKind, out param1, out param2, out param3, out invert);
                }
                finally
                {
                    _activeSymbols.Remove(full);
                }
            }
            var shortName = ma.Name.Identifier.ValueText;
            if (_symbolExpressions.TryGetValue(shortName, out var sym2) && _activeSymbols.Add(shortName))
            {
                try
                {
                    return TryEvalAoeShape(sym2, out shapeKind, out param1, out param2, out param3, out invert);
                }
                finally
                {
                    _activeSymbols.Remove(shortName);
                }
            }
        }

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = ExtractShortTypeName(oc.Type);
            var args = oc.ArgumentList?.Arguments ?? default;
            return TryEvalAoeShapeByName(typeName, args, out shapeKind, out param1, out param2, out param3, out invert);
        }

        if (expr is ImplicitObjectCreationExpressionSyntax ioc)
        {
            var declaredType = FindEnclosingVariableTypeName(ioc);
            if (!string.IsNullOrEmpty(declaredType) && declaredType.StartsWith("AOEShape", StringComparison.Ordinal))
                return TryEvalAoeShapeByName(declaredType, ioc.ArgumentList.Arguments, out shapeKind, out param1, out param2, out param3, out invert);
        }

        if (expr is ConditionalExpressionSyntax cond)
        {
            return TryEvalAoeShape(cond.WhenTrue, out shapeKind, out param1, out param2, out param3, out invert)
                || TryEvalAoeShape(cond.WhenFalse, out shapeKind, out param1, out param2, out param3, out invert);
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

    private bool TryEvalAoeShapeByName(
        string typeName,
        SeparatedSyntaxList<ArgumentSyntax> args,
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

        var invExpr = FindArg(args, -1, "invertForbiddenZone");
        if (invExpr is not null)
            TryEvalBool(invExpr, out invert);

        switch (typeName)
        {
            case "AOEShapeCircle":
                shapeKind = "Circle";
                TryEvalFloat(FindArg(args, 0, "radius", "Radius"), out param1);
                if (invExpr is null)
                    TryEvalBool(FindArg(args, 1, "invertForbiddenZone"), out invert);
                return param1 > 0f;

            case "AOEShapeDonut":
                shapeKind = "Donut";
                // BossModReborn: AOEShapeDonut(float innerRadius, float outerRadius)
                // EncounterSdk: Param1 = outerRadius, Param2 = innerRadius
                TryEvalFloat(FindArg(args, 0, "innerRadius", "InnerRadius"), out param2);
                TryEvalFloat(FindArg(args, 1, "outerRadius", "OuterRadius"), out param1);
                if (param1 <= 0f && param2 > 0f) param1 = param2 + 5f;
                return param1 > 0f;

            case "AOEShapeCone":
            case "AOEShapeTriCone":
                shapeKind = "Cone";
                TryEvalFloat(FindArg(args, 0, "radius", "Radius"), out param1);
                TryEvalFloat(FindArg(args, 1, "halfAngle", "HalfAngle"), out param2);
                if (param2 <= 0f) param2 = MathF.PI / 4f;
                return param1 > 0f;

            case "AOEShapeDonutSector":
                shapeKind = "DonutSector";
                TryEvalFloat(FindArg(args, 0, "innerRadius", "InnerRadius"), out param2);
                TryEvalFloat(FindArg(args, 1, "outerRadius", "OuterRadius"), out param1);
                TryEvalFloat(FindArg(args, 2, "halfAngle", "HalfAngle"), out param3);
                return param1 > 0f;

            case "AOEShapeRect":
                shapeKind = "Rect";
                TryEvalFloat(FindArg(args, 0, "lengthFront", "LengthFront"), out param1);
                TryEvalFloat(FindArg(args, 1, "halfWidth", "HalfWidth"), out param2);
                TryEvalFloat(FindArg(args, 2, "lengthBack", "LengthBack"), out param3);
                return param1 > 0f || param2 > 0f;

            case "AOEShapeCross":
                shapeKind = "Cross";
                TryEvalFloat(FindArg(args, 0, "length", "Length"), out param1);
                TryEvalFloat(FindArg(args, 1, "halfWidth", "HalfWidth"), out param2);
                return param1 > 0f;

            case "AOEShapeCapsule":
            case "AOEShapeArcCapsule":
                shapeKind = "Capsule";
                TryEvalFloat(FindArg(args, 0, "radius", "Radius"), out param2);
                TryEvalFloat(FindArg(args, 1, "length", "Length"), out param1);
                return param1 > 0f || param2 > 0f;
        }

        return false;
    }

    /// <summary>尝试解析 ArenaBounds* 构造表达式（Circle / Square / Rect / Custom / 方法调用 / 符号引用）。</summary>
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

        if (expr is ParenthesizedExpressionSyntax p)
            return TryEvalArenaBounds(p.Expression, out bounds);

        if (expr is IdentifierNameSyntax id)
        {
            var key = id.Identifier.ValueText;
            if (_symbolExpressions.TryGetValue(key, out var sym) && _activeSymbols.Add(key))
            {
                try
                {
                    return TryEvalArenaBounds(sym, out bounds);
                }
                finally
                {
                    _activeSymbols.Remove(key);
                }
            }
            return false;
        }

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (_symbolExpressions.TryGetValue(full, out var sym1) && _activeSymbols.Add(full))
            {
                try
                {
                    return TryEvalArenaBounds(sym1, out bounds);
                }
                finally
                {
                    _activeSymbols.Remove(full);
                }
            }
            var shortName = ma.Name.Identifier.ValueText;
            if (_symbolExpressions.TryGetValue(shortName, out var sym2) && _activeSymbols.Add(shortName))
            {
                try
                {
                    return TryEvalArenaBounds(sym2, out bounds);
                }
                finally
                {
                    _activeSymbols.Remove(shortName);
                }
            }
            return false;
        }

        if (expr is InvocationExpressionSyntax inv)
            return TryEvalArenaMethodCall(inv, out bounds);

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = ExtractShortTypeName(oc.Type);
            var args = oc.ArgumentList?.Arguments ?? default;
            return TryEvalArenaBoundsByName(typeName, args, out bounds);
        }

        if (expr is ImplicitObjectCreationExpressionSyntax ioc)
        {
            var args = ioc.ArgumentList.Arguments;
            var declaredType = FindEnclosingVariableTypeName(ioc);
            if (!string.IsNullOrEmpty(declaredType))
                return TryEvalArenaBoundsByName(declaredType, args, out bounds);
        }

        if (expr is ConditionalExpressionSyntax cond)
        {
            if (TryEvalArenaBounds(cond.WhenTrue, out bounds))
                return true;
            return TryEvalArenaBounds(cond.WhenFalse, out bounds);
        }

        return false;
    }

    private bool TryEvalArenaBoundsByName(
        string typeName,
        SeparatedSyntaxList<ArgumentSyntax> args,
        out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr();
        switch (typeName)
        {
            case "ArenaBoundsCircle":
                bounds.Shape = "Circle";
                if (TryEvalFloat(FindArg(args, 0, "radius", "Radius"), out var r) && r > 0f)
                    bounds.HalfWidthOrRadius = r;
                else
                    bounds.HalfWidthOrRadius = 20f;
                return true;

            case "ArenaBoundsSquare":
                bounds.Shape = "Rect";
                if (TryEvalFloat(FindArg(args, 0, "radius", "halfWidth", "Radius"), out var hw) && hw > 0f)
                {
                    bounds.HalfWidthOrRadius = hw;
                    bounds.HalfLength = hw;
                }
                else
                {
                    bounds.HalfWidthOrRadius = 20f;
                    bounds.HalfLength = 20f;
                }
                if (TryEvalFloat(FindArg(args, 1, "rotation", "Rotation"), out var rotSq))
                    bounds.RotationRad = rotSq;
                return true;

            case "ArenaBoundsRect":
                bounds.Shape = "Rect";
                if (TryEvalFloat(FindArg(args, 0, "halfWidth", "HalfWidth"), out var rw) && rw > 0f)
                    bounds.HalfWidthOrRadius = rw;
                else
                    bounds.HalfWidthOrRadius = 20f;
                if (TryEvalFloat(FindArg(args, 1, "halfHeight", "halfLength", "HalfHeight", "HalfLength"), out var rl) && rl > 0f)
                    bounds.HalfLength = rl;
                else
                    bounds.HalfLength = bounds.HalfWidthOrRadius;
                if (TryEvalFloat(FindArg(args, 2, "rotation", "Rotation"), out var rotR))
                    bounds.RotationRad = rotR;
                return true;

            case "ArenaBoundsCustom":
                return TryEvalCustomArenaBounds(args, out bounds);
        }

        return false;
    }

    private bool TryEvalCustomArenaBounds(
        SeparatedSyntaxList<ArgumentSyntax> args,
        out ArenaBoundsIr bounds)
    {
        bounds = new ArenaBoundsIr { Shape = "Circle", HalfWidthOrRadius = 20f };
        if (args.Count == 0)
            return true;

        var unionArg = FindArg(args, 0, "UnionShapes", "unionShapes", "shapes", "polygon");
        var diffArg = FindArg(args, 1, "DifferenceShapes", "differenceShapes", "differences");

        var unionState = new CustomShapeAccum();
        CollectCustomShapes(unionArg, unionState, new HashSet<string>(StringComparer.Ordinal));

        if (unionState.BestArea > 0f && unionState.PrimaryPrimitive is "Square" or "Rectangle" or "Circle")
        {
            if (unionState.PrimaryPrimitive == "Circle")
            {
                bounds.Shape = "Circle";
                bounds.CenterX = unionState.CenterX;
                bounds.CenterZ = unionState.CenterZ;
                bounds.HalfWidthOrRadius = unionState.Radius > 0.5f ? unionState.Radius : 20f;
            }
            else
            {
                bounds.Shape = "Rect";
                bounds.CenterX = unionState.CenterX;
                bounds.CenterZ = unionState.CenterZ;
                bounds.HalfWidthOrRadius = unionState.HalfW > 0.5f ? unionState.HalfW : 20f;
                bounds.HalfLength = unionState.HalfL > 0.5f ? unionState.HalfL : bounds.HalfWidthOrRadius;
                bounds.RotationRad = unionState.RotationRad;
            }
        }
        else if (unionState.Points.Count >= 3)
        {
            var minX = unionState.Points.Min(p => p.X);
            var maxX = unionState.Points.Max(p => p.X);
            var minZ = unionState.Points.Min(p => p.Z);
            var maxZ = unionState.Points.Max(p => p.Z);
            bounds.CenterX = (minX + maxX) * 0.5f;
            bounds.CenterZ = (minZ + maxZ) * 0.5f;
            bounds.HalfWidthOrRadius = MathF.Max(2f, (maxX - minX) * 0.5f);
            bounds.HalfLength = MathF.Max(2f, (maxZ - minZ) * 0.5f);

            var hull = ComputeConvexHull(unionState.Points);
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

        // 检查 DifferenceShapes（排除 null / 命名非差集参数；仅当存在显著挖空时转 CustomDiff）
        if (diffArg is not null &&
            diffArg is not LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression })
        {
            var diffState = new CustomShapeAccum();
            CollectCustomShapes(diffArg, diffState, new HashSet<string>(StringComparer.Ordinal));
            var cutoutSize = diffState.PrimaryPrimitive == "Circle" ? diffState.Radius : MathF.Max(diffState.HalfW, diffState.HalfL);
            if (cutoutSize >= 1.0f && diffState.HasExplicitCenter)
            {
                // 仅当挖空洞位于场地内部或边缘且主场地已定形时设为 CustomDiff，保留 union 的主场地中心与尺寸
                bounds.Shape = "CustomDiff";
                bounds.CutoutCenterX = diffState.CenterX;
                bounds.CutoutCenterZ = diffState.CenterZ;
                bounds.CutoutRadiusOrHalfWidth = diffState.PrimaryPrimitive == "Circle" ? diffState.Radius : diffState.HalfW;
                bounds.CutoutHalfLength = diffState.PrimaryPrimitive == "Circle" ? 0f : diffState.HalfL;
            }
        }

        return true;
    }

    private sealed class CustomShapeAccum
    {
        public readonly List<(float X, float Z)> Points = [];
        public string PrimaryPrimitive = string.Empty;
        public float BestArea;
        public float Radius;
        public float HalfW;
        public float HalfL;
        public float RotationRad;
        public float CenterX;
        public float CenterZ;
        public bool HasExplicitCenter;

        public void RecordCircle(float cx, float cz, bool hasCenter, float r)
        {
            if (!float.IsFinite(r) || r <= 0f)
                return;
            var area = MathF.PI * r * r;
            if (area > BestArea)
            {
                BestArea = area;
                PrimaryPrimitive = "Circle";
                Radius = r;
                HalfW = r;
                HalfL = r;
                if (hasCenter)
                {
                    CenterX = cx;
                    CenterZ = cz;
                    HasExplicitCenter = true;
                }
            }
        }

        public void RecordRect(float cx, float cz, bool hasCenter, float hw, float hl, float rot, string prim)
        {
            if (!float.IsFinite(hw) || !float.IsFinite(hl) || hw <= 0f || hl <= 0f)
                return;
            var area = 4f * hw * hl;
            if (area > BestArea)
            {
                BestArea = area;
                PrimaryPrimitive = prim;
                HalfW = hw;
                HalfL = hl;
                RotationRad = float.IsFinite(rot) ? rot : 0f;
                if (hasCenter)
                {
                    CenterX = cx;
                    CenterZ = cz;
                    HasExplicitCenter = true;
                }
            }
        }
    }

    private void CollectCustomShapes(
        ExpressionSyntax? expr,
        CustomShapeAccum acc,
        HashSet<string> visitedSymbols,
        string? implicitElementType = null)
    {
        if (expr is null || _depth >= MaxEvalDepth)
            return;

        switch (expr)
        {
            case ParenthesizedExpressionSyntax p:
                CollectCustomShapes(p.Expression, acc, visitedSymbols, implicitElementType);
                return;

            case IdentifierNameSyntax id:
                {
                    var key = id.Identifier.ValueText;
                    if (_symbolExpressions.TryGetValue(key, out var sym) && visitedSymbols.Add(key))
                    {
                        var elemType = FindEnclosingCollectionElementTypeName(sym);
                        CollectCustomShapes(sym, acc, visitedSymbols, elemType ?? implicitElementType);
                    }
                    return;
                }

            case MemberAccessExpressionSyntax ma:
                {
                    var right = ma.Name.Identifier.ValueText;
                    var full = $"{ExtractShortTypeName(ma.Expression)}.{right}";
                    if (_symbolExpressions.TryGetValue(full, out var sym1) && visitedSymbols.Add(full))
                    {
                        var elemType = FindEnclosingCollectionElementTypeName(sym1);
                        CollectCustomShapes(sym1, acc, visitedSymbols, elemType ?? implicitElementType);
                        return;
                    }
                    if (_symbolExpressions.TryGetValue(right, out var sym2) && visitedSymbols.Add(right))
                    {
                        var elemType = FindEnclosingCollectionElementTypeName(sym2);
                        CollectCustomShapes(sym2, acc, visitedSymbols, elemType ?? implicitElementType);
                    }
                    return;
                }

            case InvocationExpressionSyntax inv:
                {
                    string shortName = inv.Expression switch
                    {
                        IdentifierNameSyntax id => id.Identifier.ValueText,
                        MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                        _ => string.Empty
                    };
                    string? fullName = inv.Expression is MemberAccessExpressionSyntax ma2
                        ? $"{ExtractShortTypeName(ma2.Expression)}.{shortName}"
                        : null;

                    MethodDeclarationSyntax? method = null;
                    if (fullName is not null) _methods.TryGetValue(fullName, out method);
                    if (method is null && !string.IsNullOrEmpty(shortName)) _methods.TryGetValue(shortName, out method);
                    if (method is not null && visitedSymbols.Add($"method:{fullName ?? shortName}"))
                    {
                        var retExpr = method.ExpressionBody?.Expression
                            ?? method.Body?.DescendantNodes().OfType<ReturnStatementSyntax>().FirstOrDefault(r => r.Expression is not null)?.Expression;
                        if (retExpr is not null)
                        {
                            var localSymbols = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
                            if (method.Body is not null)
                            {
                                foreach (var ld in method.Body.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
                                {
                                    foreach (var v in ld.Declaration.Variables)
                                    {
                                        if (v.Initializer?.Value is not null)
                                            localSymbols[v.Identifier.ValueText] = v.Initializer.Value;
                                    }
                                }
                            }
                            var subEval = localSymbols.Count > 0 ? WithOverlaySymbols(localSymbols) : this;
                            subEval._depth = _depth + 1;
                            var retElemType = ExtractElementTypeFromTypeSyntax(method.ReturnType);
                            subEval.CollectCustomShapes(retExpr, acc, visitedSymbols, retElemType ?? implicitElementType);
                        }
                    }
                    return;
                }

            case CollectionExpressionSyntax col:
                {
                    var elemType = implicitElementType ?? FindEnclosingCollectionElementTypeName(col);
                    foreach (var elem in col.Elements)
                    {
                        if (elem is ExpressionElementSyntax ee)
                            CollectCustomShapes(ee.Expression, acc, visitedSymbols, elemType);
                        else if (elem is SpreadElementSyntax sp)
                            CollectCustomShapes(sp.Expression, acc, visitedSymbols, elemType);
                    }
                    return;
                }

            case ArrayCreationExpressionSyntax arr when arr.Initializer is not null:
                {
                    var elemType = ExtractShortTypeName(arr.Type.ElementType);
                    foreach (var item in arr.Initializer.Expressions)
                        CollectCustomShapes(item, acc, visitedSymbols, elemType);
                    return;
                }

            case ImplicitArrayCreationExpressionSyntax imp when imp.Initializer is not null:
                {
                    foreach (var item in imp.Initializer.Expressions)
                        CollectCustomShapes(item, acc, visitedSymbols, implicitElementType);
                    return;
                }

            case ObjectCreationExpressionSyntax oc:
                {
                    var name = ExtractShortTypeName(oc.Type);
                    var args = oc.ArgumentList?.Arguments ?? default;
                    CollectShapeObjectCreation(name, args, acc, visitedSymbols);
                    return;
                }

            case ImplicitObjectCreationExpressionSyntax ioc:
                {
                    var args = ioc.ArgumentList.Arguments;
                    var elemType = implicitElementType ?? FindEnclosingVariableTypeName(ioc);
                    if (!string.IsNullOrEmpty(elemType) && elemType is "Circle" or "Square" or "Rectangle" or "Polygon" or "PolygonCustom" or "Cross" or "DonutV" or "Donut" or "Cone" or "Ellipse")
                    {
                        CollectShapeObjectCreation(elemType, args, acc, visitedSymbols);
                        return;
                    }
                    if (args.Count == 2 &&
                        TryEvalFloat(args[0].Expression, out var px) &&
                        TryEvalFloat(args[1].Expression, out var pz))
                    {
                        acc.Points.Add((px, pz));
                    }
                    return;
                }
        }
    }

    private void CollectShapeObjectCreation(
        string name,
        SeparatedSyntaxList<ArgumentSyntax> args,
        CustomShapeAccum acc,
        HashSet<string> visitedSymbols)
    {
        switch (name)
        {
            case "Circle":
            case "Polygon":
                // Circle(WPos center, float radius) / Polygon(WPos center, float radius, int edges, Angle rotation = default)
                if (args.Count >= 2)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var r) && r > 0f)
                        acc.RecordCircle(cx, cz, hasC, r);
                }
                break;

            case "Square":
                // Square(WPos center, float halfWidth, Angle rotation = default)
                if (args.Count >= 2)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var hw) && hw > 0f)
                    {
                        float rot = 0f;
                        if (args.Count >= 3) TryEvalFloat(args[2].Expression, out rot);
                        acc.RecordRect(cx, cz, hasC, hw, hw, rot, "Square");
                    }
                }
                break;

            case "Rectangle":
                // Rectangle(WPos center, float halfWidth, float halfHeight, Angle rotation = default)
                if (args.Count >= 3)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var hw) &&
                        TryEvalFloat(args[2].Expression, out var hl))
                    {
                        float rot = 0f;
                        if (args.Count >= 4) TryEvalFloat(args[3].Expression, out rot);
                        acc.RecordRect(cx, cz, hasC, hw, hl, rot, "Rectangle");
                    }
                }
                break;

            case "Cross":
                // Cross(WPos center, float length, float halfWidth, Angle rotation = default)
                if (args.Count >= 2)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var len) && len > 0f)
                    {
                        float rot = 0f;
                        if (args.Count >= 4) TryEvalFloat(args[3].Expression, out rot);
                        acc.RecordRect(cx, cz, hasC, len, len, rot, "Square");
                    }
                }
                break;

            case "DonutV":
            case "Donut":
                // DonutV(WPos center, float innerRadius, float outerRadius, int edges)
                if (args.Count >= 3)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[2].Expression, out var outerR) && outerR > 0f)
                        acc.RecordCircle(cx, cz, hasC, outerR);
                }
                break;

            case "Ellipse":
                // Ellipse(WPos center, float halfWidth, float halfHeight, ...)
                if (args.Count >= 3)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var hw) &&
                        TryEvalFloat(args[2].Expression, out var hl))
                    {
                        acc.RecordRect(cx, cz, hasC, hw, hl, 0f, "Rectangle");
                    }
                }
                break;

            case "Cone":
                if (args.Count >= 2)
                {
                    var hasC = TryEvalVec2(args[0].Expression, out var cx, out var cz);
                    if (TryEvalFloat(args[1].Expression, out var r) && r > 0f)
                        acc.RecordCircle(cx, cz, hasC, r);
                }
                break;

            case "PolygonCustom":
                // PolygonCustom(WPos[] vertices, ...)
                if (args.Count >= 1)
                    CollectCustomShapes(args[0].Expression, acc, visitedSymbols, "WPos");
                break;

            case "WPos":
            case "Vector2":
                if (args.Count >= 2 &&
                    TryEvalFloat(args[0].Expression, out var px) &&
                    TryEvalFloat(args[1].Expression, out var pz))
                {
                    acc.Points.Add((px, pz));
                }
                break;
        }
    }

    private ExpressionSyntax? ResolveSymbolExpression(ExpressionSyntax? expr)
    {
        if (expr is IdentifierNameSyntax id && _symbolExpressions.TryGetValue(id.Identifier.ValueText, out var sym))
            return sym;
        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = $"{ExtractShortTypeName(ma.Expression)}.{ma.Name.Identifier.ValueText}";
            if (_symbolExpressions.TryGetValue(full, out var sym1))
                return sym1;
            if (_symbolExpressions.TryGetValue(ma.Name.Identifier.ValueText, out var sym2))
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
            if (method == "Cos" && inv.ArgumentList.Arguments.Count == 1 &&
                TryEvalFloat(inv.ArgumentList.Arguments[0].Expression, out var c))
            {
                value = MathF.Cos(c);
                return true;
            }
            if (method == "Sin" && inv.ArgumentList.Arguments.Count == 1 &&
                TryEvalFloat(inv.ArgumentList.Arguments[0].Expression, out var sn))
            {
                value = MathF.Sin(sn);
                return true;
            }
        }
        return false;
    }

    private bool TryEvalSymbolGuarded<T>(
        string key,
        out ExpressionSyntax? resolvedExpr,
        Func<ExpressionSyntax, (bool Ok, T Val)> evaluator,
        out T result)
    {
        resolvedExpr = null;
        result = default!;
        if (_depth >= MaxEvalDepth || !_symbolExpressions.TryGetValue(key, out var sym))
            return false;
        if (!_activeSymbols.Add(key))
            return false;

        try
        {
            resolvedExpr = sym;
            var (ok, val) = evaluator(sym);
            if (ok)
            {
                result = val;
                return true;
            }
            return false;
        }
        finally
        {
            _activeSymbols.Remove(key);
        }
    }

    /// <summary>按命名参数优先、位置参数兜底的方式读取构造参数表达式。</summary>
    public static ExpressionSyntax? FindArg(
        SeparatedSyntaxList<ArgumentSyntax> args,
        int positionalIndex,
        params string[] names)
    {
        if (names.Length > 0)
        {
            for (var i = 0; i < args.Count; i++)
            {
                var nc = args[i].NameColon?.Name.Identifier.ValueText;
                if (nc is null)
                    continue;
                for (var n = 0; n < names.Length; n++)
                {
                    if (string.Equals(nc, names[n], StringComparison.OrdinalIgnoreCase))
                        return args[i].Expression;
                }
            }
        }

        if (positionalIndex >= 0 && positionalIndex < args.Count && args[positionalIndex].NameColon is null)
            return args[positionalIndex].Expression;

        return null;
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
        NullableTypeSyntax nt => ExtractShortTypeName(nt.ElementType),
        ArrayTypeSyntax at => ExtractShortTypeName(at.ElementType),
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
            if (cur is ParameterSyntax ps && ps.Type is not null)
                return ExtractShortTypeName(ps.Type);
            if (cur is MethodDeclarationSyntax md)
                return ExtractShortTypeName(md.ReturnType);
            cur = cur.Parent;
        }
        return string.Empty;
    }

    private static string? FindEnclosingCollectionElementTypeName(SyntaxNode node)
    {
        var cur = node.Parent;
        while (cur is not null)
        {
            if (cur is VariableDeclarationSyntax vd)
                return ExtractElementTypeFromTypeSyntax(vd.Type);
            if (cur is PropertyDeclarationSyntax pd)
                return ExtractElementTypeFromTypeSyntax(pd.Type);
            if (cur is MethodDeclarationSyntax md)
                return ExtractElementTypeFromTypeSyntax(md.ReturnType);
            if (cur is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax)
                return null;
            cur = cur.Parent;
        }
        return null;
    }

    private static string? ExtractElementTypeFromTypeSyntax(TypeSyntax typeSyntax) => typeSyntax switch
    {
        ArrayTypeSyntax at => ExtractShortTypeName(at.ElementType),
        GenericNameSyntax gn when gn.TypeArgumentList.Arguments.Count == 1 => ExtractShortTypeName(gn.TypeArgumentList.Arguments[0]),
        _ => null
    };

    private static bool TryEvalPiFractionTrig(bool isCos, string memberName, out float value)
    {
        value = 0f;
        if (!memberName.StartsWith("Pi", StringComparison.Ordinal))
            return false;
        var rest = memberName.AsSpan(2);
        if (rest.Equals("Half", StringComparison.OrdinalIgnoreCase))
        {
            value = isCos ? MathF.Cos(MathF.PI * 0.5f) : MathF.Sin(MathF.PI * 0.5f);
            return true;
        }
        var digitsLen = 0;
        while (digitsLen < rest.Length && char.IsAsciiDigit(rest[digitsLen]))
            digitsLen++;
        if (digitsLen > 0 && int.TryParse(rest[..digitsLen], NumberStyles.Integer, CultureInfo.InvariantCulture, out var denom) && denom > 0)
        {
            var angle = MathF.PI / denom;
            value = isCos ? MathF.Cos(angle) : MathF.Sin(angle);
            return true;
        }
        return false;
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
