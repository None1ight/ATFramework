using System;
using System.IO;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using ATFramework.Battle.Content.Generated;
using Luban;

/// <summary>用真实生成表验证移除选择器、冻结和错误来源，不替换生产效果处理器。</summary>
internal static partial class ContentTests
{
    /// <summary>分别执行表中的 ID、标签和组合来源选择器，保留无关的强健 Buff。</summary>
    private static object RemoveBuffBySelector(BattleFrozenContent content, string abilityId)
    {
        var runtime = Ready(content);
        var baseline = runtime.ReadSnapshot().GetActor(2).Attributes.Attack;
        Act(runtime, "vigor", 2);
        Act(runtime, "fury", 2);
        var before = runtime.ReadSnapshot().GetActor(2);
        Equal(2, before.Buffs.Count, "移除前同时存在振奋与强健");
        Equal(baseline + 10, before.Attributes.Attack, "振奋修饰已生效");
        Act(runtime, abilityId, 2);
        var after = runtime.ReadSnapshot().GetActor(2);
        Equal(baseline, after.Attributes.Attack, "移除后撤销振奋修饰");
        Equal("sample.vigor", after.Buffs.Single().BuffId, "保留不匹配的强健");
        Equal(160, after.Attributes.MaxHp, "保留强健上限修饰");
        Require(!after.Tags.Contains("empowered"), "撤销被移除实例的标签");
        var spec = (BattleRemoveBuffSpec)content.Abilities.Single(item => item.AbilityId == abilityId).Effects.Single().Spec;
        if (spec.SourceKey.Length > 0)
        {
            Equal(BattleSourceIdentity.Ability(2, "fury").Key, spec.SourceKey, "表内明确来源键");
        }

        return new { AbilityId = abilityId, spec.BuffId, spec.RequiredTag, spec.SourceKey,
            BeforeCount = before.Buffs.Count, AfterCount = after.Buffs.Count, Attack = after.Attributes.Attack };
    }

    /// <summary>冻结后清空生成对象的选择器列表，已加载能力仍采用原移除定义。</summary>
    private static void RemoveBuffFrozen(string directory)
    {
        var tables = ReadTables(directory);
        var content = BattleContentLoader.Freeze(tables, Program.Load(directory).ContentHash);
        tables.TbAbility.Get("remove.fury").Effects.Clear();
        RemoveBuffBySelector(content, "remove.fury");
    }

    /// <summary>直接冻结被修改的生成对象，验证适配层也拒绝缺引用或全空选择器。</summary>
    private static void InvalidRemoveBuff(string directory, string buffId, string tag, string sourceKey, string code, string field)
    {
        var original = Program.Load(directory);
        var tables = ReadTables(directory);
        var buffer = new ByteBuf();
        buffer.WriteString(buffId);
        buffer.WriteString(tag);
        buffer.WriteString(sourceKey);
        var effects = tables.TbAbility.Get("remove.fury").Effects;
        effects.Clear();
        effects.Add(new RemoveBuff(buffer));
        var exception = Throws<BattleContentLoadException>(() => BattleContentLoader.Freeze(tables, original.ContentHash));
        var diagnostic = exception.Diagnostics.Single(item => item.Code == code);
        Equal("Ability", diagnostic.Table, "适配错误表");
        Equal("remove.fury", diagnostic.RecordId, "适配错误记录");
        Equal(field, diagnostic.FieldPath, "适配错误字段");
        Equal("Data/Ability技能配置表.xlsx", diagnostic.Workbook, "适配错误工作簿");
        Equal("Ability", diagnostic.Worksheet, "适配错误工作表");
        Equal(original.FindSource("Ability", "remove.fury", field).Cell, diagnostic.Cell, "适配错误单元格");
        Require(diagnostic.Cell.Length > 0 && diagnostic.ReferenceChain.Count > 0, "适配错误保留完整定位");
        if (code == "MissingReference")
        {
            Equal("Buff/missing.buff", diagnostic.ReferenceChain.Last(), "非空可选引用仍定位缺失目标");
        }
    }

    /// <summary>检查三个子字段都能回溯到同一实际 Excel 效果单元格。</summary>
    private static void RemoveBuffCoordinates(BattleFrozenContent content)
    {
        var root = content.FindSource("Ability", "remove.fury.source", "effects[0]");
        foreach (var field in new[] { "$type", "buffId", "requiredTag", "sourceKey" })
        {
            var source = content.FindSource("Ability", "remove.fury.source", "effects[0]." + field);
            Equal(root.Cell, source.Cell, "多态效果子字段来源");
            Equal("Data/Ability技能配置表.xlsx", source.Workbook, "子字段工作簿");
            Require(source.Cell.Length > 0, "来源坐标非空");
        }
    }

    /// <summary>在真实重导的双来源夹具上按来源移除，证明同 Buff 的其他来源保持有效。</summary>
    internal static int RemoveBuffSmoke(string directory, string report)
    {
        try
        {
            var content = Program.Load(directory);
            var runtime = Ready(content);
            var baseline = runtime.ReadSnapshot().GetActor(2).Attributes.Attack;
            Act(runtime, "fury", 2);
            Act(runtime, "fury.second", 2);
            var before = runtime.ReadSnapshot().GetActor(2);
            Equal(2, before.Buffs.Count, "同 Buff 的两个技能来源独立存在");
            Equal(baseline + 20, before.Attributes.Attack, "两个来源修饰均生效");
            Act(runtime, "remove.fury.source", 2);
            var after = runtime.ReadSnapshot().GetActor(2);
            Equal(BattleSourceIdentity.Ability(2, "fury.second").Key, after.Buffs.Single().Source.Key, "保留另一来源");
            Equal(baseline + 10, after.Attributes.Attack, "仅撤销选中来源的修饰");
            Require(after.Tags.Contains("empowered"), "未被移除的来源继续授权标签");
            Act(runtime, "remove.fury", 2);
            Equal(0, runtime.ReadSnapshot().GetActor(2).Buffs.Count, "后续按 ID 移除剩余来源");
            Equal(baseline, runtime.ReadSnapshot().GetActor(2).Attributes.Attack, "剩余修饰撤销");
            var spec = (BattleRemoveBuffSpec)content.Abilities.Single(item => item.AbilityId == "remove.fury.source").Effects.Single().Spec;
            Program.Write(report, new { Success = true, Discovered = 1, Executed = 1, Passed = 1, Failed = 0,
                content.ContentHash, spec.BuffId, spec.RequiredTag, spec.SourceKey,
                BeforeSources = before.Buffs.Select(item => item.Source.Key).ToArray(),
                AfterSources = after.Buffs.Select(item => item.Source.Key).ToArray(),
                BeforeAttack = before.Attributes.Attack, AfterAttack = after.Attributes.Attack });
            return 0;
        }
        catch (Exception exception)
        {
            Program.Write(report, new { Success = false, Discovered = 1, Executed = 1, Passed = 0, Failed = 1, Detail = exception.ToString() });
            return 1;
        }
    }

    /// <summary>从当前目录的真实 cs-bin 字节建立可编辑生成对象，仅供适配边界测试使用。</summary>
    private static Tables ReadTables(string directory)
    {
        return new Tables(name => new ByteBuf(File.ReadAllBytes(Path.Combine(directory, "Bin", name + ".bytes"))));
    }
}
