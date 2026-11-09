using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    internal interface IBattleWorldComponent
    {
    }

    /// <summary>一场战斗的稳定组件容器及事务边界；领域组件只接收本次调用的上下文。</summary>
    internal sealed class BattleWorld
    {
        private readonly Dictionary<Type, IBattleWorldComponent> _components = new Dictionary<Type, IBattleWorldComponent>();
        private BattleWorldData _data;
        internal BattleInitialSnapshot Initial
        {
            get;
        }
        internal IBattleSpace Space
        {
            get;
        }
        internal BattleEffectRegistry Effects
        {
            get;
        }

        private BattleWorld(BattleInitialSnapshot initial, IBattleSpace space, BattleEffectRegistry effects)
        {
            Initial = initial;
            Space = space;
            Effects = effects;
            _data = new BattleWorldData
            {
                At = initial.At,
                Phase = BattlePhase.CanAdvance
            };
            // 仅在组装阶段注册；构造完成后没有增删组件的入口，也不在 fork 时重建组件。
            Register(new BattleActorComponent());
            Register(new BattleTargetingComponent());
            Register(new BattleActionComponent());
            Register(new BattleTimelineComponent());
            Register(new BattleEffectComponent());
            Register(new BattleStatusComponent());
            Register(new BattleResolutionComponent());
        }

        private void Register<T>(T component)
            where T : class, IBattleWorldComponent
        {
            _components.Add(typeof(T), component);
        }

        internal T Get<T>()
            where T : class, IBattleWorldComponent
        {
            return (T)_components[typeof(T)];
        }

        internal BattleReadContext Read()
        {
            return new BattleReadContext(this, _data, Space);
        }

        internal static BattleWorld Create(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects
        )
        {
            effects = (effects ?? new BattleEffectRegistry()).Freeze();
            ValidateInitial(initial, space, effects);
            var world = new BattleWorld(initial, space, effects);
            try
            {
                var context = new BattleExecutionContext(world, world._data, space);
                world.Get<BattleActorComponent>().Initialize(context);
                var events = new List<BattleEvent>();
                if (world.Get<BattleResolutionComponent>().CheckVictory(context, events))
                {
                    context.Data.Revision = 1;
                    context.Data.InitialBatch = context.Publish(null, events);
                    return world;
                }

                foreach (var source in initial.Actors)
                {
                    var actor = context.Actor(source.ActorId);
                    if (!actor.IsAlive)
                    {
                        continue;
                    }

                    var ready = initial.Opening
                        == BattleOpening.Preemptive
                        && source.ActorId
                        == initial.LeaderActorId
                        ? initial.At
                        : source.ReadyAt
                        ?? checked(initial.At
                        + BattleMath.SpeedAdjusted(
                        context.Rules.InitialReadyBase,
                        actor.Definition.Speed
                    ));
                    world.Get<BattleTimelineComponent>().ScheduleReady(context, actor.ActorId, ready, null);
                }

                return world;
            }
            catch (BattlePreparationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new BattlePreparationException("开战准备失败: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void ValidateInitial(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects
        )
        {
            if (initial == null || initial.Definition == null || space == null)
            {
                throw new BattlePreparationException("缺少初始快照、定义或空间服务");
            }

            if (initial.At < 0 || !Enum.IsDefined(typeof(BattleOpening), initial.Opening))
            {
                throw new BattlePreparationException("非法开局时间或方式");
            }

            BattleDefinitionValidator.Validate(initial.Definition, effects);
            var ids = new HashSet<int>();
            foreach (var actor in initial.Definition.Actors)
            {
                ids.Add(actor.ActorId);
            }

            var initialIds = new HashSet<int>();
            foreach (var actor in initial.Actors)
            {
                if (actor == null || !ids.Contains(
                    actor.ActorId
                ) || !initialIds.Add(
                    actor.ActorId
                ) || !actor.Position.IsFinite || !actor.Facing.IsFinite || actor.Facing.DistanceTo(
                    default
                ) == 0 || (actor.ReadyAt.HasValue && actor.ReadyAt.Value < initial.At))
                {
                    throw new BattlePreparationException("非法或重复角色初态");
                }

                ActorDefinition definition = null;
                foreach (var candidate in initial.Definition.Actors)
                {
                    if (candidate.ActorId == actor.ActorId)
                    {
                        definition = candidate;
                        break;
                    }
                }

                if (actor.Hp < 0 || actor.Hp > definition.MaxHp || actor.Ep < 0 || actor.Ep > definition.MaxEp)
                {
                    throw new BattlePreparationException("角色资源超出定义区间: " + actor.ActorId);
                }
            }

            if (initialIds.Count != ids.Count)
            {
                throw new BattlePreparationException("角色初态与定义不完整匹配");
            }

            if (!ids.Contains(initial.LeaderActorId))
            {
                throw new BattlePreparationException("领队不存在");
            }

            if (initial.Opening == BattleOpening.Preemptive)
            {
                foreach (var actor in initial.Definition.Actors)
                {
                    if (actor.ActorId == initial.LeaderActorId && actor.Team != BattleTeam.Player)
                    {
                        throw new BattlePreparationException("先制领队必须属于玩家");
                    }
                }
            }
        }

        internal BattlePreview Evaluate(BattleActionIntent intent)
        {
            try
            {
                return EvaluateForPlanning(intent, Space);
            }
            catch (Exception exception)
            {
                _data.PendingFaultBatch = ReportFault("预览内部错误", exception);
                return new BattlePreview(BattleRejectCode.BattleFaulted, _data.Revision, diagnostic: _data.Fault);
            }
        }

        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries)
        {
            return Get<BattleActionComponent>().BuildPlan(new BattleReadContext(this, _data, queries), intent).Preview;
        }

        internal SubmitResult Submit(BattleActionIntent intent, IBattleSpace queries)
        {
            try
            {
                var staged = _data.Fork();
                var context = new BattleExecutionContext(this, staged, queries);
                var plan = Get<BattleActionComponent>().BuildPlan(context, intent);
                if (!plan.Preview.IsValid)
                {
                    return new SubmitResult(false, plan.Preview.RejectCode, plan.Preview, Read().Step());
                }

                var result = Get<BattleActionComponent>().Commit(context, plan);
                // 完成状态、序号和事实构造后才整体接纳；任何异常都丢弃整个候选数据。
                _data = staged;
                return result;
            }
            catch (Exception exception)
            {
                var batch = ReportFault("提交内部错误", exception);
                return new SubmitResult(
                    false,
                    BattleRejectCode.BattleFaulted,
                    new BattlePreview(BattleRejectCode.BattleFaulted, _data.Revision, diagnostic: _data.Fault),
                    Read().Step(batch)
                );
            }
        }

        internal BattleStep Advance()
        {
            if (_data.InitialBatch != null)
            {
                var batch = _data.InitialBatch;
                _data.InitialBatch = null;
                return Read().Step(batch);
            }

            if (_data.Phase != BattlePhase.CanAdvance)
            {
                return Read().Step();
            }

            try
            {
                var staged = _data.Fork();
                var result = Get<BattleTimelineComponent>().Advance(new BattleExecutionContext(this, staged, Space));
                _data = staged;
                return result;
            }
            catch (Exception exception)
            {
                return Read().Step(ReportFault("推进内部错误", exception));
            }
        }

        internal BattleStep TakeFaultStep()
        {
            if (_data.PendingFaultBatch == null)
            {
                return null;
            }

            var batch = _data.PendingFaultBatch;
            _data.PendingFaultBatch = null;
            return Read().Step(batch);
        }

        internal BattleEventBatch ReportFault(string context, Exception exception)
        {
            if (_data.Phase == BattlePhase.Faulted)
            {
                return null;
            }

            _data.Fault = context + (exception == null ? "" : ": " + exception.GetType().Name + ": " + exception.Message);
            _data.Phase = BattlePhase.Faulted;
            _data.DecisionActorId = null;
            _data.DecisionToken = null;
            if (_data.Revision < long.MaxValue)
            {
                _data.Revision++;
            }

            if (_data.EventSequence == long.MaxValue || _data.BatchId == long.MaxValue)
            {
                return null;
            }

            var execution = new BattleExecutionContext(this, _data, Space);
            return execution.Publish(
                null,
                new List<BattleEvent> { execution.Event(new BattleFaultedPayload(_data.Fault)) }
            );
        }
    }
}
