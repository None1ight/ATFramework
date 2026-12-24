using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using ATFramework.Battle.Content.Generated;
using Luban;

internal static partial class ContentTests
{
    internal static int Run(string directory, string report)
    {
        var cases = new List<CaseResult>();
        object vigorTrace = null;
        var removeBuffTraces = new List<object>();
        Check(cases, "CONTENT/IndependentAssemblies", IndependentAssemblies);
        Check(cases, "T-C01/2v2", () => OriginalEncounter(Program.Load(directory)));
        Check(cases, "T-C01/DirectDamage10", () => Damage(Program.Load(directory), "bolt", 10));
        Check(cases, "T-C01/SourceCoordinates", () => Coordinates(Program.Load(directory)));
        Check(cases, "T-C03/GeneratedMutation", () => GeneratedMutation(directory));
        Check(cases, "T-C03/ByteMutation", () => ByteMutation(directory));
        Check(cases, "T-C03/InputArray", () => InputArray(Program.Load(directory)));
        Check(cases, "T-C02/MissingBinary", () => MissingBinary(directory));
        Check(cases, "T-C02/BinaryMismatch", () => BinaryMismatch(directory));
        Check(cases, "CONTENT/FrozenFeatures", () => FrozenFeatures(Program.Load(directory)));
        Check(cases, "CONTENT/FuryStacks", () => FuryStacks(Program.Load(directory)));
        Check(cases, "CONTENT/BurnTicks", () => BurnTicks(Program.Load(directory)));
        Check(cases, "CONTENT/ContextDamage", () => ContextDamage(Program.Load(directory)));
        Check(cases, "CONTENT/ReactionHealing", () => ReactionHealing(Program.Load(directory)));
        Check(cases, "CONTENT/RelicLevels", () => RelicLevels(Program.Load(directory)));
        Check(cases, "CONTENT/VigorWithoutAutoHeal", () => vigorTrace = VigorWithoutAutoHeal(Program.Load(directory)));
        Check(cases, "CONTENT/RemoveBuffById", () => removeBuffTraces.Add(RemoveBuffBySelector(Program.Load(directory), "remove.fury")));
        Check(cases, "CONTENT/RemoveBuffByTag", () => removeBuffTraces.Add(RemoveBuffBySelector(Program.Load(directory), "remove.empowered")));
        Check(cases, "CONTENT/RemoveBuffBySource", () => removeBuffTraces.Add(RemoveBuffBySelector(Program.Load(directory), "remove.fury.source")));
        Check(cases, "CONTENT/RemoveBuffFrozen", () => RemoveBuffFrozen(directory));
        Check(cases, "CONTENT/RemoveBuffMissingReference", () => InvalidRemoveBuff(directory, "missing.buff", "empowered", "", "MissingReference", "effects[0].buffId"));
        Check(cases, "CONTENT/RemoveBuffEmptySelector", () => InvalidRemoveBuff(directory, "", "", "", "InvalidBuffSelector", "effects[0]"));
        Check(cases, "CONTENT/RemoveBuffCoordinates", () => RemoveBuffCoordinates(Program.Load(directory)));
        ActorCases(cases, directory);
        var failed = cases.Count(item => !item.Passed);
        Program.Write(report, new
        {
            Success = failed == 0,
            ContractVersion = BattleContentLoader.ContractVersion,
            Program.Load(directory).ContentHash,
            Discovered = cases.Count,
            Executed = cases.Count,
            Passed = cases.Count - failed,
            Failed = failed,
            Assemblies = AssemblyNames(),
            Vigor = vigorTrace,
            RemoveBuff = removeBuffTraces,
            Cases = cases
        });
        File.WriteAllLines(Path.ChangeExtension(report, ".csv"), new[] { "Id,Passed,Detail" }.Concat(
            cases.Select(item => Quote(item.Id) + "," + item.Passed + "," + Quote(item.Detail))));
        return failed == 0 ? 0 : 1;
    }

    /// <summary>按 Unity 的五个程序集边界检查可见性，避免同程序集源码编译掩盖 internal 引用错误。</summary>
    private static void IndependentAssemblies()
    {
        var assemblies = AssemblyNames();
        Equal("ATFramework.Battle.Core", assemblies[0], "Core 程序集");
        Equal("ATFramework.Battle.Content.LubanRuntime", assemblies[1], "LubanRuntime 程序集");
        Equal("ATFramework.Battle.Content.LubanGenerated", assemblies[2], "Generated 程序集");
        Equal("ATFramework.Battle.Content.Luban", assemblies[3], "Adapter 程序集");
        Equal("ATFramework.Actors.Core", assemblies[4], "通用 Actor 程序集");
        Equal(5, assemblies.Distinct().Count(), "战斗、Actor、运行库、生成物和适配器独立编译");
        Require(typeof(GeneratedContentIdentity).IsVisible, "生成身份类型跨程序集公开");
        Require(typeof(GeneratedContentCoordinates).IsVisible, "生成坐标类型跨程序集公开");
        Require(typeof(RemoveBuff).IsVisible, "移除 Buff Bean 跨程序集公开");
        Require(typeof(RemoveBuff).GetField("BuffId").IsPublic && typeof(RemoveBuff).GetField("RequiredTag").IsPublic
            && typeof(RemoveBuff).GetField("SourceKey").IsPublic, "移除选择器跨程序集公开");
        Equal(64, GeneratedContentIdentity.ContentHash.Length, "身份字段跨程序集公开");
        Equal(11, GeneratedContentCoordinates.DataHashes.Count, "数据摘要字段跨程序集公开");
        Require(GeneratedContentCoordinates.Rows.Length > 0, "来源坐标字段跨程序集公开");
    }

    /// <summary>记录实际加载的生产库名称，便于检查测试是否误把五个库合并进测试程序。</summary>
    private static string[] AssemblyNames()
    {
        return new[]
        {
            typeof(BattleRuntime).Assembly.GetName().Name,
            typeof(ByteBuf).Assembly.GetName().Name,
            typeof(Tables).Assembly.GetName().Name,
            typeof(BattleContentLoader).Assembly.GetName().Name,
            typeof(ATFramework.Actors.ActorRegistry).Assembly.GetName().Name
        };
    }

    internal static int Smoke(string directory, string report, string abilityId, int expected)
    {
        try
        {
            var content = Program.Load(directory);
            var actual = Damage(content, abilityId, expected);
            var actor = content.ActorIdentities["demo.2v2"][2];
            var chain = new[]
            {
                content.FindSource("Actor", actor.TemplateId, "abilities"),
                content.FindSource("Ability", abilityId, "id"),
                content.FindSource("Ability", abilityId, "baseValue")
            };
            Require(chain.All(item => item.Cell.Length > 0), "完整 Actor → Ability → Effect 来源坐标");
            Program.Write(report, new { Success = true, content.ContentHash, AbilityId = abilityId, Expected = expected, Actual = actual, Chain = chain });
            return 0;
        }
        catch (Exception exception)
        {
            Program.Write(report, new { Success = false, Detail = exception.ToString() });
            return 1;
        }
    }

    /// <summary>使用真实重导的 All Bean 验证两个子条件同时生效，不将合取近似为单条件。</summary>
    internal static int ConditionSmoke(string directory, string report)
    {
        try
        {
            var content = Program.Load(directory);
            var relic = content.GetRelicLevel("ember.charm", 1).CreateContribution(2, "hero.mage", "ember-conditions");
            Equal(2, relic.ContextRules[0].Conditions.Count, "All 的两个叶条件完整冻结");
            var tagSource = BattleSourceIdentity.Environment("content-test/all-burning");
            var targetTag = new BattleActorContribution(3, tagSource, tagSource.Key, tags: new[] { "burning" });
            var runtime = Ready(content, new[] { relic, targetTag });
            Act(runtime, "bolt", 3);
            var firstHp = runtime.ReadSnapshot().GetActor(3).Hp;
            Equal(90, firstHp, "满血不满足资源阈值，即使有标签也不增伤");
            Act(runtime, "bolt", 3);
            var secondHp = runtime.ReadSnapshot().GetActor(3).Hp;
            Equal(75, secondHp, "受伤且有标签时两个条件共同命中，第二次伤害为15");
            Program.Write(report, new { Success = true, content.ContentHash, Conditions = 2, FirstHp = firstHp, SecondHp = secondHp });
            return 0;
        }
        catch (Exception exception)
        {
            Program.Write(report, new { Success = false, Detail = exception.ToString() });
            return 1;
        }
    }

    private static void OriginalEncounter(BattleFrozenContent content)
    {
        var initial = content.CreateInitial("demo.2v2");
        Equal(4, initial.Actors.Count, "原四人遭遇");
        Equal(4, initial.Definition.Actors.Count, "四个角色定义");
        Equal(160, initial.Definition.Actors.Single(actor => actor.ActorId == 1).MaxHp, "H01 HP");
        Equal("H02", content.ActorIdentities["demo.2v2"][2].PresentationId, "表现 ID");
        Equal(new BattlePoint(-4, -2), initial.Actors[1].Position, "原始站位");
        Equal(content.ContentHash, initial.Definition.Version, "领域定义冻结身份");
        Equal("demo.2v2", initial.Definition.Features.EncounterId, "随机流遭遇身份");
        var runtime = BattleRuntime.Create(initial, new OpenSpace());
        Equal(4, runtime.ReadSnapshot().Actors.Count, "原始 runtime 可启动");
    }

    private static int Damage(BattleFrozenContent content, string abilityId, int expected)
    {
        var runtime = Ready(content);
        var before = runtime.ReadSnapshot().GetActor(3).Hp;
        Act(runtime, abilityId, 3);
        var actual = before - runtime.ReadSnapshot().GetActor(3).Hp;
        Equal(expected, actual, "实际结算伤害");
        return actual;
    }

    private static void Coordinates(BattleFrozenContent content)
    {
        var source = content.FindSource("Ability", "bolt", "baseValue");
        Equal("Data/Ability技能配置表.xlsx", source.Workbook, "来源文件");
        Equal("Ability", source.Worksheet, "来源工作表");
        Equal("Q9", source.Cell, "宿主数值列坐标");
        Equal("hero.mage", content.ActorIdentities["demo.2v2"][2].TemplateId, "模板 ID");
        Require(content.FindSource("Actor", "hero.mage", "abilities[4]").Cell.Length > 0, "Actor 引用的列表坐标");
        Require(content.FindSource("ReactionRule", "sample.heal.on.hit", "condition.thresholdBp").Cell.Length > 0, "条件 Bean 坐标");
        Equal("AE6", content.FindSource("Buff", "sample.fury", "inlineMods[0].value").Cell, "内联属性修饰数值子列坐标");
    }

    private static void GeneratedMutation(string directory)
    {
        var tables = new Tables(name => new ByteBuf(File.ReadAllBytes(Path.Combine(directory, "Bin", name + ".bytes"))));
        var content = BattleContentLoader.Freeze(tables, Program.Load(directory).ContentHash);
        var runtime = Ready(content);
        tables.TbActor.Get("hero.mage").Abilities.Clear();
        tables.TbAbility.Get("bolt").Effects.Clear();
        tables.TbBuff.Get("sample.fury").Mods.Clear();
        tables.TbBuff.Get("sample.fury").InlineMods.Clear();
        tables.TbBuff.Get("sample.fury").Tags.Clear();
        tables.TbReactionRule.Get("sample.heal.on.hit").Effects.Clear();
        tables.TbRelic.Get("attack.charm.1").Mods.Clear();
        tables.TbRelic.Get("attack.charm.1").InlineMods.Clear();
        tables.TbAbility.DataMap.Clear();
        tables.TbActor.DataList.Clear();
        Act(runtime, "bolt", 3);
        Equal(90, runtime.ReadSnapshot().GetActor(3).Hp, "已开 runtime 不读生成对象");
        Damage(content, "bolt", 10);
        Equal(1, content.Buffs.Get("sample.fury").Modifiers.Count, "Buff 深冻结");
        Equal(1, content.GetRelicLevel("attack.charm", 1).Modifiers.Count, "Relic 深冻结");
        var editable = (IList<BattleAbilityDefinition>)content.Abilities;
        Throws<NotSupportedException>(() => editable.Clear());
    }

    private static void ByteMutation(string directory)
    {
        var buffers = Directory.GetFiles(Path.Combine(directory, "Bin"), "*.bytes")
            .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllBytes, StringComparer.Ordinal);
        var loads = 0;
        var content = BattleContentLoader.Load(name =>
        {
            loads++;
            return buffers[name];
        });
        Equal(12, loads, "11 表及身份加载一次");
        foreach (var buffer in buffers.Values)
        {
            Array.Clear(buffer, 0, buffer.Length);
        }

        Damage(content, "bolt", 10);
        content.CreateInitial("demo.2v2");
        Equal(12, loads, "开局与重试不重新查询外部字节");
    }

    private static void InputArray(BattleFrozenContent content)
    {
        var captured = content.CreateInitial("demo.2v2");
        var states = captured.Actors.ToArray();
        var initial = new BattleInitialSnapshot(captured.Definition, states, captured.Opening, captured.LeaderActorId);
        states[0] = new ActorInitialState(1, new BattlePoint(30, 30), 1, 0);
        var runtime = BattleRuntime.Create(initial, new OpenSpace());
        Equal(160, runtime.ReadSnapshot().GetActor(1).Hp, "快照复制输入数组");
        Equal(160, content.CreateInitial("demo.2v2").Actors[0].Hp, "目录初态保持");
    }

    private static void MissingBinary(string directory)
    {
        var exception = Throws<BattleContentLoadException>(() => BattleContentLoader.Load(name => name == "tbactor"
            ? throw new FileNotFoundException("tbactor") : File.ReadAllBytes(Path.Combine(directory, "Bin", name + ".bytes"))));
        Equal("BinaryLoadFailure", exception.Diagnostics[0].Code, "缺表拒绝");
        Equal("tbactor", exception.Diagnostics[0].Table, "二进制表定位");
    }

    private static void BinaryMismatch(string directory)
    {
        var exception = Throws<BattleContentLoadException>(() => BattleContentLoader.Load(name =>
        {
            var bytes = File.ReadAllBytes(Path.Combine(directory, "Bin", name + ".bytes"));
            if (name == "tbability")
            {
                bytes[bytes.Length - 1] ^= 1;
            }

            return bytes;
        }));
        Equal("BinaryLoadFailure", exception.Diagnostics[0].Code, "混用导出版本拒绝");
        Equal("tbability", exception.Diagnostics[0].Table, "损坏表定位");
    }

    private static void FrozenFeatures(BattleFrozenContent content)
    {
        Equal(14, content.Buffs.Definitions.Count, "原四种、七种 AT Demo Buff、迁移后的 sample.poison 及两种 Round Demo Buff 均已适配");
        Equal(3, content.Relics.Count, "Relic 等级已适配");
        Equal(3, content.Buffs.Get("sample.burn").TickCount, "周期次数");
        var poison = content.Buffs.Get("sample.poison");
        Equal(BattleBuffStackPolicy.Independent, poison.StackPolicy, "迁移后的 sample.poison 保留独立叠层");
        Equal(3, poison.TickCount, "迁移后的 sample.poison 保留三跳周期");
        Equal(6, poison.TickParameters.BaseValue, "迁移后的 sample.poison 周期伤害数值归属 Buff 宿主");
        Equal(2500, content.GetRelicLevel("ember.charm", 1).Reactions[0].ProbabilityBp, "反应概率单位");
        Equal(15000, content.GetRelicLevel("ember.charm", 1).ContextRules[0].MultiplierBp, "上下文倍率");
        Equal("Buff", content.Buffs.Get("sample.fury").Modifiers[0].Coordinate.Table, "内联属性修饰来源坐标");
    }

    private static void FuryStacks(BattleFrozenContent content)
    {
        var runtime = Ready(content);
        var baseline = runtime.ReadSnapshot().GetActor(2).Attributes.Attack;
        for (var layer = 1; layer <= 3; layer++)
        {
            Act(runtime, "fury", 2);
            var actor = runtime.ReadSnapshot().GetActor(2);
            Equal(baseline + layer * 10, actor.Attributes.Attack, "表内叠层修饰");
            Equal(layer, actor.Buffs.Single(item => item.BuffId == "sample.fury").Layers.Count, "层数");
            Require(actor.Tags.Contains("empowered"), "标签授权");
            Require(actor.Abilities.Contains("bolt"), "技能授权");
        }
    }

    private static void BurnTicks(BattleFrozenContent content)
    {
        var runtime = Ready(content);
        Act(runtime, "burn", 3);
        var applied = runtime.ReadSnapshot().GetActor(3).Buffs.Single(item => item.BuffId == "sample.burn");
        Equal(20L, applied.NextTickAt.Value, "首跳 AT");
        Equal(60L, applied.ExpiresAt.Value, "到期 AT");
        for (var step = 0; (runtime.ReadSnapshot().At < 60 || runtime.ReadSnapshot().GetActor(3).Buffs.Count > 0) && step < 10; step++)
        {
            Require(runtime.ReadSnapshot().Phase == BattlePhase.CanAdvance, "周期前无其他决策");
            runtime.Advance();
        }

        Equal(82, runtime.ReadSnapshot().GetActor(3).Hp, "AT20/40/60 三跳均真实结算");
        Equal(0, runtime.ReadSnapshot().GetActor(3).Buffs.Count, "同 AT 末跳后移除");
    }

    private static void ContextDamage(BattleFrozenContent content)
    {
        var tagSource = BattleSourceIdentity.Environment("content-test/burning");
        var targetTag = new BattleActorContribution(3, tagSource, tagSource.Key, tags: new[] { "burning" });
        var relic = content.GetRelicLevel("ember.charm", 1).CreateContribution(2, "hero.mage", "ember-1");
        var runtime = Ready(content, new[] { relic, targetTag });
        Act(runtime, "bolt", 3);
        Equal(85, runtime.ReadSnapshot().GetActor(3).Hp, "条件命中时 10×15000BP=15");
        var withoutTag = Ready(content, new[] { relic });
        Act(withoutTag, "bolt", 3);
        Equal(90, withoutTag.ReadSnapshot().GetActor(3).Hp, "条件未命中时不增伤");
    }

    private static void ReactionHealing(BattleFrozenContent content)
    {
        var definition = content.Buffs.Get("sample.retaliation");
        var source = BattleSourceIdentity.Environment("content-test/retaliation");
        var contribution = new BattleActorContribution(3, source, source.Key, reactions: definition.Reactions);
        var runtime = Ready(content, new[] { contribution });
        Act(runtime, "bolt", 3);
        Equal(92, runtime.ReadSnapshot().GetActor(3).Hp, "受伤后由表内反应回复2");
    }

    private static void RelicLevels(BattleFrozenContent content)
    {
        var first = content.GetRelicLevel("attack.charm", 1).CreateContribution(2, "hero.mage", "charm-1");
        var second = content.GetRelicLevel("attack.charm", 2).CreateContribution(2, "hero.mage", "charm-1");
        Equal(first.SourceHandle, second.SourceHandle, "升级沿用稳定来源");
        var firstBattle = Ready(content, new[] { first });
        var secondBattle = Ready(content, new[] { second });
        Equal(28, firstBattle.ReadSnapshot().GetActor(2).Attributes.Attack, "一级+10");
        Equal(33, secondBattle.ReadSnapshot().GetActor(2).Attributes.Attack, "二级+15");
        Equal(18, content.CreateInitial("demo.2v2").Definition.Actors.Single(actor => actor.ActorId == 2).Attack, "基础模板不被遗物反写");
    }

    private static object VigorWithoutAutoHeal(BattleFrozenContent content)
    {
        var definition = content.Buffs.Get("sample.vigor");
        Equal(BattleBuffDurationKind.Infinite, definition.DurationKind, "强健无限持续");
        Equal(BattleBuffStackPolicy.Refresh, definition.StackPolicy, "强健重复施加只刷新");
        Equal(0, definition.OnApplyEffects.Count, "强健没有自动治疗效果");
        var runtime = Ready(content);
        var initialHp = runtime.ReadSnapshot().GetActor(2).Hp;
        Equal(110, initialHp, "基础生命值");
        Act(runtime, "vigor", 2);
        var buffed = runtime.ReadSnapshot().GetActor(2);
        Equal(160, buffed.Attributes.MaxHp, "真实表内上限修饰 +50");
        Equal(110, buffed.Hp, "增加上限不自动治疗");
        Act(runtime, "heal", 2);
        var healedHp = runtime.ReadSnapshot().GetActor(2).Hp;
        Equal(145, healedHp, "Heal35 消费有效上限");
        Act(runtime, "vigor", 2);
        var refreshed = runtime.ReadSnapshot().GetActor(2);
        Equal(160, refreshed.Attributes.MaxHp, "刷新不追加上限贡献");
        Equal(145, refreshed.Hp, "刷新不改变当前生命值");
        Equal(1, refreshed.Buffs.Single(buff => buff.BuffId == "sample.vigor").Layers.Count, "刷新保持一层");
        var baseMaxHp = content.CreateInitial("demo.2v2").Definition.Actors.Single(actor => actor.ActorId == 2).MaxHp;
        Equal(110, baseMaxHp, "临时上限不反写冻结基础模板");
        return new
        {
            BuffId = "sample.vigor",
            AbilityId = "vigor",
            InitialHp = initialHp,
            BuffedMaxHp = buffed.Attributes.MaxHp,
            HpAfterApply = buffed.Hp,
            HpAfterHeal = healedHp,
            HpAfterRefresh = refreshed.Hp,
            BaseMaxHp = baseMaxHp
        };
    }

    private static BattleRuntime Ready(BattleFrozenContent content, IEnumerable<BattleActorContribution> contributions = null)
    {
        var source = content.CreateInitial("demo.2v2");
        var sourceFeatures = source.Definition.Features;
        var features = new BattleFeatureSet(sourceFeatures.Buffs, contributions, sourceFeatures.RunSeed,
            sourceFeatures.EncounterOrdinal, sourceFeatures.EncounterId);
        var definition = new BattleDefinition(source.Definition.Actors, source.Definition.Version,
            source.Definition.Rules, source.Definition.Abilities, features);
        var states = source.Actors.Select(actor => new ActorInitialState(actor.ActorId,
            new BattlePoint(actor.ActorId == 2 ? 0 : actor.ActorId == 3 ? 2 : actor.ActorId * 4, 0),
            actor.Hp, actor.Ep, actor.ActorId == 2 ? 0 : 1000)).ToArray();
        var runtime = BattleRuntime.Create(new BattleInitialSnapshot(definition, states, BattleOpening.FixedFixture, 1), new OpenSpace());
        Decision(runtime);
        Equal(2, runtime.ReadSnapshot().DecisionActorId.Value, "固定夹具只改变站位和就绪时间");
        return runtime;
    }

    private static void Act(BattleRuntime runtime, string abilityId, int target)
    {
        var view = Decision(runtime);
        Require(view.DecisionActorId.HasValue && view.DecisionToken.HasValue, "需要有效决策");
        var targeting = runtime.InitialSnapshot.Definition.Abilities.Single(ability => ability.AbilityId == abilityId).Targeting;
        var submission = runtime.Submit(BattleActionIntent.UseAbility(view.DecisionActorId.Value,
            view.DecisionToken.Value, abilityId, targetActorId: targeting.Kind == BattleTargetKind.Self ? (int?)null : target));
        Require(submission.Accepted, abilityId + ": " + submission.Message);
    }

    private static BattleViewSnapshot Decision(BattleRuntime runtime)
    {
        for (var step = 0; step < 40; step++)
        {
            var view = runtime.ReadSnapshot();
            if (view.Phase != BattlePhase.CanAdvance)
            {
                return view;
            }

            runtime.Advance();
        }

        throw new InvalidOperationException("决策推进未收敛");
    }

    private static void Check(List<CaseResult> cases, string id, Action action)
    {
        try
        {
            action();
            cases.Add(new CaseResult { Id = id, Passed = true, Detail = "通过" });
            Console.WriteLine("PASS " + id);
        }
        catch (Exception exception)
        {
            cases.Add(new CaseResult { Id = id, Passed = false, Detail = exception.ToString() });
            Console.WriteLine("FAIL " + id + " " + exception.Message);
        }
    }

    private static TException Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new InvalidOperationException("应抛出 " + typeof(TException).Name);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        Require(EqualityComparer<T>.Default.Equals(expected, actual), message + ": expected=" + expected + ", actual=" + actual);
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private sealed class CaseResult
    {
        public string Id { get; set; }
        public bool Passed { get; set; }
        public string Detail { get; set; }
    }

    private sealed class OpenSpace : IBattleSpace
    {
        public long MapVersion => 1;

        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
        {
            return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
        }

        public bool IsPointWalkable(BattlePoint point, double actorRadius)
        {
            return true;
        }

        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
        {
            return true;
        }

        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            return true;
        }
    }
}
