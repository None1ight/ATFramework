using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ATFramework.Battle.Tests
{
    /// <summary>用真实战斗快照核验移动 Buff 对 Unity 可达区网格的影响。</summary>
    public sealed class BattleBuffUnityPresentationTests
    {
        private const string MovementBuffId = "presentation.movement";
        private const string MovementAbilityId = "presentation.apply-movement";
        private const double BaseMovementMetres = 3;
        private const double ExtraMovementMetres = 3;
        private const double MeshToleranceMetres = 0.001;

        /// <summary>
        /// 先绘制基础三米网格，再正式提交增加三米的 Buff 并用新决策重建。
        /// 网格须包含旧预算外的真实三角形，并向单轴延伸至接近六米，覆盖扫描与路径两类预算读取。
        /// </summary>
        [Test]
        public void RuntimeMovementBuffExpandsReachableMeshBeyondBaseBudget()
        {
            var space = new OpenSpace();
            var runtime = CreateRuntime(space);
            runtime.Advance();
            var baseline = runtime.ReadSnapshot();
            Assert.That(baseline.DecisionActorId, Is.EqualTo(1));
            Assert.That(baseline.GetActor(1).Attributes.MovementBudget, Is.EqualTo(BaseMovementMetres));

            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null, "项目现有 URP Unlit shader 必须可用");
            var parent = new GameObject(nameof(BattleBuffUnityPresentationTests));
            Material template = null;
            Mesh mesh = null;
            Material generatedMaterial = null;
            try
            {
                template = new Material(shader);
                var areaType = typeof(BattleDemoTurnDraft).Assembly.GetType(
                    "ATFramework.Unity.Battle.Demo.BattleDemoReachableArea", true);
                var reachableArea = Activator.CreateInstance(areaType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new object[] { parent.transform, template }, null);
                var filter = parent.GetComponentInChildren<MeshFilter>();
                Assert.That(filter, Is.Not.Null);
                mesh = filter.sharedMesh;
                generatedMaterial = filter.GetComponent<MeshRenderer>().sharedMaterial;
                var rebuild = areaType.GetMethod("Rebuild", BindingFlags.Instance | BindingFlags.Public);
                Assert.That(rebuild, Is.Not.Null);
                var actorDefinition = baseline.GetActor(1).Definition;
                rebuild.Invoke(reachableArea,
                    new object[] { CreateDraft(baseline, space.MapVersion), actorDefinition, space, baseline });

                var baselineVertices = mesh.vertices;
                var baselineTriangleCount = mesh.triangles.Length;
                Assert.That(baselineTriangleCount, Is.GreaterThan(0));
                Assert.That(baselineVertices.All(vertex => GroundDistance(vertex)
                    <= BaseMovementMetres + MeshToleranceMetres), Is.True);

                var applied = runtime.Submit(BattleActionIntent.UseAbility(1, baseline.DecisionToken.Value,
                    MovementAbilityId));
                Assert.That(applied.Accepted, Is.True, applied.Message);
                Assert.That(applied.Step.Snapshot.GetActor(1).Buffs.Single().BuffId, Is.EqualTo(MovementBuffId));
                runtime.Advance();
                var buffed = runtime.ReadSnapshot();
                var effectiveBudget = BaseMovementMetres + ExtraMovementMetres;
                Assert.That(buffed.DecisionActorId, Is.EqualTo(1));
                Assert.That(buffed.GetActor(1).Attributes.MovementBudget, Is.EqualTo(effectiveBudget));
                Assert.That(actorDefinition.MovementBudget, Is.EqualTo(BaseMovementMetres));
                Assert.That(baseline.GetActor(1).Attributes.MovementBudget, Is.EqualTo(BaseMovementMetres));

                rebuild.Invoke(reachableArea,
                    new object[] { CreateDraft(buffed, space.MapVersion), actorDefinition, space, buffed });
                var expandedVertices = mesh.vertices;
                var expandedTriangles = mesh.triangles;
                Assert.That(expandedTriangles.Length, Is.GreaterThan(baselineTriangleCount));
                Assert.That(expandedVertices.Max(vertex => vertex.x), Is.GreaterThan(effectiveBudget - 0.5),
                    "扫描范围必须扩到接近六米；仅放宽圆形裁剪仍可能被旧三米扫描方框截断");
                Assert.That(expandedVertices.All(vertex => GroundDistance(vertex)
                    <= effectiveBudget + MeshToleranceMetres), Is.True, "所有网格角点仍须在有效预算内");
                Assert.That(Enumerable.Range(0, expandedTriangles.Length / 3).Any(triangleIndex =>
                {
                    var first = triangleIndex * 3;
                    var center = (expandedVertices[expandedTriangles[first]]
                        + expandedVertices[expandedTriangles[first + 1]]
                        + expandedVertices[expandedTriangles[first + 2]]) / 3;
                    return GroundDistance(center) > BaseMovementMetres + MeshToleranceMetres;
                }), Is.True, "旧预算外必须生成可绘制三角形，不能只检查有效属性或包围盒");
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(generatedMaterial);
                Object.DestroyImmediate(template);
                Object.DestroyImmediate(parent);
            }
        }

        /// <summary>创建基础移动三米且首个决策可自施永久移动 Buff 的真实 Runtime。</summary>
        private static BattleRuntime CreateRuntime(IBattleSpace space)
        {
            var movement = new BattleBuffDefinition(MovementBuffId, BattleBuffDurationKind.Infinite,
                modifiers: new[]
                {
                    BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget, BattleModifierOperation.Flat,
                        ExtraMovementMetres, MovementBuffId, "movement-buff")
                });
            var ability = new BattleAbilityDefinition(MovementAbilityId, "增加移动预算",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(1), new[]
                {
                    BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(MovementBuffId))
                });
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "移动测试角色", BattleTeam.Player, 100, 20, 10, 10, 0, 0, 100,
                    BaseMovementMetres, 1, abilities: new[] { MovementAbilityId }),
                new ActorDefinition(2, "远处敌人", BattleTeam.Enemy, 100, 20, 10, 10, 0, 0, 100,
                    BaseMovementMetres, 1, abilities: Array.Empty<string>())
            }, abilities: new[] { ability },
                features: new BattleFeatureSet(new BattleBuffCatalog(new[] { movement })));
            return BattleRuntime.Create(new BattleInitialSnapshot(definition, new[]
            {
                new ActorInitialState(1, new BattlePoint(0, 0), 100, 20, 0),
                new ActorInitialState(2, new BattlePoint(12, 0), 100, 20, 1000)
            }), space);
        }

        /// <summary>通过现有内部构造器捕获真实决策快照，不改生产可见性或伪造草稿字段。</summary>
        private static BattleDemoTurnDraft CreateDraft(BattleViewSnapshot snapshot, long mapVersion)
        {
            return (BattleDemoTurnDraft)Activator.CreateInstance(typeof(BattleDemoTurnDraft),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { 1L, snapshot, mapVersion }, null);
        }

        /// <summary>本例固定从原点出发，按 X/Z 平面米数检查网格顶点及三角形中心。</summary>
        private static double GroundDistance(Vector3 point)
        {
            return Math.Sqrt((double)point.x * point.x + (double)point.z * point.z);
        }

        /// <summary>提供无遮挡直线路径，隔离导航烘焙，仅核验快照预算对真实网格的裁剪。</summary>
        private sealed class OpenSpace : IBattleSpace
        {
            /// <summary>本测试中的空间规则始终保持同一版本。</summary>
            public long MapVersion => 1;

            /// <summary>返回起终点构成的完整直线路径。</summary>
            public BattlePathResult FindPath(BattlePoint from, BattlePoint to, double radius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { from, to });
            }

            /// <summary>有限坐标均可行走，移动范围由生产可达区预算裁剪。</summary>
            public bool IsPointWalkable(BattlePoint point, double radius)
            {
                return point.IsFinite;
            }

            /// <summary>只接受非空且坐标有限的路径。</summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius)
            {
                return path != null && path.Count > 0 && path.All(point => point.IsFinite);
            }

            /// <summary>有限端点之间没有遮挡。</summary>
            public bool HasLineOfSight(BattlePoint from, BattlePoint to)
            {
                return from.IsFinite && to.IsFinite;
            }
        }
    }
}
