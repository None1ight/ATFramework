using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle.Content
{
    /// <summary>
    /// 单个出场单位的不可变预设定义（坐标、朝向、初始生命/能量与 AI 策略）。
    /// 场景级或代码测试级站位归属本结构，不再以散落 Excel 行表维护。
    /// </summary>
    public sealed class BattleSpawnPreset
    {
        /// <summary>出场点稳定标识。</summary>
        public string Id { get; }
        /// <summary>本场战斗内唯一角色序号。</summary>
        public int ActorId { get; }
        /// <summary>引用的角色模板 ID（对应 TbActor）。</summary>
        public string TemplateId { get; }
        /// <summary>所属参战队伍。</summary>
        public BattleTeam Team { get; }
        /// <summary>出生点 X 坐标（米）。</summary>
        public double XMeters { get; }
        /// <summary>出生点 Z 坐标（米）。</summary>
        public double ZMeters { get; }
        /// <summary>入场初始生命值。</summary>
        public int Hp { get; }
        /// <summary>入场初始能量值。</summary>
        public int Ep { get; }
        /// <summary>固定局面指定的初始就绪 AT；-1 表示由开局规则计算。</summary>
        public long ReadyAt { get; }
        /// <summary>初始朝向 X 分量。</summary>
        public double FacingX { get; }
        /// <summary>初始朝向 Z 分量。</summary>
        public double FacingZ { get; }
        /// <summary>本单位 AI 决策策略。</summary>
        public BattleAiStrategy AiStrategy { get; }

        /// <summary>创建一个不可变出场单位预设。</summary>
        public BattleSpawnPreset(
            string id,
            int actorId,
            string templateId,
            BattleTeam team,
            double xMeters,
            double zMeters,
            int hp,
            int ep,
            long readyAt,
            double facingX,
            double facingZ,
            BattleAiStrategy aiStrategy
        )
        {
            Id = id;
            ActorId = actorId;
            TemplateId = templateId;
            Team = team;
            XMeters = xMeters;
            ZMeters = zMeters;
            Hp = hp;
            Ep = ep;
            ReadyAt = readyAt;
            FacingX = facingX;
            FacingZ = facingZ;
            AiStrategy = aiStrategy;
        }
    }

    /// <summary>
    /// 单场战斗遭遇的不可变预设定义（规则预设、开场方式、出场站位与确定性种子）。
    /// </summary>
    public sealed class BattleEncounterPreset
    {
        /// <summary>遭遇稳定标识。</summary>
        public string Id { get; }
        /// <summary>使用的规则预设标识（对应 BattleRulesPresets）。</summary>
        public string RulesId { get; }
        /// <summary>开场先手策略。</summary>
        public BattleOpening Opening { get; }
        /// <summary>领队角色序号。</summary>
        public int LeaderActorId { get; }
        /// <summary>战斗起始逻辑 AT。</summary>
        public long At { get; }
        /// <summary>本场全部出场单位列表。</summary>
        public IReadOnlyList<BattleSpawnPreset> Spawns { get; }
        /// <summary>本场确定性随机种子。</summary>
        public long RunSeed { get; }
        /// <summary>遭遇场次序号。</summary>
        public int EncounterOrdinal { get; }

        /// <summary>创建一个不可变遭遇预设。</summary>
        public BattleEncounterPreset(
            string id,
            string rulesId,
            BattleOpening opening,
            int leaderActorId,
            long at,
            IReadOnlyList<BattleSpawnPreset> spawns,
            long runSeed,
            int encounterOrdinal
        )
        {
            Id = id;
            RulesId = rulesId;
            Opening = opening;
            LeaderActorId = leaderActorId;
            At = at;
            Spawns = new ReadOnlyCollection<BattleSpawnPreset>(new List<BattleSpawnPreset>(spawns));
            RunSeed = runSeed;
            EncounterOrdinal = encounterOrdinal;
        }
    }

    /// <summary>
    /// 内置战斗遭遇预设目录：将原先拆散在 Spawn / Encounter 两张 Excel 表中的 Demo 2v2 遭遇与站位收口到纯 C# 预设；
    /// 真实关卡场景则由探索场景/关卡资产直接组装站位与出场名单。
    /// </summary>
    public static class BattleEncounterPresets
    {
        /// <summary>AT 跑条制 2v2 演示遭遇标识。</summary>
        public const string DemoAtEncounterId = "demo.2v2";

        /// <summary>经典大回合制 2v2 演示遭遇标识。</summary>
        public const string DemoRoundEncounterId = "demo.2v2.round";

        /// <summary>默认 2v2 演示站位（供 AT 与 Round 双模式复用）。</summary>
        public static IReadOnlyList<BattleSpawnPreset> Demo2v2Spawns { get; } = CreateDemo2v2Spawns();

        /// <summary>全部内置遭遇预设列表。</summary>
        public static IReadOnlyList<BattleEncounterPreset> All { get; } = CreateEncounters();

        private static IReadOnlyList<BattleSpawnPreset> CreateDemo2v2Spawns()
        {
            return new ReadOnlyCollection<BattleSpawnPreset>(new[]
            {
                new BattleSpawnPreset(
                    "demo.h01", 1, "hero.front", BattleTeam.Player,
                    -4, -4, 160, 0, -1, 1, 0, BattleAiStrategy.FullCandidates
                ),
                new BattleSpawnPreset(
                    "demo.h02", 2, "hero.mage", BattleTeam.Player,
                    -4, -2, 110, 60, -1, 1, 0, BattleAiStrategy.FullCandidates
                ),
                new BattleSpawnPreset(
                    "demo.e01", 3, "enemy.front", BattleTeam.Enemy,
                    4, -4, 100, 0, -1, -1, 0, BattleAiStrategy.FullCandidates
                ),
                new BattleSpawnPreset(
                    "demo.e02", 4, "enemy.ranged", BattleTeam.Enemy,
                    4, 4, 90, 0, -1, -1, 0, BattleAiStrategy.StationaryFirst
                )
            });
        }

        private static IReadOnlyList<BattleEncounterPreset> CreateEncounters()
        {
            return new ReadOnlyCollection<BattleEncounterPreset>(new[]
            {
                new BattleEncounterPreset(
                    DemoAtEncounterId,
                    BattleRulesPresets.DemoAtRulesId,
                    BattleOpening.Normal,
                    leaderActorId: 1,
                    at: 0,
                    spawns: Demo2v2Spawns,
                    runSeed: 20261110,
                    encounterOrdinal: 0
                ),
                new BattleEncounterPreset(
                    DemoRoundEncounterId,
                    BattleRulesPresets.DemoRoundRulesId,
                    BattleOpening.Normal,
                    leaderActorId: 1,
                    at: 0,
                    spawns: Demo2v2Spawns,
                    runSeed: 20261110,
                    encounterOrdinal: 0
                )
            });
        }
    }
}
