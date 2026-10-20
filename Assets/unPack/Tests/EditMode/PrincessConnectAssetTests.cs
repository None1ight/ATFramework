using System;
using System.Linq;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Tests
{
    public sealed class PrincessConnectAssetTests
    {
        [TestCase("100361")]
        [TestCase("100261")]
        [TestCase("109731")]
        [TestCase("109831")]
        [TestCase("109931")]
        [TestCase("107531")]
        [TestCase("107631")]
        [TestCase("107831")]
        [TestCase("112031")]
        public void ImportedCharacterHasBoundAtlasAndCompleteSemanticActions(string id)
        {
            var root = "Assets/Load/Characters/PrincessConnect/" + id + "/" + id;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(root + ".prefab");
            Assert.That(prefab, Is.Not.Null);
            var view = prefab.GetComponent<SpineCharacterView>();
            var data = view.Profile.SkeletonData.GetSkeletonData(false);
            Assert.That(data.Version, Is.EqualTo("3.6.39"));
            Assert.That(view.Profile.Motions.Select(binding => binding.Motion).Distinct().Count(),
                Is.EqualTo(Enum.GetValues(typeof(CharacterMotion)).Length));
            foreach (CharacterMotion motion in Enum.GetValues(typeof(CharacterMotion)))
            {
                var binding = view.Profile.Find(motion);
                Assert.That(binding, Is.Not.Null, motion.ToString());
                Assert.That(data.FindAnimation(binding.Animation), Is.Not.Null, binding.Animation);
            }
            var atlas = view.Profile.SkeletonData.atlasAssets[0];
            Assert.That(atlas.GetAtlas(), Is.Not.Null);
            Assert.That(atlas.materials[0].shader.name, Is.EqualTo("ATFramework/Spine36 Unlit URP"));
            Assert.That(atlas.materials[0].mainTexture, Is.Not.Null);
        }
    }
}
