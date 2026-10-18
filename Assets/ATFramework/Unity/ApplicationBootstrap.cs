using ATFramework.Application;
using QFramework;
using UnityEngine;

namespace ATFramework.Unity
{
    /// <summary>任意场景进入 Play 时自动创建，切场景时保留。</summary>
    public sealed class ApplicationBootstrap : MonoBehaviour
    {
        public const string ReadyLog = "[ATFramework] QFramework application ready.";
        private static ApplicationBootstrap s_Instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetApplication()
        {
            GameArchitecture.ShutdownIfInitialized();
            s_Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (s_Instance) return;
            new GameObject("ATFramework.Application").AddComponent<ApplicationBootstrap>();
        }

        private void Awake()
        {
            if (s_Instance && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            s_Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            if (s_Instance != this) return;

            var architecture = GameArchitecture.Interface;
            // 当前使用内置 Resources；接入外部 AssetBundle 后再增加异步就绪门槛。
            ResKit.Init();
            architecture.SendCommand(new CompleteApplicationStartupCommand());
            Debug.Log(ReadyLog);
        }

        private void OnApplicationQuit() => Shutdown();
        private void OnDestroy() => Shutdown();

        private void Shutdown()
        {
            if (s_Instance != this) return;
            GameArchitecture.ShutdownIfInitialized();
            s_Instance = null;
        }
    }
}
