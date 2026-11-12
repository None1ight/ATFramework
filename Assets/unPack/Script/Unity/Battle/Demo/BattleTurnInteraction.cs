using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>
    /// 拥有单张玩家决策内的试走、技能选择、目标选择、预演与终结输入，供控制器和 HUD 共用。
    /// 试走仅改角色显示，战斗事实只经会话查询与提交端口处理；草稿始终绑定固定回合起点。
    /// 场景建立时订阅会话，显式重绑后才接纳新代；Dispose 解除通知并释放可达区，旧回调不再写场景。
    /// </summary>
    public sealed class BattleTurnInteraction : IDisposable
    {
        // 应用持有的会话端口；交互器借用其快照、编号和门禁，不直接修改核心状态。
        private readonly IBattleSessionSystem session;
        // 场景借用的导航、视线和占位规则端口；MapVersion 改变会使当前草稿失效。
        private readonly IBattleSpace space;
        // 与场景共享的角色表现索引；试走写当前角色显示，入场恢复可替换索引值。
        private readonly IDictionary<int, BattleDemoActor> actors;
        // 用于屏幕拾取和将键盘方向投影到世界 X/Z 平面的相机；准备后保持同一引用。
        private readonly Camera viewCamera;
        // 场景就绪、战斗模式与本地暂停查询；输入还须通过绑定、会话阶段和决策归属门禁。
        private readonly Func<bool> sceneAcceptsInput;
        // 懒创建可达区显示的工厂；捕获场景根与材质，实例由本交互器 Dispose。
        private readonly Func<BattleDemoReachableArea> createReachableArea;
        // 经应用查询预演而不接纳行动；内部错误可能发布故障事实，返回后须复核草稿身份。
        private readonly Func<long, BattleActionIntent, BattleSessionReply> evaluate;
        // 经应用指令入口提交行动及已显示移动凭证；可能同步触发会话通知或重绑。
        private readonly Func<long, BattleActionIntent, BattlePresentedMovement, BattleSessionReply> submit;
        // 可选音效反馈端口；只在本交互器仍有效时响应取消或已接纳提交。
        private readonly Action<BattleDemoSound> playSound;
        // 向宿主更新用户提示的可选委托；释放后不再发布。
        private readonly Action<string> report;
        // 读取宿主最近提示，供无有效决策时的 HUD 摘要回退使用。
        private readonly Func<string> readMessage;
        // 当前草稿的试走显示终点，单位为米；建立草稿或有效移动时更新，清理时置空。
        private BattlePoint? destination;
        // 地面技能瞄准圆心，单位为米；瞄准期间独立于角色位置移动，清理草稿时置空。
        private BattlePoint? groundTarget;
        // 当前候选目标的稳定编号；阶段或存活资格变化时重选，选中不等于可命中。
        private int? targetActorId;
        // 最近一次会话查询的预演结果；可节流展示，终结行动必须同步刷新，草稿过期时清空。
        private BattlePreview preview;
        // HUD 最近一次消费交互的 Unity 帧号；同帧场景键鼠入口停止，避免一次点击重复生效。
        private int lastUiFrame = -1;
        // 短输入锁截止的 Time.unscaledTime 秒数；调查关闭、入场结束等阶段切换时由场景更新。
        private float inputLockedUntil;
        // 最近一次角色拾取的非缩放秒数；用于限制重叠目标连续点击的循环窗口。
        private float lastPickTime = -1;
        // 自由试走和地面圆心的移动速度，单位为米每秒；完整重置可从新配置更新。
        private float tacticalMoveSpeed;
        // 最近一次角色拾取的屏幕像素位置；与时间及候选列表共同判定是否连续点选。
        private Vector2 lastPickPosition;
        // 最近一次屏幕命中的有序角色编号；候选变化时重新从首项开始循环。
        private int[] lastPickCandidates = Array.Empty<int>();
        // 连续点击重叠目标时的候选下标；超时、偏移或候选变化后从零开始。
        private int pickCycle;
        // 此交互器显式接纳的会话端口绑定编号；外部重绑后输入和 Changed 回调失效。
        private long bindingId;
        // Dispose 开始时置位，使会话通知、输入和外部反馈停止改写本对象。
        private bool disposed;

        /// <summary>
        /// 本交互显示数据变化时通知场景刷新；Dispose 清空订阅，监听者可同步重入，因此外部查询后须重验。
        /// </summary>
        public event Action Changed;

        /// <summary>
        /// 当前终结指令分类；自由试走保持普攻语义，技能列表和瞄准时为 Magic。
        /// </summary>
        public BattleDemoSelection Selection { get; private set; } = BattleDemoSelection.Move;

        /// <summary>
        /// 最近一次可供显示的会话预演；确认时重新计算，不能单凭此缓存决定提交合法性。
        /// </summary>
        public BattlePreview Preview => preview;

        /// <summary>
        /// 当前试走显示终点的 X/Z 米制坐标，草稿清理后为空。
        /// </summary>
        public BattlePoint? Destination => destination;

        /// <summary>
        /// 地面技能圆心的 X/Z 米制坐标，与角色试走位置分开保存。
        /// </summary>
        public BattlePoint? GroundTarget => groundTarget;

        /// <summary>
        /// 当前选择的候选角色编号；无候选时为空。
        /// </summary>
        public int? TargetActorId => targetActorId;

        /// <summary>
        /// 交互器存活且非缩放时间达到短输入锁截止时为真；场景与会话门禁仍须另查。
        /// </summary>
        public bool IsInputUnlocked => !disposed && Time.unscaledTime >= inputLockedUntil;

        /// <summary>
        /// 要求当前绑定、场景和会话均可交互，且核心正在等待玩家角色决策。
        /// </summary>
        public bool CanAcceptBattleInput => !disposed && bindingId == session.BindingId && sceneAcceptsInput()
            && !session.IsPaused
            && session.Phase == BattleSessionPhase.Active
            && Snapshot?.Phase == BattlePhase.AwaitDecision
            && Snapshot.DecisionActorId.HasValue
            && Snapshot.GetActor(Snapshot.DecisionActorId.Value).Team == BattleTeam.Player;

        /// <summary>
        /// 要求当前草稿有效、阶段可提交、没有占位冲突且最近预演合法；提交时仍同步重验。
        /// </summary>
        public bool CanConfirm => CanAcceptBattleInput && IsTurnDraftCurrent
            && InteractionState != BattleDemoInteractionState.MagicList
            && InteractionState != BattleDemoInteractionState.Submitting
            && !turnDraft.PositionOccupied
            && preview != null
            && preview.IsValid;

        /// <summary>
        /// 存活时借用会话只读快照；Dispose 后返回空，防止后续入口继续读取新场事实。
        /// </summary>
        private BattleViewSnapshot Snapshot => disposed ? null : session.Snapshot;

        /// <summary>
        /// 校验并借用会话、空间、角色和应用提交端口，捕获场景表现根与材质以懒建可达区。
        /// 保存当前绑定编号后订阅会话 Changed；调用方负责在场景销毁时 Dispose。
        /// tacticalMoveSpeed 以米每秒解释，源配置合法性在场景准备阶段校验。
        /// </summary>
        public BattleTurnInteraction(
            IBattleSessionSystem session,
            IBattleSpace space,
            IDictionary<int, BattleDemoActor> actors,
            Camera viewCamera,
            Func<bool> sceneAcceptsInput,
            Transform previewRoot,
            Material previewMaterial,
            Func<long, BattleActionIntent, BattleSessionReply> evaluate,
            Func<long, BattleActionIntent, BattlePresentedMovement, BattleSessionReply> submit,
            Action<BattleDemoSound> playSound,
            Action<string> report,
            Func<string> readMessage,
            float tacticalMoveSpeed
        )
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.space = space ?? throw new ArgumentNullException(nameof(space));
            this.actors = actors ?? throw new ArgumentNullException(nameof(actors));
            this.viewCamera = viewCamera ? viewCamera : throw new ArgumentNullException(nameof(viewCamera));
            this.sceneAcceptsInput = sceneAcceptsInput ?? throw new ArgumentNullException(nameof(sceneAcceptsInput));
            if (!previewRoot)
            {
                throw new ArgumentNullException(nameof(previewRoot));
            }

            if (!previewMaterial)
            {
                throw new ArgumentNullException(nameof(previewMaterial));
            }

            createReachableArea = () => new BattleDemoReachableArea(previewRoot, previewMaterial);
            this.evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
            this.submit = submit ?? throw new ArgumentNullException(nameof(submit));
            this.playSound = playSound;
            this.report = report;
            this.readMessage = readMessage ?? (() => "");
            this.tacticalMoveSpeed = tacticalMoveSpeed;
            bindingId = session.BindingId;
            session.Changed += OnSessionChanged;
        }

        /// <summary>
        /// 场景明确完成重绑后接纳当前 BindingId，再清理旧草稿或刷新显示。
        /// 只收到 Changed 不会自动取得新代所有权，避免迟到通知让旧场景接管新会话。
        /// </summary>
        public void BindCurrentSession()
        {
            if (disposed)
            {
                return;
            }

            bindingId = session.BindingId;
            if (turnDraft != null)
            {
                ClearDraft();
            }
            else
            {
                NotifyChanged();
            }
        }

        /// <summary>
        /// 交互器存活时更新试走与地面圆心速度，单位为米每秒；由完整重置在配置校验后调用。
        /// </summary>
        public void UpdateSettings(float movementSpeed)
        {
            if (!disposed)
            {
                tacticalMoveSpeed = movementSpeed;
            }
        }

        /// <summary>
        /// 以当前非缩放时间加给定秒数覆盖短输入锁截止点；锁是否到期由输入入口读取。
        /// </summary>
        public void LockInputFor(float seconds)
        {
            if (!disposed)
            {
                inputLockedUntil = Time.unscaledTime + seconds;
            }
        }

        /// <summary>
        /// 仅在请求显示且草稿仍有效时显示已有可达区；不在此创建或重建网格。
        /// </summary>
        public void SetReachableAreaVisible(bool visible)
        {
            if (!disposed)
            {
                reachableArea?.SetVisible(visible && IsTurnDraftCurrent);
            }
        }

        /// <summary>
        /// 只处理本对象尚存活且绑定编号匹配的会话通知。
        /// 事实变化使草稿失效时清理显示状态；其余通知只触发刷新，不自动接纳新绑定。
        /// </summary>
        private void OnSessionChanged()
        {
            if (disposed || bindingId != session.BindingId)
            {
                return;
            }

            if (turnDraft != null && !IsTurnDraftCurrent)
            {
                ClearDraft();
            }
            else
            {
                NotifyChanged();
            }
        }

        /// <summary>
        /// 仅在对象存活时发布交互刷新通知，不改变会话事实。
        /// </summary>
        private void NotifyChanged()
        {
            if (!disposed)
            {
                Changed?.Invoke();
            }
        }

        /// <summary>
        /// 对象存活时向宿主报告用户提示，缺少报告端口则忽略。
        /// </summary>
        private void SetMessage(string value)
        {
            if (!disposed)
            {
                report?.Invoke(value);
            }
        }

        /// <summary>
        /// 从共享索引读取指定角色表现，未登记时返回空；索引可能已由入场恢复替换。
        /// </summary>
        private BattleDemoActor GetActor(int id)
        {
            return actors.TryGetValue(id, out var actor) ? actor : null;
        }

        /// <summary>
        /// 幂等释放交互状态；先置标志并解除会话通知，使外部重入立即失效。
        /// 清空草稿和输入缓存，释放本对象创建的可达区并撤销 Changed 订阅，不回拉角色或提交行动。
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            // 先切断通知，再释放显示资源；释放后的外部回调不能回拉站位或提交到下一场。
            disposed = true;
            session.Changed -= OnSessionChanged;
            turnDraft = null;
            destination = groundTarget = null;
            targetActorId = null;
            preview = null;
            confirmationArmed = false;
            reachableArea?.Dispose();
            reachableArea = null;
            Changed = null;
        }

        // 拖动与试走预演每秒至多二十次；显式选择及终结操作绕过节流同步刷新。
        private const float PreviewIntervalSeconds = 1f / 20;
        // 每段试走位移不超过 0.04 米，逐段检查可行走性，避免大步跨越阻挡。
        private const float TrialSubstepMetres = 0.04f;
        // 距离固定起点小于 0.008 米时吸附，消除往返试走造成的微小残差。
        private const float OriginSnapMetres = 0.008f;
        // 以 1920×1080 为参考的拾取边距像素，按当前屏幕宽高较小比例缩放。
        private const float PickPaddingReferencePixels = 10f;
        // 本张决策的试走显示所有者；会话、令牌、状态或地图变化时清理，不能跨决策复用。
        private BattleDemoTurnDraft turnDraft;
        // 懒创建并复用的导航可达区网格；按草稿重建、清理时隐藏、Dispose 时释放。
        private BattleDemoReachableArea reachableArea;
        // 按屏幕横坐标再按 ActorId 排序的候选目标编号，用于 Tab 或 UI 循环切换。
        private int[] targetOrder = Array.Empty<int>();
        // 下次允许节流预演的 Time.unscaledTime 秒数；显式选择与终结操作仍可立即刷新。
        private float nextPreviewAt;
        // 地面技能作用区内被圆心视线排除的目标名缓存；每次预演刷新，用于 HUD 说明。
        private string occludedTargets = "";
        // 当前终结意图使用的能力编号；自由走位默认普攻，进入瞄准后改为确认的技能。
        private string selectedAbilityId = BattleAbilityIds.Attack;
        // 技能列表当前高亮项；尚未进入瞄准，不因此改变角色站位或提交行动。
        private string highlightedAbilityId;
        // 试走、圆心或候选变化后置位；节流维护或同步刷新成功后清除。
        private bool previewDirty;
        // 终结按键已松开并允许新确认的锁存；阶段切换后清除，防止长按带入新回合。
        private bool confirmationArmed;
        // 最近一次撤销输入锁存的 Unity 帧号；该帧不重新武装确认，防止切换后同帧连按。
        private int interactionChangedFrame = -1;
        // 最近一次向会话提交终结行动的 Unity 帧号；无论接纳与否，同帧不重复提交。
        private int terminalFrame = -1;

        /// <summary>
        /// 当前输入解释阶段，由本交互器维护；提交中禁止再次终结，清理后回到自由走位。
        /// </summary>
        public BattleDemoInteractionState InteractionState { get; private set; } = BattleDemoInteractionState.FreePosition;

        /// <summary>
        /// 当前玩家草稿有效，确认锁存已武装，短锁到期且未在本帧切换阶段时为真。
        /// </summary>
        public bool IsBattleInputReady => CanAcceptBattleInput && IsTurnDraftCurrent && confirmationArmed
            && Time.unscaledTime >= inputLockedUntil
            && interactionChangedFrame != Time.frameCount;

        /// <summary>
        /// 仅返回身份、修订和地图均匹配的草稿；失效草稿不向 HUD 暴露。
        /// </summary>
        public BattleDemoTurnDraft TurnDraft => IsTurnDraftCurrent ? turnDraft : null;

        /// <summary>
        /// 草稿仍属于本绑定、本会话及当前活跃角色决策，且状态与地图修订一致时为真。
        /// </summary>
        public bool IsTurnDraftCurrent => !disposed && bindingId == session.BindingId && turnDraft != null && turnDraft.Matches(
            session.SessionId,
            Snapshot,
            space.MapVersion
        );

        /// <summary>
        /// 构造当前意图使用的已选能力编号，清理草稿时恢复普攻。
        /// </summary>
        public string SelectedAbilityId => selectedAbilityId;

        /// <summary>
        /// 技能列表中的高亮编号，供 UI 标记待确认项。
        /// </summary>
        public string HighlightedAbilityId => highlightedAbilityId;

        /// <summary>
        /// 从当前快照冻结目录解析已选能力；没有快照时为空。
        /// </summary>
        public BattleAbilityDefinition SelectedAbility => Snapshot?.Definition.GetAbility(selectedAbilityId);

        /// <summary>
        /// 自由走位使用普攻目标规则，技能瞄准使用已选能力，供候选过滤共用。
        /// </summary>
        private BattleAbilityDefinition TargetingAbility => InteractionState == BattleDemoInteractionState.FreePosition
            ? Snapshot.Definition.GetAbility(BattleAbilityIds.Attack) : SelectedAbility;

        /// <summary>
        /// 当前决策角色授予目录中的技能定义，排除普攻、防御和待机，按原目录顺序返回。
        /// </summary>
        public IReadOnlyList<BattleAbilityDefinition> AvailableAbilities => Snapshot?.DecisionActorId == null
            ? Array.Empty<BattleAbilityDefinition>()
            : Snapshot.GetActor(Snapshot.DecisionActorId.Value).Abilities.Where(
            id => id != BattleAbilityIds.Attack && id != BattleAbilityIds.Defend && id != BattleAbilityIds.Wait
        ).Select(
            id => Snapshot.Definition.GetAbility(id)
        ).ToArray();

        /// <summary>
        /// 根据自由走位、列表或瞄准状态生成 HUD 标题，已释放时返回默认文案。
        /// </summary>
        public string SelectionLabel
        {
            get
            {
                if (disposed)
                {
                    return "自由走位 / 普攻";
                }
                else if (InteractionState == BattleDemoInteractionState.MagicList)
                {
                    return "选择技能";
                }
                else if (InteractionState == BattleDemoInteractionState.GroundAim
                    || InteractionState == BattleDemoInteractionState.ActorAim)
                {
                    return SelectedAbility.DisplayName + "瞄准";
                }
                else
                {
                    return "自由走位 / 普攻";
                }
            }
        }

        /// <summary>
        /// 依据当前决策源角色和能力目标规则筛选存活候选，返回只读快照枚举。
        /// 此阶段只判断阵营与目标资格，射程、视线和地面作用区域在预演中另行验证。
        /// </summary>
        private IEnumerable<ActorViewSnapshot> TargetCandidates(BattleAbilityDefinition ability)
        {
            if (Snapshot == null || !Snapshot.DecisionActorId.HasValue)
            {
                return Array.Empty<ActorViewSnapshot>();
            }

            var sourceActor = Snapshot.GetActor(Snapshot.DecisionActorId.Value);
            return Snapshot.Actors.Where(
                actor => actor.IsAlive && ability.Targeting.AllowsTarget(sourceActor.Definition, actor.Definition)
            );
        }

        /// <summary>
        /// 将当前能力候选按相机屏幕 X 再按 ActorId 排序，形成稳定的横向循环选择顺序。
        /// </summary>
        private void RebuildTargetOrder()
        {
            targetOrder = TargetCandidates(TargetingAbility).OrderBy(
                actor => viewCamera.WorldToScreenPoint(World(actor.Position, 0)).x
            ).ThenBy(
                actor => actor.ActorId
            ).Select(
                actor => actor.ActorId
            ).ToArray();
        }

        /// <summary>
        /// 撤销终结按键武装并记下当前帧，要求离开该帧且相关按键松开后才能重新确认。
        /// </summary>
        public void InvalidateInputLatch()
        {
            if (disposed)
            {
                return;
            }

            confirmationArmed = false;
            interactionChangedFrame = Time.frameCount;
        }

        /// <summary>
        /// 仅对仍属本回合的试走角色播放待机，不改变草稿位置或核心事实。
        /// </summary>
        public void StopTrialAnimation()
        {
            if (IsTurnDraftCurrent)
            {
                GetActor(turnDraft.ActorId)?.Play(CharacterMotion.Idle);
            }
        }

        /// <summary>
        /// 仅在当前玩家决策可输入时复用或创建草稿，过期草稿先清理并重新检查门禁。
        /// 从快照固定起点建立显示所有权，默认普攻目标并重建导航可达区，再刷新占位与预演。
        /// 同步预演返回后仍须拥有本次创建的草稿，且输入门禁有效，才返回真。
        /// </summary>
        public bool EnsureTurnDraft()
        {
            if (!CanAcceptBattleInput)
            {
                return false;
            }

            if (IsTurnDraftCurrent)
            {
                return true;
            }

            var expectedBindingId = bindingId;
            var expectedSessionId = session.SessionId;
            ClearDraft();
            // 清理通知也能在同一会话内重入建草稿；槽位已被新调用占用时不再覆盖它。
            if (turnDraft != null
                || !CanAcceptBattleInput
                || bindingId != expectedBindingId
                || session.BindingId != expectedBindingId
                || session.SessionId != expectedSessionId)
            {
                return false;
            }

            var createdDraft = new BattleDemoTurnDraft(session.SessionId, Snapshot, space.MapVersion);
            turnDraft = createdDraft;
            destination = turnDraft.Position;
            GetActor(turnDraft.ActorId).SetPosition(turnDraft.Position);
            GetActor(turnDraft.ActorId).SetFacing(turnDraft.FacingLeft);
            Selection = BattleDemoSelection.Attack;
            selectedAbilityId = BattleAbilityIds.Attack;
            InteractionState = BattleDemoInteractionState.FreePosition;
            RebuildTargetOrder();
            SelectInitialAttackTarget();
            reachableArea ??= createReachableArea();
            reachableArea.Rebuild(turnDraft, Snapshot.GetActor(turnDraft.ActorId).Definition, space, Snapshot);
            UpdateDraftOccupancy();
            InvalidateInputLatch();
            RefreshPreview();
            // 查询会同步通知观察者；旧建立调用不能把故障清理或换绑后的草稿当作自己的结果。
            return CanAcceptBattleInput && OwnsDraft(createdDraft, expectedBindingId);
        }

        /// <summary>
        /// 核对一次同步调用开始时捕获的草稿，防止通知清理或换绑后接管新草稿。
        /// 决策令牌、修订与地图版本仍由 IsTurnDraftCurrent 检查；对象身份不能仅用这些数值替代。
        /// </summary>
        /// <param name="expectedDraft">本次调用实际创建或准备使用的草稿对象。</param>
        /// <param name="expectedBindingId">进入同步调用前拥有的绑定编号。</param>
        private bool OwnsDraft(BattleDemoTurnDraft expectedDraft, long expectedBindingId)
        {
            return !disposed
                && expectedDraft != null
                && bindingId == expectedBindingId
                && session.BindingId == expectedBindingId
                && session.SessionId == expectedDraft.SessionId
                && ReferenceEquals(turnDraft, expectedDraft)
                && IsTurnDraftCurrent;
        }

        /// <summary>
        /// 按距离再按 ActorId 选目标，优先当前射程和视线内的候选；均不可命中时保留最近候选供提示。
        /// </summary>
        private void SelectInitialAttackTarget()
        {
            var decisionActor = Snapshot.GetActor(turnDraft.ActorId);
            var ability = TargetingAbility;
            var candidates = TargetCandidates(ability).OrderBy(actor => actor.Position.DistanceTo(turnDraft.Position)).ThenBy(
                actor => actor.ActorId
            ).ToArray();
            targetActorId = null;
            foreach (var candidate in candidates)
            {
                if (turnDraft.Position.DistanceTo(candidate.Position) <= ability.Targeting.RangeFor(decisionActor)
                    && (!ability.Targeting.RequiresLineOfSight
                    || space.HasLineOfSight(
                    turnDraft.Position,
                    candidate.Position
                )))
                {
                    targetActorId = candidate.ActorId;
                    return;
                }
            }

            if (candidates.Length > 0)
            {
                targetActorId = candidates[0].ActorId;
            }
        }

        /// <summary>
        /// 只维护当前有效草稿；候选失去目标资格时重建顺序并重新选择。
        /// 脏预演按二十赫兹的非缩放时间间隔刷新，终结行动另有同步重验入口。
        /// </summary>
        public void MaintainTargetAndPreview()
        {
            if (!IsTurnDraftCurrent)
            {
                return;
            }

            if (InteractionState != BattleDemoInteractionState.MagicList && (!targetActorId.HasValue || !TargetCandidates(
                TargetingAbility
            ).Any(
                actor => actor.ActorId == targetActorId.Value
            )))
            {
                RebuildTargetOrder();
                SelectInitialAttackTarget();
                previewDirty = true;
            }

            if (previewDirty && Time.unscaledTime >= nextPreviewAt)
            {
                RefreshPreview();
            }
        }

        /// <summary>
        /// 在自由走位或角色瞄准中按方向循环候选，跳过零方向和空集合，返回目标是否被接纳。
        /// </summary>
        public bool CycleAttackTarget(int direction)
        {
            if (!EnsureTurnDraft()
                || (InteractionState != BattleDemoInteractionState.FreePosition
                && InteractionState != BattleDemoInteractionState.ActorAim)
                || direction == 0
                || targetOrder.Length == 0)
            {
                return false;
            }

            var index = Array.IndexOf(targetOrder, targetActorId ?? 0);
            if (index < 0)
            {
                index = direction > 0 ? -1 : 0;
            }

            return SelectTarget(
                targetOrder[(index + (direction > 0 ? 1 : -1) + targetOrder.Length) % targetOrder.Length]
            );
        }

        /// <summary>
        /// 处理本帧键鼠输入，先确保草稿并排除已由 UI 消费的同帧点击。
        /// 终结按键松开后重新武装；取消、菜单、终结操作优先并立即返回，避免同帧额外走一步。
        /// 其余输入用于循环目标、屏幕拾取及按非缩放秒制步长试走或移动地面圆心。
        /// </summary>
        public void ReadBattleInput(Keyboard keys)
        {
            if (!EnsureTurnDraft())
            {
                return;
            }

            var mouse = Mouse.current;
            if (EventSystem.current && EventSystem.current.currentSelectedGameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            // 鼠标悬停 HUD 不阻止键盘；点击 UI 的这一帧留给 UI，终结输入不能多走一步。
            if (lastUiFrame == Time.frameCount || mouse != null && mouse.leftButton.wasPressedThisFrame && PointerOverUi(
                mouse.position.ReadValue()
            ))
            {
                StopTrialAnimation();
                return;
            }

            var commandKeyHeld = keys != null
                && (keys.jKey.isPressed || keys.enterKey.isPressed || keys.gKey.isPressed || keys.qKey.isPressed
                || keys.rKey.isPressed);
            if (!commandKeyHeld && interactionChangedFrame != Time.frameCount)
            {
                confirmationArmed = true;
            }

            var freshCommandInput = confirmationArmed && interactionChangedFrame != Time.frameCount;
            if (freshCommandInput && keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame)
                {
                    CancelSelection();
                    return;
                }

                if (InteractionState == BattleDemoInteractionState.MagicList)
                {
                    if (keys.wKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame)
                    {
                        CycleAbility(-1);
                        return;
                    }

                    if (keys.sKey.wasPressedThisFrame || keys.downArrowKey.wasPressedThisFrame)
                    {
                        CycleAbility(1);
                        return;
                    }
                }

                if (InteractionState == BattleDemoInteractionState.FreePosition && keys.gKey.wasPressedThisFrame)
                {
                    OpenMagicList();
                    return;
                }

                if (keys.jKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame)
                {
                    if (InteractionState == BattleDemoInteractionState.FreePosition)
                    {
                        ExecuteCommand(BattleDemoSelection.Attack);
                    }
                    else
                    {
                        ConfirmSelection();
                    }

                    return;
                }

                if (InteractionState == BattleDemoInteractionState.FreePosition)
                {
                    if (keys.gKey.wasPressedThisFrame)
                    {
                        OpenMagicList();
                        return;
                    }

                    if (keys.qKey.wasPressedThisFrame)
                    {
                        ExecuteCommand(BattleDemoSelection.Defend);
                        return;
                    }

                    if (keys.rKey.wasPressedThisFrame)
                    {
                        ExecuteCommand(BattleDemoSelection.Wait);
                        return;
                    }
                }
            }

            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                CancelSelection();
                return;
            }

            if (keys != null && keys.tabKey.wasPressedThisFrame
                && (InteractionState == BattleDemoInteractionState.FreePosition
                || InteractionState == BattleDemoInteractionState.ActorAim))
            {
                CycleAttackTarget(keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed ? -1 : 1);
            }

            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                var pointerPosition = mouse.position.ReadValue();
                if (!PointerOverUi(pointerPosition))
                {
                    if (InteractionState == BattleDemoInteractionState.FreePosition
                        || InteractionState == BattleDemoInteractionState.ActorAim)
                    {
                        PickTarget(pointerPosition);
                    }
                    else if (InteractionState == BattleDemoInteractionState.GroundAim)
                    {
                        var ray = viewCamera.ScreenPointToRay(pointerPosition);
                        if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var distance))
                        {
                            var groundWorldPoint = ray.GetPoint(distance);
                            ClickGround(new BattlePoint(groundWorldPoint.x, groundWorldPoint.z));
                        }
                    }
                }
            }
            Vector2 input;
            if (keys == null)
            {
                input = Vector2.zero;
            }
            else
            {
                input = new Vector2(
                    (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                    (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0)
                );
            }
            MoveTacticalCursor(input, Time.unscaledDeltaTime);
        }

        /// <summary>
        /// 用屏幕像素坐标显式执行 EventSystem 射线检测，避免仅凭鼠标悬停状态拦截键盘操作。
        /// </summary>
        private static bool PointerOverUi(Vector2 position)
        {
            if (!EventSystem.current)
            {
                return false;
            }

            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
            {
                position = position
            }, hits);
            return hits.Count > 0;
        }

        /// <summary>
        /// 记录本帧由 HUD 消费的交互，使随后场景键鼠读取不重复处理同一次输入。
        /// </summary>
        public void NotifyUiInteraction()
        {
            if (!disposed)
            {
                lastUiFrame = Time.frameCount;
            }
        }

        /// <summary>
        /// 为程序化入口选择指令分类；Magic 打开技能列表，其余只在自由走位接纳。
        /// 兼容 Move 值映射为普攻并刷新预演；实际终结按钮可直接调用 ExecuteCommand。
        /// </summary>
        public bool SelectMenu(BattleDemoSelection value)
        {
            if (!EnsureTurnDraft())
            {
                return false;
            }

            if (value == BattleDemoSelection.Magic)
            {
                return OpenMagicList();
            }

            if (InteractionState != BattleDemoInteractionState.FreePosition)
            {
                return false;
            }

            Selection = value == BattleDemoSelection.Move ? BattleDemoSelection.Attack : value;
            if (Selection == BattleDemoSelection.Defend)
            {
                selectedAbilityId = BattleAbilityIds.Defend;
            }
            else if (Selection == BattleDemoSelection.Wait)
            {
                selectedAbilityId = BattleAbilityIds.Wait;
            }
            else
            {
                selectedAbilityId = BattleAbilityIds.Attack;
            }
            RefreshPreview();
            return true;
        }

        /// <summary>
        /// 从自由走位进入非空授予技能列表，保留试走位置、停止动画并撤销连带确认；不能进入时返回假。
        /// </summary>
        public bool OpenMagicList()
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition)
            {
                return false;
            }

            var abilities = AvailableAbilities;
            if (abilities.Count == 0)
            {
                SetMessage("当前角色没有可用技能。");
                return false;
            }

            StopTrialAnimation();
            Selection = BattleDemoSelection.Magic;
            InteractionState = BattleDemoInteractionState.MagicList;
            if (!abilities.Any(ability => ability.AbilityId == highlightedAbilityId))
            {
                highlightedAbilityId = abilities[0].AbilityId;
            }

            InvalidateInputLatch();
            RefreshPreview();
            return true;
        }

        /// <summary>
        /// 仅在技能列表按目录顺序循环高亮项，不进入瞄准也不提交；方向为零或目录为空返回假。
        /// </summary>
        public bool CycleAbility(int direction)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.MagicList)
            {
                return false;
            }

            var ids = AvailableAbilities.Select(ability => ability.AbilityId).ToArray();
            if (ids.Length == 0 || direction == 0)
            {
                return false;
            }

            var index = Array.IndexOf(ids, highlightedAbilityId);
            highlightedAbilityId = ids[(Math.Max(index, 0) + (direction > 0 ? 1 : -1) + ids.Length) % ids.Length];
            NotifyChanged();
            return true;
        }

        /// <summary>
        /// 使用稳定火球能力编号调用通用技能选择，仍接受当前阶段与授予目录校验。
        /// </summary>
        public bool ChooseFireball()
        {
            return ChooseAbility(BattleAbilityIds.Fireball);
        }

        /// <summary>
        /// 仅在技能列表接纳角色实际被授予的能力编号，按目标规则进入地面或角色瞄准。
        /// 重新构建目标，自身技能固定到源角色，地面技能初始化圆心；保留试走位置并撤销连带确认。
        /// </summary>
        public bool ChooseAbility(string abilityId)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.MagicList || !AvailableAbilities.Any(
                ability => ability.AbilityId == abilityId
            ))
            {
                return false;
            }

            selectedAbilityId = highlightedAbilityId = abilityId;
            var ability = SelectedAbility;
            InteractionState = ability.Targeting.Kind == BattleTargetKind.GroundCircle
                ? BattleDemoInteractionState.GroundAim
                : BattleDemoInteractionState.ActorAim;
            RebuildTargetOrder();
            SelectInitialAttackTarget();
            if (ability.Targeting.Kind == BattleTargetKind.Self)
            {
                targetActorId = turnDraft.ActorId;
            }

            if (InteractionState == BattleDemoInteractionState.GroundAim && !groundTarget.HasValue)
            {
                groundTarget = targetActorId.HasValue ? Snapshot.GetActor(targetActorId.Value).Position : turnDraft.Position;
            }

            Selection = BattleDemoSelection.Magic;
            InvalidateInputLatch();
            RefreshPreview();
            return true;
        }

        /// <summary>
        /// 仅在地面瞄准接纳有限 X/Z 米制圆心并同步预演；自由走位点击空地不会隐式改变站位。
        /// </summary>
        public bool ClickGround(BattlePoint point)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.GroundAim || !point.IsFinite)
            {
                return false;
            }

            groundTarget = point;
            RefreshPreview();
            return true;
        }

        /// <summary>
        /// 仅在自由走位或角色瞄准中接纳当前能力的存活候选；自由态恢复普攻并立即刷新预演。
        /// </summary>
        public bool SelectTarget(int actorId)
        {
            if (!EnsureTurnDraft()
                || (InteractionState != BattleDemoInteractionState.FreePosition
                && InteractionState != BattleDemoInteractionState.ActorAim)
                || !TargetCandidates(TargetingAbility).Any(actor => actor.ActorId == actorId))
            {
                return false;
            }

            targetActorId = actorId;
            if (InteractionState == BattleDemoInteractionState.FreePosition)
            {
                Selection = BattleDemoSelection.Attack;
                selectedAbilityId = BattleAbilityIds.Attack;
            }

            RefreshPreview();
            return true;
        }

        /// <summary>
        /// 在屏幕像素坐标下筛选命中角色，按距角色脚底的屏幕距离再按编号排序。
        /// 半秒内、缩放后六像素内且候选相同的连续点击循环重叠目标；返回所选 ActorId，无命中为零。
        /// </summary>
        public int PickTarget(Vector2 screenPoint)
        {
            if (!EnsureTurnDraft()
                || (InteractionState != BattleDemoInteractionState.FreePosition
                && InteractionState != BattleDemoInteractionState.ActorAim))
            {
                return 0;
            }

            var screenScale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            var hitActorIds = TargetCandidates(TargetingAbility).Where(
                item => ActorScreenRect(item.ActorId, screenScale).Contains(screenPoint)
            ).OrderBy(
                item => Vector2.SqrMagnitude(
                    (Vector2)viewCamera.WorldToScreenPoint(GetActor(item.ActorId).Root.transform.position) - screenPoint
                )
            ).ThenBy(
                item => item.ActorId
            ).Select(
                item => item.ActorId
            ).ToArray();
            if (hitActorIds.Length == 0)
            {
                return 0;
            }

            var repeatedPick = Time.unscaledTime - lastPickTime <= 0.5f && Vector2.Distance(
                lastPickPosition,
                screenPoint
            ) <= 6 * screenScale && hitActorIds.SequenceEqual(lastPickCandidates);
            pickCycle = repeatedPick ? (pickCycle + 1) % hitActorIds.Length : 0;
            lastPickCandidates = hitActorIds;
            lastPickPosition = screenPoint;
            lastPickTime = Time.unscaledTime;
            SelectTarget(hitActorIds[pickCycle]);
            return hitActorIds[pickCycle];
        }

        /// <summary>
        /// 当前草稿有效时停止试走动画；瞄准退回技能列表，其余可取消阶段回到自由走位。
        /// 保留草稿显示位置，恢复相应指令与候选并撤销连带确认；提交中不取消。
        /// </summary>
        public void CancelSelection()
        {
            if (!EnsureTurnDraft())
            {
                return;
            }

            StopTrialAnimation();
            if (InteractionState == BattleDemoInteractionState.Submitting)
            {
                return;
            }

            InteractionState = InteractionState == BattleDemoInteractionState.GroundAim
                || InteractionState == BattleDemoInteractionState.ActorAim
                ? BattleDemoInteractionState.MagicList
                : BattleDemoInteractionState.FreePosition;
            Selection = InteractionState == BattleDemoInteractionState.FreePosition
                ? BattleDemoSelection.Attack
                : BattleDemoSelection.Magic;
            if (InteractionState == BattleDemoInteractionState.FreePosition)
            {
                selectedAbilityId = BattleAbilityIds.Attack;
                RebuildTargetOrder();
                SelectInitialAttackTarget();
            }

            InvalidateInputLatch();
            playSound?.Invoke(BattleDemoSound.Cancel);
            RefreshPreview();
        }

        /// <summary>
        /// 仅从自由走位接纳普攻、防御或待机，更新能力编号后立即走同一终结提交入口。
        /// </summary>
        public bool ExecuteCommand(BattleDemoSelection command)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition)
            {
                return false;
            }

            if (command != BattleDemoSelection.Attack && command != BattleDemoSelection.Defend && command != BattleDemoSelection.Wait)
            {
                return false;
            }

            Selection = command;
            if (command == BattleDemoSelection.Defend)
            {
                selectedAbilityId = BattleAbilityIds.Defend;
            }
            else if (command == BattleDemoSelection.Wait)
            {
                selectedAbilityId = BattleAbilityIds.Wait;
            }
            else
            {
                selectedAbilityId = BattleAbilityIds.Attack;
            }
            return SubmitSelection();
        }

        /// <summary>
        /// 列表中把高亮项确认为瞄准技能，其余阶段调用终结提交；返回该阶段操作是否接纳。
        /// </summary>
        public bool ConfirmSelection()
        {
            if (!EnsureTurnDraft())
            {
                return false;
            }

            if (InteractionState == BattleDemoInteractionState.MagicList)
            {
                return ChooseAbility(highlightedAbilityId);
            }

            return SubmitSelection();
        }

        /// <summary>
        /// 要求当前草稿有效且本帧未终结；先同步重算占位与预演，不使用二十赫兹展示缓存作提交依据。
        /// 合法时携带会话、令牌、状态修订、角色和精确起终点的已显示移动凭证，防止重复播放试走段。
        /// 提交可同步重绑；旧绑定只返回接纳结果，不再写表现。拒绝时保留仍有效的草稿，接纳后清理而不回拉旧起点。
        /// </summary>
        private bool SubmitSelection()
        {
            if (!IsTurnDraftCurrent || InteractionState == BattleDemoInteractionState.Submitting || terminalFrame == Time.frameCount)
            {
                return false;
            }

            var submittedDraft = turnDraft;
            var submittedBindingId = bindingId;
            StopTrialAnimation();
            // 终结操作同步重算，不信任 20 Hz 缓存；无效位置不改站位、不扣费。
            UpdateDraftOccupancy();
            RefreshPreview();
            if (!CanAcceptBattleInput || !OwnsDraft(submittedDraft, submittedBindingId))
            {
                return false;
            }

            if (!CanConfirm)
            {
                SetMessage(submittedDraft.PositionOccupied ? "当前位置与单位重叠，请移开后执行。" : preview?.Message ?? "请先选择有效目标。");
                return false;
            }

            var submittedIntent = CurrentIntent();
            // 凭证描述本回合已显示的精确移动；会话接纳后播放端仅可省略匹配的那一段。
            var presentedMovement = new BattlePresentedMovement(
                submittedDraft.SessionId,
                submittedDraft.DecisionToken,
                submittedDraft.StateRevision,
                submittedDraft.ActorId,
                submittedDraft.TurnOrigin,
                submittedDraft.Position
            );
            terminalFrame = Time.frameCount;
            InteractionState = BattleDemoInteractionState.Submitting;
            InvalidateInputLatch();
            var submissionReply = submit(submittedDraft.SessionId, submittedIntent, presentedMovement);
            // submit 内可同步切换场景；结果仍可返回，但旧交互器不得再清理新绑定的视图。
            if (disposed || bindingId != session.BindingId)
            {
                return submissionReply.Accepted;
            }

            if (!submissionReply.Accepted)
            {
                if (IsTurnDraftCurrent)
                {
                    if (Selection != BattleDemoSelection.Magic)
                    {
                        InteractionState = BattleDemoInteractionState.FreePosition;
                    }
                    else if (SelectedAbility.Targeting.Kind == BattleTargetKind.GroundCircle)
                    {
                        InteractionState = BattleDemoInteractionState.GroundAim;
                    }
                    else
                    {
                        InteractionState = BattleDemoInteractionState.ActorAim;
                    }
                    RefreshPreview();
                }
                else
                {
                    ClearDraft();
                }

                SetMessage(submissionReply.Submission?.Message ?? submissionReply.Reason);
                return false;
            }

            playSound?.Invoke(BattleDemoSound.Confirm);
            ClearDraft();
            return true;
        }

        /// <summary>
        /// 在有效草稿和决策快照前提下构造统一能力意图，使用试走终点，按目标类型携带角色或地面目标。
        /// </summary>
        private BattleActionIntent CurrentIntent()
        {
            var ability = SelectedAbility;
            return BattleActionIntent.UseAbility(
                Snapshot.DecisionActorId.Value,
                Snapshot.DecisionToken.Value,
                ability.AbilityId,
                turnDraft.Position,
                ability.Targeting.Kind == BattleTargetKind.SingleActor ? targetActorId : null,
                ability.Targeting.Kind == BattleTargetKind.GroundCircle ? groundTarget : null
            );
        }

        /// <summary>
        /// 先清缓存并设置下次节流时间，再在有效玩家草稿上通过应用端口预演当前意图。
        /// 查询返回后复核草稿身份；仍有效才接收预演、递增显示修订并生成占位与遮挡提示，最后发布刷新。
        /// </summary>
        private void RefreshPreview()
        {
            preview = null;
            previewDirty = false;
            nextPreviewAt = Time.unscaledTime + PreviewIntervalSeconds;
            if (CanAcceptBattleInput && IsTurnDraftCurrent)
            {
                var evaluatedDraft = turnDraft;
                var evaluatedBindingId = bindingId;
                var previewReply = evaluate(session.SessionId, CurrentIntent());
                if (!OwnsDraft(evaluatedDraft, evaluatedBindingId))
                {
                    // 回调可能已经为新绑定建立了合法预演；旧回复不能再清空或覆盖共享显示状态。
                    return;
                }

                preview = previewReply.Preview;
                turnDraft.PreviewRevision++;
                occludedTargets = InteractionState == BattleDemoInteractionState.GroundAim && groundTarget.HasValue
                    && SelectedAbility.Targeting.RequiresLineOfSight
                    ? string.Join(
                    "、",
                    TargetCandidates(SelectedAbility).Where(
                        enemy => enemy.Position.DistanceTo(groundTarget.Value) <= SelectedAbility.Targeting.Radius && !space.HasLineOfSight(
                            groundTarget.Value,
                            enemy.Position
                        )
                    ).Select(
                        enemy => enemy.Definition.DisplayName
                    )
                ) : "";
                string previewMessage;
                if (InteractionState == BattleDemoInteractionState.MagicList)
                {
                    previewMessage = "选择技能后进入瞄准；Esc 返回走位，站位保留。";
                }
                else if (turnDraft.PositionOccupied)
                {
                    previewMessage = "当前位置与单位重叠，请移开后执行。";
                }
                else
                {
                    previewMessage = preview?.Message ?? previewReply.Reason;
                }
                SetMessage(previewMessage);
            }

            NotifyChanged();
        }

        /// <summary>
        /// 释放本草稿的显示所有权并复位菜单、目标、预演和输入锁存。
        /// 仅当前草稿仍匹配活动会话时恢复固定起点；提交接纳后的修订已改变，不能把已确认位置拉回。
        /// </summary>
        public void ClearDraft()
        {
            if (disposed)
            {
                return;
            }

            StopTrialAnimation();
            // 取消整个场景/决策时才释放显示所有权；接受提交后的修订已变化，不能回拉到旧起点。
            if (IsTurnDraftCurrent && session.Phase == BattleSessionPhase.Active)
            {
                GetActor(turnDraft.ActorId).SetPosition(turnDraft.TurnOrigin);
            }

            turnDraft = null;
            reachableArea?.SetVisible(false);
            Selection = BattleDemoSelection.Attack;
            InteractionState = BattleDemoInteractionState.FreePosition;
            selectedAbilityId = BattleAbilityIds.Attack;
            highlightedAbilityId = null;
            destination = groundTarget = null;
            targetActorId = null;
            preview = null;
            targetOrder = lastPickCandidates = Array.Empty<int>();
            InvalidateInputLatch();
            NotifyChanged();
        }

        /// <summary>
        /// 验证试走短段和候选脚底可行走，再从固定回合起点求完整导航路径。
        /// 输出路径须完整、按角色半径可通行且总米数不超预算；不累计试走轨迹收费，占位在终结前另查。
        /// </summary>
        private bool SpatialCandidate(BattlePoint from, BattlePoint candidate, out BattlePathResult path)
        {
            path = null;
            var actor = Snapshot.GetActor(turnDraft.ActorId);
            var actorDefinition = actor.Definition;
            if (!space.IsPathWalkable(new[] { from, candidate }, actorDefinition.Radius)
                || !space.IsPointWalkable(candidate, actorDefinition.Radius))
            {
                return false;
            }

            path = space.FindPath(turnDraft.TurnOrigin, candidate, actorDefinition.Radius);
            return path.Status == BattlePathStatus.Complete
                && space.IsPathWalkable(path.Points, actorDefinition.Radius)
                && PathLength(path.Points) <= actor.Attributes.MovementBudget;
        }

        /// <summary>
        /// 当前草稿有效时比较终点与其他存活角色半径，按统一米制容差更新占位标志；不拒绝试走显示本身。
        /// </summary>
        private void UpdateDraftOccupancy()
        {
            if (!IsTurnDraftCurrent)
            {
                return;
            }

            var actor = Snapshot.GetActor(turnDraft.ActorId);
            turnDraft.PositionOccupied = Snapshot.Actors.Any(
                other => other.IsAlive && other.ActorId != actor.ActorId && other.Position.DistanceTo(
                    turnDraft.Position
                ) < actor.Definition.Radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres
            );
        }

        /// <summary>
        /// 按相机水平轴把输入与秒制步长换成米制位移；地面瞄准只移动圆心，列表和角色瞄准不移动。
        /// 自由态逐个短段防穿墙并从固定起点验证导航预算，受阻时保留可行前缀并尝试沿轴滑动。
        /// 成功仅更新 Draft、角色显示与预演脏标记，不写核心或推进其他角色；无有效位移返回假。
        /// </summary>
        public bool MoveTacticalCursor(Vector2 input, float deltaTime)
        {
            if (!EnsureTurnDraft() || InteractionState == BattleDemoInteractionState.Submitting)
            {
                return false;
            }

            if (InteractionState == BattleDemoInteractionState.MagicList || InteractionState == BattleDemoInteractionState.ActorAim)
            {
                StopTrialAnimation();
                return false;
            }

            if (!float.IsFinite(input.x)
                || !float.IsFinite(input.y)
                || !float.IsFinite(deltaTime)
                || deltaTime <= 0
                || input.sqrMagnitude == 0)
            {
                StopTrialAnimation();
                return false;
            }

            var normalizedInput = Vector2.ClampMagnitude(input, 1);
            var cameraRight = Vector3.ProjectOnPlane(viewCamera.transform.right, Vector3.up).normalized;
            var cameraForward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up).normalized;
            var frameDisplacement = (cameraRight * normalizedInput.x + cameraForward * normalizedInput.y)
                * (tacticalMoveSpeed * Mathf.Min(deltaTime, BattleDemoGeometry.MaximumTickSeconds));
            if (InteractionState == BattleDemoInteractionState.GroundAim)
            {
                var groundAimCenter = groundTarget ?? turnDraft.Position;
                groundTarget = new BattlePoint(
                    groundAimCenter.X + frameDisplacement.x,
                    groundAimCenter.Z + frameDisplacement.z
                );
                previewDirty = true;
                MaintainTargetAndPreview();
                NotifyChanged();
                return true;
            }

            Selection = BattleDemoSelection.Attack;
            selectedAbilityId = BattleAbilityIds.Attack;
            var positionBeforeMovement = turnDraft.Position;
            var candidatePosition = positionBeforeMovement;
            var substepCount = Mathf.Max(1, Mathf.CeilToInt(frameDisplacement.magnitude / TrialSubstepMetres));
            var substep = new BattlePoint(frameDisplacement.x / substepCount, frameDisplacement.z / substepCount);
            BattlePathResult acceptedPath = null;
            for (var substepIndex = 0; substepIndex < substepCount; substepIndex++)
            {
                var candidate = new BattlePoint(
                    (float)(candidatePosition.X + substep.X),
                    (float)(candidatePosition.Z + substep.Z)
                );
                if (candidate.DistanceTo(turnDraft.TurnOrigin) < OriginSnapMetres)
                {
                    candidate = turnDraft.TurnOrigin;
                }

                if (!SpatialCandidate(candidatePosition, candidate, out var path))
                {
                    // 边界保留可行前缀，尝试沿轴滑动；不越过阻挡去采远处点。
                    candidate = new BattlePoint((float)(candidatePosition.X + substep.X), candidatePosition.Z);
                    if (substep.X == 0 || !SpatialCandidate(candidatePosition, candidate, out path))
                    {
                        candidate = new BattlePoint(candidatePosition.X, (float)(candidatePosition.Z + substep.Z));
                        if (substep.Z == 0 || !SpatialCandidate(candidatePosition, candidate, out path))
                        {
                            break;
                        }
                    }
                }

                candidatePosition = candidate;
                acceptedPath = path;
            }

            if (candidatePosition == positionBeforeMovement)
            {
                StopTrialAnimation();
                return false;
            }

            turnDraft.Position = candidatePosition;
            turnDraft.Path = acceptedPath.Points;
            turnDraft.PathLength = PathLength(acceptedPath.Points);
            destination = candidatePosition;
            var actorView = GetActor(turnDraft.ActorId);
            actorView.SetPosition(candidatePosition);
            var horizontalDisplacement = Vector3.Dot(
                World(candidatePosition, 0) - World(positionBeforeMovement, 0),
                viewCamera.transform.right
            );
            if (Mathf.Abs(horizontalDisplacement) > 0.0001f)
            {
                turnDraft.FacingLeft = horizontalDisplacement < 0;
                actorView.SetFacing(turnDraft.FacingLeft);
            }

            actorView.Play(CharacterMotion.Walk);
            UpdateDraftOccupancy();
            previewDirty = true;
            MaintainTargetAndPreview();
            NotifyChanged();
            return true;
        }

        /// <summary>
        /// 以角色脚底和可见渲染包围盒生成屏幕像素命中区，再按参考分辨率比例加边距。
        /// 限制细长武器扩大的横向范围，避免拾取到相邻角色；角色在相机后方时返回空矩形。
        /// </summary>
        private Rect ActorScreenRect(int actorId, float scale)
        {
            var actor = GetActor(actorId);
            var foot = viewCamera.WorldToScreenPoint(actor.Root.transform.position);
            if (foot.z <= 0)
            {
                return Rect.zero;
            }

            var renderer = actor.View.Animation.GetComponent<Renderer>();
            var min = new Vector2(foot.x - 26 * scale, foot.y - 12 * scale);
            var max = new Vector2(foot.x + 26 * scale, foot.y + 32 * scale);
            if (renderer)
            {
                var bounds = renderer.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var screen = viewCamera.WorldToScreenPoint(
                        bounds.center + Vector3.Scale(
                            bounds.extents,
                            new Vector3(
                                (corner & 1) == 0 ? -1 : 1,
                                (corner & 2) == 0 ? -1 : 1,
                                (corner & 4) == 0 ? -1 : 1
                            )
                        )
                    );
                    if (screen.z <= 0)
                    {
                        continue;
                    }

                    // 保留角色主体命中区，同时限制细长武器把左右范围拉到邻人。
                    min = Vector2.Min(min, new Vector2(Mathf.Max(screen.x, foot.x - 80 * scale), screen.y));
                    max = Vector2.Max(max, new Vector2(Mathf.Min(screen.x, foot.x + 80 * scale), screen.y));
                }
            }

            var padding = PickPaddingReferencePixels * scale;
            return Rect.MinMaxRect(min.x - padding, min.y - padding, max.x + padding, max.y + padding);
        }

        /// <summary>
        /// 组合试走米数、预计移动 AT、目标和技能预演供 HUD 读取；无有效玩家决策时回退宿主提示。
        /// </summary>
        public string SelectionSummary
        {
            get
            {
                if (!CanAcceptBattleInput || !IsTurnDraftCurrent)
                {
                    return readMessage();
                }

                var actor = Snapshot.GetActor(turnDraft.ActorId);
                var text = new StringBuilder(
                    actor.Definition.DisplayName + "  " + SelectionLabel + "    移动 " + turnDraft.PathLength.ToString(
                        "0.00"
                    ) + "/" + actor.Attributes.MovementBudget.ToString("0.0") + " 米"
                );
                text.Append("    预计移动 AT +").Append(
                    Math.Ceiling(turnDraft.PathLength * Snapshot.Definition.Rules.MovementAtPerMetre)
                );
                if (preview?.NextReadyAt != null)
                {
                    text.Append("    预计再次就绪 ").Append(preview.NextReadyAt);
                }

                if (targetActorId.HasValue
                    && (InteractionState == BattleDemoInteractionState.FreePosition
                    || InteractionState == BattleDemoInteractionState.ActorAim))
                {
                    text.Append("\n目标 ").Append(Snapshot.GetActor(targetActorId.Value).Definition.DisplayName).Append(
                        "    距离 "
                    ).Append(
                        turnDraft.Position.DistanceTo(Snapshot.GetActor(targetActorId.Value).Position).ToString("0.00")
                    );
                }

                if (Selection == BattleDemoSelection.Magic)
                {
                    text.Append("\n").Append(SelectedAbility.DisplayName).Append(" EP ").Append(SelectedAbility.EpCost).Append(
                        SelectedAbility.Timing.IsDelayed ? "    预计吟唱完成 " + (preview?.ResolveAt?.ToString() ?? "—") + "（完成时重判）" : ""
                    );
                }

                if (preview != null && preview.PredictedHits.Count > 0)
                {
                    text.Append("    预计命中 ").Append(
                        string.Join(
                            "、",
                            preview.PredictedHits.Select(
                                hit => Snapshot.GetActor(hit.TargetActorId).Definition.DisplayName + " −" + hit.Damage
                            )
                        )
                    );
                }

                if (!string.IsNullOrEmpty(occludedTargets))
                {
                    text.Append("    墙体排除 ").Append(occludedTargets);
                }

                text.Append("\n").Append(readMessage()).Append("    蓝色 可达 / 红色 占位 / 白点 起点 / 青圈 射程 / 绿圈 可施放 / 红圈 无效");
                return text.ToString();
            }
        }

        /// <summary>
        /// 累计空间路径相邻点距离，返回总米数，供移动预算和预计 AT 使用。
        /// </summary>
        private static double PathLength(IReadOnlyList<BattlePoint> points)
        {
            var length = 0d;
            for (var index = 1; index < points.Count; index++)
            {
                length += points[index - 1].DistanceTo(points[index]);
            }

            return length;
        }

        /// <summary>
        /// 把核心 X/Z 米制点转换为 Unity 二维平面表现值。
        /// </summary>
        private static Vector2 Vec(BattlePoint value)
        {
            return new Vector2((float)value.X, (float)value.Z);
        }

        /// <summary>
        /// 把核心 X/Z 点放到给定世界高度 y（米），供方向投影和辅助线使用。
        /// </summary>
        private static Vector3 World(BattlePoint value, float y)
        {
            return new Vector3((float)value.X, y, (float)value.Z);
        }
    }
}
