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

        public static float ExtraWaitSeconds(BattleEventBatch batch)
        {
            foreach (var item in batch.Events)
                if (item.Command == BattleCommandKind.Fireball || item.Kind == BattleEventKind.CastStarted ||
                    item.Kind == BattleEventKind.CastCompleted)
                    return FireballExtraWaitSeconds;
            return NormalExtraWaitSeconds;
        }

        /// <summary>
        /// 按视图起点、整条路径/速度和实际串行阶段求正常活动秒预算。
        /// 每个可能 yield 的阶段另留一帧上限，覆盖路径点和延时的帧取整；不依赖后续进度续期。
        /// </summary>
        public static double NormalDurationSeconds(BattleEventBatch batch, float speed,
            IDictionary<int, BattlePoint> initialViewPositions, BattleMovementReceipt receipt = null, long sessionId = 0)
        {
            ValidateMovementSpeed(speed);
            var positions = new Dictionary<int, BattlePoint>(initialViewPositions);
            double seconds = MaximumFrameStepSeconds; // 开播固定异步门禁的一帧。
            foreach (var item in batch.Events)
            {
                var hasActor = item.ActorId.HasValue && positions.ContainsKey(item.ActorId.Value);
                switch (item.Kind)
                {
                    case BattleEventKind.Moved:
                        if (!hasActor) break;
                        if (receipt != null && receipt.Matches(sessionId, batch, item))
                        { positions[item.ActorId.Value] = item.After.Position; receipt = null; break; }
                        var point = positions[item.ActorId.Value];
                        foreach (var destination in item.Path)
                        {
                            var dx = destination.X - point.X;
                            var dz = destination.Z - point.Z;
                            seconds += Math.Sqrt(dx * dx + dz * dz) / speed + MaximumFrameStepSeconds;
                            point = destination;
                        }
                        positions[item.ActorId.Value] = item.After == null ? point : item.After.Position;
                        break;
                    case BattleEventKind.ActionStarted:
                        if (hasActor) seconds += ActionDurationSeconds(item.Command) + MaximumFrameStepSeconds;
                        break;
                    case BattleEventKind.CastStarted:
                    case BattleEventKind.CastCompleted:
                        seconds += CastPresentationSeconds + MaximumFrameStepSeconds;
                        break;
                    case BattleEventKind.DamageApplied:
                        seconds += DamagePresentationSeconds + MaximumFrameStepSeconds;
                        break;
                    case BattleEventKind.ActorDied:
                        seconds += DeathPresentationSeconds + MaximumFrameStepSeconds;
                        break;
                    case BattleEventKind.BattleEnded:
                        seconds += BattleEndPresentationSeconds + MaximumFrameStepSeconds;
                        break;
                }
            }
            return seconds;
        }
    }
}
