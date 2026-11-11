using System;
using System.Collections.Generic;
using ATFramework.Battle.Content.Generated;

namespace ATFramework.Battle.Content
{
    /// <summary>在生成对象转换为冻结目录前聚合语义错误，并保留对应 Excel 来源。</summary>
    internal sealed partial class BattleContentValidation
    {
        /// <summary>保证逻辑 AT 转为内部速度时基后仍可用 Int64 表示。</summary>
        private const long MaximumAt = long.MaxValue / BattleRuleConstants.SpeedReference;
        /// <summary>本次导出生成的表；只在校验和冻结准备期间读取。</summary>
        private readonly Tables _tables;
        /// <summary>导出阶段记录的完整字段坐标，用于定位嵌套 Bean 和引用。</summary>
        private readonly IReadOnlyList<BattleContentSource> _sources;
        /// <summary>按发现顺序收集的错误；任何一项都会拒绝整个目录。</summary>
        private readonly List<BattleContentDiagnostic> _errors = new List<BattleContentDiagnostic>();

        /// <summary>绑定本次生成对象与来源映射，不在校验器中修改表数据。</summary>
        internal BattleContentValidation(Tables tables, IReadOnlyList<BattleContentSource> sources)
        {
            _tables = tables;
            _sources = sources;
        }

        /// <summary>检查所有基础表和新 Features，完成全部检查后统一抛出准备错误。</summary>
        internal void Validate()
        {
            foreach (var actor in _tables.TbActor.DataList)
            {
                var path = new RecordPath("Actor", actor.Id);
                Number(actor.MaxHp > 0, path, "maxHp");
                Number(actor.MaxEp >= 0, path, "maxEp");
                Number(actor.Attack >= 0, path, "attack");
                Number(actor.MagicAttack >= 0, path, "magicAttack");
                Number(actor.Defense >= 0, path, "defense");
                Number(actor.MagicDefense >= 0, path, "magicDefense");
                Number(actor.Speed > 0, path, "speed");
                Distance(actor.MovementMeters, path, "movementMeters");
                Distance(actor.AttackRangeMeters, path, "attackRangeMeters");
                Distance(actor.RadiusMeters, path, "radiusMeters");
                Number(actor.RadiusMeters > 0, path, "radiusMeters");
                Require(!string.IsNullOrWhiteSpace(actor.PresentationId), "MissingPresentation", path, "presentationId", "必须指定表现 ID");
                References(actor.Abilities, _tables.TbAbility.DataMap, path, "abilities", "Ability");
                Require(actor.Abilities.Count > 0, "InvalidAbilityGrant", path, "abilities", "角色必须显式授予能力");
            }

            foreach (var ability in _tables.TbAbility.DataList)
            {
                var path = new RecordPath("Ability", ability.Id);
                Require(Enum.IsDefined(typeof(TargetKind), ability.TargetKind), "InvalidTargetKind", path, "targetKind", "目标形状未实现");
                Number(ability.Relations > 0 && (ability.Relations & ~7) == 0, path, "relations");
                Distance(ability.RangeMeters, path, "rangeMeters");
                Distance(ability.RadiusMeters, path, "radiusMeters");
                Require(ability.TargetKind != TargetKind.GroundCircle || ability.RadiusMeters > 0,
                    "InvalidDistance", path, "radiusMeters", "地面圆形半径必须大于零米");
                At(ability.RecoveryAt, path, "recoveryAt");
                At(ability.CastAt, path, "castAt");
                Number(ability.EpCost >= 0, path, "epCost");
                Effects(ability.Effects, path, "effects", false);
            }

            foreach (var status in _tables.TbStatus.DataList)
            {
                var path = new RecordPath("Status", status.Id);
                At(status.IntervalAt, path, "intervalAt");
                Number(status.IntervalAt > 0, path, "intervalAt");
                Number(status.TickCount > 0, path, "tickCount");
                Number(status.MaxStacks > 0, path, "maxStacks");
                Number(status.TickCount <= 0 || status.IntervalAt <= MaximumAt / status.TickCount, path, "tickCount");
                Effects(status.Effects, path, "effects", true);
            }

            foreach (var spawn in _tables.TbSpawn.DataList)
            {
                var path = new RecordPath("Spawn", spawn.Id);
                Reference(spawn.TemplateId, _tables.TbActor.DataMap, path, "templateId", "Actor");
                Number(spawn.ActorId > 0, path, "actorId");
                Require(Enum.IsDefined(typeof(Team), spawn.Team), "InvalidTeam", path, "team", "未知阵营");
                Require(Enum.IsDefined(typeof(AiStrategy), spawn.AiStrategy), "InvalidAiStrategy", path, "aiStrategy", "未知 AI 策略");
                Coordinate(spawn.XMeters, path, "xMeters");
                Coordinate(spawn.ZMeters, path, "zMeters");
                Coordinate(spawn.FacingX, path, "facingX");
                Coordinate(spawn.FacingZ, path, "facingZ");
                Number(spawn.FacingX != 0 || spawn.FacingZ != 0, path, "facingX");
                Number(spawn.ReadyAt >= -1 && spawn.ReadyAt <= MaximumAt, path, "readyAt");
                var actor = _tables.TbActor.GetOrDefault(spawn.TemplateId);
                if (actor != null)
                {
                    Number(spawn.Hp >= 0 && spawn.Hp <= actor.MaxHp, path, "hp");
                    Number(spawn.Ep >= 0 && spawn.Ep <= actor.MaxEp, path, "ep");
                }
            }

            foreach (var rule in _tables.TbBattleRules.DataList)
            {
                var path = new RecordPath("BattleRules", rule.Id);
                At(rule.InitialReadyBase, path, "initialReadyBase");
                At(rule.AttackRecovery, path, "attackRecovery");
                At(rule.DefendRecovery, path, "defendRecovery");
                At(rule.WaitRecovery, path, "waitRecovery");
                At(rule.FireballCast, path, "fireballCast");
                At(rule.FireballRecovery, path, "fireballRecovery");
                Number(rule.FireballEp >= 0, path, "fireballEp");
                Distance(rule.FireballRangeMeters, path, "fireballRangeMeters");
                Distance(rule.FireballRadiusMeters, path, "fireballRadiusMeters");
                Distance(rule.MovementAtPerMeter, path, "movementAtPerMeter");
                Number(rule.FireballBaseDamage >= 0, path, "fireballBaseDamage");
                Number(rule.FireballMagicNumerator >= 0, path, "fireballMagicNumerator");
                Number(rule.FireballMagicDenominator > 0, path, "fireballMagicDenominator");
                Number(rule.DefenseDamageDivisor > 0, path, "defenseDamageDivisor");
                Require(rule.FeatureProfile == "legacy-v1" || rule.FeatureProfile == "buff-v1",
                    "UnsupportedRuntimeProfile", path, "featureProfile", "仅支持 legacy-v1 和 buff-v1");
                Require(rule.MaxWaves == 0, "UnsupportedRuntimeBudget", path, "maxWaves", "当前运行时尚未接入该预算");
                Require(rule.MaxWorkItems == 0, "UnsupportedRuntimeBudget", path, "maxWorkItems", "当前运行时尚未接入该预算");
                Require(rule.MaxReactionDepth == 0 || rule.MaxReactionDepth == BattleFeatureLimits.MaxReactionDepth,
                    "UnsupportedRuntimeBudget", path, "maxReactionDepth", "只能使用核心固定预算或 0 表示采用固定预算");
            }

            foreach (var encounter in _tables.TbEncounter.DataList)
            {
                var path = new RecordPath("Encounter", encounter.Id);
                Reference(encounter.RulesId, _tables.TbBattleRules.DataMap, path, "rulesId", "BattleRules");
                References(encounter.Spawns, _tables.TbSpawn.DataMap, path, "spawns", "Spawn");
                Require(Enum.IsDefined(typeof(Opening), encounter.Opening), "InvalidOpening", path, "opening", "未知开局策略");
                At(encounter.At, path, "at");
                Number(encounter.RunSeed >= 0, path, "runSeed");
                Number(encounter.EncounterOrdinal >= 0, path, "encounterOrdinal");
                var actorIds = new HashSet<int>();
                var teams = new HashSet<Team>();
                foreach (var spawnId in encounter.Spawns)
                {
                    var spawn = _tables.TbSpawn.GetOrDefault(spawnId);
                    if (spawn == null)
                    {
                        continue;
                    }

                    Require(actorIds.Add(spawn.ActorId), "DuplicateActorId", new RecordPath("Spawn", spawnId),
                        "actorId", "同遭遇的 ActorId 必须唯一");
                    teams.Add(spawn.Team);
                    Require(spawn.ReadyAt == -1 || spawn.ReadyAt >= encounter.At,
                        "InvalidAt", new RecordPath("Spawn", spawnId), "readyAt", "绝对就绪 AT 不能早于遭遇 AT");
                    Require(encounter.Opening != Opening.FixedFixture || spawn.ReadyAt >= 0,
                        "MissingReadyAt", new RecordPath("Spawn", spawnId), "readyAt", "固定局面必须指定绝对就绪 AT");
                    var actor = _tables.TbActor.GetOrDefault(spawn.TemplateId);
                    var rule = _tables.TbBattleRules.GetOrDefault(encounter.RulesId);
                    if (actor != null && rule != null)
                    {
                        var movementAt = Math.Ceiling(actor.MovementMeters * rule.MovementAtPerMeter);
                        Require(Finite(movementAt) && movementAt < MaximumAt, "InvalidAt", new RecordPath("Actor", actor.Id),
                            "movementMeters", "移动预算与 AT 每米的组合溢出");
                    }
                }

                Require(teams.Contains(Team.Player) && teams.Contains(Team.Enemy), "MissingTeam", path, "spawns", "必须包含双方角色");
                Require(actorIds.Contains(encounter.LeaderActorId), "MissingLeader", path, "leaderActorId", "领队必须出场");
            }

            ValidateFeatures();
            if (_errors.Count > 0)
            {
                throw new BattleContentLoadException(_errors);
            }
        }

        /// <summary>逐项验证多态效果的数值和引用，并拒绝旧 Status 周期尚不支持的再施加行为。</summary>
        private void Effects(IReadOnlyList<Effect> effects, RecordPath path, string field, bool statusTick)
        {
            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                var prefix = field + "[" + index + "]";
                switch (effect)
                {
                    case PhysicalDamage physical:
                        Number(physical.Amount >= 0, path, prefix + ".amount");
                        Number(physical.Numerator >= 0, path, prefix + ".numerator");
                        Number(physical.Denominator > 0, path, prefix + ".denominator");
                        break;
                    case MagicDamage magic:
                        Number(magic.Amount >= 0, path, prefix + ".amount");
                        Number(magic.Numerator >= 0, path, prefix + ".numerator");
                        Number(magic.Denominator > 0, path, prefix + ".denominator");
                        break;
                    case DirectDamage direct:
                        Number(direct.Amount >= 0, path, prefix + ".amount");
                        break;
                    case Heal heal:
                        Number(heal.Amount >= 0, path, prefix + ".amount");
                        break;
                    case Defend unused:
                        break;
                    case ApplyStatus status:
                        Reference(status.StatusId, _tables.TbStatus.DataMap, path, prefix + ".statusId", "Status");
                        Number(status.Stacks > 0, path, prefix + ".stacks");
                        Require(!statusTick, "UnsupportedEffectKind", path, prefix + ".$type", "旧 Status 周期不得再施加 Status");
                        break;
                    case ApplyBuff buff:
                        Reference(buff.BuffId, _tables.TbBuff.DataMap, path, prefix + ".buffId", "Buff");
                        Number(buff.Stacks > 0 && buff.Stacks <= BattleFeatureLimits.MaxLayersPerBuff, path, prefix + ".stacks");
                        Require(!statusTick, "UnsupportedEffectKind", path, prefix + ".$type", "旧 Status 周期不支持施加新 Buff");
                        break;
                    case RemoveBuff remove:
                        if (!string.IsNullOrEmpty(remove.BuffId))
                        {
                            Reference(remove.BuffId, _tables.TbBuff.DataMap, path, prefix + ".buffId", "Buff");
                        }

                        Require(!string.IsNullOrEmpty(remove.BuffId) || !string.IsNullOrEmpty(remove.RequiredTag)
                            || !string.IsNullOrEmpty(remove.SourceKey), "InvalidBuffSelector", path, prefix,
                            "移除 Buff 必须声明 buffId、requiredTag 或 sourceKey，所有非空条件共同匹配");
                        break;
                    case UnsupportedEffect unsupported:
                        Require(false, "UnsupportedEffectKind", path, prefix + ".$type", "核心未实现的效果：" + unsupported.Feature);
                        break;
                    default:
                        Require(false, "UnknownBean", path, prefix + ".$type", "未知 Effect Bean");
                        break;
                }
            }
        }

        /// <summary>检查引用列表的目标存在且不重复，为每一项保存独立的字段下标。</summary>
        private void References<T>(
            IReadOnlyList<string> references, IDictionary<string, T> values, RecordPath path, string field, string target)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < references.Count; index++)
            {
                var child = field + "[" + index + "]";
                Reference(references[index], values, path, child, target);
                Require(seen.Add(references[index]), "DuplicateReference", path, child, "引用列表不得重复");
            }
        }

        /// <summary>检查单个稳定 ID，并在缺失时提供从使用处到目标表的引用链。</summary>
        private void Reference<T>(string id, IDictionary<string, T> values, RecordPath path, string field, string target)
        {
            if (id == null || !values.ContainsKey(id))
            {
                _errors.Add(Diagnostic("MissingReference", path, field, "引用不存在：" + target + "/" + id,
                    new[] { path.Table + "/" + path.Id + "/" + field, target + "/" + id }));
            }
        }

        /// <summary>验证非负逻辑 AT 及内部时基换算的安全范围。</summary>
        private void At(long value, RecordPath path, string field)
        {
            Require(value >= 0 && value <= MaximumAt, "InvalidAt", path, field, "逻辑 AT 必须非负且按速度折算不溢出");
        }

        /// <summary>验证非负米制距离，同时检查毫米坐标换算不会溢出。</summary>
        private void Distance(double value, RecordPath path, string field)
        {
            Require(Finite(value) && value >= 0 && value * BattleRuleConstants.MillimetresPerMetre < long.MaxValue,
                "InvalidDistance", path, field, "米制距离必须有限、非负且毫米坐标不溢出");
        }

        /// <summary>验证可正可负的有限米制坐标及其毫米范围。</summary>
        private void Coordinate(double value, RecordPath path, string field)
        {
            Require(Finite(value) && Math.Abs(value) * BattleRuleConstants.MillimetresPerMetre < long.MaxValue,
                "InvalidCoordinate", path, field, "米制坐标必须有限且毫米坐标不溢出");
        }

        /// <summary>拒绝浮点 NaN 与正负无穷进入空间或规则定义。</summary>
        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>以统一错误码记录字段数值超出语义范围的情况。</summary>
        private void Number(bool valid, RecordPath path, string field)
        {
            Require(valid, "InvalidValue", path, field, "数值超出该字段的有效范围");
        }

        /// <summary>聚合一项准备错误，不在遇到首个无效记录时中断其他表的校验。</summary>
        private void Require(bool valid, string code, RecordPath path, string field, string message)
        {
            if (!valid)
            {
                _errors.Add(Diagnostic(code, path, field, message));
            }
        }

        /// <summary>将领域准备阶段返回的错误定位到触发它的内容记录。</summary>
        internal BattleContentLoadException Failure(string code, string table, string id, string field, string message)
        {
            return new BattleContentLoadException(new[] { Diagnostic(code, new RecordPath(table, id), field, message) });
        }

        /// <summary>按完整字段路径查找真实坐标；没有映射时保留逻辑路径并明确留空物理位置。</summary>
        internal BattleContentSource Source(string table, string id, string field)
        {
            foreach (var source in _sources)
            {
                if (source.Table == table && source.RecordId == id && source.FieldPath == field)
                {
                    return source;
                }
            }

            return new BattleContentSource(table, id, field, "", "", "");
        }

        /// <summary>将语义错误与导出坐标合并，未提供引用链时使用当前字段作为起点。</summary>
        private BattleContentDiagnostic Diagnostic(
            string code, RecordPath path, string field, string message, IEnumerable<string> chain = null)
        {
            var location = new BattleContentSource(path.Table, path.Id, field, "", "", "");
            foreach (var source in _sources)
            {
                if (source.Table == path.Table && source.RecordId == path.Id && source.FieldPath == field)
                {
                    location = source;
                    break;
                }
            }

            return new BattleContentDiagnostic(code, location, message, chain ?? new[] { path.Table + "/" + path.Id + "/" + field });
        }

        /// <summary>校验过程中传递的表名和稳定记录身份，不以行号代替记录 ID。</summary>
        private readonly struct RecordPath
        {
            /// <summary>当前记录所属的逻辑表名。</summary>
            internal string Table { get; }
            /// <summary>当前记录的稳定 ID。</summary>
            internal string Id { get; }

            /// <summary>创建一次字段校验共用的记录路径。</summary>
            internal RecordPath(string table, string id)
            {
                Table = table;
                Id = id;
            }
        }
    }
}
