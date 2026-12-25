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
                Require(!string.IsNullOrWhiteSpace(actor.Name), "InvalidValue", path, "name", "角色名称不能为空");
                Require(!string.IsNullOrWhiteSpace(actor.PresentationId), "MissingPresentation", path, "presentationId", "必须指定表现 ID");
                Require(Enum.IsDefined(typeof(ActorKind), actor.Kind), "InvalidValue", path, "kind", "未知角色类别");
                Require(Enum.IsDefined(typeof(ActorFaction), actor.Faction), "InvalidValue", path, "faction", "未知角色阵营");
                Require(Enum.IsDefined(typeof(ActorControlMode), actor.DefaultControl), "InvalidValue", path, "defaultControl", "未知默认控制方式");
                Require(Enum.IsDefined(typeof(AiStrategy), actor.AiStrategy), "InvalidAiStrategy", path, "aiStrategy", "未知 AI 策略");
                Distance(actor.WalkSpeedMetersPerSecond, path, "walkSpeedMetersPerSecond");
                Require(!actor.Movement || actor.WalkSpeedMetersPerSecond > 0, "InvalidValue", path, "walkSpeedMetersPerSecond", "移动角色的行走速度必须大于零");
                Require(actor.Interaction == !string.IsNullOrWhiteSpace(actor.InteractionKey), "InvalidValue", path, "interactionKey", "交互能力与交互内容键必须同时启用或同时为空");
                if (actor.Combat)
                {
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
                    References(actor.Abilities, _tables.TbAbility.DataMap, path, "abilities", "Ability");
                    Require(actor.Abilities.Count > 0, "InvalidAbilityGrant", path, "abilities", "战斗角色必须显式授予能力");
                }
                else
                {
                    Number(actor.MaxHp >= 0, path, "maxHp");
                    Number(actor.MaxEp >= 0, path, "maxEp");
                    Number(actor.Attack >= 0, path, "attack");
                    Number(actor.MagicAttack >= 0, path, "magicAttack");
                    Number(actor.Defense >= 0, path, "defense");
                    Number(actor.MagicDefense >= 0, path, "magicDefense");
                    Number(actor.Speed >= 0, path, "speed");
                    Distance(actor.MovementMeters, path, "movementMeters");
                    Distance(actor.AttackRangeMeters, path, "attackRangeMeters");
                    Distance(actor.RadiusMeters, path, "radiusMeters");
                    References(actor.Abilities, _tables.TbAbility.DataMap, path, "abilities", "Ability");
                }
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
                Number(ability.BaseValue >= 0, path, "baseValue");
                Number(ability.ScaleBp >= 0, path, "scaleBp");
                Number(ability.Stacks > 0 && ability.Stacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "stacks");
                ValidateExtraParams(ability.ExtraParams, path, "extraParams");
                Effects(ability.Effects, path, "effects");
            }

            foreach (var encounter in BattleEncounterPresets.All)
            {
                var path = new RecordPath("Encounter", encounter.Id);
                var hasRules = BattleRulesPresets.TryResolve(encounter.RulesId, out var rule);
                Require(hasRules, "MissingReference", path, "rulesId", "未知战斗规则预设：" + encounter.RulesId);
                At(encounter.At, path, "at");
                Number(encounter.RunSeed >= 0, path, "runSeed");
                Number(encounter.EncounterOrdinal >= 0, path, "encounterOrdinal");
                var actorIds = new HashSet<int>();
                var teams = new HashSet<BattleTeam>();
                foreach (var spawn in encounter.Spawns)
                {
                    var spawnPath = new RecordPath("Spawn", spawn.Id);
                    Reference(spawn.TemplateId, _tables.TbActor.DataMap, spawnPath, "templateId", "Actor");
                    Number(spawn.ActorId > 0, spawnPath, "actorId");
                    Coordinate(spawn.XMeters, spawnPath, "xMeters");
                    Coordinate(spawn.ZMeters, spawnPath, "zMeters");
                    Coordinate(spawn.FacingX, spawnPath, "facingX");
                    Coordinate(spawn.FacingZ, spawnPath, "facingZ");
                    Number(spawn.FacingX != 0 || spawn.FacingZ != 0, spawnPath, "facingX");
                    Number(spawn.ReadyAt >= -1 && spawn.ReadyAt <= MaximumAt, spawnPath, "readyAt");
                    Require(actorIds.Add(spawn.ActorId), "DuplicateActorId", spawnPath,
                        "actorId", "同遭遇的 ActorId 必须唯一");
                    teams.Add(spawn.Team);
                    Require(spawn.ReadyAt == -1 || spawn.ReadyAt >= encounter.At,
                        "InvalidAt", spawnPath, "readyAt", "绝对就绪 AT 不能早于遭遇 AT");
                    Require(encounter.Opening != BattleOpening.FixedFixture || spawn.ReadyAt >= 0,
                        "MissingReadyAt", spawnPath, "readyAt", "固定局面必须指定绝对就绪 AT");
                    var actor = _tables.TbActor.GetOrDefault(spawn.TemplateId);
                    if (actor != null)
                    {
                        Require(actor.Combat, "InvalidValue", spawnPath, "templateId", "遭遇出场角色必须启用战斗能力");
                        Number(spawn.Hp >= 0 && spawn.Hp <= actor.MaxHp, spawnPath, "hp");
                        Number(spawn.Ep >= 0 && spawn.Ep <= actor.MaxEp, spawnPath, "ep");
                        if (rule != null)
                        {
                            var movementAt = Math.Ceiling(actor.MovementMeters * rule.MovementAtPerMetre);
                            Require(Finite(movementAt) && movementAt < MaximumAt, "InvalidAt", new RecordPath("Actor", actor.Id),
                                "movementMeters", "移动预算与 AT 每米的组合溢出");
                        }
                    }
                }

                Require(teams.Contains(BattleTeam.Player) && teams.Contains(BattleTeam.Enemy), "MissingTeam", path, "spawns", "必须包含双方角色");
                Require(actorIds.Contains(encounter.LeaderActorId), "MissingLeader", path, "leaderActorId", "领队必须出场");
            }

            ValidateFeatures();
            if (_errors.Count > 0)
            {
                throw new BattleContentLoadException(_errors);
            }
        }

        /// <summary>逐项验证纯行为多态效果及其引用，数值由宿主参数列统一校验。</summary>
        private void Effects(IReadOnlyList<Effect> effects, RecordPath path, string field)
        {
            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                var prefix = field + "[" + index + "]";
                switch (effect)
                {
                    case PhysicalDamage unused:
                    case MagicDamage unused2:
                    case DirectDamage unused3:
                    case Heal unused4:
                    case Defend unused5:
                        break;
                    case ApplyBuff buff:
                        Reference(buff.BuffId, _tables.TbBuff.DataMap, path, prefix + ".buffId", "Buff");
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

        /// <summary>检查可选命名扩展参数串的语法（key=int64;...）。</summary>
        private void ValidateExtraParams(string text, RecordPath path, string field)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            try
            {
                _ = BattleContentLoader.ParseExtraParams(text);
            }
            catch (Exception exception)
            {
                Require(false, "InvalidValue", path, field, exception.Message);
            }
        }

        /// <summary>检查引用列表的目标存在且不重复，为每一项保存独立的字段下标。</summary>
        private void References<T>(
            IReadOnlyList<string> references, IReadOnlyDictionary<string, T> values, RecordPath path, string field, string target)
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
        private void Reference<T>(string id, IReadOnlyDictionary<string, T> values, RecordPath path, string field, string target)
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
