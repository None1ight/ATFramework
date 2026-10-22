using System;
using System.Linq;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Unity asset references and exploration tuning. Runtime resources never write back here.</summary>
    [CreateAssetMenu(menuName = "ATFramework/Battle/Demo Configuration")]
    public sealed class BattleDemoConfiguration : ScriptableObject
    {
        public GameObject[] ActorPrefabs = new GameObject[4];
        public GameObject PanelPrefab;
        public Material MarkerMaterial;
        public Material SurfaceMaterial;
        public BattleDemoActorTuning[] Actors =
        {
            new BattleDemoActorTuning(1, "H01 蕾姆", BattleTeam.Player, 160, 0, 30, 0, 8, 6, 100, 5, 1.2f),
            new BattleDemoActorTuning(2, "H02 优衣", BattleTeam.Player, 110, 60, 18, 30, 5, 8, 90, 4, 5.5f, true),
            new BattleDemoActorTuning(3, "E01 怜", BattleTeam.Enemy, 100, 0, 22, 0, 6, 5, 110, 4.5f, 1.2f),
            new BattleDemoActorTuning(4, "E02 拉姆", BattleTeam.Enemy, 90, 0, 20, 0, 4, 4, 95, 4, 5)
        };
        public int FireballEp = 12;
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
        public float EntryDuration = 0.55f;
        public float PlaybackSpeed = 6;
        public float AttackDuration = 0.6f;
        public float AttackWindowStart = 0.18f;
        public float AttackWindowEnd = 0.30f;
        public float AttackRange = 1.8f;
        public Vector2[] DeploymentOffsets =
        {
            new Vector2(-1.2f, 0), new Vector2(0, -1.2f), new Vector2(0, 1.2f),
            new Vector2(1.2f, 0), new Vector2(-1.2f, -1.2f), new Vector2(-1.2f, 1.2f),
            new Vector2(1.2f, -1.2f), new Vector2(1.2f, 1.2f), new Vector2(-2.4f, 0),
            new Vector2(0, -2.4f), new Vector2(0, 2.4f), new Vector2(2.4f, 0)
        };

        /// <summary>Capture immutable core values at encounter creation. Retry never calls this again.</summary>
        public BattleDefinition CaptureDefinition() => new BattleDefinition(Actors.Select(actor => actor.Capture()),
            "demo-config-v0.1", new BattleRules(attackRecovery: AttackRecovery, defendRecovery: DefendRecovery,
                waitRecovery: WaitRecovery, fireballCast: FireballCast, fireballRecovery: FireballRecovery,
                fireballEp: FireballEp, fireballRange: FireballRange, fireballRadius: FireballRadius));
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
        public BattleDemoActorTuning(int id, string name, BattleTeam team, int hp, int ep, int attack, int magic,
            int defense, int magicDefense, int speed, float move, float range, bool fireball = false)
        {
            ActorId = id; DisplayName = name; Team = team; MaxHp = hp; MaxEp = ep; Attack = attack; MagicAttack = magic;
            Defense = defense; MagicDefense = magicDefense; Speed = speed; MovementBudget = move;
            AttackRange = range; CanUseFireball = fireball;
        }
        public ActorDefinition Capture() => new ActorDefinition(ActorId, DisplayName, Team, MaxHp, MaxEp,
            Attack, MagicAttack, Defense, MagicDefense, Speed, MovementBudget, AttackRange, CanUseFireball, 0.35);
    }
}
