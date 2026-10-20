using System;
using System.Collections;
using System.Collections.Generic;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ATFramework.Tests
{
    public sealed class PrincessConnectPlaybackTests
    {
        [UnityTest]
        public IEnumerator AllSemanticActionsGenerateMeshesWithoutMovingLogicalRoots()
        {
#if UNITY_EDITOR
            var instances = new List<GameObject>();
            try
            {
                var profiles = AssetDatabase.FindAssets("t:CharacterAnimationProfile",
                    new[] { "Assets/Load/Characters/PrincessConnect" });
                Assert.That(profiles.Length, Is.EqualTo(9));
                foreach (var guid in profiles)
                {
                    var profilePath = AssetDatabase.GUIDToAssetPath(guid);
                    var profile = AssetDatabase.LoadAssetAtPath<CharacterAnimationProfile>(profilePath);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        System.IO.Path.GetDirectoryName(profilePath).Replace('\\', '/') + "/" + profile.DisplayName + ".prefab");
                    var instance = UnityEngine.Object.Instantiate(prefab, new Vector3(4, 0, 3), Quaternion.identity);
                    instances.Add(instance);
                    yield return null;
                    var view = instance.GetComponent<SpineCharacterView>();
                    var position = instance.transform.position;
                    foreach (CharacterMotion motion in Enum.GetValues(typeof(CharacterMotion)))
                    {
                        view.Play(motion);
                        view.SetFacing(true);
                        // 采样动作全时段，验证一次性动作、混合和内部位移。
                        var duration = view.Animation.AnimationState.GetCurrent(0).Animation.Duration;
                        for (var i = 0; i < 24; i++)
                        {
                            view.Animation.Update(duration / 24f);
                            view.Animation.LateUpdate();
                            Assert.That(instance.transform.position, Is.EqualTo(position), motion.ToString());
                        }
                        var mesh = view.Animation.GetComponent<MeshFilter>().sharedMesh;
                        Assert.That(mesh.vertexCount, Is.GreaterThan(0));
                        foreach (var vertex in mesh.vertices)
                            Assert.That(float.IsNaN(vertex.x) || float.IsInfinity(vertex.x) ||
                                        float.IsNaN(vertex.y) || float.IsInfinity(vertex.y), Is.False);
                        view.SetFacing(false);
                        yield return null;
                    }
                    for (var i = 0; i < 2; i++)
                    {
                        instance.SetActive(false);
                        yield return null;
                        instance.SetActive(true);
                        view.Play(CharacterMotion.Idle);
                        yield return null;
                        Assert.That(instance.transform.position, Is.EqualTo(position));
                    }
                }
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                foreach (var instance in instances) UnityEngine.Object.Destroy(instance);
            }
#else
            Assert.Ignore("该检查通过 Editor AssetDatabase 加载 Prefab");
            yield break;
#endif
        }
    }
}
