using System;
using ATFramework.Editor.Actors;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ATFramework.Tests.Actors.Editor
{
    /// <summary>验证实际 Prefab 克隆只属于 PreviewScene，切换和关闭释放克隆与预览场景。</summary>
    public sealed class ActorPrefabPreviewTests
    {
        /// <summary>切换与重复释放均销毁旧克隆，同时保持源资产和当前用户场景不变。</summary>
        [Test]
        public void TargetSwitchAndDisposeReleaseOwnedPreviewObjects()
        {
            var path = "Assets/unPack/Tests/Actors/Editor/ActorPreviewFixture_" + Guid.NewGuid().ToString("N") + ".prefab";
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var preview = new ActorPrefabPreview();
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(source, path);
                Object.DestroyImmediate(source);
                source = null;
                var activeScene = SceneManager.GetActiveScene();
                var rootsBefore = activeScene.rootCount;
                preview.SetTarget(prefab);
                var first = preview.Instance;
                Assert.That(first, Is.Not.Null);
                var previewScene = first.scene;
                Assert.That(EditorSceneManager.IsPreviewScene(previewScene), Is.True);
                Assert.That(first.scene, Is.Not.EqualTo(activeScene));
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(activeScene));
                Assert.That(activeScene.rootCount, Is.EqualTo(rootsBefore));

                preview.SetTarget(null);
                Assert.That(first == null, Is.True);
                Assert.That(previewScene.IsValid(), Is.False);
                preview.SetTarget(prefab);
                var second = preview.Instance;
                Assert.That(second, Is.Not.Null);
                preview.Dispose();
                preview.Dispose();
                Assert.That(second == null, Is.True);
                Assert.That(preview.Instance, Is.Null);
                Assert.That(prefab != null, Is.True);
                Assert.That(activeScene.rootCount, Is.EqualTo(rootsBefore));
            }
            finally
            {
                preview.Dispose();
                if (source != null)
                {
                    Object.DestroyImmediate(source);
                }

                AssetDatabase.DeleteAsset(path);
            }
        }

        /// <summary>空预览无需分配场景，可重复切换空目标并释放。</summary>
        [Test]
        public void EmptyTargetHasNoOwnedInstance()
        {
            using (var preview = new ActorPrefabPreview())
            {
                preview.SetTarget(null);
                preview.SetTarget(null);
                Assert.That(preview.Instance, Is.Null);
            }
        }
    }
}
