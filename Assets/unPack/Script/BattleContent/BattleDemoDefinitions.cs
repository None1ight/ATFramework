using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>Demo 固定局面标识；保留编号用于关联既有回归用例，不作为核心角色或规则 ID。</summary>
    public enum BattleDemoFixture
    {
        /// <summary>延迟范围结算时，敌人可在吟唱期间移出圆形范围的固定局面。</summary>
        F18A,
        /// <summary>延迟范围结算时，敌人可在吟唱期间移入圆形范围的固定局面。</summary>
        F18B,
        /// <summary>隔墙范围结算局面，用于核对每个受影响目标的视线过滤。</summary>
        F19,
        /// <summary>吟唱者低 HP 的固定局面，用于验证死亡取消待结算吟唱。</summary>
        F20,
        /// <summary>吟唱完成与敌方就绪同 AT 的固定局面，用于验证结算优先级与死亡失效。</summary>
        F21
    }

    /// <summary>Demo 专属角色与固定开局工厂；样例编号、属性和站位不构成核心运行时的隐含前提。</summary>
    public static class BattleDemoDefinitions
    {
        /// <summary>
        /// 创建四个 Demo 角色及旧默认能力目录；角色 ID 仅在此样例定义内约定。
        /// </summary>
        public static BattleDefinition CreateDefinition()
        {
            return new BattleDefinition(
                new[] { new ActorDefinition(
                    1,
                    "H01",
                    BattleTeam.Player,
                    160,
                    0,
                    30,
                    0,
                    8,
                    6,
                    100,
                    5,
                    1.2
                ), new ActorDefinition(
                    2,
                    "H02",
                    BattleTeam.Player,
                    110,
                    60,
                    18,
                    30,
                    5,
                    8,
                    90,
                    4,
                    5.5,
                    true
                ), new ActorDefinition(
                    3,
                    "E01",
                    BattleTeam.Enemy,
                    100,
                    0,
                    22,
                    0,
                    6,
                    5,
                    110,
                    4.5,
                    1.2
                ), new ActorDefinition(
                    4,
                    "E02",
                    BattleTeam.Enemy,
                    90,
                    0,
                    20,
                    0,
                    4,
                    4,
                    95,
                    4,
                    5,
                    aiStrategy: BattleAiStrategy.StationaryFirst
                ) }
            );
        }

        /// <summary>
        /// 创建正常展示站位和满资源初态；除先制领队外，由运行时按开局规则推导未指定的就绪 AT。
        /// </summary>
        public static BattleInitialSnapshot CreateInitial(BattleOpening opening = BattleOpening.Normal)
        {
            return new BattleInitialSnapshot(
                CreateDefinition(),
                new[] { new ActorInitialState(
                    1,
                    new BattlePoint(-4, -4),
                    160,
                    0
                ), new ActorInitialState(
                    2,
                    new BattlePoint(-4, -2),
                    110,
                    60
                ), new ActorInitialState(
                    3,
                    new BattlePoint(4, -4),
                    100,
                    0,
                    facing: new BattlePoint(-1, 0)
                ), new ActorInitialState(
                    4,
                    new BattlePoint(4, 4),
                    90,
                    0,
                    facing: new BattlePoint(-1, 0)
                ) },
                opening,
                snapshotId: "Demo-" + opening
            );
        }

        /// <summary>
        /// 按固定编号设置位置、HP 和绝对就绪 AT；用于复现吟唱范围、视线、死亡与同刻排序局面。
        /// </summary>
        public static BattleInitialSnapshot CreateFixture(BattleDemoFixture fixture)
        {
            var h02Hp = fixture == BattleDemoFixture.F20 ? 10 : 110;
            var e01Hp = fixture == BattleDemoFixture.F21 ? 30 : 100;
            var e01Position = fixture == BattleDemoFixture.F18B ? new BattlePoint(
                8,
                0
            ) : fixture == BattleDemoFixture.F19 ? new BattlePoint(
                -0.5,
                0
            ) : fixture == BattleDemoFixture.F20 ? new BattlePoint(
                4,
                0
            ) : new BattlePoint(
                5,
                0
            );
            var e01Ready = fixture == BattleDemoFixture.F19 ? 220 : fixture == BattleDemoFixture.F21 ? 156 : 120;
            return new BattleInitialSnapshot(
                CreateDefinition(),
                new[] { new ActorInitialState(
                    1,
                    new BattlePoint(-4, -4),
                    160,
                    0,
                    200
                ), new ActorInitialState(
                    2,
                    new BattlePoint(3, 0),
                    h02Hp,
                    60,
                    100
                ), new ActorInitialState(
                    3,
                    e01Position,
                    e01Hp,
                    0,
                    e01Ready
                ), new ActorInitialState(
                    4,
                    fixture == BattleDemoFixture.F19 ? new BattlePoint(3.5, 1) : new BattlePoint(7, 4),
                    90,
                    0,
                    220
                ) },
                BattleOpening.FixedFixture,
                at: 100,
                snapshotId: fixture.ToString()
            );
        }

        /// <summary>
        /// 返回固定局面使用的火球圆心，单位米；F19 使用隔墙检查所需的专用中心。
        /// </summary>
        public static BattlePoint FixtureFireballCenter(BattleDemoFixture fixture)
        {
            return fixture == BattleDemoFixture.F19 ? new BattlePoint(1.5, 0) : new BattlePoint(5, 0);
        }
    }
}
