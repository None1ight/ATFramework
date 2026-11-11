using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>将冻结基础模板关联到持久角色身份，允许每场重新映射 ActorId。</summary>
    public sealed class PartyActorIdentity
    {
        /// <summary>跨遭遇保持稳定的队员身份，与每场 ActorId 分离。</summary>
        public string PersistentActorId
        {
            get;
        }
        /// <summary>该队员的冻结基础模板，永久加成以独立来源参与计算。</summary>
        public ActorDefinition Definition
        {
            get;
        }

        /// <summary>显式关联持久身份与基础模板，拒绝空身份和空定义。</summary>
        public PartyActorIdentity(string persistentActorId, ActorDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(persistentActorId))
            {
                throw new ArgumentException("必须提供持久角色身份", nameof(persistentActorId));
            }

            PersistentActorId = persistentActorId;
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }
    }

    /// <summary>探索和跨战斗保存的资源快照；显示对象只能读取它。</summary>
    public sealed class PartyActorSnapshot
    {
        /// <summary>Party 构造时保存的冻结基础定义。</summary>
        public ActorDefinition Definition
        {
            get;
        }
        /// <summary>Party 基础模板编号；Run 的每场编号通过显式映射取得。</summary>
        public int ActorId => Definition.ActorId;
        /// <summary>持久队员身份，遗物归属与新资源入口使用此身份。</summary>
        public string PersistentActorId
        {
            get;
        }
        /// <summary>当前持久生命；持续上限增加时保持原值。</summary>
        public int Hp
        {
            get;
        }
        /// <summary>当前持久能量；不会因成长自动补充。</summary>
        public int Ep
        {
            get;
        }
        /// <summary>上次接纳的持续生命上限，包含 Run 永久贡献。</summary>
        public int MaxHp
        {
            get;
        }
        /// <summary>上次接纳的持续能量上限，包含 Run 永久贡献。</summary>
        public int MaxEp
        {
            get;
        }
        /// <summary>当前持久生命是否大于零，零生命不会因上限变化复活。</summary>
        public bool IsAlive => Hp > 0;

        /// <summary>兼容旧 Party：用基础编号文本作身份，并采用基础资源上限。</summary>
        internal PartyActorSnapshot(ActorDefinition definition, int hp, int ep)
            : this(definition, definition.ActorId.ToString(CultureInfo.InvariantCulture), hp, ep,
                definition.MaxHp, definition.MaxEp)
        {
        }

        /// <summary>由已校验候选创建资源和持续上限的完整不可变快照。</summary>
        internal PartyActorSnapshot(
            ActorDefinition definition, string persistentActorId, int hp, int ep, int maxHp, int maxEp)
        {
            Definition = definition;
            PersistentActorId = persistentActorId;
            Hp = hp;
            Ep = ep;
            MaxHp = maxHp;
            MaxEp = maxEp;
        }
    }

    /// <summary>整支队伍同一修订的资源快照；构造时复制角色列表。</summary>
    public sealed class PartySnapshot
    {
        /// <summary>任何成功资源发布或 Run 成长交接后递增的修订。</summary>
        public long Revision
        {
            get;
        }
        /// <summary>按基础编号排序的不可变队员资源。</summary>
        public IReadOnlyList<PartyActorSnapshot> Actors
        {
            get;
        }

        /// <summary>复制完整队伍候选，避免外部列表继续改变已发布状态。</summary>
        internal PartySnapshot(long revision, IEnumerable<PartyActorSnapshot> actors)
        {
            Revision = revision;
            Actors = new ReadOnlyCollection<PartyActorSnapshot>(new List<PartyActorSnapshot>(actors));
        }

        /// <summary>按旧 API 的基础模板编号查找，缺失时抛出异常。</summary>
        public PartyActorSnapshot GetActor(int actorId)
        {
            foreach (var actor in Actors)
            {
                if (actor.ActorId == actorId)
                {
                    return actor;
                }
            }

            throw new KeyNotFoundException("Party actor " + actorId);
        }

        /// <summary>按持久身份查找，供跨场映射和 Run 资源入口使用。</summary>
        public PartyActorSnapshot GetActor(string persistentActorId)
        {
            foreach (var actor in Actors)
            {
                if (actor.PersistentActorId == persistentActorId)
                {
                    return actor;
                }
            }

            throw new KeyNotFoundException("Party actor " + persistentActorId);
        }
    }

    /// <summary>Party 操作回执；拒绝时保持资源、修订与绑定不变。</summary>
    public sealed class PartyChangeResult
    {
        /// <summary>本次显式变更或绑定是否被接纳。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>拒绝原因代码；成功时为空字符串。</summary>
        public string Reason
        {
            get;
        }

        /// <summary>由 Party 统一创建成功或拒绝回执。</summary>
        internal PartyChangeResult(bool accepted, string reason = "")
        {
            Accepted = accepted;
            Reason = reason ?? "";
        }
    }

    /// <summary>已计算的持续或战斗最终资源上限，只承担范围校验，不计算属性。</summary>
    internal sealed class PartyResourceLimit
    {
        /// <summary>严格大于零的生命上限。</summary>
        internal int MaxHp
        {
            get;
        }
        /// <summary>大于等于零的能量上限。</summary>
        internal int MaxEp
        {
            get;
        }

        /// <summary>拒绝不合法上限，让候选准备在任何持久写入前失败。</summary>
        internal PartyResourceLimit(int maxHp, int maxEp)
        {
            if (maxHp <= 0 || maxEp < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), "资源上限非法");
            }

            MaxHp = maxHp;
            MaxEp = maxEp;
        }

        /// <summary>验证资源同时落在零到各自有效上限的闭区间。</summary>
        internal bool Contains(int hp, int ep)
        {
            return hp >= 0 && hp <= MaxHp && ep >= 0 && ep <= MaxEp;
        }
    }

    /// <summary>共同门禁内准备的完整 Party 候选；校验完成后仅交换已分配对象。</summary>
    internal sealed class PartyPreparedChange
    {
        /// <summary>候选所属 Party，接纳前按引用身份核对。</summary>
        internal PartyState Owner;
        /// <summary>准备时的当前快照，任何资源发布都会使本候选过期。</summary>
        internal PartySnapshot Expected;
        /// <summary>准备完成的新资源快照，包含递增后的 PartyRevision。</summary>
        internal PartySnapshot Next;
        /// <summary>准备时绑定的会话，接纳前必须保持相同。</summary>
        internal long? ExpectedSessionId;
        /// <summary>准备时绑定的一次凭证，防止同修订下替换会话。</summary>
        internal string ExpectedCredential;
        /// <summary>已消费胜利会话的候选集合，接纳时与资源一起交换。</summary>
        internal HashSet<long> Victories;
        /// <summary>已消费结果对象的候选集合，防止同结果更换会话后再应用。</summary>
        internal HashSet<BattleResult> Results;
    }

    /// <summary>
    /// 只持有队员的持久 HP/EP。战斗过程仍由 BattleRuntime 独占；仅显式胜利交接能写回。
    /// 定义在构造时冻结，重置不重新读取配置，倒地队员的零 HP 不会被自动复活。
    /// </summary>
    public sealed class PartyState
    {
        /// <summary>以旧 API 基础编号索引冻结模板，构造后只读。</summary>
        private readonly Dictionary<int, ActorDefinition> definitions = new Dictionary<int, ActorDefinition>();
        /// <summary>已接纳的胜利会话；旧 Reset 同样保留消费历史。</summary>
        private HashSet<long> appliedVictories = new HashSet<long>();
        /// <summary>已交接的结果对象，阻止更换会话包装同一终局结果。</summary>
        private HashSet<BattleResult> appliedResults = new HashSet<BattleResult>();
        /// <summary>当前已接纳的资源和持续上限快照。</summary>
        private PartySnapshot snapshot;
        /// <summary>唯一有权回写的当前战斗会话；资源变更后清除。</summary>
        private long? battleSessionId;
        /// <summary>当前战斗绑定时捕获的 Party 修订。</summary>
        private long battleRevision;
        /// <summary>Run 的一次交接凭证；空字符串表示旧 API 绑定。</summary>
        private string battleCredential = "";

        /// <summary>Run 与 Party 共用的同步门禁，避免候选接纳被其他资源发布穿插。</summary>
        internal object SyncRoot
        {
            get;
        } = new object();

        /// <summary>兼容旧构造：捕获全部玩家基础模板，初始资源取基础满值。</summary>
        public PartyState(BattleDefinition frozenDefinition)
        {
            if (frozenDefinition == null)
            {
                throw new ArgumentNullException(nameof(frozenDefinition));
            }

            var roster = new List<PartyActorSnapshot>();
            var actorIds = new HashSet<int>();
            foreach (var actor in frozenDefinition.Actors)
            {
                if (actor == null || actor.ActorId <= 0 || !actorIds.Add(actor.ActorId))
                {
                    throw new ArgumentException("队伍定义含空角色、非法编号或重复编号", nameof(frozenDefinition));
                }

                if (actor.Team != BattleTeam.Player)
                {
                    continue;
                }

                if (actor.MaxHp <= 0 || actor.MaxEp < 0)
                {
                    throw new ArgumentException("队员资源上限不合法: " + actor.ActorId, nameof(frozenDefinition));
                }

                definitions.Add(actor.ActorId, actor);
                roster.Add(new PartyActorSnapshot(actor, actor.MaxHp, actor.MaxEp));
            }
            if (roster.Count == 0)
            {
                throw new ArgumentException("缺少玩家队员", nameof(frozenDefinition));
            }

            roster.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            snapshot = new PartySnapshot(0, roster);
        }

        /// <summary>以显式持久身份构造 Run 队伍，要求身份与基础编号各自唯一。</summary>
        private PartyState(IEnumerable<PartyActorIdentity> identities)
        {
            var roster = new List<PartyActorSnapshot>();
            var persistentIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var identity in identities)
            {
                var actor = identity?.Definition;
                if (actor == null || actor.ActorId <= 0 || actor.Team != BattleTeam.Player
                    || definitions.ContainsKey(actor.ActorId) || !persistentIds.Add(identity.PersistentActorId)
                    || actor.MaxHp <= 0 || actor.MaxEp < 0)
                {
                    throw new ArgumentException("队伍角色、持久身份或资源上限非法", nameof(identities));
                }

                definitions.Add(actor.ActorId, actor);
                roster.Add(new PartyActorSnapshot(actor, identity.PersistentActorId,
                    actor.MaxHp, actor.MaxEp, actor.MaxHp, actor.MaxEp));
            }

            if (roster.Count == 0)
            {
                throw new ArgumentException("缺少玩家队员", nameof(identities));
            }

            roster.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            snapshot = new PartySnapshot(0, roster);
        }

        /// <summary>创建带持久身份的新队伍；工厂保留旧构造器传空时的调用兼容性。</summary>
        public static PartyState Create(IEnumerable<PartyActorIdentity> identities)
        {
            return new PartyState(identities ?? throw new ArgumentNullException(nameof(identities)));
        }

        /// <summary>在共同门禁内读取当前不可变资源快照。</summary>
        public PartySnapshot ReadSnapshot()
        {
            lock (SyncRoot)
            {
                return snapshot;
            }
        }

        /// <summary>
        /// 可信应用协调器在 Begin/Retry 成功后登记所捕获的队伍修订；只有该会话能够交接胜利。
        /// 这是本地资源生命周期约定，不验证不可信网络结果的来源。
        /// </summary>
        public PartyChangeResult BindBattle(long sessionId, long expectedPartyRevision)
        {
            lock (SyncRoot)
            {
                var result = BindBattleCore(sessionId, expectedPartyRevision);
                if (result.Accepted)
                {
                    battleCredential = "";
                }

                return result;
            }
        }

        /// <summary>Run 额外绑定一次凭证；旧 ApplyVictory 不能绕过双方交接。</summary>
        public PartyChangeResult BindBattle(long sessionId, long expectedPartyRevision, string credential)
        {
            lock (SyncRoot)
            {
                if (string.IsNullOrWhiteSpace(credential))
                {
                    return Reject("InvalidCredential");
                }

                return BindRunBattle(sessionId, expectedPartyRevision, credential);
            }
        }

        /// <summary>Run 首次入场要求空绑定；重试只替换精确匹配的旧会话和凭证。</summary>
        internal PartyChangeResult BindRunBattle(
            long sessionId, long expectedRevision, string credential,
            long? previousSessionId = null, string previousCredential = "")
        {
            if (previousSessionId.HasValue)
            {
                if (!IsBound(previousSessionId.Value, expectedRevision, previousCredential))
                {
                    return Reject("StaleBattle");
                }
            }
            else if (battleSessionId.HasValue)
            {
                return Reject("BattleAlreadyBound");
            }

            var result = BindBattleCore(sessionId, expectedRevision);
            if (result.Accepted)
            {
                battleCredential = credential;
            }

            return result;
        }

        /// <summary>按旧绑定规则校验会话与修订；允许覆盖绑定的兼容行为由外层入口保留。</summary>
        private PartyChangeResult BindBattleCore(long sessionId, long expectedPartyRevision)
        {
            if (sessionId <= 0)
            {
                return Reject("InvalidSession");
            }

            if (expectedPartyRevision != snapshot.Revision)
            {
                return Reject("StalePartyRevision");
            }

            if (appliedVictories.Contains(sessionId))
            {
                return Reject("VictoryAlreadyApplied");
            }

            battleSessionId = sessionId;
            battleRevision = expectedPartyRevision;
            return Accept();
        }

        /// <summary>退出或回滚入场时撤销交接资格；旧会话不能撤销新的遭遇。</summary>
        public bool CancelBattle(long expectedSessionId)
        {
            lock (SyncRoot)
            {
                return CancelBattleCore(expectedSessionId);
            }
        }

        /// <summary>仅取消精确会话的交接资格，避免旧退出回调清除新绑定。</summary>
        private bool CancelBattleCore(long expectedSessionId)
        {
            if (battleSessionId != expectedSessionId)
            {
                return false;
            }

            battleSessionId = null;
            battleCredential = "";
            return true;
        }

        /// <summary>探索资源变更的集中入口；非法输入拒绝，不把越界值静默夹到上限。</summary>
        public PartyChangeResult SetResources(int actorId, int hp, int ep)
        {
            lock (SyncRoot)
            {
                return SetResourcesCore(actorId, hp, ep);
            }
        }

        /// <summary>兼容旧探索入口：按基础上限验证，成功后发布完整队伍并废弃战斗绑定。</summary>
        private PartyChangeResult SetResourcesCore(int actorId, int hp, int ep)
        {
            if (!definitions.TryGetValue(actorId, out var definition))
            {
                return Reject("UnknownPartyActor");
            }

            if (!InRange(definition, hp, ep))
            {
                return Reject("ResourceOutOfRange");
            }

            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
            {
                changed.Add(actor.ActorId == actorId
                    ? new PartyActorSnapshot(definition, actor.PersistentActorId, hp, ep, actor.MaxHp, actor.MaxEp)
                    : actor);
            }

            Publish(changed);
            return Accept();
        }

        /// <summary>新 Run 的探索资源入口使用持续上限，仍显式验证修订和输入范围。</summary>
        public PartyChangeResult SetResources(string persistentActorId, int hp, int ep, long expectedPartyRevision)
        {
            lock (SyncRoot)
            {
                if (snapshot.Revision != expectedPartyRevision)
                {
                    return Reject("StalePartyRevision");
                }

                var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
                var found = false;
                foreach (var actor in snapshot.Actors)
                {
                    if (actor.PersistentActorId != persistentActorId)
                    {
                        changed.Add(actor);
                        continue;
                    }

                    if (hp < 0 || hp > actor.MaxHp || ep < 0 || ep > actor.MaxEp)
                    {
                        return Reject("ResourceOutOfRange");
                    }

                    found = true;
                    changed.Add(new PartyActorSnapshot(actor.Definition, actor.PersistentActorId,
                        hp, ep, actor.MaxHp, actor.MaxEp));
                }

                if (!found)
                {
                    return Reject("UnknownPartyActor");
                }

                Publish(changed);
                return Accept();
            }
        }

        /// <summary>从本队构造时的冻结定义恢复；新配置应构造一个新的 PartyState。</summary>
        public void Reset()
        {
            lock (SyncRoot)
            {
                ResetCore();
            }
        }

        /// <summary>恢复基础满资源和基础上限，保留持久身份及既有胜利消费记录。</summary>
        private void ResetCore()
        {
            var restored = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
            {
                restored.Add(new PartyActorSnapshot(actor.Definition, actor.PersistentActorId,
                    actor.Definition.MaxHp, actor.Definition.MaxEp, actor.Definition.MaxHp, actor.Definition.MaxEp));
            }

            Publish(restored);
            // 同一场结果即使在重置后再次到达也不能重新应用。
        }

        /// <summary>保留遭遇站位/时序和敌方初态，只以队伍快照填入玩家 HP/EP；此操作不写回队伍。</summary>
        public BattleInitialSnapshot CaptureInitial(BattleInitialSnapshot encounter)
        {
            lock (SyncRoot)
            {
                return CaptureInitialCore(encounter);
            }
        }

        /// <summary>兼容旧场景：按相同基础编号覆盖玩家资源，要求不超过遭遇基础上限。</summary>
        private BattleInitialSnapshot CaptureInitialCore(BattleInitialSnapshot encounter)
        {
            if (encounter?.Definition == null)
            {
                throw new ArgumentNullException(nameof(encounter));
            }

            var initial = new List<ActorInitialState>(encounter.Actors.Count);
            var seen = new HashSet<int>();
            foreach (var actor in encounter.Actors)
            {
                if (actor == null || !seen.Add(actor.ActorId))
                {
                    throw new ArgumentException("遭遇初态含空角色或重复编号", nameof(encounter));
                }

                ActorDefinition definition = null;
                foreach (var candidate in encounter.Definition.Actors)
                {
                    if (candidate.ActorId == actor.ActorId)
                    {
                        definition = candidate;
                        break;
                    }
                }

                if (definition == null)
                {
                    throw new ArgumentException("遭遇初态含未知角色", nameof(encounter));
                }

                if (definition.Team == BattleTeam.Player)
                {
                    if (!definitions.ContainsKey(actor.ActorId))
                    {
                        throw new ArgumentException("遭遇含未知队员", nameof(encounter));
                    }

                    var resource = snapshot.GetActor(actor.ActorId);
                    if (!InRange(definition, resource.Hp, resource.Ep))
                    {
                        throw new ArgumentException("队员资源超出遭遇定义", nameof(encounter));
                    }

                    initial.Add(new ActorInitialState(actor.ActorId, actor.Position,
                        resource.Hp, resource.Ep, actor.ReadyAt, actor.Facing));
                }
                else
                {
                    initial.Add(actor);
                }
            }

            foreach (var actorId in definitions.Keys)
            {
                if (!seen.Contains(actorId))
                {
                    throw new ArgumentException("遭遇缺少队员: " + actorId, nameof(encounter));
                }
            }

            return new BattleInitialSnapshot(encounter.Definition, initial, encounter.Opening, encounter.LeaderActorId,
                encounter.At, encounter.SnapshotId);
        }

        /// <summary>完整校验后一次发布；失败结果、重复会话、未知/重复角色或越界资源均不写入任何队员。</summary>
        public PartyChangeResult ApplyVictory(long sessionId, BattleResult result)
        {
            lock (SyncRoot)
            {
                if (battleCredential.Length != 0)
                {
                    return Reject("RunHandoffRequired");
                }

                return ApplyVictoryCore(sessionId, result);
            }
        }

        /// <summary>兼容旧胜利路径：完整校验角色与基础上限后一次写回，再记录消费。</summary>
        private PartyChangeResult ApplyVictoryCore(long sessionId, BattleResult result)
        {
            if (sessionId <= 0)
            {
                return Reject("InvalidSession");
            }

            if (appliedVictories.Contains(sessionId))
            {
                return Reject("VictoryAlreadyApplied");
            }

            if (!battleSessionId.HasValue)
            {
                return Reject("BattleNotBound");
            }

            if (battleSessionId.Value != sessionId || battleRevision != snapshot.Revision)
            {
                return Reject("StaleBattle");
            }

            if (result == null || result.Outcome != BattleOutcome.Victory)
            {
                return Reject("VictoryRequired");
            }

            if (appliedResults.Contains(result))
            {
                return Reject("ResultAlreadyApplied");
            }

            var seen = new HashSet<int>();
            var updates = new Dictionary<int, PartyActorSnapshot>();
            foreach (var actor in result.Actors)
            {
                if (actor?.Definition == null || actor.ActorId <= 0 || !seen.Add(actor.ActorId) ||
                    !Enum.IsDefined(typeof(BattleTeam), actor.Team) || actor.Definition.MaxHp <= 0 || actor.Definition.MaxEp < 0)
                {
                    return Reject("InvalidResultActor");
                }

                if (!InRange(actor.Definition, actor.Hp, actor.Ep))
                {
                    return Reject("ResourceOutOfRange");
                }

                // 对手属于本次遭遇；Party 不把第一场敌方编号保存为永久名单。
                if (actor.Team == BattleTeam.Player)
                {
                    if (!definitions.TryGetValue(actor.ActorId, out var definition))
                    {
                        return Reject("UnknownPartyActor");
                    }

                    if (!InRange(definition, actor.Hp, actor.Ep))
                    {
                        return Reject("ResourceOutOfRange");
                    }

                    var previous = snapshot.GetActor(actor.ActorId);
                    updates.Add(actor.ActorId, new PartyActorSnapshot(definition, previous.PersistentActorId,
                        actor.Hp, actor.Ep, definition.MaxHp, definition.MaxEp));
                }
            }
            if (updates.Count != definitions.Count)
            {
                return Reject("MissingPartyActor");
            }

            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
            {
                changed.Add(updates[actor.ActorId]);
            }

            Publish(changed);
            appliedVictories.Add(sessionId);
            appliedResults.Add(result);
            return Accept();
        }

        /// <summary>共同门禁内确认会话、当前修订和一次凭证仍全部匹配。</summary>
        internal bool IsBound(long sessionId, long revision, string credential)
        {
            return battleSessionId == sessionId && battleRevision == revision
                && snapshot.Revision == revision && battleCredential == credential;
        }

        /// <summary>成长只降低超额资源；上限上升保持当前资源，零 HP 始终仍为零。</summary>
        internal string PrepareGrowth(
            long expectedRevision, IReadOnlyDictionary<string, PartyResourceLimit> limits,
            out PartyPreparedChange prepared)
        {
            prepared = null;
            if (snapshot.Revision != expectedRevision)
            {
                return "StalePartyRevision";
            }

            if (battleSessionId.HasValue)
            {
                return "BattleAlreadyBound";
            }

            if (limits.Count != snapshot.Actors.Count)
            {
                return "InvalidPartyLimits";
            }

            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
            {
                if (!limits.TryGetValue(actor.PersistentActorId, out var limit))
                {
                    return "InvalidPartyLimits";
                }

                changed.Add(new PartyActorSnapshot(actor.Definition, actor.PersistentActorId,
                    Math.Min(actor.Hp, limit.MaxHp), Math.Min(actor.Ep, limit.MaxEp), limit.MaxHp, limit.MaxEp));
            }

            prepared = Prepare(changed);
            return "";
        }

        /// <summary>先验证最终战斗上限，再夹到持续上限；所有角色通过后才创建待接纳资源。</summary>
        internal string PrepareRunVictory(
            long sessionId, long expectedRevision, string credential, BattleResult result,
            IReadOnlyDictionary<int, string> bindings,
            IReadOnlyDictionary<string, PartyResourceLimit> persistentLimits,
            IReadOnlyDictionary<int, PartyResourceLimit> finalLimits,
            out PartyPreparedChange prepared)
        {
            prepared = null;
            if (!IsBound(sessionId, expectedRevision, credential))
            {
                return "StaleBattle";
            }

            if (result == null || result.Outcome != BattleOutcome.Victory)
            {
                return "VictoryRequired";
            }

            if (appliedVictories.Contains(sessionId) || appliedResults.Contains(result))
            {
                return "VictoryAlreadyApplied";
            }

            var seen = new HashSet<int>();
            var updates = new Dictionary<string, ActorViewSnapshot>(StringComparer.Ordinal);
            foreach (var actor in result.Actors)
            {
                if (actor?.Definition == null || actor.ActorId <= 0 || !seen.Add(actor.ActorId)
                    || !Enum.IsDefined(typeof(BattleTeam), actor.Team))
                {
                    return "InvalidResultActor";
                }

                if (!finalLimits.TryGetValue(actor.ActorId, out var finalLimit)
                    || !finalLimit.Contains(actor.Hp, actor.Ep))
                {
                    return "ResourceOutOfRange";
                }

                if (actor.Team == BattleTeam.Player)
                {
                    if (!bindings.TryGetValue(actor.ActorId, out var persistentActorId)
                        || updates.ContainsKey(persistentActorId))
                    {
                        return "UnknownPartyActor";
                    }

                    updates.Add(persistentActorId, actor);
                }
            }

            if (updates.Count != snapshot.Actors.Count || persistentLimits.Count != snapshot.Actors.Count)
            {
                return "MissingPartyActor";
            }

            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
            {
                if (!updates.TryGetValue(actor.PersistentActorId, out var final)
                    || !persistentLimits.TryGetValue(actor.PersistentActorId, out var limit))
                {
                    return "MissingPartyActor";
                }

                changed.Add(new PartyActorSnapshot(actor.Definition, actor.PersistentActorId,
                    Math.Min(final.Hp, limit.MaxHp), Math.Min(final.Ep, limit.MaxEp), limit.MaxHp, limit.MaxEp));
            }

            prepared = Prepare(changed, sessionId, result);
            return "";
        }

        /// <summary>复核候选所有权、快照引用和绑定；本方法必须在共同门禁内调用。</summary>
        internal bool CanAdopt(PartyPreparedChange prepared)
        {
            return prepared != null && ReferenceEquals(prepared.Owner, this)
                && ReferenceEquals(prepared.Expected, snapshot)
                && prepared.ExpectedSessionId == battleSessionId
                && prepared.ExpectedCredential == battleCredential;
        }

        /// <summary>调用方已完成全部校验后交换候选引用并清除绑定，此处不调用外部端口。</summary>
        internal void AdoptPrepared(PartyPreparedChange prepared)
        {
            snapshot = prepared.Next;
            appliedVictories = prepared.Victories;
            appliedResults = prepared.Results;
            battleSessionId = null;
            battleCredential = "";
        }

        /// <summary>提前分配完整新快照和消费集合，溢出或校验失败时不改变当前对象。</summary>
        private PartyPreparedChange Prepare(
            IEnumerable<PartyActorSnapshot> actors, long? victorySession = null, BattleResult result = null)
        {
            var victories = new HashSet<long>(appliedVictories);
            var results = new HashSet<BattleResult>(appliedResults);
            if (victorySession.HasValue)
            {
                victories.Add(victorySession.Value);
                results.Add(result);
            }

            return new PartyPreparedChange
            {
                Owner = this,
                Expected = snapshot,
                Next = new PartySnapshot(checked(snapshot.Revision + 1), actors),
                ExpectedSessionId = battleSessionId,
                ExpectedCredential = battleCredential,
                Victories = victories,
                Results = results
            };
        }

        /// <summary>发布单独的显式资源变更，同时使原战斗交接资格失效。</summary>
        private void Publish(IEnumerable<PartyActorSnapshot> actors)
        {
            snapshot = new PartySnapshot(checked(snapshot.Revision + 1), actors);
            battleSessionId = null;
            battleCredential = "";
        }

        /// <summary>旧 API 按冻结基础上限验证闭区间，保持既有调用语义。</summary>
        private static bool InRange(ActorDefinition definition, int hp, int ep)
        {
            return hp >= 0 && hp <= definition.MaxHp && ep >= 0 && ep <= definition.MaxEp;
        }

        /// <summary>创建无拒绝原因的成功回执。</summary>
        private static PartyChangeResult Accept()
        {
            return new PartyChangeResult(true);
        }

        /// <summary>创建保留明确原因代码的拒绝回执。</summary>
        private static PartyChangeResult Reject(string reason)
        {
            return new PartyChangeResult(false, reason);
        }
    }
}
