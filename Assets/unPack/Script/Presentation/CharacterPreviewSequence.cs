using System.Collections;
using UnityEngine;

namespace ATFramework.Presentation
{
    /// <summary>预览场景专用：循环展示语义动作，不参与战斗或自动创建角色。</summary>
    public sealed class CharacterPreviewSequence : MonoBehaviour
    {
        public const string ReadyLog = "[ATFramework] Princess Connect preview ready.";
        [SerializeField] private SpineCharacterView[] characters;
        public bool IsReady { get; private set; }
        public CharacterMotion CurrentMotion { get; private set; }

        public void Configure(SpineCharacterView[] views) => characters = views;

        public void ShowMotion(CharacterMotion motion, bool faceLeft)
        {
            StopAllCoroutines();
            CurrentMotion = motion;
            foreach (var view in characters)
            {
                view.SetFacing(faceLeft);
                view.Play(motion);
            }
        }

        private IEnumerator Start()
        {
            // 让角色 Start 先完成；验证的真值是本组件状态和日志。
            yield return null;
            IsReady = true;
            Debug.Log(ReadyLog);
            while (true)
            {
                foreach (CharacterMotion motion in System.Enum.GetValues(typeof(CharacterMotion)))
                {
                    CurrentMotion = motion;
                    foreach (var view in characters)
                    {
                        view.SetFacing(false);
                        view.Play(motion);
                    }
                    yield return new WaitForSeconds(1.5f);
                    foreach (var view in characters) view.SetFacing(true);
                    yield return new WaitForSeconds(1.5f);
                }
            }
        }
    }
}
