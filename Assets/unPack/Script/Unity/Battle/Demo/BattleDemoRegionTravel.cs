using System;
using ATFramework.Application;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ATFramework.Unity.Battle.Demo
{
    public sealed partial class BattleDemoController
    {
        [SerializeField] private BattleDemoRegion region;
        private BattleDemoJourney journey;
        private bool travelling;

        public BattleDemoRegion Region => region;
        public bool IsTravelling => travelling;
        public string RegionName => region ? region.DisplayName : "森林营地";
        public string InvestigationTitle => region ? region.InvestigationTitle : "调查石碑";
        public string InvestigationText => region ? region.InvestigationText : "石碑上刻着旧日旅人的路线。前方有魔物出没。";
        public bool RegionEnemiesCleared => exploration?.EnemiesCleared ?? false;
        public string TravelHint => NearestExit() is BattleDemoRegionExit exit
            ? "F 前往" + exit.Destination.DisplayName + " · " : "";

        public void ConfigureRegion(BattleDemoRegion value)
        {
            if (GameplayReady)
            {
                throw new InvalidOperationException("区域只能在场景准备前绑定。");
            }

            region = value;
        }

        private BattleDemoRegionExit NearestExit()
        {
            if (!region || Mode != BattleDemoMode.Exploration || exploration == null || travelling)
            {
                return null;
            }

            var leader = GetActor(LeaderActorId);
            BattleDemoRegionExit nearest = null;
            var nearestDistance = float.MaxValue;
            foreach (var exit in region.Exits)
            {
                var distance = Vector2.Distance(leader.Point, exit.Position);
                if (distance <= exit.RadiusMeters && distance < nearestDistance)
                {
                    nearest = exit;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }

        /// <summary>使用与 F 键相同的距离和生命周期门禁；接纳后等待场景自己的 Start 完成绑定。</summary>
        public bool TryTravelToExit()
        {
            if (!GameplayReady || Paused || travelling || Mode != BattleDemoMode.Exploration
                || exploration.IsAttacking || !(interaction?.IsInputUnlocked ?? false)
                || Run != null && Run.EncounterPhase != RunEncounterPhase.None)
            {
                return false;
            }

            var exit = NearestExit();
            if (exit == null)
            {
                return false;
            }

            if (!UnityEngine.Application.CanStreamedLevelBeLoaded(exit.Destination.ScenePath))
            {
                SetMessage("目标场景未加入 Build Settings：" + exit.Destination.DisplayName);
                return false;
            }

            journey.Save(region.RegionId, exploration.EnemiesCleared, InvestigationRead);
            journey.Stage(exit);
            travelling = true;
            exploration.Stop();
            try
            {
                var operation = SceneManager.LoadSceneAsync(exit.Destination.ScenePath, LoadSceneMode.Single);
                if (operation == null)
                {
                    throw new InvalidOperationException("Unity 未接纳场景加载请求。");
                }

                return true;
            }
            catch (Exception error)
            {
                travelling = false;
                BattleDemoJourney.ClearPending();
                SetMessage("切换失败：" + error.Message);
                return false;
            }
        }

        private void RestoreRegionProgress()
        {
            if (!region)
            {
                return;
            }

            var progress = journey.GetProgress(region.RegionId);
            encounter.RestoreRegionProgress(progress?.EnemiesCleared ?? false, progress?.InvestigationRead ?? false);
        }
    }
}
