using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Actors;
using ATFramework.Unity.Actors;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>场景拥有的角色表现；逻辑快照只复制用于显示。</summary>
    public sealed class BattleDemoActor
    {
        public int ActorId { get; }
        /// <summary>当前冻结定义投影的实际战斗阵营，只用于表现与目标关系。</summary>
        public BattleTeam Team { get; private set; }
        public GameObject Root { get; }
        public SpineCharacterView View { get; }
        public CharacterController Body { get; }
        public LineRenderer FootRing { get; }
        public int Hp { get; private set; }
        public int Ep { get; private set; }
        public int MaxHp { get; private set; }
        public int MaxEp { get; private set; }
        public string DisplayName { get; private set; }
        public ActorDefinition Definition { get; private set; }
        public bool PresentationReady => Root && View && Body && FootRing && View.Profile && View.Animation;
        public bool IsAlive => Hp > 0;
        public bool FacingLeft { get; private set; }
        public bool Defending { get; private set; }
        public bool Casting { get; private set; }
        public BattlePoint? CastGroundTarget { get; private set; }
        public string CastAbilityId { get; private set; }
        public IReadOnlyList<BattleStatusSnapshot> Statuses { get; private set; } = System.Array.Empty<BattleStatusSnapshot>();
        public IReadOnlyList<BattleBuffSnapshot> Buffs { get; private set; } = System.Array.Empty<BattleBuffSnapshot>();
        private Vector2 lastKnownPoint;
        public Vector2 Point
        {
            get
            {
                if (Root) lastKnownPoint = new Vector2(Root.transform.position.x, Root.transform.position.z);
                return lastKnownPoint;
            }
        }
        private CharacterMotion motion = CharacterMotion.Idle;
        private readonly HashSet<CharacterMotion> missingMotions = new HashSet<CharacterMotion>();
        // 统一宿主借用绑定；旧非导表测试夹具为空，战斗播放仍可直接投影权威位置。
        private ActorUnityHost actorHost;
        public string AnimationDiagnostic { get; private set; } = "";

        /// <summary>保留旧夹具构造签名；首次设置资源时使用定义中的实际阵营校正面向。</summary>
        public BattleDemoActor(int id, GameObject prefab, Transform parent, Camera camera, Material markerMaterial)
            : this(id, prefab, parent, camera, markerMaterial, BattleTeam.Player)
        {
        }

        /// <summary>兼容非导表夹具，由本构造器创建根节点；失败时立即回收，成功后由场景拥有。</summary>
        public BattleDemoActor(
            int id, GameObject prefab, Transform parent, Camera camera, Material markerMaterial, BattleTeam team)
            : this(id, Object.Instantiate(prefab, parent), camera, markerMaterial, team)
        {
        }

        /// <summary>
        /// 在宿主已经创建的根节点上装配 Demo 表现；不重新实例化 Prefab，不拥有核心战斗事实。
        /// Root 的最终销毁由 ActorUnityHost 处理；初始化失败也会回收本次创建的对象。
        /// </summary>
        public BattleDemoActor(int id, GameObject root, Camera camera, Material markerMaterial, BattleTeam team)
        {
            ActorId = id;
            Team = team;
            Root = root;
            Root.name = "Actor_" + id;
            try
            {
                View = Root.GetComponent<SpineCharacterView>();
                if (!View || !View.Profile || !View.Animation)
                {
                    throw new System.InvalidOperationException("Actor " + id + " 缺少完整 SpineCharacterView 配置。");
                }

                var pivot = new GameObject("BattleVisualPivot").transform;
                pivot.SetParent(Root.transform, false);
                View.Animation.transform.SetParent(pivot, false);
                Root.AddComponent<BattleDemoSpineFacing>().Configure(camera, pivot);
                Body = Root.GetComponent<CharacterController>();
                if (!Body)
                {
                    Body = Root.AddComponent<CharacterController>();
                }
                Body.height = BattleDemoGeometry.BodyHeight;
                Body.radius = BattleDemoGeometry.ActorRadius;
                Body.center = new Vector3(0, BattleDemoGeometry.BodyHeight / 2, 0);
                Body.skinWidth = 0.015f;
                Body.stepOffset = 0;
                Body.slopeLimit = 0;
                Body.minMoveDistance = 0;
                FootRing = BattleDemoDrawing.CreateLine("FootRadius_035", Root.transform, markerMaterial, 0.035f);
                BattleDemoDrawing.SetCircle(FootRing, Vector3.up * 0.025f, BattleDemoGeometry.ActorRadius, true);
                SetFacing(team == BattleTeam.Enemy);
            }
            catch
            {
                Root.SetActive(false);
                if (UnityEngine.Application.isPlaying)
                {
                    Object.Destroy(Root);
                }
                else
                {
                    Object.DestroyImmediate(Root);
                }

                throw;
            }
        }

        /// <summary>借用统一宿主的控制门禁；不复制 ActorInstance 或控制版本。</summary>
        public void ConfigureControl(ActorUnityHost host)
        {
            actorHost = host;
        }

        /// <summary>探索领队交接使用 Registry 的原子操作；旧领队转为跟随，旧输入租约立即失效。</summary>
        public void TakePlayerControl()
        {
            actorHost?.Registry.TransferPlayerControl(ActorId, "local", ActorControlMode.Follow);
        }

        /// <summary>探索输入只允许当前指定控制来源驱动；旧夹具维持原有调用契约。</summary>
        public bool CanUseControl(ActorControlMode mode, ActorCapability capability)
        {
            if (actorHost == null)
            {
                return true;
            }

            var lease = actorHost.Registry.AcquireControl(ActorId);
            return lease.Mode == mode && actorHost.TryAuthorize(lease, capability);
        }

        /// <summary>把经过场景碰撞裁剪的位移送入当前控制租约；播放位置投影不经过输入门禁。</summary>
        public bool TryMove(Vector3 delta, ActorControlMode mode)
        {
            if (actorHost == null)
            {
                Body.Move(delta);
                return true;
            }

            var lease = actorHost.Registry.AcquireControl(ActorId);
            return lease.Mode == mode && actorHost.TryMove(lease, delta, (root, movement) => Body.Move(movement));
        }

        /// <summary>从冻结定义和权威资源投影阵营、名称与面板数值；不修改战斗世界的资源。</summary>
        public void SetResources(ActorDefinition definition, int hp, int ep)
        {
            if (Definition == null)
            {
                SetFacing(definition.Team == BattleTeam.Enemy);
            }

            Team = definition.Team;
            Definition = definition;
            DisplayName = definition.DisplayName;
            MaxHp = definition.MaxHp;
            MaxEp = definition.MaxEp;
            Hp = hp;
            Ep = ep;
            Defending = false;
            Casting = false;
            CastGroundTarget = null;
            CastAbilityId = null;
            Statuses = System.Array.Empty<BattleStatusSnapshot>();
            Buffs = System.Array.Empty<BattleBuffSnapshot>();
        }

        /// <summary>探索阶段从 Party 同时投影资源与持续上限，避免沿用已清理的临时上限或基础上限。</summary>
        public void ApplyPersistentResources(PartyActorSnapshot snapshot)
        {
            SetResources(snapshot.Definition, snapshot.Hp, snapshot.Ep);
            MaxHp = snapshot.MaxHp;
            MaxEp = snapshot.MaxEp;
        }

        public void Apply(ActorViewSnapshot snapshot, bool position)
        {
            SetResources(snapshot.Definition, snapshot.Hp, snapshot.Ep);
            MaxHp = snapshot.Attributes.MaxHp;
            MaxEp = snapshot.Attributes.MaxEp;
            Buffs = snapshot.Buffs;
            Defending = snapshot.IsDefending; Casting = snapshot.CastingActionId.HasValue;
            CastGroundTarget = snapshot.CastGroundTarget;
            CastAbilityId = snapshot.CastAbilityId; Statuses = snapshot.Statuses;
            if (position) SetPosition(snapshot.Position);
            if (System.Math.Abs(snapshot.Facing.X) > 0.0001) SetFacing(snapshot.Facing.X < 0);
        }

        public void SetPosition(BattlePoint point) => SetPosition(new Vector2((float)point.X, (float)point.Z));
        public void SetPosition(Vector2 point)
        {
            var enabled = Body.enabled;
            Body.enabled = false;
            Root.transform.position = new Vector3(point.x, 0, point.y);
            lastKnownPoint = point;
            Body.enabled = enabled;
        }

        public void SetFacing(bool left) { FacingLeft = left; View.SetFacing(left); }
        public void Face(Vector2 target) { if (Mathf.Abs(target.x - Point.x) > 0.001f) SetFacing(target.x < Point.x); }

        public void Play(CharacterMotion value, bool force = false)
        {
            var requested = IsAlive ? value : CharacterMotion.Down;
            if (!force && motion == requested) return;
            var selected = requested;
            if (!HasAnimation(selected))
            {
                selected = !IsAlive && HasAnimation(CharacterMotion.Down) ? CharacterMotion.Down : CharacterMotion.Idle;
                AnimationDiagnostic = "Actor " + ActorId + " missing " + requested + "; fallback " + selected;
                if (missingMotions.Add(requested)) Debug.LogWarning("[ATBattle] " + AnimationDiagnostic, Root);
            }
            if (!HasAnimation(selected)) throw new System.InvalidOperationException("Actor " + ActorId + " has no usable " + selected + " animation.");
            View.Play(selected, force); motion = selected;
        }

        private bool HasAnimation(CharacterMotion value)
        {
            var binding = View.Profile.Find(value);
            return binding != null && View.Animation.Skeleton.Data.FindAnimation(binding.Animation) != null;
        }

        /// <summary>高亮优先显示当前决策与目标，其余脚圈按实际战斗阵营着色。</summary>
        public void Highlight(bool current, bool target)
        {
            if (!FootRing)
            {
                return;
            }

            Color color;
            if (current)
            {
                color = new Color(1, 0.88f, 0.2f);
            }
            else if (target)
            {
                color = new Color(1, 0.45f, 0.85f);
            }
            else
            {
                color = Team == BattleTeam.Player ? new Color(0.25f, 0.8f, 1) : new Color(1, 0.45f, 0.3f);
            }

            FootRing.startColor = color;
            FootRing.endColor = color;
            FootRing.widthMultiplier = current || target ? 0.065f : 0.035f;
        }
    }
}
