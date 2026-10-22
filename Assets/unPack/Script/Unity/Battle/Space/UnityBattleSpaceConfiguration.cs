using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace ATFramework.Unity.Battle.Space
{
    /// <summary>Immutable, planar greybox geometry shared by navigation and rule walls.</summary>
    public sealed class UnityBattleSpaceConfiguration
    {
        public const double SupportedActorRadius = 0.35;
        public Rect BattleArea { get; }
        public IReadOnlyList<Rect> GroundAreas { get; }
        public IReadOnlyList<Bounds> Walls { get; }
        public float GroundHeight { get; }
        public int RuleWallLayer { get; }
        public float LineOfSightHeight { get; }

        public UnityBattleSpaceConfiguration(Rect battleArea, IEnumerable<Rect> groundAreas,
            IEnumerable<Bounds> walls, float groundHeight = 0, int ruleWallLayer = 31,
            float lineOfSightHeight = 1)
        {
            ValidateRectangle(battleArea, nameof(battleArea));
            if (battleArea.width <= SupportedActorRadius * 2 || battleArea.height <= SupportedActorRadius * 2)
                throw new ArgumentException("交战区域不能容纳半径 0.35 米的角色。", nameof(battleArea));
            if (!IsFinite(groundHeight)) throw new ArgumentOutOfRangeException(nameof(groundHeight));
            if (ruleWallLayer < 0 || ruleWallLayer > 31) throw new ArgumentOutOfRangeException(nameof(ruleWallLayer));
            if (!IsFinite(lineOfSightHeight) || lineOfSightHeight <= 0 || !IsFinite(groundHeight + lineOfSightHeight))
                throw new ArgumentOutOfRangeException(nameof(lineOfSightHeight));
            var groundCopy = new List<Rect>(groundAreas ?? throw new ArgumentNullException(nameof(groundAreas)));
            if (groundCopy.Count == 0) throw new ArgumentException("至少需要一块规则地面。", nameof(groundAreas));
            foreach (var area in groundCopy) ValidateRectangle(area, nameof(groundAreas));
            var wallCopy = new List<Bounds>(walls ?? Array.Empty<Bounds>());
            foreach (var wall in wallCopy)
            {
                if (!IsFinite(wall.center) || !IsFinite(wall.size) || !IsFinite(wall.min) || !IsFinite(wall.max) ||
                    wall.size.x <= 0 || wall.size.y <= 0 || wall.size.z <= 0 ||
                    wall.min.y > groundHeight || wall.max.y <= groundHeight)
                    throw new ArgumentException("规则墙体必须为与地面相交的有限正体积长方体。", nameof(walls));
            }
            BattleArea = battleArea;
            GroundAreas = new ReadOnlyCollection<Rect>(groundCopy);
            Walls = new ReadOnlyCollection<Bounds>(wallCopy);
            GroundHeight = groundHeight;
            RuleWallLayer = ruleWallLayer;
            LineOfSightHeight = lineOfSightHeight;
        }

        public static UnityBattleSpaceConfiguration CreateDemo() => new UnityBattleSpaceConfiguration(
            new Rect(-7, -6, 17, 12),
            new[] { new Rect(-12, -8, 24, 16) },
            new[] { new Bounds(new Vector3(0.5f, 1, 0), new Vector3(1, 2, 4)) });

        private static void ValidateRectangle(Rect value, string name)
        {
            if (!IsFinite(value.xMin) || !IsFinite(value.xMax) || !IsFinite(value.yMin) ||
                !IsFinite(value.yMax) || value.width <= 0 || value.height <= 0)
                throw new ArgumentException("规则矩形必须有有限、递增的 X/Z 边界。", name);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }
}
