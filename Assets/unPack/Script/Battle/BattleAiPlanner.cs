using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ATFramework.Battle
{
    /// <summary>一次 AI 规划的冻结预算；候选数、空间查询数和活动耗时均有上限，查询预算含最终提交预留。</summary>
    public sealed class BattleAiOptions
    {
        /// <summary>去重后允许保存的候选落点数，合法范围 1 至 64。</summary>
        public int MaxCandidates
        {
            get;
        }
        /// <summary>空间查询总预算口径，范围 4 至 512；规划最多使用扣除最终提交预留 4 次后的部分。</summary>
        public int MaxQueries
        {
            get;
        }
        /// <summary>本次规划允许的活动耗时上限，单位毫秒；必须有限且为正。</summary>
        public double TimeoutMilliseconds
        {
            get;
        }

        /// <summary>
        /// 保存规划预算并立即校验范围；查询预算最少覆盖最终提交保留的四次校验。
        /// </summary>
        public BattleAiOptions(int maxCandidates = 64, int maxQueries = 512, double timeoutMilliseconds = 100)
        {
            if (maxCandidates
                < 1
                || maxCandidates
                > 64
                || maxQueries
                < BattleAiPlanner.ReservedSubmitQueryCount
                || maxQueries
                > 512
                || double.IsNaN(
                timeoutMilliseconds
            ) || double.IsInfinity(
                timeoutMilliseconds
            ) || timeoutMilliseconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCandidates), "AI预算必须在1～64点、4～512次查询及正有限时长范围内");
            }

            MaxCandidates = maxCandidates;
            MaxQueries = maxQueries;
            TimeoutMilliseconds = timeoutMilliseconds;
        }
    }

    /// <summary>一次当前决策的只读规划结果；携带意图与统计，不赋予之后决策的行动权。</summary>
    public sealed class BattleAiPlan
    {
        /// <summary>为生成时角色和决策令牌创建的行动意图；提交时仍须检查它是否有效。</summary>
        public BattleActionIntent Intent
        {
            get;
        }
        /// <summary>为真表示规划因异常或预算中止而生成应急原地待机，不代表已经提交成功。</summary>
        public bool IsFallback
        {
            get;
        }
        /// <summary>方案选择或退化原因，用于诊断本次规划。</summary>
        public string Diagnostic
        {
            get;
        }
        /// <summary>本次已生成并去重保存的候选数；原地优先直接命中时记为 1。</summary>
        public int CandidateCount
        {
            get;
        }
        /// <summary>仅统计规划期间真实调用的空间查询；缓存命中不计数，最终提交另预留预算。</summary>
        public int QueryCount
        {
            get;
        }
        /// <summary>规划最后一次检查到的活动耗时，单位毫秒；不是包含暂停时间的墙钟耗时。</summary>
        public double ElapsedMilliseconds
        {
            get;
        }

        /// <summary>
        /// 保存意图、退化标记和规划统计；此构造器不校验或提交意图。
        /// </summary>
        public BattleAiPlan(
            BattleActionIntent intent,
            bool fallback,
            string diagnostic,
            int candidates,
            int queries,
            double elapsed
        )
        {
            Intent = intent;
            IsFallback = fallback;
            Diagnostic = diagnostic;
            CandidateCount = candidates;
            QueryCount = queries;
            ElapsedMilliseconds = elapsed;
        }
    }

    /// <summary>可暂停的活动耗时实现；由调用方在应用暂停时调用 Pause，并在恢复时继续计时。</summary>
    public sealed class BattleStopwatchClock : IBattlePlanningClock
    {
        /// <summary>从构造时开始累计的活动计时器；Pause 期间不推进，Resume 继续累计。</summary>
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        /// <summary>累计的活动耗时，单位毫秒；暂停时保持不变。</summary>
        public double ElapsedMilliseconds => _stopwatch.Elapsed.TotalMilliseconds;

        /// <summary>
        /// 停止累计活动耗时；调用方应与应用暂停状态同步。
        /// </summary>
        public void Pause()
        {
            _stopwatch.Stop();
        }

        /// <summary>
        /// 继续累计活动耗时，不清空此前读数，保持规划时钟的单调累计语义。
        /// </summary>
        public void Resume()
        {
            _stopwatch.Start();
        }
    }

    /// <summary>按固定候选生成与排序规则选择普攻、接近或防御；外部空间和时钟仍可能触发预算中止与待机退化。</summary>
    public static class BattleAiPlanner
    {
        // 普攻最终校验最多查询落点、寻路、整段路径和视线；原地待机只需其中两次。
        /// <summary>为最终普通攻击提交预留的最大空间查询次数：落点、寻路、整段路径和视线。</summary>
        internal const int ReservedSubmitQueryCount = 4;
        /// <summary>围绕目标生成候选点时的射程内缩量，单位米，避免落在浮点边界外。</summary>
        private const double AttackRangeInsetMetres = 0.01;
        /// <summary>候选点去重的米制距离阈值；保留先生成点及其排序编号。</summary>
        private const double CandidateMergeDistanceMetres = 0.01;
        /// <summary>接近方案至少缩短的静态路径长度，单位米，避免无收益移动。</summary>
        private const double MinimumApproachGainMetres = 0.01;
        /// <summary>可预期的规划中止信号；由规划入口统一转为一次原地待机意图。</summary>
        private sealed class PlanningAbort : Exception
        {
            /// <summary>
            /// 保留中止原因；由 Plan 的统一异常出口生成待机退化诊断。
            /// </summary>
            internal PlanningAbort(string reason) : base(reason)
            {
            }
        }

        /// <summary>本次规划中的候选落点与移动预览；仅在当前角色和决策内有效。</summary>
        private sealed class Candidate
        {
            /// <summary>本次生成顺序编号；去重后允许不连续，用于最终同分决胜。</summary>
            internal int Id;
            /// <summary>候选地面落点，单位米。</summary>
            internal BattlePoint Point;
            /// <summary>在当前决策上通过待机意图得到的移动预览；候选评估阶段赋值。</summary>
            internal BattlePreview Movement;
        }

        /// <summary>可比较的攻击或接近方案；距离先换成毫米再排序，以固定同分决胜顺序。</summary>
        private sealed class Choice
        {
            /// <summary>用于攻击或接近排序的敌方只读快照。</summary>
            internal ActorViewSnapshot Target;
            /// <summary>方案使用的本次候选落点及移动预览。</summary>
            internal Candidate Candidate;
            /// <summary>对应当前角色和决策令牌的可提交请求。</summary>
            internal BattleActionIntent Intent;
            /// <summary>此方案实际移动路径长度的毫米投影，用于整数排序。</summary>
            internal long MoveMillimetres;
            /// <summary>移动后到目标的静态路径长度毫米投影，仅接近方案使用。</summary>
            internal long RemainingMillimetres;
        }

        /// <summary>单次规划专用的空间代理；按地图版本、状态修订和角色隔离缓存，统计未命中查询并检查活动耗时。</summary>
        private sealed class BudgetSpace : IBattleSpace
        {
            /// <summary>借用的真实静态空间端口；本代理不拥有其生命周期。</summary>
            private readonly IBattleSpace _source;
            /// <summary>调用方提供的单调活动毫秒时钟；每次查询前后检查。</summary>
            private readonly IBattlePlanningClock _clock;
            /// <summary>本次规划冻结的候选、查询和活动耗时预算。</summary>
            private readonly BattleAiOptions _options;
            /// <summary>本次规划开始的活动毫秒读数，用于计算相对耗时。</summary>
            private readonly double _started;
            /// <summary>仅本次规划有效的查询结果缓存；命中不增加真实查询数。</summary>
            private readonly Dictionary<string, object> _cache = new Dictionary<string, object>();
            /// <summary>由地图版本、状态修订和当前角色组成的缓存作用域前缀。</summary>
            private readonly string _scope;
            /// <summary>已真实调用的空间查询数；查询发起前递增，失败查询也消耗预算。</summary>
            internal int Queries;
            /// <summary>最近一次检查的相对活动耗时，单位毫秒。</summary>
            internal double Elapsed;
            /// <summary>构造时捕获的静态地图版本；查询前后发现变化即中止规划。</summary>
            public long MapVersion
            {
                get;
            }

            /// <summary>
            /// 捕获地图版本、活动起点和缓存作用域；非有限时钟读数立即中止本次规划。
            /// </summary>
            internal BudgetSpace(
                IBattleSpace source,
                IBattlePlanningClock clock,
                BattleAiOptions options,
                long stateRevision,
                int actorId
            )
            {
                _source = source;
                _clock = clock;
                _options = options;
                _started = clock.ElapsedMilliseconds;
                if (double.IsNaN(_started) || double.IsInfinity(_started))
                {
                    throw new PlanningAbort("计时端口返回非有限时间");
                }

                MapVersion = source.MapVersion;
                _scope = MapVersion.ToString(
                    CultureInfo.InvariantCulture
                ) + "/" + stateRevision.ToString(
                    CultureInfo.InvariantCulture
                ) + "/" + actorId.ToString(
                    CultureInfo.InvariantCulture
                ) + "/";
            }

            /// <summary>
            /// 检查活动时钟有限且不早于本次起点，更新相对毫秒；达到超时上限即中止。
            /// </summary>
            internal void CheckTime()
            {
                var now = _clock.ElapsedMilliseconds;
                if (double.IsNaN(now) || double.IsInfinity(now) || now < _started)
                {
                    throw new PlanningAbort("计时端口不是单调活动时钟");
                }

                Elapsed = now - _started;
                if (Elapsed >= _options.TimeoutMilliseconds)
                {
                    throw new PlanningAbort("时间保护: " + Elapsed.ToString("F3", CultureInfo.InvariantCulture) + "ms");
                }
            }

            /// <summary>
            /// 查询前后检查时钟与地图版本；先查缓存，仅未命中才消耗规划预算并访问真实空间端口。
            /// </summary>
            private T Query<T>(string key, Func<T> query)
            {
                CheckTime();
                if (_source.MapVersion != MapVersion)
                {
                    throw new PlanningAbort("规划期间地图版本变化");
                }

                if (_cache.TryGetValue(_scope + key, out var cached))
                {
                    return (T)cached;
                }

                if (Queries >= _options.MaxQueries - ReservedSubmitQueryCount)
                {
                    throw new PlanningAbort("空间查询预算耗尽（已为最终提交预留4次）");
                }

                Queries++;
                var result = query();
                CheckTime();
                if (_source.MapVersion != MapVersion)
                {
                    throw new PlanningAbort("空间查询期间地图版本变化");
                }

                _cache.Add(_scope + key, result);
                return result;
            }

            /// <summary>
            /// 用不丢失 double 表示精度的固定文化格式拼接坐标，避免地区格式影响本次缓存键。
            /// </summary>
            private static string P(BattlePoint point)
            {
                return point.X.ToString(
                    "R",
                    CultureInfo.InvariantCulture
                ) + "," + point.Z.ToString(
                    "R",
                    CultureInfo.InvariantCulture
                );
            }

            /// <summary>
            /// 按起点、终点和米制角色半径缓存静态寻路结果，并统一消耗预算。
            /// </summary>
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                return Query(
                    "path/" + P(
                        start
                    ) + "/" + P(
                        destination
                    ) + "/" + actorRadius.ToString(
                        "R",
                        CultureInfo.InvariantCulture
                    ),
                    () => _source.FindPath(start, destination, actorRadius)
                );
            }

            /// <summary>
            /// 按点和米制角色半径缓存可走性结果，并统一消耗预算。
            /// </summary>
            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return Query(
                    "point/" + P(point) + "/" + actorRadius.ToString("R", CultureInfo.InvariantCulture),
                    () => _source.IsPointWalkable(point, actorRadius)
                );
            }

            /// <summary>
            /// 按整条路径各点与米制半径生成缓存键；缓存和预算均限定在本次规划。
            /// </summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                var key = new StringBuilder("whole/").Append(actorRadius.ToString("R", CultureInfo.InvariantCulture));
                foreach (var point in path)
                {
                    key.Append('/').Append(P(point));
                }

                return Query(key.ToString(), () => _source.IsPathWalkable(path, actorRadius));
            }

            /// <summary>
            /// 按起终点缓存静态视线结果，并统一消耗预算。
            /// </summary>
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return Query(
                    "los/" + P(start) + "/" + P(destination),
                    () => _source.HasLineOfSight(start, destination)
                );
            }
        }

        /// <summary>
        /// 只为当前等待决策的角色规划；按策略尝试原地攻击、有限候选普攻、接近后待机，最后原地防御。
        /// 预算、地图、时钟或计算异常均生成同一决策的一次待机退化意图，调用方仍须提交。
        /// </summary>
        /// <exception cref="InvalidOperationException">运行时当前没有有效决策者或决策令牌。</exception>
        public static BattleAiPlan Plan(
            BattleRuntime runtime,
            IBattlePlanningClock clock,
            BattleAiOptions options = null
        )
        {
            if (runtime == null || clock == null)
            {
                throw new ArgumentNullException(runtime == null ? nameof(runtime) : nameof(clock));
            }

            options = options ?? new BattleAiOptions();
            var snapshot = runtime.ReadSnapshot();
            if (snapshot.Phase != BattlePhase.AwaitDecision || !snapshot.DecisionActorId.HasValue || !snapshot.DecisionToken.HasValue)
            {
                throw new InvalidOperationException("AI只能为当前决策者规划");
            }

            var actor = snapshot.GetActor(snapshot.DecisionActorId.Value);
            var token = snapshot.DecisionToken.Value;
            var fallback = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Wait);
            var candidates = new List<Candidate>();
            BudgetSpace queries = null;
            try
            {
                queries = new BudgetSpace(runtime.Space, clock, options, snapshot.StateRevision, actor.ActorId);
                var targets = new List<ActorViewSnapshot>();
                foreach (var target in snapshot.Actors)
                {
                    if (target.IsAlive && target.Team != actor.Team)
                    {
                        targets.Add(target);
                    }
                }

                targets.Sort((a, b) => a.ActorId.CompareTo(b.ActorId));
                if (targets.Count == 0)
                {
                    throw new PlanningAbort("决策局面没有存活敌人，需检查胜负不变量");
                }

                // 原地优先策略先按绝对 HP、ActorId 检查可攻击目标。
                if (actor.Definition.AiStrategy == BattleAiStrategy.StationaryFirst)
                {
                    var stationaryTargets = new List<ActorViewSnapshot>(targets);
                    stationaryTargets.Sort((a, b) =>
                    {
                        var c = a.Hp.CompareTo(b.Hp);
                        return c != 0 ? c : a.ActorId.CompareTo(b.ActorId);
                    });
                    foreach (var target in stationaryTargets)
                    {
                        var intent = new BattleActionIntent(
                            actor.ActorId,
                            token,
                            BattleCommandKind.Attack,
                            targetActorId: target.ActorId
                        );
                        if (runtime.EvaluateForPlanning(intent, queries).IsValid)
                        {
                            return Result(intent, false, "原地合法普攻", 1, queries);
                        }
                    }
                }

                var generatedId = 0;
                AddCandidate(candidates, actor.Position, generatedId++, options);
                for (var ring = 1; ring <= 4; ring++)
                {
                    for (var direction = 0; direction < 8; direction++)
                    {
                        AddCandidate(
                            candidates,
                            Radial(actor.Position, actor.Definition.MovementBudget * ring / 4, direction),
                            generatedId++,
                            options
                        );
                    }
                }

                foreach (var target in targets)
                {
                    for (var direction = 0; direction < 8; direction++)
                    {
                        AddCandidate(
                            candidates,
                            Radial(
                                target.Position,
                                Math.Max(0, actor.Definition.AttackRange - AttackRangeInsetMetres),
                                direction
                            ),
                            generatedId++,
                            options
                        );
                    }
                }

                var baseLengths = new Dictionary<int, double>();
                foreach (var target in targets)
                {
                    var path = StaticPath(queries, actor.Position, target.Position, actor.Definition.Radius);
                    if (path != null)
                    {
                        baseLengths.Add(target.ActorId, BattleRuntime.PathLength(path));
                        AddCandidate(
                            candidates,
                            PointAlong(path, actor.Definition.MovementBudget),
                            generatedId,
                            options
                        );
                    }

                    generatedId++;
                }

                var attacks = new List<Choice>();
                var legal = new List<Candidate>();
                foreach (var candidate in candidates)
                {
                    queries.CheckTime();
                    candidate.Movement = runtime.EvaluateForPlanning(
                        new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Wait, candidate.Point),
                        queries
                    );
                    if (!candidate.Movement.IsValid)
                    {
                        continue;
                    }

                    legal.Add(candidate);
                    foreach (var target in targets)
                    {
                        var intent = new BattleActionIntent(
                            actor.ActorId,
                            token,
                            BattleCommandKind.Attack,
                            candidate.Point,
                            target.ActorId
                        );
                        var preview = runtime.EvaluateForPlanning(intent, queries);
                        if (preview.IsValid)
                        {
                            attacks.Add(
                                new Choice
                                {
                                    Target = target,
                                    Candidate = candidate,
                                    Intent = intent,
                                    MoveMillimetres = Millimetres(
                                    preview.PathLength
                                )
                                }
                            );
                        }
                    }
                }

                if (attacks.Count > 0)
                {
                    attacks.Sort(CompareAttack);
                    queries.CheckTime();
                    return Result(attacks[0].Intent, false, "完整候选集合法普攻", candidates.Count, queries);
                }

                var approaches = new List<Choice>();
                foreach (var candidate in legal)
                {
                    foreach (var target in targets)
                    {
                        if (!baseLengths.TryGetValue(target.ActorId, out var original))
                        {
                            continue;
                        }

                        var remainingPath = StaticPath(
                            queries,
                            candidate.Point,
                            target.Position,
                            actor.Definition.Radius
                        );
                        if (remainingPath == null)
                        {
                            continue;
                        }

                        var remaining = BattleRuntime.PathLength(remainingPath);
                        if (remaining > original - MinimumApproachGainMetres)
                        {
                            continue;
                        }

                        approaches.Add(
                            new Choice
                            {
                                Target = target,
                                Candidate = candidate,
                                Intent = new BattleActionIntent(
                                actor.ActorId,
                                token,
                                BattleCommandKind.Wait,
                                candidate.Point
                            ),
                                MoveMillimetres = Millimetres(
                                candidate.Movement.PathLength
                            ),
                                RemainingMillimetres = Millimetres(
                                remaining
                            )
                            }
                        );
                    }
                }

                if (approaches.Count > 0)
                {
                    approaches.Sort(CompareApproach);
                    queries.CheckTime();
                    return Result(approaches[0].Intent, false, "接近目标后待机", candidates.Count, queries);
                }

                var defend = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Defend);
                if (!runtime.EvaluateForPlanning(defend, queries).IsValid)
                {
                    throw new PlanningAbort("原地防御不合法");
                }

                queries.CheckTime();
                return Result(defend, false, "没有可缩短路径的点，原地防御", candidates.Count, queries);
            }
            catch (Exception exception)
            {
                return new BattleAiPlan(
                    fallback,
                    true,
                    "AI回退原地待机一次: " + exception.GetType().Name + ": " + exception.Message,
                    candidates.Count,
                    queries?.Queries ?? 0,
                    queries?.Elapsed ?? 0
                );
            }
        }

        /// <summary>
        /// 提交计划意图并遵守当前行动权校验；旧计划正常拒绝，只有当前决策的应急待机被拒绝才报告战斗故障。
        /// </summary>
        public static SubmitResult Submit(BattleRuntime runtime, BattleAiPlan plan)
        {
            if (runtime == null || plan == null)
            {
                throw new ArgumentNullException();
            }

            var before = runtime.ReadSnapshot();
            var currentDecision = before.Phase
                == BattlePhase.AwaitDecision
                && plan.Intent
                != null
                && before.DecisionActorId
                == plan.Intent.ActorId
                && before.DecisionToken
                == plan.Intent.DecisionToken;
            var result = runtime.Submit(plan.Intent);
            var after = runtime.ReadSnapshot();
            if (!result.Accepted
                && plan.IsFallback
                && currentDecision
                && after.Phase
                != BattlePhase.Ended
                && after.Phase
                != BattlePhase.Faulted)
            {
                var batch = runtime.ReportFault("AI原地待机回退被拒绝: " + result.RejectCode);
                return new SubmitResult(
                    false,
                    BattleRejectCode.BattleFaulted,
                    new BattlePreview(
                        BattleRejectCode.BattleFaulted,
                        runtime.ReadSnapshot().StateRevision,
                        diagnostic: runtime.ReadSnapshot().Fault
                    ),
                    new BattleStep(runtime.ReadSnapshot(), batch)
                );
            }

            return result;
        }

        /// <summary>
        /// 将正常选择的意图和最后一次活动计时、真实查询统计组成结果；不执行提交。
        /// </summary>
        private static BattleAiPlan Result(
            BattleActionIntent intent,
            bool fallback,
            string diagnostic,
            int candidates,
            BudgetSpace queries
        )
        {
            return new BattleAiPlan(intent, fallback, diagnostic, candidates, queries.Queries, queries.Elapsed);
        }

        /// <summary>
        /// 按米制阈值去重并保留先生成编号；新增点超过预算则中止整次规划，不使用不完整集合择优。
        /// </summary>
        private static void AddCandidate(List<Candidate> candidates, BattlePoint point, int id, BattleAiOptions options)
        {
            foreach (var existing in candidates)
            {
                if (existing.Point.DistanceTo(point) < CandidateMergeDistanceMetres)
                {
                    return;
                }
            }

            if (candidates.Count >= options.MaxCandidates)
            {
                throw new PlanningAbort("候选点预算耗尽");
            }

            candidates.Add(new Candidate { Id = id, Point = point });
        }

        /// <summary>
        /// 以方向编号每次旋转四十五度，在地面 X/Z 平面生成米制半径上的候选点。
        /// </summary>
        private static BattlePoint Radial(BattlePoint center, double radius, int direction)
        {
            var angle = direction * Math.PI / 4;
            return new BattlePoint(center.X + radius * Math.Cos(angle), center.Z + radius * Math.Sin(angle));
        }

        /// <summary>
        /// 查询到目标的完整静态路径并校验端点、有限坐标和整段可走性；不完整或不可走返回空值。
        /// </summary>
        private static IReadOnlyList<BattlePoint> StaticPath(
            IBattleSpace space,
            BattlePoint start,
            BattlePoint end,
            double radius
        )
        {
            var result = space.FindPath(start, end, radius);
            if (result == null)
            {
                throw new InvalidOperationException("静态路径返回空对象");
            }

            if (result.Status != BattlePathStatus.Complete)
            {
                return null;
            }

            if (result.Points.Count == 0 || result.Points[0] != start || result.Points[result.Points.Count - 1] != end)
            {
                return null;
            }

            foreach (var point in result.Points)
            {
                if (!point.IsFinite)
                {
                    throw new InvalidOperationException("静态路径点非有限");
                }
            }

            return space.IsPathWalkable(result.Points, radius) ? result.Points : null;
        }

        /// <summary>
        /// 沿已验证的非空路径消耗米制预算，在线段内插值；预算足够时返回末点。
        /// </summary>
        private static BattlePoint PointAlong(IReadOnlyList<BattlePoint> path, double budget)
        {
            var remaining = budget;
            for (var index = 1; index < path.Count; index++)
            {
                var length = path[index - 1].DistanceTo(path[index]);
                if (length > remaining)
                {
                    var ratio = remaining / length;
                    return new BattlePoint(
                        path[index - 1].X + (path[index].X - path[index - 1].X) * ratio,
                        path[index - 1].Z + (path[index].Z - path[index - 1].Z) * ratio
                    );
                }

                remaining -= length;
            }

            return path[path.Count - 1];
        }

        /// <summary>
        /// 把米制距离按远离零的四舍五入转换为毫米长整数，供方案稳定比较使用。
        /// </summary>
        private static long Millimetres(double metres)
        {
            return checked((long)Math.Round(
                metres * BattleRuleConstants.MillimetresPerMetre,
                MidpointRounding.AwayFromZero
            ));
        }

        /// <summary>
        /// 依次比较目标绝对 HP、移动毫米数、目标 ActorId 和候选生成编号，值越小越优先。
        /// </summary>
        private static int CompareAttack(Choice a, Choice b)
        {
            var c = a.Target.Hp.CompareTo(b.Target.Hp);
            if (c != 0)
            {
                return c;
            }

            c = a.MoveMillimetres.CompareTo(b.MoveMillimetres);
            if (c != 0)
            {
                return c;
            }

            c = a.Target.ActorId.CompareTo(b.Target.ActorId);
            return c != 0 ? c : a.Candidate.Id.CompareTo(b.Candidate.Id);
        }

        /// <summary>
        /// 依次比较目标绝对 HP、剩余路径毫米数、移动毫米数、目标 ActorId 和候选生成编号。
        /// </summary>
        private static int CompareApproach(Choice a, Choice b)
        {
            var c = a.Target.Hp.CompareTo(b.Target.Hp);
            if (c != 0)
            {
                return c;
            }

            c = a.RemainingMillimetres.CompareTo(b.RemainingMillimetres);
            if (c != 0)
            {
                return c;
            }

            c = a.MoveMillimetres.CompareTo(b.MoveMillimetres);
            if (c != 0)
            {
                return c;
            }

            c = a.Target.ActorId.CompareTo(b.Target.ActorId);
            return c != 0 ? c : a.Candidate.Id.CompareTo(b.Candidate.Id);
        }
    }
}
