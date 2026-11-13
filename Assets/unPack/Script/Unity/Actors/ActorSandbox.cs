using System;
using System.Collections.Generic;
using ATFramework.Actors;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using ATFramework.Unity.Battle.Content;
using UnityEngine;

namespace ATFramework.Unity.Actors
{
    /// <summary>沙盒的显式出生配置；模板、实例编号和战斗阵营各自独立，不通过名称猜测。</summary>
    [Serializable]
    public sealed class ActorSandboxSpawn
    {
        // 冻结目录中的通用模板标识。
        public string ProfileId;
        // 本次出生的实例编号，默认示例故意使用稀疏编号。
        public int InstanceId;
        // 仅在模板具有战斗能力时传入桥接，不决定控制路由。
        public BattleTeam Team;
        // 相对沙盒根节点的出生位置，单位米。
        public Vector3 LocalPosition;
        // 默认 Player 实例需要不同的来源标识，避免隐式抢占控制权。
        public string ControllerId = "local";
    }

    /// <summary>
    /// 可直接 AddComponent 的六模板入口；启用时加载真实导表并使用统一宿主创建，禁用时完整释放。
    /// ContextMenu 演示控制交接、NPC 交互和释放；不创建场景，也不维护第二份战斗 HP 或 Buff。
    /// </summary>
    public sealed class ActorSandbox : MonoBehaviour
    {
        // 可选的场景直引目录；为空时使用统一默认资产。
        public ActorPresentationCatalog Presentations;
        // 明确的出生配置；NPC 的 Team 不参与桥接，普通敌人与 Boss 使用同一创建循环。
        public ActorSandboxSpawn[] Spawns =
        {
            new ActorSandboxSpawn
            {
                ProfileId = "hero.front",
                InstanceId = 101,
                Team = BattleTeam.Player,
                LocalPosition = new Vector3(-4, 0, 0)
            },
            new ActorSandboxSpawn
            {
                ProfileId = "hero.mage",
                InstanceId = 205,
                Team = BattleTeam.Player,
                LocalPosition = new Vector3(-2, 0, 0)
            },
            new ActorSandboxSpawn
            {
                ProfileId = "enemy.front",
                InstanceId = 309,
                Team = BattleTeam.Enemy,
                LocalPosition = new Vector3(2, 0, 0)
            },
            new ActorSandboxSpawn
            {
                ProfileId = "enemy.ranged",
                InstanceId = 412,
                Team = BattleTeam.Enemy,
                LocalPosition = new Vector3(4, 0, 0)
            },
            new ActorSandboxSpawn
            {
                ProfileId = "npc.villager",
                InstanceId = 517,
                Team = BattleTeam.Player,
                LocalPosition = new Vector3(0, 0, 2)
            },
            new ActorSandboxSpawn
            {
                ProfileId = "boss.ruins",
                InstanceId = 621,
                Team = BattleTeam.Enemy,
                LocalPosition = new Vector3(6, 0, 0)
            }
        };
        // ContextMenu 所选择的控制目标，与数组下标无关。
        public int SelectedInstanceId = 101;
        // ContextMenu 所选择的交互目标，可在 Inspector 改成其他交互实例。
        public int InteractionTargetId = 517;
        // 资源句柄晚于宿主释放，确保克隆存活期间源 Prefab 依赖仍被持有。
        private ActorPresentationResources resources;
        // 本组件独占的宿主及注册，仅在启用的运行阶段持有。
        private ActorUnityHost host;
        // 只保存不可变战斗定义，用于核验桥接；不创建可写 HP 或 Buff 容器。
        private readonly Dictionary<int, ActorDefinition> combatDefinitions = new Dictionary<int, ActorDefinition>();

        /// <summary>返回当前借用的宿主，输入方应在接收输入时捕获租约并在执行时复验。</summary>
        public ActorUnityHost Host => host;

        /// <summary>运行时启用组件即装配；编辑状态只允许配置，不偷偷创建场景对象。</summary>
        private void OnEnable()
        {
            if (UnityEngine.Application.isPlaying)
            {
                Initialize();
            }
        }

        /// <summary>加载真实冻结内容；整组出生失败时回收已创建对象，重复初始化保持原实例。</summary>
        [ContextMenu("Actors/加载六模板")]
        public void Initialize()
        {
            if (!UnityEngine.Application.isPlaying || host != null)
            {
                return;
            }

            var content = BattleContentResources.Load();
            ValidateSpawns(content);
            ActorPresentationResources nextResources = null;
            ActorUnityHost nextHost = null;
            try
            {
                nextResources = new ActorPresentationResources(Presentations);
                var registry = new ActorRegistry(content.Actors);
                nextHost = new ActorUnityHost(content.Actors, registry, nextResources.Catalog, transform);
                foreach (var spawn in Spawns)
                {
                    nextHost.Spawn(spawn.ProfileId, spawn.InstanceId, controllerId: spawn.ControllerId, initialize: binding =>
                    {
                        binding.Root.transform.localPosition = spawn.LocalPosition;
                        if (binding.Instance.Template.HasCapability(ActorCapability.Combat))
                        {
                            var definition = content.CreateBattleActor(binding.Instance, spawn.InstanceId, spawn.Team);
                            combatDefinitions.Add(spawn.InstanceId, definition);
                        }
                    });
                }

                resources = nextResources;
                host = nextHost;
                Debug.Log("[ActorSandbox] 已加载 " + registry.Instances.Count + " 个角色，NPC 保持无战斗状态。", this);
            }
            catch
            {
                nextHost?.Dispose();
                nextResources?.Dispose();
                combatDefinitions.Clear();
                throw;
            }
        }

        /// <summary>全部出生身份和资源先验证；重复实例、重复玩家来源和缺失 Profile 在创建前报错。</summary>
        private void ValidateSpawns(BattleFrozenContent content)
        {
            if (Spawns == null || Spawns.Length == 0)
            {
                throw new InvalidOperationException("ActorSandbox 出生配置不能为空。");
            }

            var registry = new ActorRegistry(content.Actors);
            foreach (var spawn in Spawns)
            {
                if (spawn == null || !Enum.IsDefined(typeof(BattleTeam), spawn.Team)
                    || !IsFinite(spawn.LocalPosition))
                {
                    throw new InvalidOperationException("ActorSandbox 出生条目、阵营或位置无效。");
                }

                registry.Spawn(spawn.ProfileId, spawn.InstanceId, controllerId: spawn.ControllerId);
            }

            registry.Clear();
        }

        /// <summary>按显式目标切换控制；Player 使用原子交接，角色身份和战斗定义保持原样。</summary>
        public bool TrySetControl(int instanceId, ActorControlMode mode)
        {
            if (host == null || mode != ActorControlMode.Player && mode != ActorControlMode.AI)
            {
                return false;
            }

            host.Get(instanceId);
            if (mode == ActorControlMode.Player)
            {
                host.Registry.TransferPlayerControl(instanceId, "local", ActorControlMode.AI);
            }
            else
            {
                host.Registry.SetControl(instanceId, mode, "local");
            }

            return true;
        }

        /// <summary>把 Inspector 指定的实例交给本地玩家，旧玩家租约立即失效。</summary>
        [ContextMenu("Actors/所选角色转玩家")]
        public void SelectPlayerControl()
        {
            TrySetControl(SelectedInstanceId, ActorControlMode.Player);
        }

        /// <summary>把 Inspector 指定的实例转为 AI，供外部 AI 输入持租约驱动。</summary>
        [ContextMenu("Actors/所选角色转AI")]
        public void SelectAiControl()
        {
            TrySetControl(SelectedInstanceId, ActorControlMode.AI);
        }

        /// <summary>真实交互入口返回目标配置键；NPC 默认 None 不会阻止作为交互目标。</summary>
        public bool TryInteract(ActorControlLease requester, int targetId, out string interactionKey)
        {
            interactionKey = null;
            return host != null && host.TryInteract(requester, targetId, out interactionKey);
        }

        /// <summary>使用当前所选角色的有效玩家租约请求交互，并输出应用可消费的交互键。</summary>
        [ContextMenu("Actors/与所选NPC交互")]
        public void InteractWithSelectedNpc()
        {
            if (host == null)
            {
                return;
            }

            var lease = host.Registry.AcquireControl(SelectedInstanceId);
            if (lease.Mode == ActorControlMode.Player && TryInteract(lease, InteractionTargetId, out var key))
            {
                Debug.Log("[ActorSandbox] " + key, this);
            }
        }

        /// <summary>探索位移使用模板米每秒速度和原始租约；沙盒没有战斗世界，直接写入 Unity 位置。</summary>
        public bool TryMove(ActorControlLease lease, Vector3 direction, float elapsedSeconds)
        {
            if (host == null || !IsFinite(direction) || float.IsNaN(elapsedSeconds)
                || float.IsInfinity(elapsedSeconds) || elapsedSeconds < 0
                || !host.TryAuthorize(lease, ActorCapability.Movement))
            {
                return false;
            }

            var speed = host.Get(lease.InstanceId).Instance.Template.WalkSpeedMetersPerSecond;
            var delta = Vector3.ClampMagnitude(direction, 1) * (float)speed * elapsedSeconds;
            return host.TryMove(lease, delta, ApplyMovement);
        }

        /// <summary>只在宿主通过门禁后应用探索位移，不承载战斗位置或碰撞裁决。</summary>
        private static void ApplyMovement(GameObject root, Vector3 delta)
        {
            root.transform.position += delta;
        }

        /// <summary>读取装配时桥接的不可变定义；无战斗能力的普通 NPC 返回空。</summary>
        public ActorDefinition GetCombatDefinition(int instanceId)
        {
            return combatDefinitions.TryGetValue(instanceId, out var definition) ? definition : null;
        }

        /// <summary>按实例释放并撤销租约；重复释放返回假，保留其余角色。</summary>
        public bool Despawn(int instanceId)
        {
            combatDefinitions.Remove(instanceId);
            return host != null && host.Despawn(instanceId);
        }

        /// <summary>先撤销输入与销毁克隆，再归还资源；禁用、销毁和手动释放可重复调用。</summary>
        [ContextMenu("Actors/释放全部角色")]
        public void Release()
        {
            var previousHost = host;
            host = null;
            previousHost?.Dispose();
            combatDefinitions.Clear();
            resources?.Dispose();
            resources = null;
        }

        /// <summary>组件禁用即归还本组件拥有的全部运行资源。</summary>
        private void OnDisable()
        {
            Release();
        }

        /// <summary>组件销毁兜底释放，重复通知不重复销毁源资产。</summary>
        private void OnDestroy()
        {
            Release();
        }

        /// <summary>出生位置和输入方向只接受有限坐标。</summary>
        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}
