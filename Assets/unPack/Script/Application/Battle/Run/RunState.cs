using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>
    /// 一次 Run 的同步协调器。内容、遗物和初态冻结；战斗事实由真实 BattleRuntime 独占。
    /// 与 Party 共用门禁完成 prepare/adopt，通知只在双方已接纳后发送。
    /// </summary>
    public sealed class RunState
    {
        /// <summary>首次处理每个命令的完整回执；拒绝也保留，重放不重复通知或应用。</summary>
        private readonly Dictionary<string, RunGrowthResult> growthResults =
            new Dictionary<string, RunGrowthResult>(StringComparer.Ordinal);
        /// <summary>本 Run 成功打开过的尝试会话；放弃和胜利后仍不得重用。</summary>
        private readonly HashSet<long> usedSessions = new HashSet<long>();
        /// <summary>当前已接纳的持久状态；候选准备完成前不替换。</summary>
        private RunSnapshot snapshot;
        /// <summary>唯一当前尝试；胜利或放弃后清空，重试以新对象替换。</summary>
        private RunEncounter encounter;
        /// <summary>当前遭遇门禁；失败后继续冻结成长，直到重试或显式放弃。</summary>
        private RunEncounterPhase phase;
        /// <summary>本 Run 已分配的凭证流水号，只在成功绑定后推进。</summary>
        private long nextCredential;

        /// <summary>整个 Run 固定的内容目录。</summary>
        public RunContentCatalog Catalog
        {
            get;
        }
        /// <summary>共享资源和原子门禁的 Party；新 Run 应显式配套新建。</summary>
        public PartyState Party
        {
            get;
        }
        /// <summary>状态接纳并释放共同门禁后同步通知；订阅者允许立即开启下一场。</summary>
        public event Action Changed;

        /// <summary>创建无遗物的新 Run，并确认目录每场均能映射当前完整 Party 的基础模板。</summary>
        public RunState(string runId, ulong seed, RunContentCatalog catalog, PartyState party)
        {
            RunFrozen.RequireId(runId, nameof(runId));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Party = party ?? throw new ArgumentNullException(nameof(party));
            lock (Party.SyncRoot)
            {
                var roster = Party.ReadSnapshot();
                foreach (var definition in catalog.Encounters)
                {
                    ValidateRoster(definition, roster);
                }

                snapshot = new RunSnapshot(runId, seed, catalog.ContentId, 0, 0,
                    Array.Empty<RunRelicInstance>(), Array.Empty<RunEncounterCompletion>());
            }
        }

        /// <summary>在与 Party 共用的门禁内读取当前不可变 Run 快照。</summary>
        public RunSnapshot ReadSnapshot()
        {
            lock (Party.SyncRoot)
            {
                return snapshot;
            }
        }

        /// <summary>读取当前生命周期；只有 None 允许新成长和首次入场。</summary>
        public RunEncounterPhase EncounterPhase
        {
            get
            {
                lock (Party.SyncRoot)
                {
                    return phase;
                }
            }
        }

        /// <summary>读取当前尝试凭证，未入场、胜利或放弃后为空。</summary>
        public RunEncounter CurrentEncounter
        {
            get
            {
                lock (Party.SyncRoot)
                {
                    return encounter;
                }
            }
        }

        /// <summary>先查命令历史；相同输入返回同一结果对象，不因当前场次或修订重复应用。</summary>
        public RunGrowthResult ApplyGrowth(RunGrowthCommand command)
        {
            if (command == null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            RunGrowthResult result;
            lock (Party.SyncRoot)
            {
                if (growthResults.TryGetValue(command.CommandId, out var previous))
                {
                    return previous.Command.HasSameInput(command)
                        ? previous
                        : GrowthResult(false, "CommandInputMismatch", command);
                }

                result = PrepareAndApplyGrowth(command);
                growthResults.Add(command.CommandId, result);
            }

            if (result.Accepted)
            {
                Changed?.Invoke();
            }

            return result;
        }

        /// <summary>显式会话 ID 必须在本 Run 内唯一；失败准备不会绑定 Party 或占用该编号。</summary>
        public RunEncounterReply BeginEncounter(
            long sessionId, string encounterId, IBattleSpace space, BattleEffectRegistry effects = null)
        {
            return BeginEncounterCore(sessionId, encounterId, null, space, effects);
        }

        /// <summary>以同目录定义捕获现场部署和开局；只替换本场初态，不修改 Run 冻结目录。</summary>
        public RunEncounterReply BeginEncounter(
            long sessionId, string encounterId, BattleInitialSnapshot deployment,
            IBattleSpace space, BattleEffectRegistry effects = null)
        {
            if (deployment == null)
            {
                return EntryRejected("DeploymentRequired");
            }

            return BeginEncounterCore(sessionId, encounterId, deployment, space, effects);
        }

        /// <summary>统一校验生命周期和来源；现场输入只能沿用目录中的基础定义及持久身份映射。</summary>
        private RunEncounterReply BeginEncounterCore(
            long sessionId, string encounterId, BattleInitialSnapshot deployment,
            IBattleSpace space, BattleEffectRegistry effects)
        {
            RunEncounterReply reply;
            lock (Party.SyncRoot)
            {
                if (phase != RunEncounterPhase.None)
                {
                    return EntryRejected("EncounterAlreadyOpen");
                }

                if (sessionId <= 0 || usedSessions.Contains(sessionId))
                {
                    return EntryRejected("InvalidOrReusedSession");
                }

                if (encounterId == null || !Catalog.TryGetEncounter(encounterId, out var definition))
                {
                    return EntryRejected("UnknownEncounter");
                }

                if (deployment != null && !ReferenceEquals(deployment.Definition, definition.Initial.Definition))
                {
                    return EntryRejected("ForeignEncounterDefinition");
                }

                try
                {
                    if (deployment != null)
                    {
                        definition = new RunEncounterDefinition(encounterId, deployment, definition.PartyBindings);
                    }

                    var capture = Capture(definition, space, effects);
                    reply = Open(capture, sessionId);
                }
                catch (Exception exception) when (IsPreparationFailure(exception))
                {
                    return EntryRejected("PreparationFailed:" + exception.Message);
                }
            }

            if (reply.Accepted)
            {
                Changed?.Invoke();
            }

            return reply;
        }

        /// <summary>败局只改变重试资格，不写 Party 资源、Run 修订或进度。</summary>
        public RunChangeResult ReportFailure(RunEncounter expectedEncounter, BattleResult result)
        {
            RunChangeResult reply;
            lock (Party.SyncRoot)
            {
                var reason = ValidateEncounter(expectedEncounter, RunEncounterPhase.Active);
                if (reason.Length != 0)
                {
                    return ChangeRejected(reason);
                }

                if (result == null || result.Outcome != BattleOutcome.Defeat
                    || !ReferenceEquals(result, expectedEncounter.Runtime.ReadSnapshot().Result))
                {
                    return ChangeRejected("CurrentDefeatRequired");
                }

                phase = RunEncounterPhase.Retryable;
                reply = ChangeAccepted();
            }

            Changed?.Invoke();
            return reply;
        }

        /// <summary>验证失败资格后以新会话重建 Runtime，复用冻结初态、内容、来源和随机根输入。</summary>
        public RunEncounterReply Retry(RunEncounter failedEncounter, long newSessionId)
        {
            RunEncounterReply reply;
            lock (Party.SyncRoot)
            {
                var reason = ValidateEncounter(failedEncounter, RunEncounterPhase.Retryable);
                if (reason.Length != 0)
                {
                    return EntryRejected(reason);
                }

                if (newSessionId <= 0 || usedSessions.Contains(newSessionId))
                {
                    return EntryRejected("InvalidOrReusedSession");
                }

                try
                {
                    reply = Open(failedEncounter.Capture, newSessionId, failedEncounter);
                }
                catch (Exception exception) when (IsPreparationFailure(exception))
                {
                    return EntryRejected("PreparationFailed:" + exception.Message);
                }
            }

            if (reply.Accepted)
            {
                Changed?.Invoke();
            }

            return reply;
        }

        /// <summary>按当前凭证显式废弃进行中或待重试遭遇；不恢复资源，随后允许成长和重新捕获。</summary>
        public RunChangeResult Abandon(RunEncounter expectedEncounter)
        {
            RunChangeResult reply;
            lock (Party.SyncRoot)
            {
                if (expectedEncounter == null || !ReferenceEquals(encounter, expectedEncounter)
                    || !ReferenceEquals(expectedEncounter.Owner, this) || phase == RunEncounterPhase.None)
                {
                    return ChangeRejected("StaleEncounter");
                }

                var next = new RunSnapshot(snapshot.RunId, snapshot.Seed, snapshot.ContentId,
                    checked(snapshot.Revision + 1), snapshot.EncounterOrdinal,
                    snapshot.Relics, snapshot.CompletedEncounters);
                if (Party.IsBound(expectedEncounter.SessionId, expectedEncounter.PartyRevision, expectedEncounter.Credential))
                {
                    Party.CancelBattle(expectedEncounter.SessionId);
                }

                snapshot = next;
                encounter = null;
                phase = RunEncounterPhase.None;
                reply = ChangeAccepted();
            }

            Changed?.Invoke();
            return reply;
        }

        /// <summary>只接受当前 Runtime 的终局结果；准备期间不修改任一持久状态或消费凭证。</summary>
        public RunVictoryPreparation PrepareVictory(RunEncounter expectedEncounter, BattleResult result)
        {
            lock (Party.SyncRoot)
            {
                var reason = ValidateEncounter(expectedEncounter, RunEncounterPhase.Active);
                if (reason.Length != 0)
                {
                    return PreparationRejected(expectedEncounter, reason);
                }

                if (result == null || result.Outcome != BattleOutcome.Victory
                    || !ReferenceEquals(result, expectedEncounter.Runtime.ReadSnapshot().Result))
                {
                    return PreparationRejected(expectedEncounter, "CurrentVictoryRequired");
                }

                try
                {
                    var finalLimits = new Dictionary<int, PartyResourceLimit>();
                    foreach (var actor in result.Actors)
                    {
                        finalLimits.Add(actor.ActorId, new PartyResourceLimit(actor.Attributes.MaxHp, actor.Attributes.MaxEp));
                    }

                    reason = Party.PrepareRunVictory(expectedEncounter.SessionId, expectedEncounter.PartyRevision,
                        expectedEncounter.Credential, result, expectedEncounter.Capture.Bindings,
                        expectedEncounter.Capture.PersistentLimits, finalLimits, out var partyChange);
                    if (reason.Length != 0)
                    {
                        return PreparationRejected(expectedEncounter, reason);
                    }

                    var completions = new List<RunEncounterCompletion>(snapshot.CompletedEncounters)
                    {
                        new RunEncounterCompletion(expectedEncounter)
                    };
                    var next = new RunSnapshot(snapshot.RunId, snapshot.Seed, snapshot.ContentId,
                        checked(snapshot.Revision + 1), checked(snapshot.EncounterOrdinal + 1), snapshot.Relics, completions);
                    return new RunVictoryPreparation(this, expectedEncounter, "", next, partyChange, result);
                }
                catch (Exception exception) when (IsPreparationFailure(exception))
                {
                    return PreparationRejected(expectedEncounter, "PreparationFailed:" + exception.Message);
                }
            }
        }

        /// <summary>在双方共用门禁内复核候选；完成全部可失败工作后只交换引用，再通知观察者。</summary>
        public RunChangeResult AdoptVictory(RunVictoryPreparation preparation)
        {
            RunChangeResult reply;
            lock (Party.SyncRoot)
            {
                if (preparation == null || !preparation.Accepted || !ReferenceEquals(preparation.Owner, this))
                {
                    return ChangeRejected(string.IsNullOrEmpty(preparation?.Reason)
                        ? "InvalidPreparation" : preparation.Reason);
                }

                var reason = ValidateEncounter(preparation.Encounter, RunEncounterPhase.Active);
                if (reason.Length != 0)
                {
                    return ChangeRejected(reason);
                }

                if (!Party.CanAdopt(preparation.PartyChange)
                    || !ReferenceEquals(preparation.Result, preparation.Encounter.Runtime.ReadSnapshot().Result))
                {
                    return ChangeRejected("StalePreparation");
                }

                reply = new RunChangeResult(true, "", preparation.Run, preparation.Party);
                Party.AdoptPrepared(preparation.PartyChange);
                snapshot = preparation.Run;
                encounter = null;
                phase = RunEncounterPhase.None;
            }

            Changed?.Invoke();
            return reply;
        }

        /// <summary>立即准备并接纳真实胜利；需要分阶段交接时使用 PrepareVictory 和 AdoptVictory。</summary>
        public RunChangeResult ApplyVictory(RunEncounter expectedEncounter, BattleResult result)
        {
            return AdoptVictory(PrepareVictory(expectedEncounter, result));
        }

        /// <summary>共同门禁内校验成长、计算持续上限并准备双方候选，成功后一起接纳。</summary>
        private RunGrowthResult PrepareAndApplyGrowth(RunGrowthCommand command)
        {
            if (phase != RunEncounterPhase.None)
            {
                return GrowthResult(false, "EncounterOrRetryOpen", command);
            }

            if (command.ExpectedRunRevision != snapshot.Revision)
            {
                return GrowthResult(false, "StaleRunRevision", command);
            }

            if (command.ExpectedPartyRevision != Party.ReadSnapshot().Revision)
            {
                return GrowthResult(false, "StalePartyRevision", command);
            }

            if (!Enum.IsDefined(typeof(RunGrowthKind), command.Kind))
            {
                return GrowthResult(false, "InvalidGrowthKind", command);
            }

            var relics = new List<RunRelicInstance>(snapshot.Relics);
            var index = relics.FindIndex(value => value.InstanceId == command.RelicInstanceId);
            if (command.Kind == RunGrowthKind.GrantRelic)
            {
                if (index >= 0)
                {
                    return GrowthResult(false, "RelicInstanceExists", command);
                }

                if (!Catalog.TryGetRelic(command.RelicId, out var definition) || !definition.HasLevel(command.Level))
                {
                    return GrowthResult(false, "UnknownRelicOrLevel", command);
                }

                relics.Add(new RunRelicInstance(command.RelicInstanceId, command.PersistentActorId, definition, command.Level));
            }
            else
            {
                if (index < 0 || relics[index].PersistentActorId != command.PersistentActorId
                    || relics[index].Definition.RelicId != command.RelicId)
                {
                    return GrowthResult(false, "UnknownRelicInstance", command);
                }

                var previous = relics[index];
                if (command.Kind == RunGrowthKind.RemoveRelic)
                {
                    relics.RemoveAt(index);
                }
                else
                {
                    if (command.Level <= previous.Level || !previous.Definition.HasLevel(command.Level))
                    {
                        return GrowthResult(false, "InvalidUpgradeLevel", command);
                    }

                    relics[index] = new RunRelicInstance(previous.InstanceId,
                        previous.PersistentActorId, previous.Definition, command.Level);
                }
            }

            relics.Sort((left, right) => StringComparer.Ordinal.Compare(left.Source.Key, right.Source.Key));
            try
            {
                var limits = PersistentLimits(relics, Party.ReadSnapshot());
                var reason = Party.PrepareGrowth(command.ExpectedPartyRevision, limits, out var partyChange);
                if (reason.Length != 0)
                {
                    return GrowthResult(false, reason, command);
                }

                var next = new RunSnapshot(snapshot.RunId, snapshot.Seed, snapshot.ContentId,
                    checked(snapshot.Revision + 1), snapshot.EncounterOrdinal, relics, snapshot.CompletedEncounters);
                var result = new RunGrowthResult(true, "", command, next, partyChange.Next);
                Party.AdoptPrepared(partyChange);
                snapshot = next;
                return result;
            }
            catch (Exception exception) when (IsPreparationFailure(exception))
            {
                return GrowthResult(false, "PreparationFailed:" + exception.Message, command);
            }
        }

        /// <summary>首次入场冻结 Party 资源并装配一次 Run 来源；几何和效果端口随输入包复用。</summary>
        private RunEncounterCapture Capture(
            RunEncounterDefinition definition, IBattleSpace space, BattleEffectRegistry effects)
        {
            var party = Party.ReadSnapshot();
            ValidateRoster(definition, party);
            var bindings = new Dictionary<int, string>();
            var contributions = new List<BattleActorContribution>(definition.Initial.Definition.Features.Contributions);
            var handles = new HashSet<(int ActorId, string SourceHandle)>();
            foreach (var contribution in contributions)
            {
                if (contribution.Source.Kind == BattleSourceKind.Relic
                    || !handles.Add((contribution.ActorId, contribution.SourceHandle)))
                {
                    throw new ArgumentException("遭遇模板不能预装 Run 遗物或重复来源");
                }
            }

            foreach (var binding in definition.PartyBindings)
            {
                bindings.Add(binding.ActorId, binding.PersistentActorId);
                foreach (var relic in snapshot.Relics)
                {
                    if (relic.PersistentActorId == binding.PersistentActorId)
                    {
                        var contribution = relic.Assemble(binding.ActorId);
                        if (!handles.Add((contribution.ActorId, contribution.SourceHandle)))
                        {
                            throw new ArgumentException("Run 来源重复");
                        }

                        contributions.Add(contribution);
                    }
                }
            }

            var template = definition.Initial;
            var features = new BattleFeatureSet(template.Definition.Features.Buffs,
                contributions, snapshot.Seed, snapshot.EncounterOrdinal, definition.EncounterId);
            var battle = new BattleDefinition(template.Definition.Actors, template.Definition.Version,
                template.Definition.Rules, template.Definition.Abilities, template.Definition.Statuses, features);
            var limits = PersistentLimits(snapshot.Relics, party);
            var initial = new List<ActorInitialState>();
            foreach (var actor in template.Actors)
            {
                if (bindings.TryGetValue(actor.ActorId, out var persistentId))
                {
                    var resource = party.GetActor(persistentId);
                    var limit = limits[persistentId];
                    initial.Add(new ActorInitialState(actor.ActorId, actor.Position,
                        Math.Min(resource.Hp, limit.MaxHp), Math.Min(resource.Ep, limit.MaxEp), actor.ReadyAt, actor.Facing));
                }
                else
                {
                    initial.Add(actor);
                }
            }

            return new RunEncounterCapture
            {
                Catalog = Catalog,
                Definition = definition,
                Run = snapshot,
                Party = party,
                Initial = new BattleInitialSnapshot(battle, initial, template.Opening,
                    template.LeaderActorId, template.At, template.SnapshotId),
                Bindings = new ReadOnlyDictionary<int, string>(bindings),
                PersistentLimits = new ReadOnlyDictionary<string, PartyResourceLimit>(limits),
                Space = space ?? throw new ArgumentNullException(nameof(space)),
                Effects = (effects ?? new BattleEffectRegistry()).Freeze()
            };
        }

        /// <summary>先建立真实 Runtime，再复核外部空间调用可能造成的重入，最后绑定本次凭证。</summary>
        private RunEncounterReply Open(
            RunEncounterCapture capture, long sessionId, RunEncounter previousEncounter = null)
        {
            var runtime = BattleRuntime.Create(capture.Initial, capture.Space, capture.Effects);
            if (!ReferenceEquals(snapshot, capture.Run) || usedSessions.Contains(sessionId)
                || !ReferenceEquals(encounter, previousEncounter)
                || phase != (previousEncounter == null ? RunEncounterPhase.None : RunEncounterPhase.Retryable))
            {
                return EntryRejected("EntryChangedDuringPreparation");
            }

            var credentialOrdinal = checked(nextCredential + 1);
            var credential = snapshot.RunId.Length.ToString(CultureInfo.InvariantCulture) + ":" + snapshot.RunId
                + ":" + credentialOrdinal.ToString(CultureInfo.InvariantCulture);
            var opened = new RunEncounter(this, capture, sessionId, credential, runtime);
            var binding = Party.BindRunBattle(sessionId, capture.Party.Revision, credential,
                previousEncounter?.SessionId, previousEncounter?.Credential ?? "");
            if (!binding.Accepted)
            {
                return EntryRejected(binding.Reason);
            }

            usedSessions.Add(sessionId);
            nextCredential = credentialOrdinal;
            encounter = opened;
            phase = RunEncounterPhase.Active;
            return new RunEncounterReply(true, encounter: opened);
        }

        /// <summary>按精确尝试对象、生命周期、双方修订和一次凭证校验所有权。</summary>
        private string ValidateEncounter(RunEncounter expected, RunEncounterPhase expectedPhase)
        {
            if (expected == null || !ReferenceEquals(expected.Owner, this) || !ReferenceEquals(encounter, expected))
            {
                return "StaleEncounter";
            }

            if (phase != expectedPhase)
            {
                return "InvalidEncounterPhase";
            }

            if (!ReferenceEquals(snapshot, expected.Capture.Run) || expected.RunRevision != snapshot.Revision
                || expected.EncounterOrdinal != snapshot.EncounterOrdinal || expected.ContentId != Catalog.ContentId)
            {
                return "StaleRunRevision";
            }

            return Party.IsBound(expected.SessionId, expected.PartyRevision, expected.Credential)
                ? "" : "StalePartyRevisionOrBinding";
        }

        /// <summary>将遗物映射到 Party 基础编号，统一调用属性 API 计算移除临时来源后的上限。</summary>
        private static Dictionary<string, PartyResourceLimit> PersistentLimits(
            IEnumerable<RunRelicInstance> relics, PartySnapshot party)
        {
            var contributions = new List<BattleActorContribution>();
            var actorIds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var actor in party.Actors)
            {
                actorIds.Add(actor.PersistentActorId, actor.ActorId);
            }

            foreach (var relic in relics)
            {
                if (!actorIds.TryGetValue(relic.PersistentActorId, out var actorId))
                {
                    throw new ArgumentException("遗物持有者不在 Party 中");
                }

                contributions.Add(relic.Assemble(actorId));
            }

            var limits = new Dictionary<string, PartyResourceLimit>(StringComparer.Ordinal);
            foreach (var actor in party.Actors)
            {
                var values = BattleFeatureAttributes.Calculate(actor.Definition, contributions);
                limits.Add(actor.PersistentActorId, new PartyResourceLimit(values.MaxHp, values.MaxEp));
            }

            return limits;
        }

        /// <summary>确认每个遭遇恰好包含完整 Party 且基础属性相同，避免把遗物加成烘焙进模板。</summary>
        private static void ValidateRoster(RunEncounterDefinition encounter, PartySnapshot party)
        {
            if (encounter.PartyBindings.Count != party.Actors.Count)
            {
                throw new ArgumentException("遭遇必须恰好包含完整 Party");
            }

            foreach (var binding in encounter.PartyBindings)
            {
                var basis = party.GetActor(binding.PersistentActorId).Definition;
                var actor = RunEncounterDefinition.FindActor(encounter.Initial.Definition, binding.ActorId);
                if (actor == null || actor.MaxHp != basis.MaxHp || actor.MaxEp != basis.MaxEp
                    || actor.Attack != basis.Attack || actor.MagicAttack != basis.MagicAttack
                    || actor.Defense != basis.Defense || actor.MagicDefense != basis.MagicDefense
                    || actor.Speed != basis.Speed || actor.MovementBudget != basis.MovementBudget
                    || actor.AttackRange != basis.AttackRange)
                {
                    throw new ArgumentException("遭遇队员必须保留同一冻结基础属性");
                }
            }
        }

        /// <summary>将可预期的输入与候选准备错误转为拒绝回执，其他程序错误继续暴露。</summary>
        private static bool IsPreparationFailure(Exception exception)
        {
            return exception is ArgumentException || exception is InvalidOperationException
                || exception is OverflowException || exception is KeyNotFoundException
                || exception is BattlePreparationException;
        }

        /// <summary>保留首次处理命令时的双方快照，供幂等重放返回。</summary>
        private RunGrowthResult GrowthResult(bool accepted, string reason, RunGrowthCommand command)
        {
            return new RunGrowthResult(accepted, reason, command, snapshot, Party.ReadSnapshot());
        }

        /// <summary>拒绝生命周期操作并返回未改变的双方持久快照。</summary>
        private RunChangeResult ChangeRejected(string reason)
        {
            return new RunChangeResult(false, reason, snapshot, Party.ReadSnapshot());
        }

        /// <summary>捕获操作已完成时的双方快照，避免通知重入改变本次回执。</summary>
        private RunChangeResult ChangeAccepted()
        {
            return new RunChangeResult(true, "", snapshot, Party.ReadSnapshot());
        }

        /// <summary>返回无待接纳候选的拒绝结果，不消费遭遇凭证。</summary>
        private RunVictoryPreparation PreparationRejected(RunEncounter expected, string reason)
        {
            return new RunVictoryPreparation(this, expected, reason);
        }

        /// <summary>返回无 Runtime 凭证的入场拒绝回执。</summary>
        private static RunEncounterReply EntryRejected(string reason)
        {
            return new RunEncounterReply(false, reason);
        }
    }
}
