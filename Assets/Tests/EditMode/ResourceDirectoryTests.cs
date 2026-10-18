using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using QFramework;

namespace ATFramework.Tests
{
    public sealed class ResourceDirectoryTests
    {
        [Test]
        public void MissingOptionalAssetBundleDirectoryProducesNoResults()
        {
            var absentDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var results = new List<string>();
            Assert.DoesNotThrow(() => AssetBundlePathHelper.GetFileInFolder(absentDirectory, "*.bin", results));
            Assert.That(results, Is.Empty);
        }
    }
}
