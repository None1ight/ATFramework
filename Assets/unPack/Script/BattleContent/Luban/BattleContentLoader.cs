using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using ATFramework.Battle.Content.Generated;
using ByteBuf = global::Luban.ByteBuf;

namespace ATFramework.Battle.Content
{
    /// <summary>
    /// 将本次生成的二进制表校验并深度复制为纯 C# 内容目录；读取资源的职责由调用者提供。
    /// </summary>
    public static class BattleContentLoader
    {
        /// <summary>
        /// 标识适配器支持的配置语义，参与内容身份计算。
        /// </summary>
        public const string ContractVersion = "battle-content-c01-buff-actor-v1";

        /// <summary>
        /// 按无扩展名资源键读取身份和所有表，检查逐表摘要后一次性冻结；任何错误均拒绝整个目录。
        /// </summary>
        public static BattleFrozenContent Load(Func<string, byte[]> readBytes)
        {
            if (readBytes == null)
            {
                throw new ArgumentNullException(nameof(readBytes));
            }

            var buffers = new List<ByteBuf>();
            var currentTable = "";
            Tables tables;
            string contentHash;
            try
            {
                contentHash = Encoding.UTF8.GetString(CopyBytes(readBytes("contentidentity"))).Trim();
                if (contentHash.Length != 64 || !IsHex(contentHash) || contentHash != GeneratedContentIdentity.ContentHash)
                {
                    throw new InvalidOperationException("内容身份必须为 manifest.json 对应的 SHA256");
                }

                tables = new Tables(name =>
                {
                    currentTable = name;
                    var bytes = CopyBytes(readBytes(name));
                    if (!GeneratedContentCoordinates.DataHashes.TryGetValue(name, out var expected) || Hash(bytes) != expected)
                    {
                        throw new InvalidOperationException("二进制数据摘要与本次生成的代码不匹配");
                    }

                    var buffer = new ByteBuf(bytes);
                    buffers.Add(buffer);
                    return buffer;
                });
                foreach (var buffer in buffers)
                {
                    if (buffer.ReaderIndex != buffer.WriterIndex)
                    {
                        throw new InvalidOperationException("二进制记录后存在未消费字节");
                    }
                }
            }
            catch (Exception exception) when (!(exception is BattleContentLoadException))
            {
                throw new BattleContentLoadException(new[]
                {
                    new BattleContentDiagnostic(
                        "BinaryLoadFailure", new BattleContentSource(currentTable, "", "$bytes", "", "", ""),
                        exception.Message, new[] { currentTable }
                    )
                });
            }

            return Freeze(tables, contentHash);
        }

        /// <summary>
        /// 校验已经反序列化的本次生成对象，并复制所有集合；返回后生成对象的改动不影响目录。
        /// </summary>
        public static BattleFrozenContent Freeze(Tables tables, string contentHash)
        {
            if (tables == null)
            {
                throw new ArgumentNullException(nameof(tables));
            }

            if (string.IsNullOrWhiteSpace(contentHash))
            {
                throw new ArgumentException("调用者必须提供本次内容身份", nameof(contentHash));
            }

            var sources = new List<BattleContentSource>();
            foreach (var coordinate in GeneratedContentCoordinates.Rows)
            {
                sources.Add(new BattleContentSource(
                    coordinate[0], coordinate[1], coordinate[2], coordinate[3], coordinate[4], coordinate[5]
                ));
            }

            var validation = new BattleContentValidation(tables, sources);
            validation.Validate();
            var actorProfiles = ActorContentProfiles.Freeze(tables, validation);
            var features = new BattleContentFeatures(tables, validation);
            var abilities = new List<BattleAbilityDefinition>();
            foreach (var ability in tables.TbAbility.DataList)
            {
                abilities.Add(new BattleAbilityDefinition(
                    ability.Id, ability.Name,
                    new BattleTargetingDefinition(
                        (BattleTargetKind)ability.TargetKind, (BattleTargetRelation)ability.Relations,
                        ability.RangeMeters, ability.RadiusMeters, ability.UseActorAttackRange,
                        ability.RequiresLineOfSight, ability.RequireWalkableGround
                    ),
                    new BattleTimingDefinition(ability.RecoveryAt, ability.CastAt, ability.Delayed),
                    ConvertEffects(ability.Effects), ability.EpCost, ability.PresentationKey
                ));
            }

            var statuses = new List<BattleStatusDefinition>();
            foreach (var status in tables.TbStatus.DataList)
            {
                statuses.Add(new BattleStatusDefinition(
                    status.Id, status.Name, status.IntervalAt, status.TickCount, ConvertEffects(status.Effects), status.MaxStacks
                ));
            }

            var encounters = new Dictionary<string, BattleInitialSnapshot>(StringComparer.Ordinal);
            var identities = new Dictionary<string, IReadOnlyDictionary<int, BattleContentActorIdentity>>(StringComparer.Ordinal);
            foreach (var encounter in tables.TbEncounter.DataList)
            {
                var rule = tables.TbBattleRules.Get(encounter.RulesId);
                var rules = new BattleRules(
                    rule.InitialReadyBase, rule.AttackRecovery, rule.DefendRecovery, rule.WaitRecovery,
                    rule.FireballCast, rule.FireballRecovery, rule.FireballEp, rule.FireballRangeMeters,
                    rule.FireballRadiusMeters, rule.MovementAtPerMeter, rule.FireballBaseDamage,
                    rule.FireballMagicNumerator, rule.FireballMagicDenominator, rule.DefenseDamageDivisor
                );
                var actors = new List<ActorDefinition>();
                var states = new List<ActorInitialState>();
                var encounterIdentities = new Dictionary<int, BattleContentActorIdentity>();
                foreach (var spawnId in encounter.Spawns)
                {
                    var spawn = tables.TbSpawn.Get(spawnId);
                    var actor = tables.TbActor.Get(spawn.TemplateId);
                    actors.Add(new ActorDefinition(
                        spawn.ActorId, actor.Name, (BattleTeam)spawn.Team, actor.MaxHp, actor.MaxEp,
                        actor.Attack, actor.MagicAttack, actor.Defense, actor.MagicDefense, actor.Speed,
                        actor.MovementMeters, actor.AttackRangeMeters, radius: actor.RadiusMeters,
                        aiStrategy: (BattleAiStrategy)spawn.AiStrategy, abilities: new List<string>(actor.Abilities)
                    ));
                    states.Add(new ActorInitialState(
                        spawn.ActorId, new BattlePoint(spawn.XMeters, spawn.ZMeters), spawn.Hp, spawn.Ep,
                        spawn.ReadyAt == -1 ? (long?)null : spawn.ReadyAt, new BattlePoint(spawn.FacingX, spawn.FacingZ)
                    ));
                    encounterIdentities.Add(spawn.ActorId, new BattleContentActorIdentity(actor.Id, actor.PresentationId));
                }

                var featureSet = new BattleFeatureSet(features.Buffs, runSeed: (ulong)encounter.RunSeed,
                    encounterOrdinal: (uint)encounter.EncounterOrdinal, encounterId: encounter.Id);
                var definition = new BattleDefinition(actors, contentHash, rules, abilities, statuses, featureSet);
                try
                {
                    BattleDefinitionValidator.Validate(definition);
                }
                catch (BattlePreparationException exception)
                {
                    throw validation.Failure("RuntimePreparation", "Encounter", encounter.Id, "spawns", exception.Message);
                }

                encounters.Add(encounter.Id, new BattleInitialSnapshot(
                    definition, states, (BattleOpening)encounter.Opening, encounter.LeaderActorId, encounter.At,
                    contentHash + "/" + encounter.Id
                ));
                identities.Add(encounter.Id, new ReadOnlyDictionary<int, BattleContentActorIdentity>(encounterIdentities));
            }

            return new BattleFrozenContent(
                contentHash, abilities, statuses, encounters, sources, identities, features.Buffs, features.Relics,
                actorProfiles, ActorContentProfiles.FreezeCombatTemplates(tables)
            );
        }

        /// <summary>
        /// 保持 Bean 定义顺序创建领域效果；只允许已经通过准备校验的类型。
        /// </summary>
        internal static IReadOnlyList<BattleEffectDefinition> ConvertEffects(IReadOnlyList<Effect> effects)
        {
            var result = new List<BattleEffectDefinition>();
            foreach (var effect in effects)
            {
                BattleEffectSpec spec;
                switch (effect)
                {
                    case PhysicalDamage physical:
                        spec = new BattlePhysicalDamageSpec(physical.Amount, physical.Numerator, physical.Denominator);
                        break;
                    case MagicDamage magic:
                        spec = new BattleMagicDamageSpec(magic.Amount, magic.Numerator, magic.Denominator);
                        break;
                    case DirectDamage direct:
                        spec = new BattleDirectDamageSpec(direct.Amount);
                        break;
                    case Heal heal:
                        spec = new BattleHealSpec(heal.Amount);
                        break;
                    case Defend unused:
                        spec = new BattleDefendSpec();
                        break;
                    case ApplyStatus status:
                        spec = new BattleApplyStatusSpec(status.StatusId, status.Stacks);
                        break;
                    case ApplyBuff buff:
                        spec = new BattleApplyBuffSpec(buff.BuffId, buff.Stacks);
                        break;
                    case RemoveBuff remove:
                        spec = new BattleRemoveBuffSpec(remove.BuffId, remove.RequiredTag, remove.SourceKey);
                        break;
                    default:
                        throw new InvalidOperationException("已校验内容中出现未支持的 Effect");
                }

                result.Add(BattleEffectDefinition.FromSpec(spec));
            }

            return new ReadOnlyCollection<BattleEffectDefinition>(result);
        }

        /// <summary>
        /// 取得当前读取结果的独立副本，避免调用者复用或修改缓冲区影响反序列化。
        /// </summary>
        private static byte[] CopyBytes(byte[] input)
        {
            if (input == null)
            {
                throw new InvalidOperationException("缺少显式指定的内容字节");
            }

            return (byte[])input.Clone();
        }

        /// <summary>
        /// 验证内容身份只包含规范的小写十六进制字符。
        /// </summary>
        private static bool IsHex(string input)
        {
            foreach (var character in input)
            {
                if (!((character >= '0' && character <= '9') || (character >= 'a' && character <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 计算规范小写 SHA256，以便检查二进制与生成代码是否来自同一次导出。
        /// </summary>
        private static string Hash(byte[] input)
        {
            using (var algorithm = SHA256.Create())
            {
                return BitConverter.ToString(algorithm.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
