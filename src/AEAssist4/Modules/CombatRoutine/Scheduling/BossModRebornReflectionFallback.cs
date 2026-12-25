using System.Linq.Expressions;
using System.Reflection;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 原版或未修改第三方 BossModReborn 的只读反射兜底：
/// 仅在定制 IPC 通道缺失时按需从 <c>BossMod.ActionManagerEx.Instance</c> 编译零分配表达式委托，
/// 补齐凝视倒计时与精确死刑点名掩码，并在插件变化或卸载时释放引用避免钉死可回收程序集上下文。
/// </summary>
internal sealed class BossModRebornReflectionFallback
{
    private const BindingFlags StaticPublicFlags = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags InstanceAnyFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const int DamageTypeTankbuster = 1;

    private readonly Func<IEnumerable<Assembly>> _assemblyProvider;
    private readonly string _actionManagerExTypeName;
    private readonly bool _filterByBossModAssemblyName;

    private bool _attempted;
    private Func<float?>? _readForbiddenDirNextInSeconds;
    private Func<ulong?>? _readNextTankbusterDamagePlayers;

    public BossModRebornReflectionFallback()
        : this(null, "BossMod.ActionManagerEx", filterByBossModAssemblyName: true)
    {
    }

    internal BossModRebornReflectionFallback(
        Func<IEnumerable<Assembly>>? assemblyProvider = null,
        string actionManagerExTypeName = "BossMod.ActionManagerEx",
        bool filterByBossModAssemblyName = true)
    {
        _assemblyProvider = assemblyProvider ?? (static () => AppDomain.CurrentDomain.GetAssemblies());
        _actionManagerExTypeName = actionManagerExTypeName;
        _filterByBossModAssemblyName = filterByBossModAssemblyName;
    }

    /// <summary>读取最早一条凝视禁区距离当前世界时钟的剩余秒数；不可用或无禁区时返回 null。</summary>
    public float? TryReadForbiddenDirectionsNextActivation()
    {
        EnsureBound();
        var reader = _readForbiddenDirNextInSeconds;
        if (reader is null)
            return null;

        try
        {
            return reader();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>遍历预测伤害列表返回首条死刑的目标位掩码；列表无死刑返回 0，不可用返回 null。</summary>
    public ulong? TryReadNextTankbusterDamagePlayers()
    {
        EnsureBound();
        var reader = _readNextTankbusterDamagePlayers;
        if (reader is null)
            return null;

        try
        {
            return reader();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>清空编译委托与绑定状态，防止持有已卸载 BossModReborn 程序集的强引用。</summary>
    public void Reset()
    {
        _attempted = false;
        _readForbiddenDirNextInSeconds = null;
        _readNextTankbusterDamagePlayers = null;
    }

    private void EnsureBound()
    {
        if (_attempted)
            return;

        _attempted = true;
        try
        {
            var type = FindActionManagerExType();
            if (type is null)
                return;

            var instanceMember = (MemberInfo?)type.GetField("Instance", StaticPublicFlags)
                ?? type.GetProperty("Instance", StaticPublicFlags);
            if (instanceMember is null)
                return;

            var hintsField = type.GetField("_hints", InstanceAnyFlags);
            var wsField = type.GetField("_ws", InstanceAnyFlags);
            if (hintsField is null)
                return;

            if (wsField is not null)
                _readForbiddenDirNextInSeconds = CompileForbiddenDirectionsReader(instanceMember, hintsField, wsField);

            _readNextTankbusterDamagePlayers = CompileTankbusterPlayersReader(instanceMember, hintsField);
        }
        catch (Exception)
        {
            ResetToFailed();
        }
    }

    private void ResetToFailed()
    {
        _readForbiddenDirNextInSeconds = null;
        _readNextTankbusterDamagePlayers = null;
    }

    private Type? FindActionManagerExType()
    {
        foreach (var assembly in _assemblyProvider())
        {
            if (_filterByBossModAssemblyName)
            {
                var name = assembly.GetName().Name;
                if (!string.Equals(name, "BossModReborn", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(name, "BossMod", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            var type = assembly.GetType(_actionManagerExTypeName, throwOnError: false);
            if (type is not null)
                return type;
        }

        return null;
    }

    private static Func<float?>? CompileForbiddenDirectionsReader(
        MemberInfo instanceMember,
        FieldInfo hintsField,
        FieldInfo wsField)
    {
        var forbiddenField = hintsField.FieldType.GetField("ForbiddenDirections", InstanceAnyFlags);
        var currentTimeMember = (MemberInfo?)wsField.FieldType.GetProperty("CurrentTime", InstanceAnyFlags)
            ?? wsField.FieldType.GetField("CurrentTime", InstanceAnyFlags);
        if (forbiddenField is null || currentTimeMember is null)
            return null;

        var listType = forbiddenField.FieldType;
        var countProp = listType.GetProperty("Count", InstanceAnyFlags);
        var indexerProp = listType.GetProperty("Item", InstanceAnyFlags, null, null, [typeof(int)], null);
        if (countProp is null || indexerProp is null)
            return null;

        var entryType = indexerProp.PropertyType;
        var activationField = entryType.GetField("Item3", InstanceAnyFlags)
            ?? entryType.GetField("activation", InstanceAnyFlags);
        if (activationField is null || activationField.FieldType != typeof(DateTime))
            return null;

        var returnTarget = Expression.Label(typeof(float?));
        var instanceVar = Expression.Variable(instanceMember.DeclaringType!, "inst");
        var hintsVar = Expression.Variable(hintsField.FieldType, "hints");
        var wsVar = Expression.Variable(wsField.FieldType, "ws");
        var listVar = Expression.Variable(listType, "dirs");
        var entryVar = Expression.Variable(entryType, "entry");

        var totalSecondsProp = typeof(TimeSpan).GetProperty(nameof(TimeSpan.TotalSeconds))!;
        var body = Expression.Block(
            [instanceVar, hintsVar, wsVar, listVar, entryVar],
            Expression.Assign(instanceVar, Expression.MakeMemberAccess(null, instanceMember)),
            Expression.IfThen(
                Expression.Equal(instanceVar, Expression.Constant(null, instanceVar.Type)),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(float?)))),
            Expression.Assign(hintsVar, Expression.Field(instanceVar, hintsField)),
            Expression.Assign(wsVar, Expression.Field(instanceVar, wsField)),
            Expression.IfThen(
                Expression.OrElse(
                    Expression.Equal(hintsVar, Expression.Constant(null, hintsVar.Type)),
                    Expression.Equal(wsVar, Expression.Constant(null, wsVar.Type))),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(float?)))),
            Expression.Assign(listVar, Expression.Field(hintsVar, forbiddenField)),
            Expression.IfThen(
                Expression.OrElse(
                    Expression.Equal(listVar, Expression.Constant(null, listType)),
                    Expression.Equal(Expression.Property(listVar, countProp), Expression.Constant(0))),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(float?)))),
            Expression.Assign(entryVar, Expression.MakeIndex(listVar, indexerProp, [Expression.Constant(0)])),
            Expression.Return(
                returnTarget,
                Expression.Convert(
                    Expression.Convert(
                        Expression.Property(
                            Expression.Subtract(
                                Expression.Field(entryVar, activationField),
                                Expression.MakeMemberAccess(wsVar, currentTimeMember)),
                            totalSecondsProp),
                        typeof(float)),
                    typeof(float?))),
            Expression.Label(returnTarget, Expression.Constant(null, typeof(float?))));

        return Expression.Lambda<Func<float?>>(body).Compile();
    }

    private static Func<ulong?>? CompileTankbusterPlayersReader(
        MemberInfo instanceMember,
        FieldInfo hintsField)
    {
        var predictedField = hintsField.FieldType.GetField("PredictedDamage", InstanceAnyFlags);
        if (predictedField is null)
            return null;

        var listType = predictedField.FieldType;
        var countProp = listType.GetProperty("Count", InstanceAnyFlags);
        var indexerProp = listType.GetProperty("Item", InstanceAnyFlags, null, null, [typeof(int)], null);
        if (countProp is null || indexerProp is null)
            return null;

        var entryType = indexerProp.PropertyType;
        var playersField = entryType.GetField("Players", InstanceAnyFlags)
            ?? entryType.GetField("Item1", InstanceAnyFlags);
        var typeField = entryType.GetField("Type", InstanceAnyFlags)
            ?? entryType.GetField("Item3", InstanceAnyFlags);
        if (playersField is null || typeField is null)
            return null;

        var rawField = playersField.FieldType.GetField("Raw", InstanceAnyFlags);
        if (rawField is null || rawField.FieldType != typeof(ulong))
            return null;

        var returnTarget = Expression.Label(typeof(ulong?));
        var breakLoop = Expression.Label();
        var instanceVar = Expression.Variable(instanceMember.DeclaringType!, "inst");
        var hintsVar = Expression.Variable(hintsField.FieldType, "hints");
        var listVar = Expression.Variable(listType, "predicted");
        var countVar = Expression.Variable(typeof(int), "count");
        var indexVar = Expression.Variable(typeof(int), "i");
        var entryVar = Expression.Variable(entryType, "entry");

        var loop = Expression.Loop(
            Expression.Block(
                Expression.IfThen(
                    Expression.GreaterThanOrEqual(indexVar, countVar),
                    Expression.Break(breakLoop)),
                Expression.Assign(entryVar, Expression.MakeIndex(listVar, indexerProp, [indexVar])),
                Expression.IfThen(
                    Expression.Equal(
                        Expression.Convert(Expression.Field(entryVar, typeField), typeof(int)),
                        Expression.Constant(DamageTypeTankbuster)),
                    Expression.Return(
                        returnTarget,
                        Expression.Convert(
                            Expression.Field(Expression.Field(entryVar, playersField), rawField),
                            typeof(ulong?)))),
                Expression.PostIncrementAssign(indexVar)),
            breakLoop);

        var body = Expression.Block(
            [instanceVar, hintsVar, listVar, countVar, indexVar, entryVar],
            Expression.Assign(instanceVar, Expression.MakeMemberAccess(null, instanceMember)),
            Expression.IfThen(
                Expression.Equal(instanceVar, Expression.Constant(null, instanceVar.Type)),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(ulong?)))),
            Expression.Assign(hintsVar, Expression.Field(instanceVar, hintsField)),
            Expression.IfThen(
                Expression.Equal(hintsVar, Expression.Constant(null, hintsVar.Type)),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(ulong?)))),
            Expression.Assign(listVar, Expression.Field(hintsVar, predictedField)),
            Expression.IfThen(
                Expression.Equal(listVar, Expression.Constant(null, listType)),
                Expression.Return(returnTarget, Expression.Constant(null, typeof(ulong?)))),
            Expression.Assign(countVar, Expression.Property(listVar, countProp)),
            Expression.Assign(indexVar, Expression.Constant(0)),
            loop,
            Expression.Return(returnTarget, Expression.Constant((ulong?)0UL, typeof(ulong?))),
            Expression.Label(returnTarget, Expression.Constant(null, typeof(ulong?))));

        return Expression.Lambda<Func<ulong?>>(body).Compile();
    }
}
