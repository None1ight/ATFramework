using System;
using System.Collections.Generic;
using ATFramework.Actors;
using ATFramework.Battle.Content.Generated;

namespace ATFramework.Battle.Content
{
    /// <summary>将生成表复制成通用角色目录；错误保留 ActorProfile 工作簿和字段来源。</summary>
    internal static class ActorContentProfiles
    {
        /// <summary>校验可选引用和能力组合，将错误关联到真实工作簿字段。</summary>
        internal static ActorCatalog Freeze(Tables tables, BattleContentValidation validation)
        {
            var templates = new List<ActorTemplate>();
            foreach (var record in tables.TbActorProfile.DataList)
            {
                if (record.Combat && tables.TbActor.GetOrDefault(record.BattleTemplateId) == null)
                {
                    throw validation.Failure("MissingReference", "ActorProfile", record.Id, "battleTemplateId", "战斗模板不存在");
                }

                try
                {
                    var capabilities = ActorCapability.None;
                    if (record.Movement)
                    {
                        capabilities |= ActorCapability.Movement;
                    }

                    if (record.Combat)
                    {
                        capabilities |= ActorCapability.Combat;
                    }

                    if (record.Interaction)
                    {
                        capabilities |= ActorCapability.Interaction;
                    }

                    templates.Add(new ActorTemplate(
                        record.Id, record.Name,
                        Parse<ATFramework.Actors.ActorKind>(record.Kind.ToString(), "kind"),
                        Parse<ATFramework.Actors.ActorFaction>(record.Faction.ToString(), "faction"),
                        Parse<ATFramework.Actors.ActorControlMode>(record.DefaultControl.ToString(), "defaultControl"),
                        capabilities, record.PresentationId, record.BattleTemplateId,
                        Parse<ActorAiStrategy>(record.AiStrategy.ToString(), "aiStrategy"),
                        record.WalkSpeedMetersPerSecond, record.InteractionKey
                    ));
                }
                catch (ArgumentException exception)
                {
                    var field = exception.ParamName == "displayName" ? "name" : exception.ParamName;
                    throw validation.Failure("InvalidActorProfile", "ActorProfile", record.Id, field ?? "id", exception.Message);
                }
            }

            return new ActorCatalog(templates);
        }

        /// <summary>按名称映射两个程序集的枚举，避免生成枚举序号变化导致静默误配。</summary>
        private static T Parse<T>(string value, string field) where T : struct
        {
            if (!Enum.TryParse<T>(value, out var parsed) || !Enum.IsDefined(typeof(T), parsed))
            {
                throw new ArgumentException("未知 Actor 配置枚举：" + value, field);
            }

            return parsed;
        }

        /// <summary>复制战斗原型与能力集合，只供冻结目录内部按实例生成战斗定义。</summary>
        internal static IDictionary<string, ActorDefinition> FreezeCombatTemplates(Tables tables)
        {
            var templates = new Dictionary<string, ActorDefinition>(StringComparer.Ordinal);
            foreach (var record in tables.TbActor.DataList)
            {
                // 原型只在目录内部使用；创建战斗定义时必须传入本场 ID 和阵营。
                templates.Add(record.Id, new ActorDefinition(
                    1, record.Name, BattleTeam.Player, record.MaxHp, record.MaxEp, record.Attack,
                    record.MagicAttack, record.Defense, record.MagicDefense, record.Speed,
                    record.MovementMeters, record.AttackRangeMeters, radius: record.RadiusMeters,
                    abilities: new List<string>(record.Abilities)
                ));
            }

            return templates;
        }
    }
}
