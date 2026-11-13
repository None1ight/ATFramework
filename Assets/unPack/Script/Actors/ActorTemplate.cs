using System;

namespace ATFramework.Actors
{
    /// <summary>内容分类只描述角色用途，不决定阵营、控制器或战斗规则。</summary>
    public enum ActorKind
    {
        Character,
        Npc,
        Enemy,
        Boss
    }

    /// <summary>世界中的关系身份；进入战斗时由应用显式映射为本场 BattleTeam。</summary>
    public enum ActorFaction
    {
        Player,
        Neutral,
        Enemy
    }

    /// <summary>当前唯一输入来源；切换输入不改变模板、阵营、资源或战斗状态。</summary>
    public enum ActorControlMode
    {
        None,
        Player,
        Follow,
        AI
    }

    /// <summary>与现有战斗候选规划对应的显式策略；不使用角色种类或射程猜测策略。</summary>
    public enum ActorAiStrategy
    {
        FullCandidates,
        StationaryFirst
    }

    /// <summary>首版仅组合已经提供消费入口的能力，不据此建立任意组件反射注册系统。</summary>
    [Flags]
    public enum ActorCapability
    {
        None = 0,
        Movement = 1,
        Combat = 2,
        Interaction = 4
    }

    /// <summary>
    /// 经过校验的共享角色模板。只保存身份、装配引用和探索参数；不拥有 HP、Buff 或战斗位置。
    /// 运行中的实例持有本次冻结模板，重新导表不会回写已经创建的角色。
    /// </summary>
    public sealed class ActorTemplate
    {
        private const ActorCapability SupportedCapabilities =
            ActorCapability.Movement | ActorCapability.Combat | ActorCapability.Interaction;

        /// <summary>配置表中的稳定模板 ID，不是运行实例编号。</summary>
        public string Id { get; }
        /// <summary>可编辑展示名称，不参与规则分支。</summary>
        public string DisplayName { get; }
        /// <summary>内容用途分类，不赋予额外战斗行为。</summary>
        public ActorKind Kind { get; }
        /// <summary>世界阵营，不决定当前输入来源。</summary>
        public ActorFaction Faction { get; }
        /// <summary>新实例默认控制模式；实例切换不会回写此值。</summary>
        public ActorControlMode DefaultControl { get; }
        /// <summary>创建时冻结的可用能力组合。</summary>
        public ActorCapability Capabilities { get; }
        /// <summary>由 Unity 表现目录解析的资源键，核心不持有 GameObject。</summary>
        public string PresentationId { get; }
        /// <summary>可选战斗模板引用；无战斗能力时为空。</summary>
        public string BattleTemplateId { get; }
        /// <summary>本角色战斗定义使用的显式候选策略。</summary>
        public ActorAiStrategy AiStrategy { get; }
        /// <summary>探索移动速度，单位米/秒；战斗移动预算仍取战斗模板。</summary>
        public double WalkSpeedMetersPerSecond { get; }
        /// <summary>由应用解释的交互内容键；首版交互端口返回此键，不冒充已实现对话系统。</summary>
        public string InteractionKey { get; }

        /// <summary>检查枚举、能力及引用组合，拒绝非有限移动参数后构造不可变模板。</summary>
        public ActorTemplate(
            string id,
            string displayName,
            ActorKind kind,
            ActorFaction faction,
            ActorControlMode defaultControl,
            ActorCapability capabilities,
            string presentationId,
            string battleTemplateId,
            ActorAiStrategy aiStrategy,
            double walkSpeedMetersPerSecond,
            string interactionKey
        )
        {
            RequireText(id, nameof(id));
            RequireText(displayName, nameof(displayName));
            RequireText(presentationId, nameof(presentationId));
            RequireEnum(kind, nameof(kind));
            RequireEnum(faction, nameof(faction));
            RequireEnum(defaultControl, nameof(defaultControl));
            RequireEnum(aiStrategy, nameof(aiStrategy));
            if ((capabilities & ~SupportedCapabilities) != 0)
            {
                throw new ArgumentException("包含尚未实现的 Actor 能力", nameof(capabilities));
            }

            BattleTemplateId = battleTemplateId ?? "";
            InteractionKey = interactionKey ?? "";
            if (Has(capabilities, ActorCapability.Combat) != !string.IsNullOrWhiteSpace(BattleTemplateId))
            {
                throw new ArgumentException("战斗能力与 battleTemplateId 必须同时启用或同时为空", nameof(battleTemplateId));
            }

            if (Has(capabilities, ActorCapability.Interaction) != !string.IsNullOrWhiteSpace(InteractionKey))
            {
                throw new ArgumentException("交互能力与 interactionKey 必须同时启用或同时为空", nameof(interactionKey));
            }

            if (double.IsNaN(walkSpeedMetersPerSecond) || double.IsInfinity(walkSpeedMetersPerSecond)
                || walkSpeedMetersPerSecond < 0
                || (Has(capabilities, ActorCapability.Movement) && walkSpeedMetersPerSecond <= 0))
            {
                throw new ArgumentOutOfRangeException(nameof(walkSpeedMetersPerSecond), "移动速度必须为有限非负数，移动角色必须大于零");
            }

            Id = id;
            DisplayName = displayName;
            Kind = kind;
            Faction = faction;
            DefaultControl = defaultControl;
            Capabilities = capabilities;
            PresentationId = presentationId;
            AiStrategy = aiStrategy;
            WalkSpeedMetersPerSecond = walkSpeedMetersPerSecond;
            ValidateControl(defaultControl);
        }

        /// <summary>只有同时包含全部请求位时才允许使用能力；None 不作为可授权的操作。</summary>
        public bool HasCapability(ActorCapability capability)
        {
            return capability != ActorCapability.None && (Capabilities & capability) == capability;
        }

        /// <summary>在修改控制状态之前校验模式和所需能力，保证失败时旧控制保持有效。</summary>
        public void ValidateControl(ActorControlMode mode)
        {
            RequireEnum(mode, nameof(mode));
            if (mode == ActorControlMode.Follow && !HasCapability(ActorCapability.Movement))
            {
                throw new ArgumentException("Follow 控制需要移动能力", nameof(mode));
            }

            if (mode == ActorControlMode.AI
                && !HasCapability(ActorCapability.Movement) && !HasCapability(ActorCapability.Combat))
            {
                throw new ArgumentException("AI 控制需要移动或战斗能力", nameof(mode));
            }
        }

        /// <summary>构造期间检查能力位，避免读取尚未赋值的模板属性。</summary>
        private static bool Has(ActorCapability capabilities, ActorCapability capability)
        {
            return (capabilities & capability) == capability;
        }

        /// <summary>拒绝空身份与空表现引用，避免运行时才发现装配缺口。</summary>
        private static void RequireText(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("Actor 的稳定 ID、名称和表现引用不能为空", parameter);
            }
        }

        /// <summary>枚举只接受已实现成员，不接受未定义的数字强转。</summary>
        private static void RequireEnum<T>(T value, string parameter) where T : struct
        {
            if (!Enum.IsDefined(typeof(T), value))
            {
                throw new ArgumentOutOfRangeException(parameter, "未知的 Actor 枚举值");
            }
        }
    }
}
