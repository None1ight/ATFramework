using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 一份来源持有的不可变贡献，由 Run 等调用者每场重新装配。
    /// 核心保存来源与移除句柄，按角色汇总贡献，不反写角色基础定义。
    /// </summary>
    public sealed class BattleActorContribution
    {
        /// <summary>接收并持有本份贡献的战斗角色标识。</summary>
        public int ActorId
        {
            get;
        }

        /// <summary>参与稳定排序和来源归属的结构化身份。</summary>
        public BattleSourceIdentity Source
        {
            get;
        }

        /// <summary>本角色内用于独立移除贡献及其反应绑定的来源句柄。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>本来源提供的不可变属性修饰定义。</summary>
        public IReadOnlyList<BattleAttributeModifier> Modifiers
        {
            get;
        }

        /// <summary>本来源授予角色的标签，与其他存续来源合并去重。</summary>
        public IReadOnlyList<string> Tags
        {
            get;
        }

        /// <summary>本来源授予角色的技能标识，不覆盖角色原有技能。</summary>
        public IReadOnlyList<string> GrantedAbilities
        {
            get;
        }

        /// <summary>贡献安装时各创建一个运行时绑定的反应规则。</summary>
        public IReadOnlyList<BattleReactionRule> Reactions
        {
            get;
        }

        /// <summary>本来源存续期间参与伤害上下文匹配的倍率规则。</summary>
        public IReadOnlyList<BattleContextRule> ContextRules
        {
            get;
        }

        /// <summary>
        /// 校验目标、来源身份和句柄，并将所有集合复制为只读列表。
        /// 构造不安装贡献；容量、重复句柄和内容引用由战斗准备流程继续校验。
        /// </summary>
        public BattleActorContribution(
            int actorId,
            BattleSourceIdentity source,
            string sourceHandle,
            IEnumerable<BattleAttributeModifier> modifiers = null,
            IEnumerable<string> tags = null,
            IEnumerable<string> grantedAbilities = null,
            IEnumerable<BattleReactionRule> reactions = null,
            IEnumerable<BattleContextRule> contextRules = null
        )
        {
            if (actorId <= 0 || source == null || string.IsNullOrWhiteSpace(sourceHandle))
            {
                throw new BattlePreparationException("角色贡献必须包含目标、来源身份和来源句柄");
            }

            ActorId = actorId;
            Source = source;
            SourceHandle = sourceHandle;
            Modifiers = Frozen.Copy(modifiers ?? Array.Empty<BattleAttributeModifier>());
            Tags = Frozen.Copy(tags ?? Array.Empty<string>());
            GrantedAbilities = Frozen.Copy(grantedAbilities ?? Array.Empty<string>());
            Reactions = Frozen.Copy(reactions ?? Array.Empty<BattleReactionRule>());
            ContextRules = Frozen.Copy(contextRules ?? Array.Empty<BattleContextRule>());
        }
    }

    /// <summary>
    /// 本场冻结的可选特性输入，包含 Buff 目录、初始贡献和随机播种身份。
    /// 构造时以全目录修饰建立保守属性依赖图；运行进度与随机流由战斗数据单独持有。
    /// </summary>
    public sealed class BattleFeatureSet
    {
        /// <summary>不包含 Buff 或初始贡献、采用默认播种身份的共享冻结输入。</summary>
        public static BattleFeatureSet Empty
        {
            get;
        } = new BattleFeatureSet();

        /// <summary>本场可引用的完整 Buff 定义目录。</summary>
        public BattleBuffCatalog Buffs
        {
            get;
        }

        /// <summary>入场时按目标角色安装的初始来源贡献。</summary>
        public IReadOnlyList<BattleActorContribution> Contributions
        {
            get;
        }

        /// <summary>调用方显式提供的运行种子，参与版本化 PCG 播种。</summary>
        public ulong RunSeed
        {
            get;
        }

        /// <summary>从零开始的遭遇序号，与种子及稳定遭遇标识共同播种。</summary>
        public uint EncounterOrdinal
        {
            get;
        }

        /// <summary>稳定的遭遇内容标识，不能为空或使用运行时显示名替代。</summary>
        public string EncounterId
        {
            get;
        }

        /// <summary>覆盖全 Buff 目录和初始贡献依赖的不可变属性求值器。</summary>
        internal BattleAttributeEvaluator AttributeEvaluator
        {
            get;
        }

        /// <summary>
        /// 冻结本场输入，收集所有潜在修饰并校验完整属性依赖图。
        /// 未激活的 Buff 也参加环检测；此处不创建角色运行态或推进随机流。
        /// </summary>
        public BattleFeatureSet(
            BattleBuffCatalog buffs = null,
            IEnumerable<BattleActorContribution> contributions = null,
            ulong runSeed = 0,
            uint encounterOrdinal = 0,
            string encounterId = "standalone"
        )
        {
            if (string.IsNullOrWhiteSpace(encounterId))
            {
                throw new BattlePreparationException("随机播种必须使用稳定遭遇 ID");
            }

            Buffs = buffs ?? new BattleBuffCatalog();
            Contributions = Frozen.Copy(contributions ?? Array.Empty<BattleActorContribution>());
            RunSeed = runSeed;
            EncounterOrdinal = encounterOrdinal;
            EncounterId = encounterId;
            var potentialModifiers = new List<BattleAttributeModifier>();
            foreach (var definition in Buffs.Definitions)
            {
                potentialModifiers.AddRange(definition.Modifiers);
            }

            foreach (var contribution in Contributions)
            {
                if (contribution == null)
                {
                    throw new BattlePreparationException("初始贡献包含空记录");
                }

                potentialModifiers.AddRange(contribution.Modifiers);
            }

            AttributeEvaluator = new BattleAttributeEvaluator(BattleAttributeCatalog.Create(potentialModifiers));
        }
    }
}
