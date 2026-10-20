using System;
using System.Linq;
using ATFramework.Editor.DevelopmentTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using Object = UnityEngine.Object;

namespace ATFramework.Tests.DevelopmentTools
{
    public sealed class DevelopmentToolsTests
    {
        private string root;

        [SetUp]
        public void SetUp()
        {
            root = "Assets/__DevelopmentToolsTest_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", root.Substring("Assets/".Length));
            foreach (var folder in new[] { "A", "AB", "B" })
                AssetDatabase.CreateFolder(root, folder);
        }

        [TearDown]
        public void TearDown() => AssetDatabase.DeleteAsset(root);

        [Test]
        public void FolderBoundaryDoesNotConfusePrefixes()
        {
            Assert.That(DependencyAudit.IsWithinFolder(root + "/AB/mesh.asset", root + "/A"), Is.False);
            Assert.That(DependencyAudit.IsWithinFolder(root + "/A/mesh.asset", root + "/A/"), Is.True);
        }

        [Test]
        public void MultipleSelectedFoldersFormOneBoundary()
        {
            var mesh = CreateMesh(root + "/B/mesh.asset");
            CreatePrefab(root + "/A/object.prefab", mesh);
            var oneFolder = DependencyAudit.FindExternalDependencies(new[] { root + "/A" });
            Assert.That(oneFolder, Does.Contain(root + "/B/mesh.asset"));
            var twoFolders = DependencyAudit.FindExternalDependencies(new[] { root + "/A", root + "/B" });
            Assert.That(twoFolders, Does.Not.Contain(root + "/B/mesh.asset"));
        }

        [Test]
        public void RefreshRemovesOldReverseReferencesAndDeletedAssets()
        {
            var meshPath = root + "/B/mesh.asset";
            var prefabPath = root + "/A/object.prefab";
            var mesh = CreateMesh(meshPath);
            CreatePrefab(prefabPath, mesh);
            var meshGuid = AssetDatabase.AssetPathToGUID(meshPath);
            var prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
            var graph = new ReferenceFinderData();
            Assert.That(graph.CollectDependenciesInfo(new[] { prefabPath, meshPath }, false), Is.True);
            Assert.That(graph.assetDict[meshGuid].references, Does.Contain(prefabGuid));

            CreatePrefab(prefabPath, null);
            graph.CollectDependenciesInfo(new[] { prefabPath, meshPath }, false);
            Assert.That(graph.assetDict[meshGuid].references, Does.Not.Contain(prefabGuid));
            AssetDatabase.DeleteAsset(meshPath);
            graph.CollectDependenciesInfo(new[] { prefabPath }, false);
            Assert.That(graph.assetDict.ContainsKey(meshGuid), Is.False);
        }

        [Test]
        public void ImportedEditorWindowsCanBeCreated()
        {
            var names = new[] {
                typeof(ReferenceFinderWindow).FullName,
                "Unity.MemoryProfiler.Editor.MemoryProfilerWindow"
            };
            foreach (var name in names)
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name))
                    .FirstOrDefault(t => t != null);
                Assert.That(type, Is.Not.Null, name);
                var window = ScriptableObject.CreateInstance(type) as EditorWindow;
                Assert.That(window, Is.Not.Null, name);
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void ProBuilderCreatesEditableGeometry()
        {
            var mesh = ShapeGenerator.CreateShape(ShapeType.Cube);
            try
            {
                Assert.That(mesh.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(0));
                Assert.That(mesh.faceCount, Is.GreaterThan(0));
                Assert.That(mesh.GetComponent<MeshRenderer>().sharedMaterial, Is.Not.Null);
            }
            finally { Object.DestroyImmediate(mesh.gameObject); }
        }

        private static Mesh CreateMesh(string path)
        {
            var mesh = new Mesh { name = "Test mesh", vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 } };
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void CreatePrefab(string path, Mesh mesh)
        {
            var go = new GameObject("Dependency test", typeof(MeshFilter));
            try
            {
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
