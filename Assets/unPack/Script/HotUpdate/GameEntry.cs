using ATFramework.Application;
using ATFramework.HotUpdate.Battle;
using QFramework;
using UnityEngine;

namespace ATFramework.HotUpdate
{
    public static class GameEntry
    {
        public const string ReadyLog = "[ATFramework] Hot-update entry ready.";

        public static void Start()
        {
            var architecture = GameArchitecture.Interface;
            if (architecture.GetSystem<IBattleSessionSystem>() == null)
                architecture.RegisterSystem<IBattleSessionSystem>(new BattleSessionSystem());
            GameArchitecture.Interface.SendCommand(new CompleteApplicationStartupCommand());
            Debug.Log(ReadyLog);
        }
    }
}
