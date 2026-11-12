using System;
using System.Globalization;
using ATFramework.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace ATFramework.Unity.Battle.UI
{
    public sealed partial class BattleDemoPanel
    {
        [Serializable]
        public sealed class TimelineRow
        {
            public GameObject Root;
            public Image Background;
            public Image Accent;
            public Image Portrait;
            public Text Order;
            public Text Name;
            public Text Time;
            public Text State;
        }

        [Serializable]
        public sealed class ActorPortrait
        {
            public int ActorId;
            public string DisplayName;
            public Sprite Portrait;
        }

        public const int TimelineCapacity = 9;
        public const float TimelineRowHeight = 60;
        public const float TimelineVerticalPadding = 94;
        public TimelineRow[] TimelineRows = Array.Empty<TimelineRow>();
        public ActorPortrait[] TimelinePortraits = Array.Empty<ActorPortrait>();
        public Text TimelineClock;
        public Text TimelineEmpty;

        private static readonly Color PlayerTimelineTint = new Color(0.28f, 0.83f, 0.95f);
        private static readonly Color EnemyTimelineTint = new Color(1f, 0.43f, 0.36f);
        private static readonly Color CurrentTimelineTint = new Color(1f, 0.82f, 0.43f);

        /// <summary>按核心快照的原始排程顺序投影；AT 是逻辑刻度，不转换成现实秒数。</summary>
        private void RefreshTimeline(BattleViewSnapshot snapshot)
        {
            if (TimelineClock)
            {
                TimelineClock.text = "AT  " + snapshot.At.ToString("D4", CultureInfo.InvariantCulture);
            }

            var rowIndex = 0;
            if (snapshot.DecisionActorId.HasValue && rowIndex < TimelineRows.Length)
            {
                BindTimelineRow(TimelineRows[rowIndex++], snapshot, snapshot.DecisionActorId.Value,
                    snapshot.At, "行动中", true, 0);
            }

            foreach (var entry in snapshot.Timeline)
            {
                if (rowIndex >= TimelineRows.Length)
                {
                    break;
                }

                var state = entry.Kind switch
                {
                    BattleTimelineKind.CastComplete => "咏唱完成",
                    BattleTimelineKind.StatusTick => "状态生效",
                    BattleTimelineKind.BuffTick => "Buff 生效",
                    BattleTimelineKind.BuffExpire => "Buff 到期",
                    _ => "行动就绪"
                };
                BindTimelineRow(TimelineRows[rowIndex], snapshot, entry.ActorId,
                    entry.At, state, false, rowIndex + (snapshot.DecisionActorId.HasValue ? 0 : 1));
                rowIndex++;
            }

            for (var index = rowIndex; index < TimelineRows.Length; index++)
            {
                TimelineRows[index].Root.SetActive(false);
            }

            ((RectTransform)TimelineArea.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                TimelineVerticalPadding + Math.Max(1, rowIndex) * TimelineRowHeight);

            if (TimelineEmpty)
            {
                TimelineEmpty.gameObject.SetActive(rowIndex == 0);
                TimelineEmpty.text = snapshot.Result != null ? "战斗结束" : "等待下一次行动";
            }
        }

        private void BindTimelineRow(TimelineRow row, BattleViewSnapshot snapshot, int actorId,
            long at, string state, bool current, int order)
        {
            var actor = snapshot.GetActor(actorId);
            var portrait = FindTimelinePortrait(actorId);
            var teamTint = actor.Team == BattleTeam.Player ? PlayerTimelineTint : EnemyTimelineTint;
            var accent = current ? CurrentTimelineTint : teamTint;
            row.Root.SetActive(true);
            row.Background.color = current
                ? new Color(0.2f, 0.17f, 0.105f, 0.96f)
                : new Color(0.045f, 0.075f, 0.115f, 0.92f);
            row.Accent.color = accent;
            row.Order.text = current ? "▶" : order.ToString("D2", CultureInfo.InvariantCulture);
            row.Order.color = accent;
            row.Name.text = !string.IsNullOrEmpty(portrait?.DisplayName)
                ? portrait.DisplayName : actor.Definition.DisplayName;
            row.Time.text = current ? "NOW  ·  AT " + at.ToString(CultureInfo.InvariantCulture)
                : "+" + Math.Max(0, at - snapshot.At).ToString(CultureInfo.InvariantCulture)
                    + " AT   /   " + at.ToString(CultureInfo.InvariantCulture);
            row.Time.color = current ? CurrentTimelineTint : new Color(0.86f, 0.92f, 0.98f);
            row.State.text = state;
            row.State.color = teamTint;
            row.Portrait.sprite = portrait?.Portrait;
            row.Portrait.enabled = row.Portrait.sprite;
            row.Portrait.color = Color.white;
        }

        private ActorPortrait FindTimelinePortrait(int actorId)
        {
            foreach (var binding in TimelinePortraits)
            {
                if (binding.ActorId == actorId)
                {
                    return binding;
                }
            }

            return null;
        }
    }
}
