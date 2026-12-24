using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using UnityEngine;
using ATFramework.Unity.Battle.Space;
using ATFramework.Unity.Battle.Content;
using ATFramework.Unity.Actors;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Demo 资源与调参来源；每次新开局复制，运行时不回写资源。</summary>
    [CreateAssetMenu(menuName = "ATFramework/Battle/Demo Configuration")]
    public sealed class BattleDemoConfiguration : ScriptableObject
    {
        public const int CurrentSchemaVersion = 1;
        [HideInInspector] public int SchemaVersion;
        public bool UseLubanContent;
        public string ContentEncounterId = "demo.2v2";
        [Tooltip("切换到大回合制（RoundSchedulePolicy）演示时使用的遭遇 ID。")]
        public string RoundContentEncounterId = "demo.2v2.round";
        // 可选直接资源引用；为空时由表现资源句柄加载默认目录。
        [Tooltip("为空时加载统一默认表现目录；仅存资源映射，不在此复制导表数值。")]
        public ActorPresentationCatalog ActorPresentations;
        // 显式出生身份配置；不从战斗模板的第一条匹配结果推断 Profile。
        [Tooltip("明确指定出生槽位使用的 Profile，同一战斗模板的普通敌人与 Boss 不能靠首条匹配区分。")]
        public BattleDemoActorProfileBinding[] ActorProfiles =
        {
            new BattleDemoActorProfileBinding
            {
                ActorId = 1,
                ProfileId = "hero.front"
            },
            new BattleDemoActorProfileBinding
            {
                ActorId = 2,
                ProfileId = "hero.mage"
            },
            new BattleDemoActorProfileBinding
            {
                ActorId = 3,
                ProfileId = "enemy.front"
            },
            new BattleDemoActorProfileBinding
            {
                ActorId = 4,
                ProfileId = "enemy.ranged"
            }
        };
        public GameObject[] ActorPrefabs = new GameObject[4];
        public GameObject PanelPrefab;
        public Material MarkerMaterial;
        public Material SurfaceMaterial;
        public BattleDemoActorTuning[] Actors =
        {
            new BattleDemoActorTuning(1, "H01 蕾姆", BattleTeam.Player, 160, 0, 30, 0, 8, 6, 100, 5, 1.2f),
            new BattleDemoActorTuning(2, "H02 优衣", BattleTeam.Player, 110, 60, 18, 30, 5, 8, 90, 4, 5.5f, true),
            new BattleDemoActorTuning(3, "E01 怜", BattleTeam.Enemy, 100, 0, 22, 0, 6, 5, 110, 4.5f, 1.2f),
            new BattleDemoActorTuning(4, "E02 拉姆", BattleTeam.Enemy, 90, 0, 20, 0, 4, 4, 95, 4, 5, aiStrategy: BattleAiStrategy.StationaryFirst)
        };
        public int FireballEp = 12;
        public float MovementAtPerMetre = 10;
        public int FireballBaseDamage = 10, FireballMagicNumerator = 12, FireballMagicDenominator = 10;
        public int DefenseDamageDivisor = 2;
        public float FireballRange = 6, FireballRadius = 2.5f;
        public long FireballCast = 50, FireballRecovery = 120;
        public long AttackRecovery = 100, DefendRecovery = 60, WaitRecovery = 40;
        public Vector2 LeaderSpawn = new Vector2(-10, 0);
        public Vector2 FollowerSpawn = new Vector2(-11.2f, 0);
        public Vector2 EnemyOneSpawn = new Vector2(5, -1);
        public Vector2 EnemyTwoSpawn = new Vector2(7, 2);
        public Vector2 InvestigationPoint = new Vector2(-8, -4);
        public float InvestigationRadius = 1.5f;
        public float ContactDistance = 0.8f;
        public float FollowDistance = 1.2f;
        public float EnemySpeed = 2;
        public float WalkSpeed = 2.5f, RunSpeed = 4, FollowerSpeed = 4;
        public float EnemyChaseDistance = 4, EnemyPatrolArrivalDistance = 0.15f;
        public Vector2 EnemyPatrolStart = new Vector2(5, -1), EnemyPatrolEnd = new Vector2(5, 2);
        public float FailedEncounterSuppressionSeconds = 1, ContactReleaseMargin = 0.05f;
        public float FollowerRecoveryDistance = 6, FollowerRecoverySeconds = 2;
        public float DeploymentPlayerPathLimit = 3, DeploymentGridSpacing = 2;
        public float AttackHalfAngleDegrees = 60;
        public float EntryDuration = 0.55f;
        public float PlaybackSpeed = 6;
        [Tooltip("玩家决策试走和圆心移动速度，米/秒；不是行动表现速度。")]
        public float TacticalMoveSpeed = 4;
        public float AttackDuration = 0.6f;
        public float AttackWindowStart = 0.18f;
        public float AttackWindowEnd = 0.30f;
        public float AttackRange = 1.8f;
        private BattleAbilityDefinition[] additionalAbilities = Array.Empty<BattleAbilityDefinition>();
        private BattleBuffDefinition[] additionalBuffs = Array.Empty<BattleBuffDefinition>();
        public Vector2[] DeploymentOffsets =
        {
            new Vector2(-1.2f, 0), new Vector2(0, -1.2f), new Vector2(0, 1.2f),
            new Vector2(1.2f, 0), new Vector2(-1.2f, -1.2f), new Vector2(-1.2f, 1.2f),
            new Vector2(1.2f, -1.2f), new Vector2(1.2f, 1.2f), new Vector2(-2.4f, 0),
            new Vector2(0, -2.4f), new Vector2(0, 2.4f), new Vector2(2.4f, 0)
        };

        /// <summary>只在新开局捕获核心规则；本场重试复用原始快照。</summary>
        public BattleDefinition CaptureDefinition()
        {
            if (UseLubanContent)
            {
                return BattleContentResources.Load().CreateInitial(ContentEncounterId).Definition;
            }

            if (FireballMagicNumerator < 0 || FireballMagicDenominator <= 0)
            {
                throw new BattlePreparationException("FireballMagic: 分子必须非负且分母必须为正。");
            }

            var rules = new BattleRules(
                movementAtPerMetre: MovementAtPerMetre,
                defenseDamageDivisor: DefenseDamageDivisor
            );
            var fireballScaleBp = (int)((long)FireballMagicNumerator * BattleEffectParameters.DefaultScaleBp / FireballMagicDenominator);
            var self = new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self);
            var builtInAbilities = new[]
            {
                new BattleAbilityDefinition(
                    BattleAbilityIds.Attack,
                    "攻击",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, useActorAttackRange: true),
                    new BattleTimingDefinition(AttackRecovery),
                    new[] { BattleEffectDefinition.FromSpec(new BattlePhysicalDamageSpec()) }
                ),
                new BattleAbilityDefinition(
                    BattleAbilityIds.Defend,
                    "防御",
                    self,
                    new BattleTimingDefinition(DefendRecovery),
                    new[] { BattleEffectDefinition.FromSpec(new BattleDefendSpec()) }
                ),
                new BattleAbilityDefinition(
                    BattleAbilityIds.Wait,
                    "待机",
                    self,
                    new BattleTimingDefinition(WaitRecovery),
                    Array.Empty<BattleEffectDefinition>()
                ),
                new BattleAbilityDefinition(
                    BattleAbilityIds.Fireball,
                    "火球",
                    new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: FireballRange, radius: FireballRadius),
                    new BattleTimingDefinition(FireballRecovery, FireballCast, true),
                    new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                    epCost: FireballEp,
                    parameters: new BattleEffectParameters(baseValue: FireballBaseDamage, scaleBp: fireballScaleBp)
                )
            };
            var buffs = BattleSampleContent.CreateBuffs().Concat(additionalBuffs);
            return new BattleDefinition(
                Actors.Select(actor => actor.Capture()),
                "demo-config-v0.1",
                rules,
                builtInAbilities.Concat(BattleSampleContent.CreateAbilities()).Concat(additionalAbilities),
                new BattleFeatureSet(new BattleBuffCatalog(buffs))
            );
        }

        /// <summary>向样例目录追加任意内容定义；重复 ID 由准备校验拒绝，不能静默覆盖正在使用的规则。</summary>
        public void ConfigureDefinitions(
            IEnumerable<BattleAbilityDefinition> abilities,
            IEnumerable<BattleBuffDefinition> buffs = null
        )
        {
            additionalAbilities = abilities?.ToArray() ?? Array.Empty<BattleAbilityDefinition>();
            additionalBuffs = buffs?.ToArray() ?? Array.Empty<BattleBuffDefinition>();
        }

        // Unity 克隆只复制序列化字段；运行时注入的不可变定义需与本场配置一并冻结。
        internal void CopyRuntimeDefinitionsFrom(BattleDemoConfiguration source) =>
            ConfigureDefinitions(source.additionalAbilities, source.additionalBuffs);

        /// <summary>按显式出生槽位解析唯一 Profile；不通过战斗模板相同而挑选首个角色。</summary>
        public string ResolveActorProfile(int actorId)
        {
            if (ActorProfiles == null)
            {
                throw new BattlePreparationException("ActorProfiles 不能为空。");
            }

            var seenIds = new HashSet<int>();
            string result = null;
            foreach (var binding in ActorProfiles)
            {
                if (binding == null || binding.ActorId <= 0 || string.IsNullOrWhiteSpace(binding.ProfileId)
                    || !seenIds.Add(binding.ActorId))
                {
                    throw new BattlePreparationException("ActorProfiles 存在空条目、非法编号或重复出生槽位。");
                }

                if (binding.ActorId == actorId)
                {
                    result = binding.ProfileId;
                }
            }

            if (result == null)
            {
                throw new BattlePreparationException("ActorProfiles 缺少出生槽位：" + actorId);
            }

            return result;
        }

        /// <summary>准备前拒绝坏调参；错误包含 Inspector 字段路径。</summary>
        public void ValidateTuning(UnityBattleSpaceConfiguration geometry)
        {
            Require(geometry != null, "Space", "不能为空");
            Require(Actors != null && Actors.Length == BattleDemoGeometry.ActorCount, "Actors", "Demo 必须配置固定四人阵容");
            for (var index = 0; index < Actors.Length; index++)
            {
                var actor = Actors[index];
                Require(actor != null, "Actors[" + index + "]", "不能为空");
                Require(actor.ActorId == index + 1, "Actors[" + index + "].ActorId", "Demo 编号必须按 1..4 排列");
                Require(actor.Team == (index < 2 ? BattleTeam.Player : BattleTeam.Enemy), "Actors[" + index + "].Team", "与 Demo 阵容不符");
            }
            BattleDefinitionValidator.Validate(CaptureDefinition());
            Positive(EntryDuration, nameof(EntryDuration));
            Positive(TacticalMoveSpeed, nameof(TacticalMoveSpeed));
            try { BattleDemoPlaybackPolicy.ValidateMovementSpeed(PlaybackSpeed); }
            catch (ArgumentOutOfRangeException error)
            { throw new BattlePreparationException(nameof(PlaybackSpeed) + ": " + error.Message); }
            Require(EntryDuration <= BattleDemoGeometry.MaximumInteractionDurationSeconds, nameof(EntryDuration), "超出 Demo 交互等待上限（秒）");
            Positive(ContactDistance, nameof(ContactDistance)); Positive(FollowDistance, nameof(FollowDistance));
            Nonnegative(EnemySpeed, nameof(EnemySpeed)); Positive(WalkSpeed, nameof(WalkSpeed));
            Positive(RunSpeed, nameof(RunSpeed)); Positive(FollowerSpeed, nameof(FollowerSpeed));
            Positive(EnemyChaseDistance, nameof(EnemyChaseDistance)); Positive(EnemyPatrolArrivalDistance, nameof(EnemyPatrolArrivalDistance));
            Nonnegative(FailedEncounterSuppressionSeconds, nameof(FailedEncounterSuppressionSeconds));
            Nonnegative(ContactReleaseMargin, nameof(ContactReleaseMargin));
            Positive(FollowerRecoveryDistance, nameof(FollowerRecoveryDistance)); Positive(FollowerRecoverySeconds, nameof(FollowerRecoverySeconds));
            Positive(DeploymentPlayerPathLimit, nameof(DeploymentPlayerPathLimit)); Positive(DeploymentGridSpacing, nameof(DeploymentGridSpacing));
            Positive(AttackDuration, nameof(AttackDuration));
            Require(AttackDuration <= BattleDemoGeometry.MaximumInteractionDurationSeconds, nameof(AttackDuration), "超出 Demo 交互等待上限（秒）");
            Require(DeploymentGridSpacing >= BattleDemoGeometry.MinimumSeparation, nameof(DeploymentGridSpacing), "网格步长不能小于合法站立间距");
            Nonnegative(AttackWindowStart, nameof(AttackWindowStart));
            Nonnegative(AttackWindowEnd, nameof(AttackWindowEnd)); Positive(AttackRange, nameof(AttackRange));
            Positive(InvestigationRadius, nameof(InvestigationRadius)); Positive(AttackHalfAngleDegrees, nameof(AttackHalfAngleDegrees));
            Require(AttackHalfAngleDegrees < 90, nameof(AttackHalfAngleDegrees), "当前扇形实现要求半角小于 90 度");
            Require(AttackWindowStart <= AttackWindowEnd, nameof(AttackWindowEnd), "必须不小于 AttackWindowStart");
            Require(AttackWindowEnd <= AttackDuration, nameof(AttackWindowEnd), "必须不大于 AttackDuration");
            Require(ContactDistance >= BattleDemoGeometry.MinimumSeparation, nameof(ContactDistance), "不能小于双方站立半径之和减占位容差");
            Require(FollowDistance >= BattleDemoGeometry.MinimumSeparation, nameof(FollowDistance), "不能小于合法站立间距");
            Point(LeaderSpawn, nameof(LeaderSpawn)); Point(FollowerSpawn, nameof(FollowerSpawn));
            Point(EnemyOneSpawn, nameof(EnemyOneSpawn)); Point(EnemyTwoSpawn, nameof(EnemyTwoSpawn));
            Point(InvestigationPoint, nameof(InvestigationPoint)); Point(EnemyPatrolStart, nameof(EnemyPatrolStart)); Point(EnemyPatrolEnd, nameof(EnemyPatrolEnd));
            var bounds = new BattleDemoGeometry(geometry);
            var spawns = new[] { LeaderSpawn, FollowerSpawn, EnemyOneSpawn, EnemyTwoSpawn };
            var spawnPaths = new[] { nameof(LeaderSpawn), nameof(FollowerSpawn), nameof(EnemyOneSpawn), nameof(EnemyTwoSpawn) };
            for (var index = 0; index < spawns.Length; index++)
            {
                Require(bounds.IsStandingPointClear(spawns[index]), spawnPaths[index], "站立体积超出地面边界或与规则墙重叠");
                for (var other = 0; other < index; other++)
                    Require(Vector2.Distance(spawns[index], spawns[other]) >= BattleDemoGeometry.MinimumSeparation,
                        spawnPaths[index], "与其他角色站立体积重叠");
            }
            Require(DeploymentOffsets != null && DeploymentOffsets.Length > 0, nameof(DeploymentOffsets), "至少需要一个展开候选点");
            for (var index = 0; index < DeploymentOffsets.Length; index++) Point(DeploymentOffsets[index], "DeploymentOffsets[" + index + "]");
        }

        public void ValidateResources(Camera camera)
        {
            Require(camera, "ViewCamera", "缺少相机引用");
            Require(PanelPrefab, nameof(PanelPrefab), "缺少面板引用");
            Require(MarkerMaterial && MarkerMaterial.shader, nameof(MarkerMaterial), "缺少材质或 Shader");
            Require(SurfaceMaterial && SurfaceMaterial.shader, nameof(SurfaceMaterial), "缺少材质或 Shader");
            if (!UseLubanContent)
            {
                Require(ActorPrefabs != null && ActorPrefabs.Length == BattleDemoGeometry.ActorCount,
                    nameof(ActorPrefabs), "必须配置四个角色资源");
                for (var index = 0; index < ActorPrefabs.Length; index++)
                {
                    Require(ActorPrefabs[index], "ActorPrefabs[" + index + "]", "缺少角色资源");
                }
            }
        }
        private static void Point(Vector2 value, string path) { Nonnegative(Mathf.Abs(value.x), path + ".x"); Nonnegative(Mathf.Abs(value.y), path + ".y"); }
        private static void Positive(float value, string path) => Require(Finite(value) && value > 0, path, "必须为有限正数");
        private static void Nonnegative(float value, string path) => Require(Finite(value) && value >= 0, path, "必须为有限非负数");
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static void Require(bool condition, string path, string reason)
        { if (!condition) throw new BattlePreparationException(path + ": " + reason); }
    }

    /// <summary>Demo 出生槽位和通用 ActorProfile 的明确关联；同一模板可以由多个不同实例消费。</summary>
    [Serializable]
    public sealed class BattleDemoActorProfileBinding
    {
        // 遭遇定义中的实例出生槽位。
        public int ActorId;
        // 本次出生明确选择的通用模板标识。
        public string ProfileId;
    }

    [Serializable]
    public sealed class BattleDemoActorTuning
    {
        public int ActorId;
        public string DisplayName;
        public BattleTeam Team;
        public int MaxHp, MaxEp, Attack, MagicAttack, Defense, MagicDefense, Speed;
        public float MovementBudget, AttackRange;
        public bool CanUseFireball;
        [Tooltip("在基础行动外授予的技能 ID；从冻结目录读取名称、目标规则和表现键。")]
        public string[] AdditionalAbilityIds = Array.Empty<string>();
        public BattleAiStrategy AiStrategy;
        public BattleDemoActorTuning(int id, string name, BattleTeam team, int hp, int ep, int attack, int magic,
            int defense, int magicDefense, int speed, float move, float range, bool fireball = false, BattleAiStrategy aiStrategy = BattleAiStrategy.FullCandidates)
        {
            ActorId = id; DisplayName = name; Team = team; MaxHp = hp; MaxEp = ep; Attack = attack; MagicAttack = magic;
            Defense = defense; MagicDefense = magicDefense; Speed = speed; MovementBudget = move;
            AttackRange = range; CanUseFireball = fireball; AiStrategy = aiStrategy;
        }
        public ActorDefinition Capture()
        {
            var abilities = new List<string> { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait };
            if (CanUseFireball) abilities.Add(BattleAbilityIds.Fireball);
            if (AdditionalAbilityIds != null) abilities.AddRange(AdditionalAbilityIds);
            return new ActorDefinition(ActorId, DisplayName, Team, MaxHp, MaxEp,
                Attack, MagicAttack, Defense, MagicDefense, Speed, MovementBudget, AttackRange, CanUseFireball,
                UnityBattleSpaceConfiguration.SupportedActorRadius, AiStrategy, abilities);
        }
    }
}
