using System;
using System.Linq;
using System.Reflection;

namespace ATFramework.Unity
{
    /// <summary>调用已加载的业务程序集；不建立 AOT 到热更程序集的编译依赖。</summary>
    public static class HotUpdateEntryPoint
    {
        public const string AssemblyName = "ATFramework.HotUpdate";

        public static void Run()
        {
            // 当前预接入阶段：Editor / Mono 由 Unity 加载包内程序集。
            // IL2CPP 热更新需先安装兼容运行时、补充 AOT 元数据并加载 DLL，尚未启用。
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .SingleOrDefault(value => value.GetName().Name == AssemblyName);
            if (assembly == null)
                throw new InvalidOperationException($"{AssemblyName} 尚未加载；当前仅验证 Editor / Mono 预接入路径。");

            var type = assembly.GetType("ATFramework.HotUpdate.GameEntry", throwOnError: true);
            var method = type.GetMethod("Start", BindingFlags.Public | BindingFlags.Static,
                binder: null, types: Type.EmptyTypes, modifiers: null);
            if (method == null) throw new MissingMethodException(type.FullName, "Start");

            method.Invoke(null, null);
        }
    }
}
