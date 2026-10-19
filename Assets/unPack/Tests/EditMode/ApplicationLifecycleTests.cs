using ATFramework.Application;
using NUnit.Framework;
using QFramework;

namespace ATFramework.Tests
{
    public sealed class ApplicationLifecycleTests
    {
        [SetUp]
        public void SetUp() => GameArchitecture.ShutdownIfInitialized();

        [TearDown]
        public void TearDown() => GameArchitecture.ShutdownIfInitialized();

        [Test]
        public void StartupPublishesReadyOnceAfterStateChanges()
        {
            var architecture = GameArchitecture.Interface;
            Assert.That(architecture.SendQuery(new IsApplicationReadyQuery()), Is.False);
            var count = 0;
            var subscription = architecture.RegisterEvent<ApplicationReadyEvent>(_ =>
            {
                Assert.That(architecture.SendQuery(new IsApplicationReadyQuery()), Is.True);
                count++;
            });

            try
            {
                architecture.SendCommand(new CompleteApplicationStartupCommand());
                architecture.SendCommand(new CompleteApplicationStartupCommand());
                Assert.That(count, Is.EqualTo(1));
            }
            finally
            {
                subscription.UnRegister();
            }
        }

        [Test]
        public void ReinitializationStartsCleanAndDoesNotReuseEventSubscriptions()
        {
            var first = GameArchitecture.Interface;
            var oldEventCount = 0;
            first.RegisterEvent<ApplicationReadyEvent>(_ => oldEventCount++);
            first.SendCommand(new CompleteApplicationStartupCommand());

            GameArchitecture.ShutdownIfInitialized();
            Assert.That(GameArchitecture.IsInitialized, Is.False);
            GameArchitecture.ShutdownIfInitialized();
            Assert.That(GameArchitecture.IsInitialized, Is.False);

            var second = GameArchitecture.Interface;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.SendQuery(new IsApplicationReadyQuery()), Is.False);
            second.SendCommand(new CompleteApplicationStartupCommand());
            Assert.That(oldEventCount, Is.EqualTo(1));
        }
    }
}
