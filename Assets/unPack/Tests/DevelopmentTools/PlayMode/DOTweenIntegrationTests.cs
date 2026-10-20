using System.Collections;
using DG.Tweening;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ATFramework.Tests.DevelopmentTools
{
    public sealed class DOTweenIntegrationTests
    {
        [UnityTest]
        public IEnumerator UiTweenRunsWhilePausedAndIsKilledWithItsOwner()
        {
            var owner = new GameObject("DOTween integration", typeof(CanvasGroup));
            var originalTimeScale = Time.timeScale;
            Tween tween = null;
            try
            {
                var group = owner.GetComponent<CanvasGroup>();
                group.alpha = 0;
                Time.timeScale = 0;
                var completed = false;
                tween = group.DOFade(1, 0.05f).SetUpdate(true).SetAutoKill(false)
                    .SetLink(owner, LinkBehaviour.KillOnDestroy).OnComplete(() => completed = true);
                var deadline = Time.realtimeSinceStartup + 3;
                while (!completed && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(completed, Is.True);
                Assert.That(group.alpha, Is.EqualTo(1).Within(0.001));
                Object.Destroy(owner);
                yield return null;
                yield return null;
                Assert.That(tween.IsActive(), Is.False);
            }
            finally
            {
                Time.timeScale = originalTimeScale;
                tween?.Kill();
                if (owner) Object.Destroy(owner);
            }
        }
    }
}
