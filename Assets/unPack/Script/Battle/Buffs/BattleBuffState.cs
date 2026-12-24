using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>单次 Buff 申请的实际结果，成功类型与局部申请拒绝分别记录。</summary>
    public enum BattleBuffApplyKind
    {
        /// <summary>成功创建未替换旧实例的新实例。</summary>
        Applied,

        /// <summary>向已有实例追加至少一层，并刷新公共到期时间。</summary>
        Stacked,

        /// <summary>未追加层，只刷新已有实例的公共到期时间。</summary>
        Refreshed,

        /// <summary>成功创建新实例，并移除了同来源或互斥组内的旧实例。</summary>
        Replaced,

        /// <summary>目标命中免疫标签，申请未改变实例集合。</summary>
        Immune,

        /// <summary>互斥组内已有更高优先级实例，申请未改变实例集合。</summary>
        ExclusiveRejected,

        /// <summary>申请后的实例、层、修饰或反应绑定容量超限，保留所有旧实例。</summary>
        CapacityRejected
    }

    /// <summary>一层不可变来源快照；刷新和层数上限不会覆盖既有层。</summary>
    public sealed class BattleBuffLayerSnapshot
    {
        /// <summary>本层施加时的绝对 AT，刷新不会改写。</summary>
        public long AppliedAt
        {
            get;
        }

        /// <summary>捕获来源属性时的来源修订号，用于追踪本层数值出处。</summary>
        public long SourceRevision
        {
            get;
        }

        /// <summary>本层施加时冻结的来源属性，供快照模式周期效果读取。</summary>
        public BattleAttributeValues SourceAttributes
        {
            get;
        }

        /// <summary>保存施加坐标和非空来源属性快照；属性值不可变，可跨 Fork 共享。</summary>
        public BattleBuffLayerSnapshot(long appliedAt, long sourceRevision, BattleAttributeValues sourceAttributes)
        {
            AppliedAt = appliedAt;
            SourceRevision = sourceRevision;
            SourceAttributes = sourceAttributes ?? throw new ArgumentNullException(nameof(sourceAttributes));
        }
    }

    /// <summary>对外发布的 Buff 实例视图，所有层共享到期与下跳，不暴露可写次数。</summary>
    public sealed class BattleBuffSnapshot
    {
        /// <summary>本场分配的实例标识，区分独立实例与 Replace 后的新实例。</summary>
        public long InstanceId
        {
            get;
        }

        /// <summary>实例所引用的冻结 Buff 定义标识。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>承担数值来源及击杀归属的角色标识；环境等无角色来源可以为空。</summary>
        public int? SourceActorId
        {
            get;
        }

        /// <summary>持有本实例及其贡献的目标角色标识。</summary>
        public int TargetActorId
        {
            get;
        }

        /// <summary>同目标、同定义合并实例时使用的结构化来源身份。</summary>
        public BattleSourceIdentity Source
        {
            get;
        }

        /// <summary>本 Buff 实例自己的贡献和反应绑定句柄，不是施加方的来源句柄。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>到期排程的代数，刷新递增后旧代数排程失效。</summary>
        public long ExpiryGeneration
        {
            get;
        }

        /// <summary>本实例首次创建的绝对 AT，刷新不重置。</summary>
        public long AppliedAt
        {
            get;
        }

        /// <summary>全部层共享的绝对到期 AT；无时间到期点时为空。</summary>
        public long? ExpiresAt
        {
            get;
        }

        /// <summary>全部层共享的下一跳绝对 AT；无后续周期时为空。</summary>
        public long? NextTickAt
        {
            get;
        }

        /// <summary>实例剩余的周期执行次数，一次合法跳动只减一次。</summary>
        public int RemainingTicks
        {
            get;
        }

        /// <summary>轨道 B（信号驱动）剩余持续信号次数；非信号模式为空。</summary>
        public long? RemainingSignalDuration
        {
            get;
        }

        /// <summary>轨道 B（信号驱动）距离下一次周期触发的剩余信号次数；非信号周期为空。</summary>
        public long? RemainingSignalTickInterval
        {
            get;
        }

        /// <summary>事件持续方式剩余的规则准入预算；负一表示不限制。</summary>
        public int RemainingUses
        {
            get;
        }

        /// <summary>按创建顺序复制的只读层列表，层对象及其属性快照保持不可变共享。</summary>
        public IReadOnlyList<BattleBuffLayerSnapshot> Layers
        {
            get;
        }

        /// <summary>从当前候选实例复制对外视图，隔离可变次数及层列表的后续更新。</summary>
        internal BattleBuffSnapshot(BattleBuffInstanceState state)
        {
            InstanceId = state.InstanceId;
            BuffId = state.Definition.BuffId;
            SourceActorId = state.SourceActorId;
            TargetActorId = state.TargetActorId;
            Source = state.Source;
            SourceHandle = state.SourceHandle;
            ExpiryGeneration = state.ExpiryGeneration;
            AppliedAt = state.AppliedAt;
            ExpiresAt = state.ExpiresAt;
            NextTickAt = state.NextTickAt;
            RemainingTicks = state.RemainingTicks;
            RemainingSignalDuration = state.RemainingSignalDuration;
            RemainingSignalTickInterval = state.RemainingSignalTickInterval;
            RemainingUses = state.RemainingUses;
            Layers = Frozen.Copy(state.Layers);
        }
    }

    /// <summary>
    /// 单个候选中的可变 Buff 实例，由特性运行时维护生命周期和共享周期进度。
    /// 来源合并身份、数值角色、实例贡献句柄与施加方释放句柄分别保存。
    /// </summary>
    internal sealed class BattleBuffInstanceState
    {
        /// <summary>由当前战斗实例序列分配的唯一实例标识。</summary>
        internal long InstanceId;

        /// <summary>入场冻结的共享定义，运行时只读。</summary>
        internal BattleBuffDefinition Definition;

        /// <summary>数值及击杀归属的来源角色标识，无角色来源时为空。</summary>
        internal int? SourceActorId;

        /// <summary>持有本实例的目标角色标识，生命周期清理按该角色处理。</summary>
        internal int TargetActorId;

        /// <summary>同目标、同定义实例合并时比较的不可变来源身份。</summary>
        internal BattleSourceIdentity Source;

        /// <summary>由本实例标识生成的贡献及反应绑定句柄，移除实例时用于清理。</summary>
        internal string SourceHandle;

        /// <summary>施加方的来源句柄，显式释放时据此匹配来源持有型实例。</summary>
        internal string ApplicationSourceHandle;

        /// <summary>创建实例的技能标识，供周期效果上下文保留施加出处。</summary>
        internal string AbilityId;

        /// <summary>实例创建的绝对 AT，刷新不改写。</summary>
        internal long AppliedAt;

        /// <summary>所有层共享的绝对到期 AT，无时间到期点时为空。</summary>
        internal long? ExpiresAt;

        /// <summary>每次施加或刷新递增的到期代数，用于丢弃迟到的旧排程。</summary>
        internal long ExpiryGeneration;

        /// <summary>实例下一次合法周期的绝对 AT，由周期执行器推进。</summary>
        internal long? NextTickAt;

        /// <summary>合法周期每执行一次递减的剩余跳数，刷新及追加层不补回。</summary>
        internal int RemainingTicks;

        /// <summary>轨道 B（信号驱动）剩余持续信号次数，收到匹配信号递减；刷新重置。</summary>
        internal long? RemainingSignalDuration;

        /// <summary>轨道 B（信号驱动）距离下一次周期跳的剩余信号次数，归零时触发周期并重置。</summary>
        internal long? RemainingSignalTickInterval;

        /// <summary>任一所属规则准入时消费的实例预算，负一表示无次数限制。</summary>
        internal int RemainingUses;

        /// <summary>按创建顺序保存的不可变层快照，可变列表归本候选实例所有。</summary>
        internal readonly List<BattleBuffLayerSnapshot> Layers = new List<BattleBuffLayerSnapshot>();

        /// <summary>复制全部可变进度与层列表，冻结定义、身份和层快照继续共享。</summary>
        internal BattleBuffInstanceState Copy()
        {
            var copy = new BattleBuffInstanceState
            {
                InstanceId = InstanceId,
                Definition = Definition,
                SourceActorId = SourceActorId,
                TargetActorId = TargetActorId,
                Source = Source,
                SourceHandle = SourceHandle,
                ApplicationSourceHandle = ApplicationSourceHandle,
                AbilityId = AbilityId,
                AppliedAt = AppliedAt,
                ExpiresAt = ExpiresAt,
                ExpiryGeneration = ExpiryGeneration,
                NextTickAt = NextTickAt,
                RemainingTicks = RemainingTicks,
                RemainingSignalDuration = RemainingSignalDuration,
                RemainingSignalTickInterval = RemainingSignalTickInterval,
                RemainingUses = RemainingUses
            };
            copy.Layers.AddRange(Layers);
            return copy;
        }
    }

    /// <summary>单个来源安装的可变反应绑定，次数和冷却归当前候选独立所有。</summary>
    internal sealed class BattleReactionBindingState
    {
        /// <summary>由战斗绑定序列分配的标识，用于稳定排序和根工作内执行标记。</summary>
        internal long BindingId;

        /// <summary>持有反应规则并决定阵营与自身目标的角色标识。</summary>
        internal int OwnerActorId;

        /// <summary>安装本绑定的贡献或 Buff 实例句柄，用于显式来源清理。</summary>
        internal string SourceHandle;

        /// <summary>所属 Buff 实例标识；永久贡献安装的绑定为空。</summary>
        internal long? BuffInstanceId;

        /// <summary>入场冻结的反应定义，准入和执行时只读共享。</summary>
        internal BattleReactionRule Rule;

        /// <summary>剩余准入次数，准入时递减；负一表示无限，零禁止后续准入。</summary>
        internal int RemainingCharges;

        /// <summary>下一次允许准入的绝对 AT，准入成功后按规则冷却时长更新。</summary>
        internal long ReadyAt;

        /// <summary>轨道 B（信号驱动）剩余冷却信号次数；为零表示冷却完毕。</summary>
        internal long RemainingCooldownSignals;

        /// <summary>复制次数及冷却等值状态，字符串和不可变规则引用可安全共享。</summary>
        internal BattleReactionBindingState Copy()
        {
            return (BattleReactionBindingState)MemberwiseClone();
        }
    }

    /// <summary>一次实例申请的内部结果，供上层安排排程、发布事实及记录替换清理。</summary>
    internal sealed class BattleBuffApplicationResult
    {
        /// <summary>本次申请被接纳、刷新或局部拒绝的具体原因。</summary>
        internal BattleBuffApplyKind Kind;

        /// <summary>成功时的实际实例；申请被拒绝时为空。</summary>
        internal BattleBuffInstanceState Instance;

        /// <summary>本次成功替换前捕获的旧实例视图，拒绝时不删除也不记录旧实例。</summary>
        internal readonly List<BattleBuffSnapshot> Removed = new List<BattleBuffSnapshot>();

        /// <summary>申请是否属于成功创建、叠层、刷新或替换。</summary>
        internal bool Succeeded => Kind <= BattleBuffApplyKind.Replaced;
    }

    /// <summary>角色的全部来源事实；Fork 深复制进度，定义与层快照保持不可变共享。</summary>
    internal sealed class BattleActorFeatureState
    {
        /// <summary>当前角色持有的冻结来源贡献，列表归当前候选所有。</summary>
        internal readonly List<BattleActorContribution> Contributions = new List<BattleActorContribution>();

        /// <summary>当前角色的可变 Buff 实例，Fork 时逐实例复制。</summary>
        internal readonly List<BattleBuffInstanceState> Buffs = new List<BattleBuffInstanceState>();

        /// <summary>所有存续来源的反应绑定，Fork 时复制各自次数及冷却。</summary>
        internal readonly List<BattleReactionBindingState> Bindings = new List<BattleReactionBindingState>();

        /// <summary>属性来源变更时检查溢出后递增的修订号，供缓存和层捕获追踪。</summary>
        internal long AttributeRevision;

        /// <summary>当前修订对应的不可变有效属性，由求值路径填充，来源变化时清空。</summary>
        internal BattleAttributeValues CachedAttributes;

        /// <summary>
        /// 为候选 Fork 复制角色特性状态，隔离实例、绑定与各可变列表。
        /// 冻结贡献、层属性及仍有效的属性缓存可共享，后续失效只修改各自引用。
        /// </summary>
        internal BattleActorFeatureState Copy()
        {
            var copy = new BattleActorFeatureState
            {
                AttributeRevision = AttributeRevision,
                CachedAttributes = CachedAttributes
            };
            copy.Contributions.AddRange(Contributions);
            foreach (var instance in Buffs)
            {
                copy.Buffs.Add(instance.Copy());
            }

            foreach (var binding in Bindings)
            {
                copy.Bindings.Add(binding.Copy());
            }

            return copy;
        }

        /// <summary>来源或实例变化后递增属性修订并清空缓存，修订溢出由候选边界处理。</summary>
        internal void Invalidate()
        {
            AttributeRevision = checked(AttributeRevision + 1);
            CachedAttributes = null;
        }

        /// <summary>汇总永久贡献和活动 Buff 的标签，按序号字符串排序并去重。</summary>
        internal List<string> Tags()
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var contribution in Contributions)
            {
                names.UnionWith(contribution.Tags);
            }

            foreach (var instance in Buffs)
            {
                names.UnionWith(instance.Definition.Tags);
            }

            return new List<string>(names);
        }

        /// <summary>在基础技能上合并各存续来源授予的技能，返回稳定排序的去重列表。</summary>
        internal List<string> Abilities(IReadOnlyList<string> baseline)
        {
            var names = new SortedSet<string>(baseline, StringComparer.Ordinal);
            foreach (var contribution in Contributions)
            {
                names.UnionWith(contribution.GrantedAbilities);
            }

            foreach (var instance in Buffs)
            {
                names.UnionWith(instance.Definition.GrantedAbilities);
            }

            return new List<string>(names);
        }

        /// <summary>按本场实例标识返回当前可变实例，已被移除时返回空值。</summary>
        internal BattleBuffInstanceState Find(long instanceId)
        {
            return Buffs.Find(instance => instance.InstanceId == instanceId);
        }

        /// <summary>
        /// 安装一份冻结贡献及其反应绑定，调用方须已确认目标角色和内容引用有效。
        /// 同角色句柄重复或容量超限时抛准备异常；安装完成后使有效属性缓存失效。
        /// </summary>
        internal void AddContribution(BattleActorContribution contribution, Func<long> nextBindingId)
        {
            if (Contributions.Exists(existing => existing.SourceHandle == contribution.SourceHandle))
            {
                throw new BattlePreparationException("同角色来源句柄重复: " + contribution.SourceHandle);
            }

            if (ModifierCount() + contribution.Modifiers.Count > BattleFeatureLimits.MaxModifiersPerActor
                || Bindings.Count + contribution.Reactions.Count > BattleFeatureLimits.MaxBindingsPerActor)
            {
                throw new BattlePreparationException("初始来源超过 Modifier 或反应绑定容量: " + contribution.SourceHandle);
            }

            Contributions.Add(contribution);
            AddBindings(contribution.ActorId, contribution.SourceHandle, null, contribution.Reactions, nextBindingId);
            Invalidate();
        }

        /// <summary>
        /// 在当前候选内申请实例，依次判定免疫、互斥和扣除待替换项后的容量。
        /// 局部拒绝不删除旧实例；成功后更新公共到期代数，既有实例保留原层快照和周期进度。
        /// 上层负责据结果发布事实和安装时间轴条目，算术异常由候选事务边界处理。
        /// </summary>
        /// <param name="definition">已冻结并完成引用校验的 Buff 定义。</param>
        /// <param name="targetActorId">持有本实例的目标角色标识。</param>
        /// <param name="sourceActorId">数值与击杀归属的来源角色，无角色来源时为空。</param>
        /// <param name="source">同目标、同定义实例的合并身份。</param>
        /// <param name="applicationSourceHandle">施加方释放句柄，空值时使用来源键。</param>
        /// <param name="abilityId">本次施加的技能标识，空值保存为空字符串。</param>
        /// <param name="layer">本次施加时冻结的来源层快照。</param>
        /// <param name="requestedLayers">请求层数，必须大于零。</param>
        /// <param name="at">当前候选的绝对 AT。</param>
        /// <param name="nextInstanceId">新建实例时由当前候选提供的实例编号分配器。</param>
        /// <param name="nextBindingId">安装反应绑定时由当前候选提供的绑定编号分配器。</param>
        /// <returns>申请结果、成功实例以及已被替换的旧实例视图。</returns>
        internal BattleBuffApplicationResult Apply(
            BattleBuffDefinition definition,
            int targetActorId,
            int? sourceActorId,
            BattleSourceIdentity source,
            string applicationSourceHandle,
            string abilityId,
            BattleBuffLayerSnapshot layer,
            int requestedLayers,
            long at,
            Func<long> nextInstanceId,
            Func<long> nextBindingId
        )
        {
            if (source == null || layer == null || requestedLayers <= 0)
            {
                throw new ArgumentException("Buff 申请必须包含来源、正层数及本次来源快照");
            }

            var result = new BattleBuffApplicationResult();
            var tags = Tags();
            foreach (var blocked in definition.BlockedByTags)
            {
                if (tags.Contains(blocked))
                {
                    result.Kind = BattleBuffApplyKind.Immune;
                    return result;
                }
            }

            BattleBuffInstanceState existing = null;
            if (definition.StackPolicy != BattleBuffStackPolicy.Independent)
            {
                existing = Buffs.Find(instance => instance.Definition.BuffId == definition.BuffId
                    && instance.Source.Equals(source));
            }

            var removals = new List<BattleBuffInstanceState>();
            foreach (var instance in Buffs)
            {
                if (instance == existing || definition.ExclusiveGroup.Length == 0
                    || definition.ExclusiveGroup != instance.Definition.ExclusiveGroup)
                {
                    continue;
                }

                if (instance.Definition.Priority > definition.Priority)
                {
                    result.Kind = BattleBuffApplyKind.ExclusiveRejected;
                    return result;
                }

                removals.Add(instance);
            }

            var create = existing == null || definition.StackPolicy == BattleBuffStackPolicy.Replace;
            if (existing != null && create)
            {
                removals.Add(existing);
            }

            var layersToAdd = 0;
            if (create)
            {
                layersToAdd = Math.Min(requestedLayers, definition.MaxLayers);
            }
            else if (definition.StackPolicy == BattleBuffStackPolicy.StackAndRefresh)
            {
                layersToAdd = Math.Min(requestedLayers, definition.MaxLayers - existing.Layers.Count);
            }

            var nextBuffCount = Buffs.Count - removals.Count + (create ? 1 : 0);
            var nextLayerCount = LayerCount() + layersToAdd;
            var nextModifierCount = ModifierCount() + definition.Modifiers.Count * layersToAdd;
            var nextBindingCount = Bindings.Count + (create ? definition.Reactions.Count : 0);
            foreach (var removal in removals)
            {
                nextLayerCount -= removal.Layers.Count;
                nextModifierCount -= removal.Layers.Count * removal.Definition.Modifiers.Count;
                nextBindingCount -= removal.Definition.Reactions.Count;
            }

            if (nextBuffCount > BattleFeatureLimits.MaxBuffsPerActor
                || nextLayerCount > BattleFeatureLimits.MaxLayersPerActor
                || nextModifierCount > BattleFeatureLimits.MaxModifiersPerActor
                || nextBindingCount > BattleFeatureLimits.MaxBindingsPerActor)
            {
                result.Kind = BattleBuffApplyKind.CapacityRejected;
                return result;
            }

            long? expiresAt = definition.Duration.Mode == BattleDurationMode.TimelineTicks
                ? checked(at + definition.Duration.Amount)
                : (long?)null;
            long? signalDuration = definition.Duration.Mode == BattleDurationMode.LifecycleSignal
                ? definition.Duration.Amount
                : (long?)null;
            long? firstTickAt = create && definition.TickCount > 0
                && definition.TickSchedule.Mode == BattleDurationMode.TimelineTicks
                ? checked(at + definition.TickSchedule.Amount)
                : (long?)null;
            long? firstSignalTick = create && definition.TickCount > 0
                && definition.TickSchedule.Mode == BattleDurationMode.LifecycleSignal
                ? definition.TickSchedule.Amount
                : (long?)null;
            foreach (var removal in removals)
            {
                result.Removed.Add(new BattleBuffSnapshot(removal));
                Remove(removal.InstanceId);
            }

            var instanceState = existing;
            if (create)
            {
                var instanceId = nextInstanceId();
                instanceState = new BattleBuffInstanceState
                {
                    InstanceId = instanceId,
                    Definition = definition,
                    TargetActorId = targetActorId,
                    SourceActorId = sourceActorId,
                    Source = source,
                    SourceHandle = "buff:" + instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ApplicationSourceHandle = applicationSourceHandle ?? source.Key,
                    AbilityId = abilityId ?? "",
                    AppliedAt = at,
                    RemainingTicks = definition.TickCount,
                    RemainingSignalTickInterval = firstSignalTick,
                    RemainingUses = definition.Duration.Mode == BattleDurationMode.EventUses
                        ? checked((int)definition.Duration.Amount)
                        : -1,
                    NextTickAt = firstTickAt
                };
                Buffs.Add(instanceState);
                AddBindings(targetActorId, instanceState.SourceHandle, instanceId, definition.Reactions, nextBindingId);
            }

            instanceState.ExpiresAt = expiresAt;
            instanceState.RemainingSignalDuration = signalDuration;
            instanceState.ExpiryGeneration = checked(instanceState.ExpiryGeneration + 1);
            for (var layerIndex = 0; layerIndex < layersToAdd; layerIndex++)
            {
                instanceState.Layers.Add(layer);
            }

            result.Instance = instanceState;
            if (create)
            {
                result.Kind = removals.Count > 0 ? BattleBuffApplyKind.Replaced : BattleBuffApplyKind.Applied;
            }
            else
            {
                result.Kind = layersToAdd > 0 ? BattleBuffApplyKind.Stacked : BattleBuffApplyKind.Refreshed;
            }

            Invalidate();
            return result;
        }

        /// <summary>移除指定实例及其所属反应绑定，实际发生移除时使属性缓存失效。</summary>
        internal bool Remove(long instanceId)
        {
            var removed = Buffs.RemoveAll(instance => instance.InstanceId == instanceId) > 0;
            if (removed)
            {
                Bindings.RemoveAll(binding => binding.BuffInstanceId == instanceId);
                Invalidate();
            }

            return removed;
        }

        /// <summary>
        /// 释放当前角色内指定句柄的贡献及绑定，并移除由同一施加方句柄持有的来源型实例。
        /// 普通定时或无限 Buff 不因来源释放自动删除，其他角色的实例也不在此遍历。
        /// </summary>
        internal void Release(string sourceHandle)
        {
            var removed = Contributions.RemoveAll(contribution => contribution.SourceHandle == sourceHandle) > 0;
            Bindings.RemoveAll(binding => binding.SourceHandle == sourceHandle);
            var held = Buffs.FindAll(instance => instance.ApplicationSourceHandle == sourceHandle
                && instance.Definition.Duration.Mode == BattleDurationMode.SourceHeld);
            foreach (var instance in held)
            {
                Remove(instance.InstanceId);
            }

            if (removed)
            {
                Invalidate();
            }
        }

        /// <summary>清空本角色全部贡献、实例和绑定，供死亡等清理路径使用并使属性缓存失效。</summary>
        internal void Clear()
        {
            Contributions.Clear();
            Buffs.Clear();
            Bindings.Clear();
            Invalidate();
        }

        /// <summary>累计当前角色所有活动实例的实际层数，用于申请前容量计算。</summary>
        private int LayerCount()
        {
            var total = 0;
            foreach (var instance in Buffs)
            {
                total += instance.Layers.Count;
            }

            return total;
        }

        /// <summary>累计永久贡献与逐层 Buff 展开后的修饰数，用于统一属性容量限制。</summary>
        private int ModifierCount()
        {
            var total = 0;
            foreach (var contribution in Contributions)
            {
                total += contribution.Modifiers.Count;
            }

            foreach (var instance in Buffs)
            {
                total += instance.Layers.Count * instance.Definition.Modifiers.Count;
            }

            return total;
        }

        /// <summary>
        /// 为来源的每条冻结规则安装一个独立绑定，并初始化其剩余准入次数。
        /// 调用方已完成容量检查；绑定编号只由当前候选分配，Buff 层数不重复安装绑定。
        /// </summary>
        private void AddBindings(
            int ownerActorId,
            string handle,
            long? instanceId,
            IReadOnlyList<BattleReactionRule> rules,
            Func<long> nextBindingId
        )
        {
            foreach (var rule in rules)
            {
                Bindings.Add(new BattleReactionBindingState
                {
                    BindingId = nextBindingId(),
                    OwnerActorId = ownerActorId,
                    SourceHandle = handle,
                    BuffInstanceId = instanceId,
                    Rule = rule,
                    RemainingCharges = rule.Charges
                });
            }
        }
    }
}
