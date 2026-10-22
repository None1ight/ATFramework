using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Scene-owned view. Logical snapshots are copied only for display.</summary>
    public sealed class BattleDemoActor
    {
        public int ActorId { get; }
        public GameObject Root { get; }
        public SpineCharacterView View { get; }
        public CharacterController Body { get; }
        public PlanarExplorationController Movement { get; }
        public LineRenderer FootRing { get; }
        public int Hp { get; private set; }
        public int Ep { get; private set; }
        public int MaxHp { get; private set; }
        public int MaxEp { get; private set; }
        public string DisplayName { get; private set; }
        public ActorDefinition Definition { get; private set; }
        public bool PresentationReady => Root && View && Body && Movement && FootRing && View.Profile && View.Animation;
        public bool IsAlive => Hp > 0;
        public bool FacingLeft { get; private set; }
        public bool Defending { get; private set; }
        public bool Casting { get; private set; }
        public BattlePoint? CastGroundTarget { get; private set; }
        private Vector2 lastKnownPoint;
        public Vector2 Point
        {
            get
            {
                if (Root) lastKnownPoint = new Vector2(Root.transform.position.x, Root.transform.position.z);
                return lastKnownPoint;
            }
        }
        private CharacterMotion motion = CharacterMotion.Idle;
        private readonly HashSet<CharacterMotion> missingMotions = new HashSet<CharacterMotion>();
        public string AnimationDiagnostic { get; private set; } = "";

        public BattleDemoActor(int id, GameObject prefab, Transform parent, Camera camera, Material markerMaterial)
        {
            ActorId = id;
            Root = Object.Instantiate(prefab, parent);
            Root.name = "Actor_" + id;
            View = Root.GetComponent<SpineCharacterView>();
            if (!View || !View.Profile || !View.Animation)
                throw new System.InvalidOperationException("Actor " + id + " needs a configured SpineCharacterView prefab.");
            var pivot = new GameObject("BattleVisualPivot").transform;
            pivot.SetParent(Root.transform, false);
            View.Animation.transform.SetParent(pivot, false);
            Root.AddComponent<SpineExplorationFacing>().Configure(camera, pivot);
            Body = Root.AddComponent<CharacterController>();
            Body.height = 1.4f; Body.radius = 0.35f; Body.center = new Vector3(0, 0.7f, 0);
            Body.skinWidth = 0.015f; Body.stepOffset = 0; Body.slopeLimit = 0; Body.minMoveDistance = 0;
            Movement = Root.AddComponent<PlanarExplorationController>();
            Movement.Configure(camera, View);
            Movement.AcceptKeyboardInput = false;
            FootRing = BattleDemoDrawing.CreateLine("FootRadius_035", Root.transform, markerMaterial, 0.035f);
            BattleDemoDrawing.SetCircle(FootRing, Vector3.up * 0.025f, 0.35f, true);
            SetFacing(id > 2);
        }

        public void SetResources(ActorDefinition definition, int hp, int ep)
        { Definition = definition; DisplayName = definition.DisplayName; MaxHp = definition.MaxHp; MaxEp = definition.MaxEp; Hp = hp; Ep = ep; Defending = Casting = false; CastGroundTarget = null; }

        public void SetResourceValues(int hp, int ep)
        { Hp = Mathf.Clamp(hp, 0, MaxHp); Ep = Mathf.Clamp(ep, 0, MaxEp); }

        public void Apply(ActorViewSnapshot snapshot, bool position)
        {
            SetResources(snapshot.Definition, snapshot.Hp, snapshot.Ep);
            Defending = snapshot.IsDefending; Casting = snapshot.CastingActionId.HasValue;
            CastGroundTarget = snapshot.CastGroundTarget;
            if (position) SetPosition(snapshot.Position);
            if (System.Math.Abs(snapshot.Facing.X) > 0.0001) SetFacing(snapshot.Facing.X < 0);
        }

        public void SetPosition(BattlePoint point) => SetPosition(new Vector2((float)point.X, (float)point.Z));
        public void SetPosition(Vector2 point)
        {
            var enabled = Body.enabled;
            Body.enabled = false;
            Root.transform.position = new Vector3(point.x, 0, point.y);
            lastKnownPoint = point;
            Body.enabled = enabled;
        }

        public void SetFacing(bool left) { FacingLeft = left; View.SetFacing(left); }
        public void Face(Vector2 target) { if (Mathf.Abs(target.x - Point.x) > 0.001f) SetFacing(target.x < Point.x); }

        public void Play(CharacterMotion value, bool force = false)
        {
            var requested = IsAlive ? value : CharacterMotion.Down;
            if (!force && motion == requested) return;
            var selected = requested;
            if (!HasAnimation(selected))
            {
                selected = !IsAlive && HasAnimation(CharacterMotion.Down) ? CharacterMotion.Down : CharacterMotion.Idle;
                AnimationDiagnostic = "Actor " + ActorId + " missing " + requested + "; fallback " + selected;
                if (missingMotions.Add(requested)) Debug.LogWarning("[ATBattle] " + AnimationDiagnostic, Root);
            }
            if (!HasAnimation(selected)) throw new System.InvalidOperationException("Actor " + ActorId + " has no usable " + selected + " animation.");
            View.Play(selected); motion = selected;
        }

        private bool HasAnimation(CharacterMotion value)
        {
            var binding = View.Profile.Find(value);
            return binding != null && View.Animation.Skeleton.Data.FindAnimation(binding.Animation) != null;
        }

        public void Highlight(bool current, bool target)
        {
            if (!FootRing) return;
            var color = current ? new Color(1, 0.88f, 0.2f) : target ? new Color(1, 0.45f, 0.85f) :
                ActorId <= 2 ? new Color(0.25f, 0.8f, 1) : new Color(1, 0.45f, 0.3f);
            FootRing.startColor = FootRing.endColor = color;
            FootRing.widthMultiplier = current || target ? 0.065f : 0.035f;
        }
    }
}
