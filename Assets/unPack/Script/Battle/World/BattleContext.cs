using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>一次调用的只读视角；查询只返回不可变快照，不能泄露 Actor 或当前集合。</summary>
    internal class BattleReadContext
    {
        private readonly BattleWorld _world;
        private readonly BattleWorldData _data;
        internal BattleReadContext(BattleWorld world, BattleWorldData data, IBattleSpace queries)
        {
            _world = world;
            _data = data;
            Space = queries;
        }

        internal BattleInitialSnapshot Initial => _world.Initial;
        internal BattleRules Rules => Initial.Definition.Rules;
        internal BattleEffectRegistry Effects => _world.Effects;
        internal IBattleSpace Space
        {
            get;
        }
        internal BattlePhase Phase => _data.Phase;
        internal long At => _data.At;
        internal long Revision => _data.Revision;
        internal int? DecisionActorId => _data.DecisionActorId;
        internal long? DecisionToken => _data.DecisionToken;

        internal long ReadyGeneration(int actorId)
        {
            return _data.ActorsById[actorId].ReadyGeneration;
        }

        internal T Get<T>()
            where T : class, IBattleWorldComponent
        {
            return _world.Get<T>();
        }

        internal ActorViewSnapshot Actor(int actorId)
        {
            return Get<BattleActorComponent>().View(_data.ActorsById[actorId]);
        }

        internal bool TryActor(int actorId, out ActorViewSnapshot snapshot)
        {
            var found = _data.ActorsById.TryGetValue(actorId, out var actor);
            snapshot = found ? Get<BattleActorComponent>().View(actor) : null;
            return found;
        }

        internal List<ActorViewSnapshot> Actors()
        {
            var result = new List<ActorViewSnapshot>(_data.Actors.Count);
            foreach (var actor in _data.Actors)
            {
                result.Add(Get<BattleActorComponent>().View(actor));
            }

            return result;
        }

        internal BattleViewSnapshot Snapshot()
        {
            var timeline = new List<BattleTimelineItem>();
            if (Phase != BattlePhase.Ended)
            {
                foreach (var entry in _data.Timeline)
                {
                    if (Get<BattleTimelineComponent>().IsValid(this, entry))
                    {
                        timeline.Add(entry);
                    }
                }
            }

            timeline.Sort(BattleTimelineComponent.CompareEntries);
            return new BattleViewSnapshot(
                Initial.Definition,
                Phase,
                At,
                Revision,
                DecisionActorId,
                DecisionToken,
                Actors(),
                timeline,
                _data.Result,
                _data.Fault,
                _data.ActionId,
                _data.BatchId,
                _data.EventSequence,
                _data.DecisionSequence,
                _data.CreationSequence
            );
        }

        internal BattleStep Step(BattleEventBatch batch = null)
        {
            return new BattleStep(Snapshot(), batch);
        }
    }

    /// <summary>仅在当前执行栈使用；组件不能保存此上下文，外部效果处理器也不能取得它。</summary>
    internal sealed class BattleExecutionContext : BattleReadContext
    {
        internal BattleExecutionContext(
            BattleWorld world,
            BattleWorldData data,
            IBattleSpace queries
        ) : base(
            world,
            data,
            queries
        )
        {
            Data = data;
        }

        internal BattleWorldData Data
        {
            get;
        }

        internal BattleEvent Event(BattleEventPayload payload)
        {
            Data.EventSequence = checked(Data.EventSequence + 1);
            return new BattleEvent(Data.EventSequence, payload);
        }

        internal BattleEventBatch Publish(long? actionId, List<BattleEvent> events)
        {
            Data.BatchId = checked(Data.BatchId + 1);
            return new BattleEventBatch(Data.BatchId, actionId, At, events);
        }
    }
}
