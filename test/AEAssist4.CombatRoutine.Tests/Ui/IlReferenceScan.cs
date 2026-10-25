using System.Reflection;
using System.Reflection.Emit;

namespace AEAssist4.CombatRoutine.Tests;

// IL 字符串字面量扫描：回答"这个方法里到底引了哪些字符串"。
//
// 存在的理由是"界面接了什么"在无头测试里没法直接验证——ImGui 没有 context 时是进程级
// 访问违例，连 catch 都走不到。所以退一步钉接线：界面方法体里必须出现那个 loc 键。
//
// **两个扫描都包含这个方法创建的闭包**（见 `WithClosures`）：编译器把 lambda 与局部函数生成为
// 另一个方法，只扫外层方法体会看不见它们，而 ImGuiEx 的封装恰好把调用移进 lambda
// （`UiLayout.SameLine(() => StatusBadge.Warning(...))`）——不跟进去，这张网会静默变瞎。
internal static class IlReferenceScan
{
    public static IReadOnlyList<string> StringLiterals(MethodBase method)
    {
        var literals = new List<string>();
        foreach (var body in WithClosures(method))
        {
            var il = body.GetMethodBody()?.GetILAsByteArray() ?? [];
            for (var index = 0; index < il.Length; index++)
            {
                if (il[index] != (byte)OpCodes.Ldstr.Value || index + 4 >= il.Length)
                    continue;
                // 裸字节扫描会把操作数里的 0x72 当成 `ldstr`，解出来的"token"多半不是字符串
                // （真实症状：`System.ArgumentException: Token 6f0a0002 is not a valid string token`）。
                // 解不出来就跳过——那条假命中本来也不是字面量。这条不是理论风险：同一份方法体在**别人**
                // 加了类型/成员（元数据 token 重编号）之后就会换一批假命中，而扫描的代码一个字没动。
                string literal;
                try { literal = body.Module.ResolveString(BitConverter.ToInt32(il, index + 1)); }
                catch (ArgumentException) { continue; }
                literals.Add(literal);
                index += 4;
            }
        }
        return literals;
    }

    // 单个方法体里的 call/callvirt 目标。裸字节扫描会把数据字节当成操作码，解不出来的 token 一律跳过
    // （与 `StringLiterals` 同一套"解不出来就跳过"的纪律）。
    //
    // 三个操作码都要扫：`call`（0x28）打在静态方法与非虚实例方法上、`call` 的 `calli`（0x29）与
    // `callvirt`（0x6F）打在接口与虚方法上——`ui.ReadHotkey` / `ui.SetHotkey` 走的是后者，
    // 只扫 0x28 会看不见它们（`RotationHotkeyListTests` 因此红过一次）。
    public static List<MethodBase> CalledMethods(MethodBase method)
    {
        var calls = new List<MethodBase>();
        foreach (var body in WithClosures(method))
        {
            var il = body.GetMethodBody()?.GetILAsByteArray() ?? [];
            for (var index = 0; index + 4 < il.Length; index++)
            {
                if (il[index] is not (0x28 or 0x29 or 0x6F))
                    continue;
                try { calls.Add(body.Module.ResolveMethod(BitConverter.ToInt32(il, index + 1))!); }
                catch (ArgumentException) { }
            }
        }
        return calls;
    }

    // 这个方法 + 它创建的闭包。
    //
    // 编译器把每个 lambda / 局部函数生成成声明类型的**嵌套类型**上的一个方法：不捕获局部变量时落在
    // `<>c` 单例上（`<DrawHotkeyPage>b__12_0`），捕获了则落在 `<>c__DisplayClass…` 上；局部函数是
    // `<DrawHotkeyPage>g__Name|12_1`。三种的名字都以 `<外层方法名>` 开头，所以按前缀认。
    // 同名重载会互相带上对方的闭包——这里只会让断言更严，不会放松。
    private static IEnumerable<MethodBase> WithClosures(MethodBase method)
    {
        yield return method;

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
        {
            var prefix = $"<{method.Name}>";
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                foreach (var candidate in nested.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                            | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (candidate.Name.StartsWith(prefix, StringComparison.Ordinal))
                        yield return candidate;
                }
            }
        }
    }
}
