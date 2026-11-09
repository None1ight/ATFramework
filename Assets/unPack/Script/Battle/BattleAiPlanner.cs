using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ATFramework.Battle
{
    public sealed class BattleAiOptions
    {
        public int MaxCandidates
        {
            get;
        }
        public int MaxQueries
        {
            get;
        }
        public double TimeoutMilliseconds
        {
            get;
        }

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

    public sealed class BattleAiPlan
    {
        public BattleActionIntent Intent
        {
            get;
        }
        public bool IsFallback
        {
            get;
        }
        public string Diagnostic
        {
            get;
        }
        public int CandidateCount
        {
            get;
        }
        /// <summary>仅统计规划查询；最终提交另预留完整校验预算。</summary>
        public int QueryCount
        {
            get;
        }
        public double ElapsedMilliseconds
        {
            get;
        }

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

    public sealed class BattleStopwatchClock : IBattlePlanningClock
    {
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        public double ElapsedMilliseconds => _stopwatch.Elapsed.TotalMilliseconds;

        public void Pause()
        {
            _stopwatch.Stop();
        }

        public void Resume()
        {
            _stopwatch.Start();
        }
    }

    /// <summary>有预算上限的确定性策略；计划只属于生成时的角色及决策令牌。</summary>
    public static class BattleAiPlanner
    {
        // 普攻最终校验最多查询落点、寻路、整段路径和视线；原地待机只需其中两次。
        internal const int ReservedSubmitQueryCount = 4;
        private const double AttackRangeInsetMetres = 0.01;
        private const double CandidateMergeDistanceMetres = 0.01;
        private const double MinimumApproachGainMetres = 0.01;
        private sealed class PlanningAbort : Exception
        {
            internal PlanningAbort(string reason) : base(reason)
            {
            }
        }

        private sealed class Candidate
        {
            internal int Id;
            internal BattlePoint Point;
            internal BattlePreview Movement;
        }

        private sealed class Choice
        {
            internal ActorViewSnapshot Target;
            internal Candidate Candidate;
            internal BattleActionIntent Intent;
            internal long MoveMillimetres;
            internal long RemainingMillimetres;
        }

        private sealed class BudgetSpace : IBattleSpace
        {
            private readonly IBattleSpace _source;
            private readonly IBattlePlanningClock _clock;
            private readonly BattleAiOptions _options;
            private readonly double _started;
            private readonly Dictionary<string, object> _cache = new Dictionary<string, object>();
            private readonly string _scope;
            internal int Queries;
            internal double Elapsed;
            public long MapVersion
            {
                get;
            }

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

            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return Query(
                    "point/" + P(point) + "/" + actorRadius.ToString("R", CultureInfo.InvariantCulture),
                    () => _source.IsPointWalkable(point, actorRadius)
                );
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                var key = new StringBuilder("whole/").Append(actorRadius.ToString("R", CultureInfo.InvariantCulture));
                foreach (var point in path)
                {
                    key.Append('/').Append(P(point));
                }

                return Query(key.ToString(), () => _source.IsPathWalkable(path, actorRadius));
            }

            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return Query(
                    "los/" + P(start) + "/" + P(destination),
                    () => _source.HasLineOfSight(start, destination)
                );
            }
        }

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

        /// <summary>旧计划正常拒绝；仅当前决策的应急待机不合法时报告规则或空间故障。</summary>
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

        private static BattlePoint Radial(BattlePoint center, double radius, int direction)
        {
            var angle = direction * Math.PI / 4;
            return new BattlePoint(center.X + radius * Math.Cos(angle), center.Z + radius * Math.Sin(angle));
        }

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

        private static long Millimetres(double metres)
        {
            return checked((long)Math.Round(
                metres * BattleRuleConstants.MillimetresPerMetre,
                MidpointRounding.AwayFromZero
            ));
        }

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
