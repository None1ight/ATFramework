using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Unity.Battle.UI;
using QFramework;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    public enum BattleDemoSound { Confirm, Cancel, Swing, Hit, Cast, Victory, Defeat }

    /// <summary>Replaceable greybox feedback. Every input is an already-applied fact or a UI intent.</summary>
    public sealed class BattleDemoFeedback : IDisposable
    {
        private sealed class Pulse
        {
            public Transform Root;
            public LineRenderer Ring;
            public Vector3 InitialScale;
            public Vector3 Center;
            public Color Color;
            public float Radius, Duration, Age;
        }
        private readonly Transform parent;
        private readonly Material markerMaterial;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Func<BattleDemoPanel> panel;
        private readonly Func<double> fireballRadius;
        private readonly List<Pulse> pulses = new List<Pulse>();
        private readonly Dictionary<BattleDemoSound, AudioClip> clips = new Dictionary<BattleDemoSound, AudioClip>();
        private readonly HashSet<AudioPlayer> playingSounds = new HashSet<AudioPlayer>();
        private bool paused;
        public int ActiveVisualCount => pulses.Count;
        public int ActiveSoundCount => playingSounds.Count;

        public BattleDemoFeedback(Transform owner, Material material, IDictionary<int, BattleDemoActor> views,
            Func<BattleDemoPanel> currentPanel, Func<double> currentFireballRadius)
        {
            parent = owner; markerMaterial = material; actors = views; panel = currentPanel; fireballRadius = currentFireballRadius;
            foreach (BattleDemoSound sound in Enum.GetValues(typeof(BattleDemoSound))) clips.Add(sound, Tone(sound));
        }

        public void Sound(BattleDemoSound sound)
        {
            if (paused) return;
            // These generated tones are explicit placeholders; replace the clips here without changing battle rules.
            var player = AudioKit.PlaySound(clips[sound], callBack: finished => playingSounds.Remove(finished),
                volume: 0.22f, playSoundMode: AudioKit.PlaySoundModes.EveryOne);
            if (player != null && !player.IsRecycled) playingSounds.Add(player);
        }

        public void Present(BattleEvent item)
        {
            actors.TryGetValue(item.ActorId ?? 0, out var source);
            switch (item.Kind)
            {
                case BattleEventKind.ActionStarted:
                    if (item.Command == BattleCommandKind.Attack)
                    {
                        Sound(BattleDemoSound.Swing);
                        if (source != null) Burst("SwingPlaceholder", source.Root.transform.position +
                            new Vector3(source.FacingLeft ? -0.6f : 0.6f, 0.8f, 0), new Color(1, 0.87f, 0.5f), 0.35f, 0.16f);
                    }
                    break;
                case BattleEventKind.CastStarted:
                    Sound(BattleDemoSound.Cast);
                    if (source != null) Ring("CastStartPlaceholder", source.Root.transform.position, new Color(1, 0.7f, 0.2f), 0.7f, 0.4f);
                    break;
                case BattleEventKind.CastCompleted:
                    Sound(BattleDemoSound.Cast);
                    if (item.GroundTarget.HasValue)
                    {
                        var ground = new Vector3((float)item.GroundTarget.Value.X, 0.09f, (float)item.GroundTarget.Value.Z);
                        Ring("FireballExplosionPlaceholder", ground, new Color(1, 0.43f, 0.12f), (float)fireballRadius(), 0.45f);
                        Burst("FireballCorePlaceholder", ground + Vector3.up * 0.35f, new Color(1, 0.75f, 0.2f), 0.8f, 0.3f);
                    }
                    break;
                case BattleEventKind.DamageApplied:
                    Sound(BattleDemoSound.Hit);
                    if (item.After != null && actors.TryGetValue(item.After.ActorId, out var target))
                    {
                        Burst("HitFlashPlaceholder", target.Root.transform.position + Vector3.up * 0.8f,
                            new Color(1, 0.88f, 0.45f), 0.45f, 0.14f);
                        panel()?.ShowDamage(target.Root.transform.position + Vector3.up * 1.65f, item.Amount);
                    }
                    break;
                case BattleEventKind.BattleEnded:
                    Sound(item.Outcome == BattleOutcome.Victory ? BattleDemoSound.Victory : BattleDemoSound.Defeat);
                    break;
            }
        }

        public void ExplorationSwing(BattleDemoActor actor)
        {
            Sound(BattleDemoSound.Swing);
            Burst("FieldSwingPlaceholder", actor.Root.transform.position + new Vector3(actor.FacingLeft ? -0.7f : 0.7f, 0.8f, 0),
                new Color(1, 0.88f, 0.6f), 0.35f, 0.18f);
        }

        private void Ring(string name, Vector3 point, Color color, float radius, float duration)
        {
            var line = BattleDemoDrawing.CreateLine(name, parent, markerMaterial, 0.09f);
            line.startColor = line.endColor = color;
            BattleDemoDrawing.SetCircle(line, point + Vector3.up * 0.015f, radius * 0.2f);
            pulses.Add(new Pulse { Root = line.transform, Ring = line, Center = point + Vector3.up * 0.015f, Color = color, Radius = radius, Duration = duration });
        }

        private void Burst(string name, Vector3 point, Color color, float size, float duration)
        {
            var burst = GameObject.CreatePrimitive(PrimitiveType.Cube);
            burst.name = name; burst.transform.SetParent(parent, false); burst.transform.position = point;
            burst.transform.localScale = Vector3.one * size;
            burst.transform.rotation = Quaternion.Euler(0, 45, 45);
            UnityEngine.Object.Destroy(burst.GetComponent<Collider>());
            var renderer = burst.GetComponent<Renderer>(); renderer.sharedMaterial = markerMaterial;
            var properties = new MaterialPropertyBlock(); properties.SetColor("_BaseColor", color); properties.SetColor("_Color", color);
            renderer.SetPropertyBlock(properties);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            pulses.Add(new Pulse { Root = burst.transform, InitialScale = burst.transform.localScale, Duration = duration });
        }

        public void Tick(float deltaTime)
        {
            if (paused) return;
            for (var index = pulses.Count - 1; index >= 0; index--)
            {
                var pulse = pulses[index]; pulse.Age += Mathf.Min(deltaTime, 0.05f);
                if (!pulse.Root || pulse.Age >= pulse.Duration)
                { if (pulse.Root) UnityEngine.Object.Destroy(pulse.Root.gameObject); pulses.RemoveAt(index); continue; }
                var t = pulse.Age / pulse.Duration;
                if (pulse.Ring)
                {
                    BattleDemoDrawing.SetCircle(pulse.Ring, pulse.Center, pulse.Radius * Mathf.Lerp(0.2f, 1, t));
                    pulse.Ring.widthMultiplier = Mathf.Lerp(0.12f, 0.025f, t);
                }
                else pulse.Root.localScale = pulse.InitialScale * Mathf.Lerp(1, 0.1f, t);
            }
        }

        public void SetPaused(bool value)
        {
            paused = value;
            foreach (var player in playingSounds)
                if (!player.IsRecycled) { if (value) player.Pause(); else player.Resume(); }
        }
        public void Clear()
        {
            foreach (var pulse in pulses) if (pulse.Root) UnityEngine.Object.Destroy(pulse.Root.gameObject);
            pulses.Clear(); panel()?.ClearDamageNumbers();
            var sounds = new List<AudioPlayer>(playingSounds);
            playingSounds.Clear();
            foreach (var player in sounds) if (!player.IsRecycled) player.Stop();
        }
        public void Dispose()
        { Clear(); foreach (var clip in clips.Values) UnityEngine.Object.Destroy(clip); clips.Clear(); }

        private static AudioClip Tone(BattleDemoSound kind)
        {
            const int sampleRate = 22050;
            var duration = kind == BattleDemoSound.Victory || kind == BattleDemoSound.Defeat ? 0.38f : 0.12f;
            var data = new float[Mathf.CeilToInt(duration * sampleRate)];
            var frequency = kind == BattleDemoSound.Confirm ? 660 : kind == BattleDemoSound.Cancel ? 330 :
                kind == BattleDemoSound.Swing ? 170 : kind == BattleDemoSound.Hit ? 110 : kind == BattleDemoSound.Cast ? 440 :
                kind == BattleDemoSound.Victory ? 523 : 196;
            for (var index = 0; index < data.Length; index++)
            {
                var t = (float)index / sampleRate;
                var envelope = Mathf.Sin(Mathf.PI * index / data.Length) * Mathf.Exp(-t * 8);
                var sweep = kind == BattleDemoSound.Victory ? 1 + t * 1.5f : kind == BattleDemoSound.Defeat ? 1 - t * 0.8f : 1;
                data[index] = Mathf.Sin(2 * Mathf.PI * frequency * t * sweep) * envelope * 0.2f;
            }
            var clip = AudioClip.Create("ATBattle.Placeholder." + kind, data.Length, 1, sampleRate, false);
            clip.SetData(data, 0); return clip;
        }
    }
}
