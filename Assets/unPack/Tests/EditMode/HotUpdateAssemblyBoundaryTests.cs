using System.Linq;
using NUnit.Framework;
using UnityEditor.Compilation;

namespace ATFramework.Tests
{
    public sealed class HotUpdateAssemblyBoundaryTests
    {
        [Test]
        public void AotAssembliesDoNotReferenceHotUpdateAssembly()
        {
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player);
            Assert.That(assemblies.Any(value => value.name == "ATFramework.HotUpdate"), Is.True);

            foreach (var assembly in assemblies.Where(value => value.name != "ATFramework.HotUpdate"))
            {
                Assert.That(assembly.assemblyReferences.Any(value => value.name == "ATFramework.HotUpdate"),
                    Is.False, $"{assembly.name} 不得反向依赖热更新程序集");
            }
        }
    }
}
