using ATFramework.Application;
using QFramework;
using UnityEngine;

namespace ATFramework.HotUpdate
{
    public static class GameEntry
    {
        public const string ReadyLog = "[ATFramework] Hot-update entry ready.";

        public static void Start()
        {
            GameArchitecture.Interface.SendCommand(new CompleteApplicationStartupCommand());
            Debug.Log(ReadyLog);
        }
    }
}
