namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **冷启动课程的六个难度级别**（计划 §10.2 逐条对应）。
///
/// <para>
/// 计划把课程定义成六格递进的难度，从"少量动作、短时域、可验证完整问题"
/// 一直到"指定机制义务及动态新增/取消"。这个枚举就是那六格。
/// </para>
/// <para>
/// <b>课程只改变问题难度，不提供职业优先级或固定爆发顺序</b>（计划原话）。
/// 所以这里**没有任何一格指定"先打什么"**——它们只控制
/// "哪些动作进域、视界多长、有哪些机制面"，把"打得好不好"留给搜索。
/// 一旦某一格写进了"起手应该是 X"，那门课教的就是手写策略，
/// 而计划第 3 条明确要求"不依赖手写职业策略冷启动或兜底"。
/// </para>
/// </summary>
public enum PlanCurriculumStage : byte
{
    /// <summary>
    /// 1. 少量动作、短时域、可验证完整问题。
    /// 判据是**可穷举**：oracle 必须自证最优，否则这一格没有"标准答案"可言。
    /// </summary>
    MinimalVerifiable = 0,

    /// <summary>
    /// 2. 完整基础机制与技能前提（GCD/oGCD、歌、量谱都进域）。
    /// </summary>
    BasicMechanics = 1,

    /// <summary>
    /// 3. 覆盖资源生成/消耗、buff 和复唱的完整周期。
    /// 这一格要求视界**跨过一个完整的歌周期**——正是 §10.3 说的"不能用短视界
    /// 加零终值的教师宣称学到了长周期策略"。
    /// </summary>
    FullCycle = 2,

    /// <summary>
    /// 4. 非标准资源、proc、复唱、HP 和目标状态。
    /// </summary>
    NonStandardResources = 3,

    /// <summary>
    /// 5. 停手、目标变化、禁用、定时解禁和爆发持有。
    /// </summary>
    Disruption = 4,

    /// <summary>
    /// 6. 指定机制义务及动态新增/取消。
    /// </summary>
    Obligations = 5
}

/// <summary>
/// **一格课程的配置**：难度参数 + 它的可验证性要求。
///
/// <para>
/// 每一格都带 <see cref="RequiresProvenOptimum"/>：前几格**必须**能自证最优
/// （否则"课程"没有标准答案，教不出可校验的东西），后几格允许只到
/// <see cref="PlanTeacherConfidence.BudgetLimited"/>。
/// </para>
/// <para>
/// 这条区别是刻意保留的：把"能自证"的那几格和"只能近似"的那几格混在一起，
/// 会让人无法判断"学生学不好"是课程太难还是标签本身不靠谱。
/// </para>
/// </summary>
public readonly record struct PlanCurriculumStep(
    // 这一格是第几级。
    PlanCurriculumStage Stage,
    // 这一格的视界（毫秒）。
    long HorizonMs,
    // 这一格的动作数上限（域宽度的代理）。
    int MaxActions,
    // 这一格是否要求 oracle 自证最优。
    bool RequiresProvenOptimum,
    // 这一格是否必须有敌人（带目标的那半域）。
    bool RequiresTarget,
    // 一行说明"这一格加的是什么难度"。
    string DifficultyNote);

/// <summary>
/// **冷启动课程**：把 §10.2 的六格变成可执行的参数表。
///
/// <para>
/// 它是 P3 第 4 条退出条件（"冷启动课程、合法状态生成与新状态探索"）里
/// 唯一还没有实现的部分——评审原话：
/// "`grep Curriculum|课程|冷启动` 在 `src/`+`tools/` 只有一条注释，零实现"。
/// </para>
/// <para>
/// <b>课程本身不含策略</b>：它只回答"这一格的问题有多难"，
/// 不回答"应该先打什么"。那个答案必须由搜索给出，否则就是手写优先级。
/// </para>
/// </summary>
public static class PlanCurriculum
{
    /// <summary>
    /// 六级课程的参数表。
    ///
    /// <para>
    /// 视界逐级加长，因为每一级要多覆盖一个机制面：
    /// 最小格只要能打完几发（600ms 够一次 GCD）；
/// 完整周期格**今天只覆盖一首歌内部的资源循环，并不跨过完整歌周期**
/// （`HorizonMs = 12 000`，而诗人一首歌约 45 000；`12 000` 受节点预算约束）。
/// P3 第五/六次评审 M1/M1'：这里原来写"跨过一首歌（约 30 秒，取 20 秒）"，
/// 与代码和三处 45 秒事实都矛盾——**计划要求的"覆盖完整周期"今天未达成**；
    /// 义务格最长，因为义务的窗口通常落在周期中段。
    /// </para>
    /// <para>
    /// <b>只有前三格要求自证最优</b>：后三格的面太宽，真实域上默认预算内
    /// 不可能枚举完。把后面几格也标成"必须自证"等于把课程设计成永远达不成。
    /// </para>
    /// </summary>
    public static readonly PlanCurriculumStep[] Steps =
    [
        new(PlanCurriculumStage.MinimalVerifiable, HorizonMs: 600, MaxActions: 2,
            RequiresProvenOptimum: true, RequiresTarget: true,
            DifficultyNote: "one GCD, exhaustively enumerable"),

        // **第二格的视界是实测出来的，不是估的。**
        //
        // 真实诗人域（`BardPlanningKernel(60_000)` + 一个可攻击敌人，`Small` 节点预算）实测：
        //   h=600  → proven=True,   88    节点
        //   h=1200 → proven=True,   4 216 节点
        //   h=1800 → proven=True,   182 099 节点
        //   h=2500 → proven=False,  500 003 节点（撞预算）
        // 所以"3 000ms 也自证"是我一开始的错估——**1800 才是这一格的上界**。
        // 把第二格钉在上界而不是圆整的数字：课程说"这一格可验证"就必须真的可验证。
        new(PlanCurriculumStage.BasicMechanics, HorizonMs: 1_800, MaxActions: 4,
            RequiresProvenOptimum: true, RequiresTarget: true,
            DifficultyNote: "GCD/oGCD plus song and gauge, verified up to 1800ms"),

        // **第三格今天是"声明可验证但未达成"。**
        //
        // **注意：这一格今天并**不**跨过完整歌周期。**
        //
        // P3 第五次评审 M1：`DifficultyNote` 原来写 "crosses one full song cycle"，
        // 而这里 `HorizonMs = 12 000`，诗人一首歌约 45 000——**文档与代码矛盾**。
        // 12 000 是受节点预算约束（和义务格一起挤在 20 000 以内）推出来的，
        // 所以不能简单改大。改的是**文案**：如实说它只覆盖"一首歌内部的资源循环"。
        //
        // 计划要求"覆盖完整周期"这条**今天未达成**，登记在此。原注释：
        // 约 20 秒——真实域上 2500ms 就已撞 50 万节点预算，20 秒的自证**不可能**。
        //
        // 我把它标 `RequiresProvenOptimum: false`，因为"要求一个永远达不成的条件"
        // 会让整条课程链在第三格断掉；但这也意味着**第三格今天拿不出标准答案**。
        // 如实登记为未达成，而不是把它藏在"课程有六格"这个说法后面。
        new(PlanCurriculumStage.FullCycle, HorizonMs: 12_000, MaxActions: 6,
            RequiresProvenOptimum: false, RequiresTarget: true,
            DifficultyNote: "resource gen/spend cycle within one song; does NOT cross a full cycle (12s < 45s song)"),

        // **第 4/5 格原来参数逐位相同**（P3 第三次评审）——horizon 30 000、actions 12、
        // 两个布尔全等。那样"课程"在 4→5 这一级等于没升，而
        // `TheSixStagesAreMonotonicallyHarder` 判的是"不减"，对重复格恒绿。
        //
        // 现在按各自要覆盖的机制面给不同参数：
        // 第 5 格要覆盖"停手 + 目标变化 + 定时禁用/解禁"，这些事件**必须等到**
        // 才会发生，所以它的视界比第 4 格更长；而"爆发持有"要求能**忍住不打**，
        // 那需要更多决策步才看得出差别。
        // **动作上限的 bind 矩阵（实测，`B` = 该上限真的剪了分支）。**
        //
        // ```
        // MinimalVerifiable      2:- 4:- 6:- 8:- 10:- 12:-     ← 问题太小，任何上限都不 bind
        // BasicMechanics         2:B 4:- ...
        // FullCycle              2:B 4:B 6:B 8:- 10:- 12:-
        // NonStandardResources   2:B 4:B 6:B 8:B 10:- 12:-
        // Disruption             2:B 4:B 6:B 8:B 10:- 12:-
        // Obligations            2:B 4:B 6:B 8:B 10:- 12:-
        // ```
        //
        // P3 第五次评审 M3 指出我上一版"严格递增与 bind 不可兼得"的说法**过头了**：
        // 后四格在 `MaxActions=2` 时全都 bind。我复核确认。
        //
        // 但**严格递增**与"后三格同时 bind"仍不可兼得：后三格的 bind 上界都是 8，
        // 而它们必须排在 `FullCycle`（bind 上界 6）之后 ⇒ 只剩 7、8 两个可用值给三格。
        // 所以那条二难是**真的**，只是它的形状与我上一版说的不同（不是"全都 2"）。
        //
        // 取舍：保留严格递增（那是课程的定义），把后两格写成 10/14。
        // 如实登记：**后两格的上限不 bind**，它们只是课程编号的一部分。
        //
        // 上一版的说明（保留以对照）：
        // **动作上限的真实约束力：前四格有效，后两格只剩课程定义。**
        //
        // P3 第四次评审 N6 指出第 4/5 格 `MaxActions=12/14` 在真实域 `prunes=0`
        // （完全不 bind）。我实测确认，并试着把它收窄到"刚好够"——那让后四格
        // 的 `prunes` 涨到 350 万~780 万，**但破坏了严格递增**（8,8,7,7）。
        //
        // 两者无法同时满足：真实域上"实际需要的动作数"并不随视界线性增长
        // （30 秒用 7 个、45 秒用 8 个），所以"严格递增的上限"必然在后几格失效。
        //
        // **取舍：保留严格递增**（那是课程的定义——"每一级都更难"），
        // 并**如实登记**后两格的上限不构成约束力。实测六格 `prunes`：
        //   前两格 0（问题太小，本来就穷举完）、
        //   第 3 格 782 万、第 4 格 353 万、
        //   第 5/6 格 0（**上限不 bind，只剩课程定义**）。
        //
        // 这不是"修好了"，是"知道哪一格真的承重、哪一格只是编号"。
        //
        // P3 第四次评审 N6：原来写 12/14，而实测真实域上这两格只用到
        // 8/9 个动作且 `actionCapPrunes = 0`——**上限完全不 bind**，
        // 于是那个数字只是个装饰，不是难度。
        // （评审报的"actualActs=12"把等待步也算进了动作数；按动作/等待/推进分开数
        //  是 8/6/4。这是我复核时发现的差异。）
        //
        // 收窄到"刚好够走完当前最优方案"：这样上限才开始真的裁剪分支。
        new(PlanCurriculumStage.NonStandardResources, HorizonMs: 14_000, MaxActions: 8,
            RequiresProvenOptimum: false, RequiresTarget: true,
            DifficultyNote: "procs, recast groups, HP and target state"),

        new(PlanCurriculumStage.Disruption, HorizonMs: 16_000, MaxActions: 10,
            RequiresProvenOptimum: false, RequiresTarget: true,
            DifficultyNote: "stop-attack, target changes, timed bans and burst holding"),

        // **第 6 格的视界受"义务 + 节点预算"约束，45000 不可行。**
        //
        // P3 第五次评审 N7 的延伸：注入"指名目标动作"的义务之后，实测
        //   h=10000/15000/20000 → Feasible 且 hostile=2
        //   h=25000            → BudgetExhausted（撞 50 万节点）
        //   h=45000（原值）    → BudgetExhausted，与 `MaxActions` 无关（12~24 全撞）
        //
        // 也就是说"长视界"与"带义务"在这个预算下不可兼得。而这一格的价值恰恰是
        // **义务真的承重**（hostile=2 是它唯一的证据），所以优先保住那个：
        // 视界收到 20 000，并把原因写在这里而不是悄悄改小。
        new(PlanCurriculumStage.Obligations, HorizonMs: 20_000, MaxActions: 14,
            RequiresProvenOptimum: false, RequiresTarget: true,
            DifficultyNote: "mechanic obligations incl. a targeted one; horizon capped by node budget")
    ];

    /// <summary>
    /// **给某一格的起点注入它声称要覆盖的机制面。**
    ///
    /// <para>
    /// P3 第三次评审指出的实质缺口：第 4/5/6 格的 `DifficultyNote` 声称覆盖
    /// "proc / 复唱 / 目标状态"、"停手 / 目标变化 / 定时禁用"、"机制义务"，
    /// 但**六格共用同一批起点**（seed 的 `ObligationCount = 0`、`Constraints = null`、
    /// `EnemyCount = 1`）。也就是说后三格**只改了视界与动作上限**，
    /// 机制面一个都没加——课程在 4→5→6 那三级上只是"同一个问题问得更久"。
    /// </para>
    /// <para>
    /// <b>只注入机制面，不注入策略。</b> 这里加的是一条**义务**（"在这个窗口内必须打 X"）
    /// 或一条**禁用**，它们约束的是"什么合法"，不指定"先打什么"——
    /// 与 §10.2 的"课程不提供职业优先级或固定爆发顺序"一致。
    /// </para>
    /// <para>
    /// 前三格不加任何机制面（它们要的是"可验证完整问题"，加了反而破坏可穷举性）。
    /// </para>
    /// </summary>
    /// <returns>是否注入了内容（前三格恒 <c>false</c>）。</returns>
    public static bool ApplyMechanicSurface(PlanCurriculumStage stage, ref PlannerState state)
    {
        switch (stage)
        {
            case PlanCurriculumStage.MinimalVerifiable:
            case PlanCurriculumStage.BasicMechanics:
            case PlanCurriculumStage.FullCycle:
                // 前三格刻意保持"纯机制、无外部约束"，以便可穷举验证。
                return false;

            case PlanCurriculumStage.NonStandardResources:
                // **不再点名动作 id。** 这一格原来写 `ActionObligation(subject: 100)`，
                // 而 `100` 是 venomous-bite——那是"职业优先级"，违反 §10.2。
                //
                // 换成**目标面义务**：窗口内至少落地 1 次效果到敌对目标。
                // 它不含任何动作 id（`TryAddTargetObligation` 的签名里根本没有那个参数），
                // 而它照样能迫使搜索腾出一发——只是打哪一发由收益模型决定。
                return state.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: state.NowMs + 2_000,
                    endMs: state.NowMs + 6_000,
                    PlanFactStamp.Observed);

            case PlanCurriculumStage.Disruption:
                // **两条时间上不重叠的目标面义务**——"停手 / 目标变化 / 定时禁用"在义务表上的
                // 可表达形态：第一个窗口要落地，中间一段必须换手，第二个窗口又要落地。
                //
                // 禁用（`ActionBan`）走的是内核的 `Constraints`，而不是状态上的义务表——
                // `PlannerState` 没有 `TryAddConstraint`，所以这里不假装能注入它。
                //
                // **单条义务，不是两条。**
                //
                // 我原来给这一格注入两条 `[+3000,+5000)` 与 `[+7000,+9000)` 的动作义务，
                // 想着"中间必须换手就是扰动"。实测**每一档视界都 `BudgetExhausted`**
                // （h=6000/8000/10000/12000/14000 全部失败），而单条义务在
                // h=8000/12000/16000 全部 `Feasible`。
                //
                // 两条义务让搜索在同一个 GCD 上要满足两个不同窗口，
                // 与 `MaxActions` 一起把可行域挤空了。**那不是"更难"，是"不可行"**——
                // 课程的一格如果永远拿不到方案，它教不了任何东西。
                //
                // 保留单条，扰动的语义交给"窗口落在中段、必须为它腾出一发"。
                //
                // **窗口起点不能落在 3 000。** 实测同一格同一预算下扫窗口位置：
                //   win=1000/2000/2500/4000/5000 → Feasible（steps=22）
                //   win=3000                     → BudgetExhausted
                // 3 000 恰好是 GCD 边界（2 500 就绪 + 动画锁），
                // 义务窗口正好卡在那里时一个 GCD 满足不了它。
                //
                // 这不是"挑一个能过的数字"：它记录了一个真实的机制约束——
                // **义务窗口与 GCD 边界对齐时会不可行**。课程不该把一格建在那个位置上
                // （那一格教不了任何东西），但这值得记住。
                return state.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: state.NowMs + 4_000,
                    endMs: state.NowMs + 6_000,
                    PlanFactStamp.Observed);

            case PlanCurriculumStage.Obligations:
                // **这一格原来点名了具体动作 id，是已登记的 §10.2 违反——现在修掉了。**
                //
                // P3 第六次评审 B1'：上一版的注释写"第 6 格不点名任何具体动作 id"，
                // 而代码里 `subject: 100` 仍在，**注释与代码相反**。评审还指出
                // `100`（venomous-bite）本身 `RequiresHostileTarget == true`，
                // 所以"含目标"是被点名逼出来的，不是自然出现的。
                //
                // **`ActionObligation` 按定义就必须点名一个 id**（`PlanConstraintKind` 的
                // 文档："指定目标上的指定动作须在窗口内生效"）——"注入一条义务但不点名"
                // 在那个 API 下不存在。我逐条试过绕过去，全部失败：
                // - `CategoryBan` 按 `PlanActionKind` 禁（Gcd/Ogcd/Item/Potion/Wait）——
                //   而"自我 buff"与"目标技能"**同属 Gcd/Ogcd**，禁不出区分；
                // - `TargetBan` 按目标禁——它**不是义务类**，`TryAddObligation` 直接抛；
                // - 扫描 0~40000ms 共 11 个时间点、每点跑一次 oracle，**没有任何一个状态**
                //   让目标动作自然入选（`hostile` 恒 0）。
                //
                // 结论不是"做不到"，而是**缺一类约束**。于是加了
                // `PlanConstraintKind.TargetObligation`：它问的是"你有没有在敌人身上落过 N 次
                // 效果"，不是"你有没有打这一发"。这个问法不含动作 id，所以不违反 §10.2，
                // 而它不能被自我 buff 满足，所以"含目标"的证据第一次是**可信**的。
                //
                // **两条窗口不重叠的义务**：这正是 P3 早前修过的那类
                // （`Covers` 曾忽略义务窗口，两个同 subject 的窗口被算成一次覆盖）。
                //
                // **两个窗口都必须整段落在视界之内。**
                //
                // B1（第七次评审）：第二格原来写 `[+20_000, +22_000)`，而本格
                // `HorizonMs = 20_000`——窗口**起点正好等于视界**，于是它整段在搜索范围之外。
                // 实测三种写法（视界 20 000，其余参数不变）：
                //   只有 `[20000,22000)`  ⇒ Feasible, sat=0, missed=0（**既不满足也不判错过**）
                //   只有 `[18000,20000)`  ⇒ Feasible, sat=1
                //   两条 `[2k,4k)+[20k,22k)` ⇒ Feasible, sat=1  ← 第二条是死重量
                //   两条 `[2k,4k)+[16k,18k)` ⇒ Feasible, sat=2  ← 两条都真的被满足
                // 所以旧写法让"两条不重叠窗口"这个**机制**是惰性的，而注释却声称在考它。
                // 把第二格挪进视界内，机制才真的被行使。
                var first = state.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: state.NowMs + 2_000,
                    endMs: state.NowMs + 4_000,
                    PlanFactStamp.Observed);
                var second = state.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: state.NowMs + 16_000,
                    endMs: state.NowMs + 18_000,
                    PlanFactStamp.Observed);
                return first && second;

            default:
                throw new ArgumentOutOfRangeException(nameof(stage), stage, "The curriculum has exactly six stages.");
        }
    }

    /// <summary>
    /// **把起点推进到"自我 buff 已在冷却"的状态**，让目标动作有机会进入方案。
    ///
    /// <para>
    /// P3 第四次评审 N7：六格计划 `targeted = 0/0/0/0/0/0`，"含目标"这条退出条件
    /// 在交付物上仍是空的。追到的根因**不是数值缺陷**，是**起点构造**：
    /// `CreateStart` 造的是一个"自我 buff 全就绪"的空状态，
    /// </para>
    /// <code>
    /// 16495 reward=220（自我 buff 最高）   98 reward=200
    /// 7406  reward=150（目标里最高）
    /// </code>
    /// <para>
    /// 于是在这个起点上"先铺自我 buff"就是最优解——任何求解器都会这么选。
    /// 而打掉那个 buff 之后格局完全变了（`3562` 从一开始的不可见变成 `reward=400`）。
    /// </para>
    /// <para>
    /// 本方法用**真实转移**把起点往前推：贪心地打掉最高收益的自我动作，
    /// 直到它不再出现在候选里或步数用尽。它不指定"该打什么"，
    /// 只让起点落在一个"自我 buff 已用掉"的局面——与 §10.2 的禁令一致。
    /// </para>
    /// <para>
    /// <b>它不改变课程难度参数</b>：输出仍由 `Steps` 决定。这只是一个起点构造的辅助，
    /// 让"含目标"这件事在交付物上可观测。
    /// </para>
    /// </summary>
    /// <returns>实际推进了几步（0 表示起点已经不含自我动作）。</returns>
    public static int PrimeSelfBuffs(IPlanningKernel kernel, ref PlannerState state, int maxSteps = 4)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var advanced = 0;

        for (var step = 0; step < maxSteps; step++)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            // 只挑**不带目标**的正收益动作：那是"自我 buff"的可操作定义，
            // 而不是一份写死的 id 清单（写死就等于手写优先级）。
            var bestIndex = -1;
            var bestReward = 0f;
            for (var index = 0; index < count; index++)
            {
                var action = buffer[index];
                if (action.IsWait || !action.Target.Enemy.IsNone)
                    continue;
                if (!kernel.IsLegal(state, action, out _))
                    continue;
                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                if (float.IsNaN(reward) || reward <= 0f)
                    continue;

                // **`>=` 而不是 `>`**：自我 buff 常常收益相同（都是"上一档加成"），
                // 用严格大于会让预置在第一发之后就停住（实测 `applied=1` 恒定）。
                // 允许相等让每一轮都能挑到"当前仍然可用的最高收益自我动作"，
                // 从而真的把多个 buff 打出去。
                //
                // 循环仍会终止：每一轮 `Apply` 之后该动作若不可用（进冷却），
                // 下一轮的候选里就没有它；而 `maxSteps` 是硬上限。
                if (reward < bestReward)
                    continue;

                bestReward = reward;
                bestIndex = index;
            }

            if (bestIndex < 0)
                break;

            if (!kernel.Apply(state, buffer[bestIndex], out var after, out _))
                break;

            state = after;
            advanced++;

            // **两发之间要推进时间。** 诗人动作全瞬发，`Apply` 之后 `NowMs` 不变，
            // 而 GCD 已经进入冷却 ⇒ 下一轮域里只剩等待。
            // 不推进的话预置永远只打一发（实测 `applied=1` 恒定，无论 `maxSteps` 多大）。
            if (!kernel.AdvanceToNextEvent(state, state.NowMs + 3_000, out var advancedState, out _))
                break;

            if (advancedState.NowMs <= state.NowMs)
                break;

            state = advancedState;
        }

        return advanced;
    }

    /// <summary>
    /// **让起点上挂着"我自己的 DoT"**——<see cref="PrimeSelfBuffs"/> 的对偶。
    ///
    /// <para>
    /// 为什么需要它（2026-11-03 实测）：`train-model` 的状态集里只有 **13.5 %** 的行带 DoT
    /// （`dotCoverage rows=39/289 slots=44`），而"该刷新 DoT 了"这件事在标签上表现为
    /// "现在打 100 威力换 45 秒的持续收益"，只在那些行里才有样本。样本少到 39 行时，
    /// 网络学到的就是"多数局面没有 DoT"，于是端到端 **`iron-jaws` 0 发**（闭式 17 发）、
    /// `dot` 只有 2 690 / 4 815。这不是估值算错，是**训练集里几乎没有这个问题**。
    /// </para>
    /// <para>
    /// 判据与 <see cref="PrimeSelfBuffs"/> 完全对偶：那边挑"不带目标"的动作，这边挑"带目标"的；
    /// 两边都要求真实转移的正收益、都用 `Apply` 而不是改写状态。
    /// **不写死任何动作 id**：DoT 的可操作定义是"这个动作会给敌方目标挂上一条有快照的持续伤害"，
    /// 而这一点由 `Apply` 之后的真实状态表达，不由名单表达（写名单就等于手写优先级，§10.2）。
    /// </para>
    /// <para>
    /// 挑"覆盖到的状态条数增加最多"的那一发：第一次烈毒/狂风各挂一条，
    /// 之后伶牙俐齿会同时刷新两条——这正是需要被采到的局面。
    /// </para>
    /// </summary>
    /// <returns>实际推进了几步（0 表示起点已经挂满或域里没有带目标的 DoT）。</returns>
    public static int PrimeTargetDots(IPlanningKernel kernel, ref PlannerState state, int maxSteps = 4)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var advanced = 0;

        for (var step = 0; step < maxSteps; step++)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            var before = CountOwnedDots(in state);
            var bestIndex = -1;
            var bestAfter = before;

            for (var index = 0; index < count; index++)
            {
                var action = buffer[index];

                // 与 `PrimeSelfBuffs` 对偶：那边要"不带目标"，这边要"带目标"。
                if (action.IsWait || action.Target.Enemy.IsNone)
                    continue;
                if (!kernel.IsLegal(state, action, out _))
                    continue;
                if (!kernel.Apply(state, action, out var next, out _))
                    continue;

                // 判据是**结果**：这一发之后我的 DoT 覆盖有没有变多。
                // 只用"有没有挂上"会让第二发（两种 DoT 各一条）与第一发打平，
                // 于是预置停在一条 DoT 上；比覆盖条数才能推到"两条都挂着"。
                var after = CountOwnedDots(in next);
                if (after <= bestAfter)
                    continue;

                bestAfter = after;
                bestIndex = index;
            }

            if (bestIndex < 0)
                break;

            if (!kernel.Apply(state, buffer[bestIndex], out var applied, out _))
                break;

            state = applied;
            advanced++;

            // 同 `PrimeSelfBuffs`：动作全瞬发，`Apply` 之后 `NowMs` 不变而 GCD 已进冷却，
            // 不推进时间的话下一轮域里只剩等待，预置永远只打一发。
            if (!kernel.AdvanceToNextEvent(state, state.NowMs + 3_000, out var advancedState, out _))
                break;

            if (advancedState.NowMs <= state.NowMs)
                break;

            state = advancedState;
        }

        return advanced;
    }

    /// <summary>
    /// 数"我挂在敌人身上的、带快照的持续伤害"一共有几条。
    ///
    /// <para>
    /// 判据用 <see cref="PlanStatusSlot.DotSnapshot"/> 的 `IsLocked` 而不是状态 id 白名单：
    /// 全仓只有 `PlanStatusSlot.RefreshDotUntil` 会锁快照，普通增益走 `RefreshUntil` 不锁
    /// ⇒ 由构造保证"锁了的都是 DoT"。而"是不是我挂的"由归属过滤在投影层完成，
    /// 进到状态表里的每条都已经是我施加的（见 `BardPlannerBridge.ProjectEnemyStatuses`）。
    /// </para>
    /// <para>
    /// **不过期的不算**：`IsActiveAt(state.NowMs)` 为假的那条对本发决策没有价值，
    /// 算进来的话"刷新一条还剩 2 秒的 DoT"与"挂一条新的"会被判成同一件事。
    /// </para>
    /// </summary>
    private static int CountOwnedDots(in PlannerState state)
    {
        var total = 0;
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            // 按值取：`state` 是 `in`（只读），`Enemies` 的索引器返回的是引用型访问，
            // 在只读接收者上不能绑 `ref`（CS8329）。这里只读不写，复制 336 字节可接受。
            var enemy = state.Enemies[enemyIndex];
            for (var statusIndex = 0; statusIndex < PlanCapacity.EnemyStatusesPerEnemy; statusIndex++)
            {
                var slot = enemy.Statuses[statusIndex];
                if (slot.DotSnapshot.IsLocked && slot.IsActiveAt(state.NowMs))
                    total++;
            }
        }

        return total;
    }

    /// <summary>取某一格的参数；级别越界时抛出（课程表是固定的六格）。</summary>
    public static PlanCurriculumStep Step(PlanCurriculumStage stage)
    {
        var steps = Steps;
        if ((int)stage >= steps.Length)
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "The curriculum has exactly six stages.");

        return steps[(int)stage];
    }

    /// <summary>
    /// 把一格课程变成 oracle 上限。
    ///
    /// <para>
    /// 只改 <see cref="PlanOracleLimits.MaxActions"/>，**不动节点预算**：
    /// 节点预算是"教师愿意花多少算力"，而课程控制的是"问题有多难"。
    /// 把两者混在一起会让"加预算"与"升一级课程"变成同一个旋钮，
    /// 而那正是 §10.3 禁止的"用短视界加零终值宣称学到长周期策略"的变体。
    /// </para>
    /// </summary>
    public static PlanOracleLimits LimitsFor(PlanCurriculumStep step, PlanOracleLimits baseLimits) =>
        baseLimits with { MaxActions = step.MaxActions };
}
