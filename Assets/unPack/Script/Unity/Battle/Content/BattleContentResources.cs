using ATFramework.Battle;
using ATFramework.Battle.Content;
using UnityEngine;

namespace ATFramework.Unity.Battle.Content
{
    /// <summary>从本次真实导表资源装配冻结内容；缺字节或身份不匹配时阻止入场。</summary>
    public static class BattleContentResources
    {
        /// <summary>逐表读取 Resources/BattleContent 并执行工具身份、字节摘要和内容契约校验。</summary>
        public static BattleFrozenContent Load()
        {
            return BattleContentLoader.Load(name =>
            {
                var asset = Resources.Load<TextAsset>("BattleContent/" + name);
                if (!asset)
                {
                    throw new BattlePreparationException("BattleContent/" + name + ": 缺少本次导表字节资源");
                }

                return asset.bytes;
            });
        }
    }
}
