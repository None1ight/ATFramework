#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    /// <summary>
    /// 使用样例场景和真实会话复现预演中的同步重入，校验旧调用不能继续使用已清理或被替换的草稿。
    /// 测试交互器只借用场景角色、相机和材质，独立拥有其可达区与当前会话绑定。
    /// </summary>
    public sealed class BattleDemoPreviewReentryTests
    {
        // 只用于等待场景资源准备，单位为非缩放秒；查询和重入本身均在同一帧同步执行。
        private const float SceneReadyTimeoutSeconds = 20f;
        // 首次玩家决策之前允许推进的批次数上限，防止初态变化把测试困在推进循环中。
        private const int MaximumOpeningPumps = 64;
        // 沿用真实样例场景的表现对象，由本测试在拆卸阶段销毁。
        private BattleDemoController demo;
        // 从样例借用的实际会话端口；拆卸只解绑本测试仍拥有的绑定。
        private IBattleSessionSystem session;
        // 新交互器借用真实空间，由装饰器仅在指定的核心查询中抛出一次可观测故障。
        private FaultingPointQuerySpace space;
        // 独立创建的测试交互器；其草稿与可达区不与控制器原交互器共享。
        private BattleTurnInteraction interaction;
        // 从真实入场冻结的初态，换绑时重复使用以排除玩法配置差异。
        private BattleInitialSnapshot initial;
        // 当前测试明确建立的绑定编号；其他所有者换入的绑定不能在清理中解绑。
        private long ownedBindingId;
        // 下一次预演端口的一次性同步回调；先清空再调用，允许内部正常建立新草稿。
        private Func<long, BattleActionIntent, BattleSessionReply> nextEvaluation;
        // 终结提交端口的实际调用次数；失效预演必须在触达提交前返回。
        private int submitCalls;
        // 测试绑定建立后的真实会话通知次数，用来确认故障经过了同步 Changed 链路。
        private int sessionNotifications;

        /// <summary>
        /// 加载真实样例并取得冻结初态，再以可控空间和立即完成的表现端口建立本测试拥有的会话。
        /// 原控制器保持旧绑定，测试交互器明确借用当前场景的表现资源。
        /// </summary>
        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity",
                new LoadSceneParameters(LoadSceneMode.Single)
            );
            yield return Until(() => (demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>())
                && demo.GameplayReady);
            demo.DebugSetPaused(false);
            demo.DebugResetDemo();
            demo.AutomaticEnemyTurns = false;
            Assert.That(demo.DebugStartBattle(true), Is.True);
            yield return Until(() => demo.IsBattleInputReady);
            demo.AutomaticPump = false;

            session = demo.Session;
            initial = session.InitialSnapshot;
            space = new FaultingPointQuerySpace(Read<IBattleSpace>(demo, "space"));
            nextEvaluation = null;
            submitCalls = 0;
            sessionNotifications = 0;
            BindAtPlayerDecision();
            session.Changed += CountSessionNotification;
            var originalInteraction = Read<BattleTurnInteraction>(demo, "interaction");
            interaction = new BattleTurnInteraction(
                session,
                space,
                Read<IDictionary<int, BattleDemoActor>>(demo, "actors"),
                demo.ViewCamera,
                () => true,
                Read<Transform>(demo, "runtimeRoot"),
                Read<Material>(demo, "markerMaterial"),
                Evaluate,
                Submit,
                null,
                null,
                () => "",
                Read<float>(originalInteraction, "tacticalMoveSpeed")
            );
        }

        /// <summary>
        /// 先释放本交互器的可达区，再按绑定身份撤销本测试的会话，最后释放场景控制器。
        /// </summary>
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            interaction?.Dispose();
            interaction = null;
            if (session != null)
            {
                session.Changed -= CountSessionNotification;
                if (session.BindingId == ownedBindingId)
                {
                    session.Unbind();
                }
            }

            if (demo)
            {
                UnityEngine.Object.Destroy(demo.gameObject);
            }

            yield return null;
        }

        /// <summary>
        /// 初次草稿预演中的真实空间异常会同步发布故障并清理草稿，建立入口必须返回失败。
        /// </summary>
        [UnityTest]
        public IEnumerator InitialPreviewFaultReturnsFalseAndClearsTheDraft()
        {
            FaultDuringNextEvaluation();
            var accepted = true;
            var notificationsBefore = sessionNotifications;

            Assert.DoesNotThrow(() => accepted = interaction.EnsureTurnDraft());

            Assert.That(accepted, Is.False, "初次预演返回时，建立的草稿已被故障通知清理");
            AssertFaultClearedDraft(notificationsBefore);
            yield return null;
        }

        /// <summary>
        /// 已有草稿的待机终结会同步重算预演；故障通知清理草稿后不得继续读取占位或提交行动。
        /// </summary>
        [UnityTest]
        public IEnumerator TerminalPreviewFaultReturnsFalseWithoutSubmitting()
        {
            Assert.That(interaction.EnsureTurnDraft(), Is.True);
            Assert.That(interaction.TurnDraft, Is.Not.Null);
            FaultDuringNextEvaluation();
            var accepted = true;
            var notificationsBefore = sessionNotifications;

            Assert.DoesNotThrow(() => accepted = interaction.ExecuteCommand(BattleDemoSelection.Wait));

            Assert.That(accepted, Is.False);
            AssertFaultClearedDraft(notificationsBefore);
            yield return null;
        }

        /// <summary>
        /// 初次查询返回前允许实际重绑并建立新草稿；旧建立调用应失败，旧预演不得写入新草稿。
        /// </summary>
        [UnityTest]
        public IEnumerator InitialPreviewRebindPreservesTheReplacementDraftAndPreview()
        {
            var replacement = ReplaceDuringNextEvaluation();
            var accepted = true;

            Assert.DoesNotThrow(() => accepted = interaction.EnsureTurnDraft());

            Assert.That(accepted, Is.False, "旧建立调用不能借用同步回调中新建的草稿宣告成功");
            AssertReplacementPreserved(replacement);
            yield return null;
        }

        /// <summary>
        /// 终结查询返回前实际重绑并建立合法待机草稿，旧终结调用不能覆盖它或把它提交掉。
        /// </summary>
        [UnityTest]
        public IEnumerator TerminalPreviewRebindPreservesTheReplacementDraftWithoutSubmitting()
        {
            Assert.That(interaction.EnsureTurnDraft(), Is.True);
            var replacement = ReplaceDuringNextEvaluation();
            var accepted = true;

            Assert.DoesNotThrow(() => accepted = interaction.ExecuteCommand(BattleDemoSelection.Wait));

            Assert.That(accepted, Is.False, "旧终结输入不能接管同步重入中新建的合法草稿");
            AssertReplacementPreserved(replacement);
            yield return null;
        }

        /// <summary>
        /// 清理草稿的同步 Changed 可以在同一会话与绑定内重建草稿，外层建立入口不得覆盖重入的结果。
        /// </summary>
        [UnityTest]
        public IEnumerator DraftClearingReentryPreservesTheSameBindingReplacementDraft()
        {
            var replacement = new ReplacementPreview();
            var replacementSelection = BattleDemoSelection.Move;
            var originalBindingId = session.BindingId;
            var originalSessionId = session.SessionId;
            Action rebuildDraft = null;
            rebuildDraft = () =>
            {
                // 先解除一次性监听，再递归建立草稿，避免自身重复响应清理与预演通知。
                interaction.Changed -= rebuildDraft;
                Assert.That(interaction.EnsureTurnDraft(), Is.True);
                Assert.That(interaction.SelectMenu(BattleDemoSelection.Wait), Is.True);
                Assert.That(interaction.CanConfirm, Is.True);
                replacement.Draft = interaction.TurnDraft;
                replacement.Preview = interaction.Preview;
                replacement.Snapshot = session.Snapshot;
                replacement.PreviewRevision = replacement.Draft.PreviewRevision;
                replacementSelection = interaction.Selection;
            };
            interaction.Changed += rebuildDraft;
            var accepted = true;
            try
            {
                Assert.DoesNotThrow(() => accepted = interaction.EnsureTurnDraft());
            }
            finally
            {
                interaction.Changed -= rebuildDraft;
            }

            Assert.That(accepted, Is.False, "外层建立调用不能覆盖清理通知中建立的同代草稿");
            Assert.That(session.BindingId, Is.EqualTo(originalBindingId));
            Assert.That(session.SessionId, Is.EqualTo(originalSessionId));
            AssertReplacementPreserved(replacement);
            Assert.That(replacementSelection, Is.EqualTo(BattleDemoSelection.Wait));
            Assert.That(interaction.Selection, Is.EqualTo(replacementSelection));
            yield return null;
        }

        /// <summary>
        /// 仅在核心 Evaluate 即将执行时启用空间故障，避免初态校验和可达区构建提前失败。
        /// </summary>
        private void FaultDuringNextEvaluation()
        {
            nextEvaluation = (sessionId, intent) =>
            {
                space.ThrowOnPointQuery = true;
                return session.Evaluate(sessionId, intent);
            };
        }

        /// <summary>
        /// 先取得旧会话的真实预演，再同步重绑并建立合法待机草稿，最后把旧回复还给原调用。
        /// 返回观察容器供调用结束后比较，内部不修改任何生产字段。
        /// </summary>
        private ReplacementPreview ReplaceDuringNextEvaluation()
        {
            var replacement = new ReplacementPreview();
            nextEvaluation = (sessionId, intent) =>
            {
                var oldReply = session.Evaluate(sessionId, intent);
                Assert.That(oldReply.Preview, Is.Not.Null);
                var oldBindingId = session.BindingId;
                BindAtPlayerDecision();
                Assert.That(session.BindingId, Is.Not.EqualTo(oldBindingId));
                Assert.That(session.SessionId, Is.Not.EqualTo(sessionId));
                interaction.BindCurrentSession();
                Assert.That(interaction.EnsureTurnDraft(), Is.True);
                Assert.That(interaction.SelectMenu(BattleDemoSelection.Wait), Is.True);
                Assert.That(interaction.CanConfirm, Is.True);
                replacement.Draft = interaction.TurnDraft;
                replacement.Preview = interaction.Preview;
                replacement.Snapshot = session.Snapshot;
                replacement.PreviewRevision = replacement.Draft.PreviewRevision;
                Assert.That(replacement.Preview, Is.Not.SameAs(oldReply.Preview));
                return oldReply;
            };
            return replacement;
        }

        /// <summary>
        /// 复用冻结初态建立实际会话并推进到首个玩家决策；立即完成的表现只解除门禁，不递归推进。
        /// </summary>
        private void BindAtPlayerDecision()
        {
            session.Bind(space, new ImmediatePlayback());
            ownedBindingId = session.BindingId;
            Assert.That(session.Begin(initial).Accepted, Is.True);
            for (var pumps = 0; pumps < MaximumOpeningPumps; pumps++)
            {
                var snapshot = session.Snapshot;
                if (snapshot.Phase == BattlePhase.AwaitDecision)
                {
                    Assert.That(snapshot.DecisionActorId.HasValue, Is.True);
                    Assert.That(snapshot.GetActor(snapshot.DecisionActorId.Value).Team, Is.EqualTo(BattleTeam.Player));
                    Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Active));
                    return;
                }

                Assert.That(session.Pump(session.SessionId), Is.True, "冻结的玩家先制初态应能到达玩家决策");
            }

            Assert.Fail("玩家先制初态在限定推进次数内未到达决策");
        }

        /// <summary>
        /// 一次性注入重入后恢复真实查询；先摘下回调，使同步新草稿可以正常 Evaluate。
        /// </summary>
        private BattleSessionReply Evaluate(long sessionId, BattleActionIntent intent)
        {
            var callback = nextEvaluation;
            nextEvaluation = null;
            if (callback != null)
            {
                return callback(sessionId, intent);
            }

            return session.Evaluate(sessionId, intent);
        }

        /// <summary>
        /// 计数后调用真实提交端口，使任何意外继续提交都能被次数和实际快照共同识别。
        /// </summary>
        private BattleSessionReply Submit(long sessionId, BattleActionIntent intent, BattlePresentedMovement movement)
        {
            submitCalls++;
            return session.Submit(sessionId, intent, movement);
        }

        /// <summary>
        /// 确认异常来自真实空间查询，并已通过会话通知清掉草稿与预演，且从未触达提交端口。
        /// </summary>
        private void AssertFaultClearedDraft(int notificationsBefore)
        {
            Assert.That(space.PointQueryFaults, Is.EqualTo(1));
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Faulted));
            Assert.That(session.Snapshot.Phase, Is.EqualTo(BattlePhase.Faulted));
            Assert.That(sessionNotifications, Is.GreaterThan(notificationsBefore));
            Assert.That(Read<BattleDemoTurnDraft>(interaction, "turnDraft"), Is.Null);
            Assert.That(interaction.TurnDraft, Is.Null);
            Assert.That(interaction.Preview, Is.Null);
            Assert.That(submitCalls, Is.Zero);
        }

        /// <summary>
        /// 旧预演返回后，新草稿、预演对象、预演修订和核心快照都必须保持同步重入完成时的值。
        /// </summary>
        private void AssertReplacementPreserved(ReplacementPreview replacement)
        {
            Assert.That(replacement.Draft, Is.Not.Null, "必须真实执行换绑并建立替换草稿");
            Assert.That(session.BindingId, Is.EqualTo(ownedBindingId));
            Assert.That(session.SessionId, Is.EqualTo(replacement.Draft.SessionId));
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Active));
            Assert.That(session.Snapshot, Is.SameAs(replacement.Snapshot));
            Assert.That(interaction.TurnDraft, Is.SameAs(replacement.Draft));
            Assert.That(interaction.Preview, Is.SameAs(replacement.Preview), "旧回复不能覆盖新预演");
            Assert.That(replacement.Draft.PreviewRevision, Is.EqualTo(replacement.PreviewRevision));
            Assert.That(submitCalls, Is.Zero, "旧调用不得提交同步回调中新建的草稿");
        }

        /// <summary>
        /// 记录实际 Changed 发布次数，不对会话或交互器施加额外操作。
        /// </summary>
        private void CountSessionNotification()
        {
            sessionNotifications++;
        }

        /// <summary>
        /// 只读借用现有场景与交互器的私有接线；字段缺失时立即报告测试前提变化。
        /// </summary>
        private static T Read<T>(object owner, string field)
        {
            var info = owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(info, Is.Not.Null, field);
            return (T)info.GetValue(owner);
        }

        /// <summary>
        /// 等待真实场景生命周期达到测试前提，超时以明确断言终止。
        /// </summary>
        private static IEnumerator Until(Func<bool> ready)
        {
            var deadline = Time.realtimeSinceStartup + SceneReadyTimeoutSeconds;
            while (!ready())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Demo 未到达目标生命周期");
                yield return null;
            }
        }

        /// <summary>
        /// 保存同步换绑结束时观察到的对象身份与修订，仅供旧查询返回后的回归断言使用。
        /// </summary>
        private sealed class ReplacementPreview
        {
            // 同步回调中新建的草稿，旧输入必须保留其所有权。
            public BattleDemoTurnDraft Draft;
            // 新草稿最后一次实际查询的预演对象，不能被旧会话回复替换。
            public BattlePreview Preview;
            // 新会话当前核心快照，旧终结输入不应推进它。
            public BattleViewSnapshot Snapshot;
            // 回调结束时的新草稿预演修订，旧回复不得额外递增。
            public long PreviewRevision;
        }

        /// <summary>
        /// 借用真实导航空间，仅在明确启用后让点查询抛错，以经过真实核心故障与会话通知链。
        /// </summary>
        private sealed class FaultingPointQuerySpace : IBattleSpace
        {
            // 场景拥有的真实空间，装饰器不释放它。
            private readonly IBattleSpace inner;

            /// <summary>保留真实地图版本，避免故障注入以外的草稿失效原因。</summary>
            public long MapVersion => inner.MapVersion;

            /// <summary>由一次性预演回调启用，初态校验和可达区建立期间保持关闭。</summary>
            public bool ThrowOnPointQuery { get; set; }

            /// <summary>实际抛出点查询异常的次数，证明测试经过了核心查询。</summary>
            public int PointQueryFaults { get; private set; }

            /// <summary>
            /// 借用实际场景空间，测试装饰器仅控制故障发生时机。
            /// </summary>
            public FaultingPointQuerySpace(IBattleSpace inner)
            {
                this.inner = inner;
            }

            /// <summary>
            /// 原样委托米制寻路，不改变初态与可达区的导航行为。
            /// </summary>
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                return inner.FindPath(start, destination, actorRadius);
            }

            /// <summary>
            /// 正常时借用真实点查询；启用故障后记录次数并抛出核心可捕获的空间异常。
            /// </summary>
            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                if (ThrowOnPointQuery)
                {
                    PointQueryFaults++;
                    throw new InvalidOperationException("预演重入测试：点查询故障");
                }

                return inner.IsPointWalkable(point, actorRadius);
            }

            /// <summary>
            /// 保留真实路径整段校验，避免测试绕开样例地图约束。
            /// </summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                return inner.IsPathWalkable(path, actorRadius);
            }

            /// <summary>
            /// 保留真实视线查询，使目标选择和实际预演使用同一场景规则。
            /// </summary>
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return inner.HasLineOfSight(start, destination);
            }
        }

        /// <summary>
        /// 不持有动画状态的同步完成端口，隔离测试中的表现等待，同时保留真实会话批次门禁。
        /// </summary>
        private sealed class ImmediatePlayback : IBattlePlayback
        {
            /// <summary>
            /// 立即回报批次完成，仅解除本次表现门禁，不主动推进下一核心阶段。
            /// </summary>
            public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed)
            {
                completed(BattlePlaybackStatus.Completed);
            }

            /// <summary>
            /// 该端口没有未完成的动画或回调，解绑时无待取消状态。
            /// </summary>
            public void Cancel()
            {
            }

            /// <summary>
            /// 该端口不保存时间推进状态，所有批次已在 Play 内同步完成。
            /// </summary>
            public void SetPaused(bool paused)
            {
            }
        }
    }
}
#endif
