using System;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ATFramework.Tests
{
    public sealed class ForestClearingSettingsTests
    {
        [Test]
        public void InvalidPaletteAndCollapsedRoadAreRejectedBeforeGeneration()
        {
            var settings = ScriptableObject.CreateInstance<ForestClearingSettings>();
            try
            {
                Assert.DoesNotThrow(settings.ValidateOrThrow);
                var original = settings.GrassColor;
                settings.GrassColor = new Color(float.NaN, 0, 0);
                Assert.Throws<InvalidOperationException>(settings.ValidateOrThrow);
                settings.GrassColor = original;
                settings.PathCentersXZ[1] = settings.PathCentersXZ[0];
                Assert.Throws<InvalidOperationException>(settings.ValidateOrThrow);
            }
            finally { Object.DestroyImmediate(settings); }
        }
    }
}
