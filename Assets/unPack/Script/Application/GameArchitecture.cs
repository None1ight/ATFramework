using QFramework;

namespace ATFramework.Application
{
    /// <summary>应用模块的组装入口；后续在这里注册战斗会话服务。</summary>
    public sealed class GameArchitecture : Architecture<GameArchitecture>
    {
        public static bool IsInitialized => mArchitecture != null;

        protected override void Init()
        {
            RegisterModel<IApplicationModel>(new ApplicationModel());
        }

        public static void ShutdownIfInitialized()
        {
            // 退出时不能访问 Interface，否则会意外创建一个新实例。
            mArchitecture?.Deinit();
        }
    }
}
