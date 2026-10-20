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
        [TestCase("100361", "怜")]
        [TestCase("100261", "优衣")]
        [TestCase("109731", "蕾姆")]
        [TestCase("109831", "拉姆")]
        [TestCase("109931", "爱蜜莉雅")]
        [TestCase("107531", "佩可（夏日）")]
        [TestCase("107631", "可可萝（夏日）")]
        [TestCase("107831", "凯露（夏日）")]
        [TestCase("112031", "凯露（新年）")]
        public void ImportedCharacterHasBoundAtlasAndCompleteSemanticActions(string id, string displayName)
        {
            var root = "Assets/Load/Characters/PrincessConnect/" + displayName + "_" + id + "/" + displayName;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(root + ".prefab");
            Assert.That(prefab, Is.Not.Null);
            var view = prefab.GetComponent<SpineCharacterView>();
            Assert.That(prefab.name, Is.EqualTo(displayName));
            Assert.That(view.Profile.DisplayName, Is.EqualTo(displayName));
            Assert.That(view.Profile.CharacterId, Is.EqualTo(id));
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
