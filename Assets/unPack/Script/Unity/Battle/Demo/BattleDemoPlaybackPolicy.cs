using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Application;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Demo 表现活动时间策略；正常预算在开播时冻结，等待本身不能续期。</summary>
    public static class BattleDemoPlaybackPolicy
    {
        // 每帧最多推进 0.05 活动秒。低于 20 FPS 时表现和看门狗一起放慢，暂停不推进。
        public const float MaximumFrameStepSeconds = 0.05f;
        // 沿用原播放器支持的 0.1 米/活动秒下限，避免极小 float 位移被坐标舍入吞掉而永久不前进。
        public const float MinimumMovementSpeedMetresPerActiveSecond = 0.1f;
        // 每个阶段的固定表现时长，单位活动秒；不控制核心结算时机。
        public const float AttackPresentationSeconds = 0.28f;
        public const float OtherActionPresentationSeconds = 0.12f;
        public const float CastPresentationSeconds = 0.3f;
        public const float DamagePresentationSeconds = 0.22f;
        public const float DeathPresentationSeconds = 0.28f;
        public const float BattleEndPresentationSeconds = 0.45f;
        // 只给丢回调、异常协程等额外等待留余量，不能当成整批正常播放时长。
        public const float NormalExtraWaitSeconds = 3f;
        public const float FireballExtraWaitSeconds = 5f;
        public const float MovementArrivalToleranceMetres = 0.001f;

        public static float FrameStepSeconds(float unscaledDeltaTime) =>
            Math.Max(0, Math.Min(unscaledDeltaTime, MaximumFrameStepSeconds));

        public static void ValidateMovementSpeed(float speed)
        {
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < MinimumMovementSpeedMetresPerActiveSecond)
                throw new ArgumentOutOfRangeException(nameof(speed), "表现移动速度必须为有限数且不小于 " + MinimumMovementSpeedMetresPerActiveSecond + " 米/活动秒。");
        }

        public static float ActionDurationSeconds(BattleCommandKind? command) =>
            command == BattleCommandKind.Attack ? AttackPresentationSeconds : OtherActionPresentationSeconds;

        public static float ExtraWaitSeconds(BattleEventBatch batch) =>
            BattleDemoPresentationRegistry.CreateDefault().Build(batch, 1, new Dictionary<int, BattlePoint>()).ExtraWaitSeconds;

        /// <summary>兼容预算查询；与实际播放器共用注册处理器生成的步骤，不维护事件分支副本。</summary>
        public static double NormalDurationSeconds(BattleEventBatch batch, float speed,
            IDictionary<int, BattlePoint> initialViewPositions, BattleMovementReceipt receipt = null, long sessionId = 0) =>
            BattleDemoPresentationRegistry.CreateDefault().Build(batch, speed, initialViewPositions,
                receipt: receipt, sessionId: sessionId).NormalDurationSeconds;
    }
}
