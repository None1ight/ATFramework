using System.Collections.Generic;

namespace ATFramework.Battle
{
    public enum BattleDemoFixture
    {
        F18A,
        F18B,
        F19,
        F20,
        F21
    }

    public static class BattleDemoDefinitions
    {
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

        public static BattlePoint FixtureFireballCenter(BattleDemoFixture fixture)
        {
            return fixture == BattleDemoFixture.F19 ? new BattlePoint(1.5, 0) : new BattlePoint(5, 0);
        }
    }
}
