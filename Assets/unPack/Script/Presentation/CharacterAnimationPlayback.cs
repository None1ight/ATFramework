using System;

namespace ATFramework.Presentation
{
    public enum CharacterAnimationPlaybackStatus { Playing, Completed, Interrupted, Cancelled }

    /// <summary>单次播放句柄；循环动画只在打断/取消时结束，终态通知最多一次。</summary>
    public sealed class CharacterAnimationPlayback
    {
        public long Id { get; }
        public CharacterMotion Motion { get; }
        public CharacterAnimationPlaybackStatus Status { get; private set; } = CharacterAnimationPlaybackStatus.Playing;
        public bool IsFinished => Status != CharacterAnimationPlaybackStatus.Playing;
        public event Action<CharacterAnimationPlayback> Finished;
        internal CharacterAnimationPlayback(long id, CharacterMotion motion) { Id = id; Motion = motion; }

        internal void Finish(CharacterAnimationPlaybackStatus status)
        {
            if (IsFinished) return;
            Status = status;
            var callback = Finished;
            Finished = null;
            callback?.Invoke(this);
        }
    }
}
