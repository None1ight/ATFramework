using System.Collections;
using ATFramework.Application;
using NUnit.Framework;
using QFramework;
using UnityEditor;
using UnityEngine.TestTools;

namespace ATFramework.Tests
{
    public sealed class EditorPlaySessionTests
    {
        [UnityTest]
        public IEnumerator ConsecutivePlaySessionsInitializeAndShutdownCleanly()
        {
            Assert.That(EditorSettings.enterPlayModeOptionsEnabled &&
                        EditorSettings.enterPlayModeOptions.HasFlag(EnterPlayModeOptions.DisableDomainReload),
                Is.False, "当前 QF 接入要求 Play 时进行域重载");

            yield return new EnterPlayMode();
            yield return null;
            Assert.That(GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery()), Is.True);
            yield return new ExitPlayMode();
            Assert.That(GameArchitecture.IsInitialized, Is.False);

            yield return new EnterPlayMode();
            yield return null;
            Assert.That(GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery()), Is.True);
            yield return new ExitPlayMode();
            Assert.That(GameArchitecture.IsInitialized, Is.False);
        }
    }
}
