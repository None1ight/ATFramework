using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Actors;
using ATFramework.Battle;
using ATFramework.Battle.Content;

internal static partial class ContentTests
{
    private static void ActorCases(List<CaseResult> cases, string directory)
    {
        Check(cases, "ACTOR/FourKindsFromLuban", () => ActorKinds(Program.Load(directory)));
        Check(cases, "ACTOR/SparseAndIndependentInstances", () => ActorInstances(Program.Load(directory)));
        Check(cases, "ACTOR/ExclusivePlayerAndAtomicTransfer", () => ActorControl(Program.Load(directory)));
        Check(cases, "ACTOR/LeaseRevocationAndRespawn", () => ActorLeaseLifecycle(Program.Load(directory)));
        Check(cases, "ACTOR/ForeignRegistryLease", () => ActorForeignLease(Program.Load(directory)));
        Check(cases, "ACTOR/RejectInvalidControlWithoutMutation", ActorControlValidation);
        Check(cases, "ACTOR/NonCombatNpc", () => ActorNpc(Program.Load(directory)));
        Check(cases, "ACTOR/BossUsesSharedBattleAssembly", () => ActorBoss(Program.Load(directory)));
        Check(cases, "ACTOR/FrozenAfterGeneratedMutation", () => ActorFrozen(directory));
        Check(cases, "ACTOR/RejectOtherContentEpoch", () => ActorEpoch(directory));
        Check(cases, "ACTOR/BattleHpBuffIsolationAndControlSwitch", () => ActorBattleIsolation(Program.Load(directory)));
        Check(cases, "ACTOR/InvalidProfilesFailAtPreparation", ActorInvalidTemplates);
        Check(cases, "ACTOR/SourceCoordinates", () => ActorCoordinates(Program.Load(directory)));
    }

    private static void ActorKinds(BattleFrozenContent content)
    {
        Equal(6, content.Actors.Templates.Count, "真实导表包含六模板");
        Equal(4, content.Actors.Templates.Select(template => template.Kind).Distinct().Count(), "四类角色");
        Equal("ATFramework.Actors.Core", typeof(ActorCatalog).Assembly.GetName().Name, "独立无Unity库");
        Require(!typeof(ActorCatalog).Assembly.GetReferencedAssemblies().Any(item => item.Name.Contains("Unity") || item.Name.Contains("Battle")),
            "通用角色核心不依赖Unity和战斗");
    }

    private static void ActorInstances(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var first = registry.Spawn("enemy.front", 17);
        var second = registry.Spawn("enemy.front", 9001);
        Require(ReferenceEquals(first.Template, second.Template), "实例共享不可变模板");
        registry.SetControl(first.InstanceId, ActorControlMode.None);
        Equal(ActorControlMode.AI, second.ControlMode, "运行控制独立");
        Equal(ActorControlMode.AI, first.Template.DefaultControl, "模板默认值未回写");
        Throws<ArgumentException>(() => registry.Spawn("enemy.front", 9001));
        Equal(2, registry.Instances.Count, "重复注册失败无残留");
        registry.Spawn("hero.mage", 300, "party.mage");
        Throws<ArgumentException>(() => registry.Spawn("hero.mage", 301, "party.mage"));
        Equal(3, registry.Instances.Count, "持久身份不能重复装配");
    }

    private static void ActorControl(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var first = registry.Spawn("hero.front", 17, "party.front");
        var second = registry.Spawn("hero.mage", 32, "party.mage");
        var oldLease = registry.AcquireControl(17);
        Throws<InvalidOperationException>(() => registry.SetControl(32, ActorControlMode.Player));
        Equal(ActorControlMode.Follow, second.ControlMode, "切换失败不改变目标");
        registry.TransferPlayerControl(32, "local", ActorControlMode.AI);
        Equal(ActorControlMode.AI, first.ControlMode, "同队角色可由AI控制");
        Equal(ActorControlMode.Player, second.ControlMode, "目标接管玩家输入");
        Equal(ActorFaction.Player, first.Template.Faction, "切换不改变阵营");
        Require(!registry.TryAuthorize(oldLease, ActorCapability.Movement), "旧玩家输入失效");
        Require(registry.TryAuthorize(registry.AcquireControl(32), ActorCapability.Combat), "新玩家租约可用");
    }

    private static void ActorLeaseLifecycle(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var actor = registry.Spawn("enemy.front", 88);
        var original = registry.AcquireControl(88);
        registry.SetControl(88, ActorControlMode.AI);
        Require(!registry.TryAuthorize(original, ActorCapability.Combat), "同模式重新绑定也撤销旧租约");
        var beforeDespawn = registry.AcquireControl(88);
        Require(registry.Despawn(88), "首次释放成功");
        Require(!actor.IsSpawned && !registry.Despawn(88), "重复释放幂等");
        registry.Spawn("enemy.front", 88);
        Require(!registry.TryAuthorize(beforeDespawn, ActorCapability.Combat), "同编号重生不能恢复旧租约");
        Require(!registry.TryAuthorize(default, ActorCapability.Combat), "默认空租约无效");
        registry.Clear();
        Equal(0, registry.Instances.Count, "统一释放清空注册");
    }

    private static void ActorForeignLease(BattleFrozenContent content)
    {
        var left = new ActorRegistry(content.Actors);
        var right = new ActorRegistry(content.Actors);
        left.Spawn("enemy.front", 1);
        right.Spawn("enemy.front", 1);
        Require(!right.TryAuthorize(left.AcquireControl(1), ActorCapability.Combat), "不同世界相同编号和修订不共享输入权限");
        Require(!right.TryAuthorize(right.AcquireControl(1), ActorCapability.None), "None不是可授权能力");
    }

    private static void ActorControlValidation()
    {
        var actor = new ActorTemplate("stationary", "固定角色", ActorKind.Npc, ActorFaction.Neutral,
            ActorControlMode.Player, ActorCapability.Interaction, "model", "", ActorAiStrategy.FullCandidates, 0, "talk");
        var target = new ActorTemplate("target", "目标", ActorKind.Character, ActorFaction.Player,
            ActorControlMode.None, ActorCapability.None, "model", "", ActorAiStrategy.FullCandidates, 0, "");
        var registry = new ActorRegistry(new ActorCatalog(new[] { actor, target }));
        var previous = registry.Spawn("stationary", 1);
        registry.Spawn("target", 3);
        var lease = registry.AcquireControl(1);
        Throws<ArgumentException>(() => registry.TransferPlayerControl(3, "local", ActorControlMode.Follow));
        Equal(ActorControlMode.Player, previous.ControlMode, "失败交接不改变旧控制");
        Require(registry.TryAuthorize(lease, ActorCapability.Interaction), "失败交接不撤销有效租约");
        Throws<ArgumentException>(() => registry.SetControl(1, ActorControlMode.AI));
    }

    private static void ActorNpc(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var npc = registry.Spawn("npc.villager", 700);
        Equal("", npc.Template.BattleTemplateId, "无战斗模板");
        Equal(ActorFaction.Neutral, npc.Template.Faction, "中立NPC");
        Require(npc.Template.HasCapability(ActorCapability.Interaction), "NPC具有交互能力");
        Throws<ArgumentException>(() => content.CreateBattleActor(npc, 700, BattleTeam.Player));
        Require(!registry.TryAuthorize(registry.AcquireControl(700), ActorCapability.Movement), "None控制不接纳输入");
        registry.SetControl(700, ActorControlMode.Follow);
        Require(registry.TryAuthorize(registry.AcquireControl(700), ActorCapability.Movement), "NPC也走统一控制和移动能力");
    }

    private static void ActorBoss(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var enemy = registry.Spawn("enemy.front", 18);
        var boss = registry.Spawn("boss.ruins", 777);
        var ordinary = content.CreateBattleActor(enemy, 18, BattleTeam.Enemy);
        var definition = content.CreateBattleActor(boss, 777, BattleTeam.Enemy);
        Equal(ordinary.MaxHp, definition.MaxHp, "演示Boss复用现有战斗模板");
        Equal(BattleAiStrategy.StationaryFirst, definition.AiStrategy, "策略由profile显式覆盖");
        Equal(777, definition.ActorId, "稀疏本场身份显式绑定");
        Equal(BattleTeam.Player, content.CreateBattleActor(boss, 901, BattleTeam.Player).Team, "种类不决定阵营映射");
        registry.Despawn(777);
        Throws<ArgumentException>(() => content.CreateBattleActor(boss, 777, BattleTeam.Enemy));
    }

    private static void ActorFrozen(string directory)
    {
        var tables = ReadTables(directory);
        var content = BattleContentLoader.Freeze(tables, "actor-test-freeze");
        var registry = new ActorRegistry(content.Actors);
        var actor = registry.Spawn("hero.mage", 205);
        tables.TbActor.Get("hero.mage").Abilities.Clear();
        tables.TbActorProfile.DataList.Clear();
        var definition = content.CreateBattleActor(actor, 205, BattleTeam.Player);
        Require(definition.Abilities.Contains("vigor"), "冻结战斗能力不受生成表改动影响");
        Equal(6, content.Actors.Templates.Count, "冻结目录不与生成表共享容器");
    }

    private static void ActorEpoch(string directory)
    {
        var original = Program.Load(directory);
        var reloaded = Program.Load(directory);
        var registry = new ActorRegistry(original.Actors);
        var actor = registry.Spawn("enemy.front", 1);
        Throws<ArgumentException>(() => reloaded.CreateBattleActor(actor, 1, BattleTeam.Enemy));
        Equal(100, original.CreateBattleActor(actor, 1, BattleTeam.Enemy).MaxHp, "旧实例继续使用自己的冻结目录");
    }

    private static void ActorBattleIsolation(BattleFrozenContent content)
    {
        var registry = new ActorRegistry(content.Actors);
        var first = registry.Spawn("hero.mage", 101);
        var second = registry.Spawn("hero.mage", 205);
        var enemy = registry.Spawn("enemy.front", 999);
        var actors = new[] { content.CreateBattleActor(first, 101, BattleTeam.Player),
            content.CreateBattleActor(second, 205, BattleTeam.Player), content.CreateBattleActor(enemy, 999, BattleTeam.Enemy) };
        var source = content.CreateInitial("demo.2v2").Definition;
        var definition = new BattleDefinition(actors, content.ContentHash, source.Rules, content.Abilities, content.Statuses, source.Features);
        var states = new[] { new ActorInitialState(101, new BattlePoint(0, 0), 100, 60, 0),
            new ActorInitialState(205, new BattlePoint(2, 0), 110, 60, 1000),
            new ActorInitialState(999, new BattlePoint(4, 0), 100, 0, 1000) };
        var runtime = BattleRuntime.Create(new BattleInitialSnapshot(definition, states, BattleOpening.FixedFixture, 101), new OpenSpace());
        Act(runtime, "vigor", 101);
        var before = runtime.ReadSnapshot().GetActor(101);
        Equal(160, before.Attributes.MaxHp, "首实例实际Buff生效");
        Equal(100, before.Hp, "Buff增加上限不自动治疗");
        Equal(110, runtime.ReadSnapshot().GetActor(205).Attributes.MaxHp, "同模板第二实例不受Buff影响");
        registry.SetControl(101, ActorControlMode.Player);
        var old = registry.AcquireControl(101);
        registry.SetControl(101, ActorControlMode.AI);
        var after = runtime.ReadSnapshot().GetActor(101);
        Equal(before.Hp, after.Hp, "控制切换保留HP");
        Equal(before.Buffs.Count, after.Buffs.Count, "控制切换保留Buff");
        Require(!registry.TryAuthorize(old, ActorCapability.Combat), "旧战斗控制输入失效");
        Equal(110, content.CreateBattleActor(first, 101, BattleTeam.Player).MaxHp, "运行Buff不污染模板");
    }

    private static void ActorInvalidTemplates()
    {
        Throws<ArgumentException>(() => new ActorTemplate("bad", "无战斗引用", ActorKind.Npc, ActorFaction.Neutral,
            ActorControlMode.None, ActorCapability.Combat, "H01", "", ActorAiStrategy.FullCandidates, 0, ""));
        Throws<ArgumentOutOfRangeException>(() => new ActorTemplate("bad", "NaN", ActorKind.Character, ActorFaction.Player,
            ActorControlMode.None, ActorCapability.Movement, "H01", "", ActorAiStrategy.FullCandidates, double.NaN, ""));
        Throws<ArgumentException>(() => new ActorCatalog(new[] { SampleTemplate(), SampleTemplate() }));
    }

    private static ActorTemplate SampleTemplate()
    {
        return new ActorTemplate("sample", "示例", ActorKind.Npc, ActorFaction.Neutral, ActorControlMode.None,
            ActorCapability.None, "model", "", ActorAiStrategy.FullCandidates, 0, "");
    }

    private static void ActorCoordinates(BattleFrozenContent content)
    {
        var source = content.FindSource("ActorProfile", "npc.villager", "interactionKey");
        Equal("Data/ActorProfile角色档案配置表.xlsx", source.Workbook, "工作簿来源");
        Require(source.Cell.Length > 0, "保留A1坐标");
    }
}
