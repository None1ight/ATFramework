using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ATFramework.Actors;

namespace ATFramework.Battle.Content
{
    /// <summary>将遭遇内 ActorId 关联到内容模板及表现资源，不向纯核心引入 Unity 资源对象。</summary>
    public sealed class BattleContentActorIdentity
    {
        /// <summary>Actor 表内的稳定模板 ID。</summary>
        public string TemplateId { get; }
        /// <summary>由表现层解析的资源 ID；不参与伤害或胜负计算。</summary>
        public string PresentationId { get; }

        /// <summary>捕获加载时的模板与表现身份，此后不查询生成表。</summary>
        public BattleContentActorIdentity(string templateId, string presentationId)
        {
            TemplateId = templateId;
            PresentationId = presentationId;
        }
    }

    /// <summary>
    /// 持有一次成功加载的纯 C# 内容目录；所有集合与生成对象解除可变别名。
    /// Run、开局和失败重试应保存本目录或其初态，重导表不会改变既有战斗。
    /// </summary>
    public sealed class BattleFrozenContent
    {
        /// <summary>内部冻结战斗原型，外部必须通过显式实例映射取得本场定义。</summary>
        private readonly IReadOnlyDictionary<string, ActorDefinition> _combatTemplates;
        /// <summary>通用角色冻结目录，含无战斗能力的 NPC；与本次战斗内容拥有相同内容身份。</summary>
        public ActorCatalog Actors { get; }
        /// <summary>加载时建立的遭遇初态，只由构造器写入，随整个目录一起失效。</summary>
        private readonly IReadOnlyDictionary<string, BattleInitialSnapshot> _encounters;

        /// <summary>同时绑定 schema、规范化输入、生成产物、工具及适配器的 SHA256 身份。</summary>
        public string ContentHash { get; }
        /// <summary>冻结的能力定义，供所有遭遇按稳定 ID 引用。</summary>
        public IReadOnlyList<BattleAbilityDefinition> Abilities { get; }
        /// <summary>冻结的旧 Status 定义，继续服务现有周期状态入口。</summary>
        public IReadOnlyList<BattleStatusDefinition> Statuses { get; }
        /// <summary>按序号字符串比较排序的可用遭遇 ID。</summary>
        public IReadOnlyList<string> EncounterIds { get; }
        /// <summary>本次导出的完整来源坐标，包含多态效果与条件子字段。</summary>
        public IReadOnlyList<BattleContentSource> Sources { get; }
        /// <summary>经校验的新 Buff 目录，通过 BattleFeatureSet 交给核心。</summary>
        public BattleBuffCatalog Buffs { get; }
        /// <summary>可交给 Run 适配器的遗物各等级冻结定义。</summary>
        public IReadOnlyList<BattleContentRelicLevel> Relics { get; }
        /// <summary>以遭遇 ID、ActorId 两级索引的模板及表现身份。</summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, BattleContentActorIdentity>> ActorIdentities { get; }

        /// <summary>复制目录容器并接管已冻结的核心定义；调用方必须先完成全表校验。</summary>
        internal BattleFrozenContent(
            string contentHash,
            IEnumerable<BattleAbilityDefinition> abilities,
            IEnumerable<BattleStatusDefinition> statuses,
            IDictionary<string, BattleInitialSnapshot> encounters,
            IEnumerable<BattleContentSource> sources,
            IDictionary<string, IReadOnlyDictionary<int, BattleContentActorIdentity>> identities,
            BattleBuffCatalog buffs,
            IEnumerable<BattleContentRelicLevel> relics,
            ActorCatalog actors,
            IDictionary<string, ActorDefinition> combatTemplates
        )
        {
            ContentHash = contentHash;
            Actors = actors;
            _combatTemplates = new ReadOnlyDictionary<string, ActorDefinition>(
                new Dictionary<string, ActorDefinition>(combatTemplates, StringComparer.Ordinal));
            Buffs = buffs;
            Relics = new ReadOnlyCollection<BattleContentRelicLevel>(new List<BattleContentRelicLevel>(relics));
            Abilities = new ReadOnlyCollection<BattleAbilityDefinition>(new List<BattleAbilityDefinition>(abilities));
            Statuses = new ReadOnlyCollection<BattleStatusDefinition>(new List<BattleStatusDefinition>(statuses));
            _encounters = new ReadOnlyDictionary<string, BattleInitialSnapshot>(
                new Dictionary<string, BattleInitialSnapshot>(encounters));
            var encounterIds = new List<string>(encounters.Keys);
            encounterIds.Sort(System.StringComparer.Ordinal);
            EncounterIds = new ReadOnlyCollection<string>(encounterIds);
            Sources = new ReadOnlyCollection<BattleContentSource>(new List<BattleContentSource>(sources));
            ActorIdentities = new ReadOnlyDictionary<string, IReadOnlyDictionary<int, BattleContentActorIdentity>>(
                new Dictionary<string, IReadOnlyDictionary<int, BattleContentActorIdentity>>(identities)
            );
        }

        /// <summary>
        /// 将仍存活的世界角色映射为本场战斗定义；不复制战斗运行状态，HP/Buff 继续由 BattleWorld 持有。
        /// 显式传入本场 ID 和阵营，NPC 和其他冻结目录的实例不得误入当前战斗。
        /// </summary>
        public ActorDefinition CreateBattleActor(ActorInstance actor, int battleActorId, BattleTeam team)
        {
            if (actor == null || !actor.IsSpawned || !actor.Template.HasCapability(ActorCapability.Combat))
            {
                throw new ArgumentException("只有存活且具有战斗能力的 Actor 可以进入战斗", nameof(actor));
            }

            if (!Actors.TryGet(actor.Template.Id, out var template) || !ReferenceEquals(template, actor.Template))
            {
                throw new ArgumentException("Actor 与战斗目录必须使用同一次冻结内容", nameof(actor));
            }

            if (battleActorId <= 0 || !Enum.IsDefined(typeof(BattleTeam), team))
            {
                throw new ArgumentException("本场 ActorId 必须为正数，BattleTeam 必须有效");
            }

            var combat = _combatTemplates[template.BattleTemplateId];
            var strategy = template.AiStrategy == ActorAiStrategy.StationaryFirst
                ? BattleAiStrategy.StationaryFirst
                : BattleAiStrategy.FullCandidates;
            return new ActorDefinition(
                battleActorId, template.DisplayName, team, combat.MaxHp, combat.MaxEp, combat.Attack,
                combat.MagicAttack, combat.Defense, combat.MagicDefense, combat.Speed,
                combat.MovementBudget, combat.AttackRange, radius: combat.Radius,
                aiStrategy: strategy, abilities: combat.Abilities
            );
        }

        /// <summary>
        /// 从目录中复制指定遭遇的初态容器，不重新加载表或捕获新的成长贡献。
        /// 返回值复用不可变定义，可用于首次开局及保持本场内容身份的重试。
        /// </summary>
        /// <exception cref="BattleContentLoadException">目录中不存在该遭遇。</exception>
        public BattleInitialSnapshot CreateInitial(string encounterId)
        {
            if (!_encounters.TryGetValue(encounterId, out var initial))
            {
                throw new BattleContentLoadException(new[]
                {
                    new BattleContentDiagnostic(
                        "MissingReference", new BattleContentSource("Encounter", encounterId, "id", "", "", ""),
                        "冻结目录不存在该遭遇", new[] { "Encounter/" + encounterId }
                    )
                });
            }

            return new BattleInitialSnapshot(
                initial.Definition, initial.Actors, initial.Opening, initial.LeaderActorId, initial.At, initial.SnapshotId
            );
        }

        /// <summary>按稳定记录和完整字段路径定位 Excel 来源；缺失来源时返回保留逻辑身份的空坐标。</summary>
        public BattleContentSource FindSource(string table, string recordId, string fieldPath)
        {
            foreach (var source in Sources)
            {
                if (source.Table == table && source.RecordId == recordId && source.FieldPath == fieldPath)
                {
                    return source;
                }
            }

            return new BattleContentSource(table, recordId, fieldPath, "", "", "");
        }

        /// <summary>按跨等级遗物 ID 和等级精确查询；缺失时拒绝，不能回落到其他等级。</summary>
        public BattleContentRelicLevel GetRelicLevel(string relicId, int level)
        {
            foreach (var relic in Relics)
            {
                if (relic.RelicId == relicId && relic.Level == level)
                {
                    return relic;
                }
            }

            throw new KeyNotFoundException("Relic " + relicId + "/" + level);
        }
    }
}
