using System;
using System.Globalization;
using ATFramework.Editor.Actors;
using NUnit.Framework;
using UnityEngine;

namespace ATFramework.Tests.Actors.Editor
{
    /// <summary>验证工作台的 JSON 协议、草稿隔离、能力组合和失败恢复，不调用真实工作簿 writer。</summary>
    public sealed class ActorAuthoringDocumentTests
    {
        /// <summary>读取 Python 风格 JSON 后保存仍使用原生布尔、数字和文本枚举，忽略只读模板的额外列。</summary>
        [Test]
        public void BridgeJsonRoundTripPreservesEveryProfileField()
        {
            const string input = "{\"success\":true,\"message\":\"读取完成\",\"revision\":\"hash-01\","
                + "\"profiles\":[{\"id\":\"npc_207\",\"name\":\"旅人\",\"kind\":\"Npc\",\"faction\":\"Neutral\","
                + "\"defaultControl\":\"None\",\"movement\":false,\"combat\":false,\"interaction\":true,"
                + "\"presentationId\":\"H01\",\"battleTemplateId\":\"\",\"aiStrategy\":\"StationaryFirst\","
                + "\"walkSpeedMetersPerSecond\":0.125,\"interactionKey\":\"npc.greeting\"}],"
                + "\"battleTemplates\":[{\"id\":\"H01\",\"name\":\"英雄\",\"presentationId\":\"H01\",\"hp\":\"120\"}],"
                + "\"presentations\":[\"H01\"]}";
            var document = new ActorAuthoringDocument();
            document.Accept(JsonUtility.FromJson<ActorAuthoringSnapshot>(input));
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                var json = document.BuildSaveJson();
                var request = JsonUtility.FromJson<ActorAuthoringSaveRequest>(json);
                var profile = request.profiles[0];
                Assert.That(request.revision, Is.EqualTo("hash-01"));
                Assert.That(profile.id, Is.EqualTo("npc_207"));
                Assert.That(profile.name, Is.EqualTo("旅人"));
                Assert.That(profile.kind, Is.EqualTo("Npc"));
                Assert.That(profile.faction, Is.EqualTo("Neutral"));
                Assert.That(profile.defaultControl, Is.EqualTo("None"));
                Assert.That(profile.movement, Is.False);
                Assert.That(profile.combat, Is.False);
                Assert.That(profile.interaction, Is.True);
                Assert.That(profile.presentationId, Is.EqualTo("H01"));
                Assert.That(profile.battleTemplateId, Is.Empty);
                Assert.That(profile.aiStrategy, Is.EqualTo("StationaryFirst"));
                Assert.That(profile.walkSpeedMetersPerSecond, Is.EqualTo(0.125));
                Assert.That(profile.interactionKey, Is.EqualTo("npc.greeting"));
                StringAssert.Contains("\"interaction\":true", json);
                StringAssert.Contains("\"walkSpeedMetersPerSecond\":0.125", json);
                StringAssert.DoesNotContain("battleTemplates", json);
                Assert.That(document.ValidateFields(), Is.Empty);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        /// <summary>能力修改产生 dirty，改回原值自动恢复；切换为非战斗 NPC 后可完整保存并丢弃恢复。</summary>
        [Test]
        public void CapabilityEditsTrackDirtyAndDiscardWithoutLosingOriginalRow()
        {
            var document = CreateDocument();
            var profile = document.Snapshot.profiles[0];
            Assert.That(document.IsDirty, Is.False);
            profile.movement = false;
            Assert.That(document.IsDirty, Is.True);
            profile.movement = true;
            Assert.That(document.IsDirty, Is.False);

            profile.kind = "Npc";
            profile.defaultControl = "None";
            profile.movement = false;
            profile.combat = false;
            profile.battleTemplateId = "";
            profile.interaction = true;
            profile.interactionKey = "village.talk";
            var request = JsonUtility.FromJson<ActorAuthoringSaveRequest>(document.BuildSaveJson());
            Assert.That(request.profiles[0].combat, Is.False);
            Assert.That(request.profiles[0].battleTemplateId, Is.Empty);
            Assert.That(request.profiles[0].interaction, Is.True);
            Assert.That(request.profiles[0].interactionKey, Is.EqualTo("village.talk"));
            Assert.That(document.ValidateFields(), Is.Empty);

            document.Discard();
            Assert.That(document.IsDirty, Is.False);
            Assert.That(document.Snapshot.profiles[0].combat, Is.True);
            Assert.That(document.Snapshot.profiles[0].battleTemplateId, Is.EqualTo("H01"));
            Assert.That(document.Snapshot.profiles[0].interaction, Is.False);
        }

        /// <summary>复制使用独立 DTO 与唯一 ID，删除和丢弃不会影响最后一次读取的来源。</summary>
        [Test]
        public void CopyDeleteAndDiscardKeepRowsIsolated()
        {
            var document = CreateDocument();
            var original = document.Snapshot.profiles[0];
            var copyIndex = document.Add(original);
            var copy = document.Snapshot.profiles[copyIndex];
            Assert.That(copy.id, Is.Not.EqualTo(original.id));
            copy.walkSpeedMetersPerSecond = 6.25;
            copy.battleTemplateId = "E01";
            Assert.That(original.walkSpeedMetersPerSecond, Is.EqualTo(3));
            Assert.That(original.battleTemplateId, Is.EqualTo("H01"));
            var secondCopy = document.Add(original);
            Assert.That(document.Snapshot.profiles[secondCopy].id, Is.Not.EqualTo(copy.id));
            document.Remove(copyIndex);
            Assert.That(document.IsDirty, Is.True);
            document.Discard();
            Assert.That(document.Snapshot.profiles.Length, Is.EqualTo(1));
            Assert.That(document.IsDirty, Is.False);
        }

        /// <summary>不完整结果和来源冲突不能把草稿误标为已保存，也不能覆盖来源 revision。</summary>
        [Test]
        public void FailedOrIncompleteSnapshotLeavesDraftAndRevisionIntact()
        {
            var document = CreateDocument();
            document.Snapshot.profiles[0].name = "未保存名称";
            var before = document.BuildSaveJson();
            Assert.Throws<ArgumentException>(() => document.Accept(new ActorAuthoringSnapshot
            {
                success = false,
                message = "SourceConflict",
                revision = "external"
            }));
            Assert.Throws<ArgumentException>(() => document.Accept(new ActorAuthoringSnapshot
            {
                success = true,
                revision = "partial",
                profiles = new ActorProfileRow[0]
            }));
            Assert.That(document.BuildSaveJson(), Is.EqualTo(before));
            Assert.That(document.IsDirty, Is.True);
        }

        /// <summary>只有成功完整快照更新保存基线；调用方之后修改其原始 DTO 不能写穿已接纳的草稿。</summary>
        [Test]
        public void SuccessfulSaveAdvancesRevisionAndOwnsSnapshot()
        {
            var document = CreateDocument();
            document.Snapshot.profiles[0].walkSpeedMetersPerSecond = 4.5;
            var response = JsonUtility.FromJson<ActorAuthoringSnapshot>(JsonUtility.ToJson(document.Snapshot));
            response.revision = "hash-02";
            document.Accept(response);
            response.profiles[0].name = "外部 DTO 的后续修改";
            Assert.That(document.IsDirty, Is.False);
            Assert.That(document.Snapshot.revision, Is.EqualTo("hash-02"));
            Assert.That(document.Snapshot.profiles[0].walkSpeedMetersPerSecond, Is.EqualTo(4.5));
            Assert.That(document.Snapshot.profiles[0].name, Is.EqualTo("角色一"));
        }

        /// <summary>未知枚举、非有限速度和无效能力组合均在启动写表前可诊断。</summary>
        [Test]
        public void InvalidEnumSpeedAndCapabilityReferencesAreRejectedLocally()
        {
            var document = CreateDocument();
            var profile = document.Snapshot.profiles[0];
            profile.kind = "Unknown";
            profile.walkSpeedMetersPerSecond = double.NaN;
            profile.combat = false;
            profile.interaction = true;
            profile.interactionKey = "";
            var errors = string.Join("\n", document.ValidateFields());
            StringAssert.Contains("未知种类", errors);
            StringAssert.Contains("速度", errors);
            StringAssert.Contains("BattleTemplate", errors);
            StringAssert.Contains("交互", errors);
            Assert.That(document.IsDirty, Is.True);
        }

        /// <summary>完整诊断读取大写协议字段并保留工作簿 A1 来源。</summary>
        [Test]
        public void DiagnosticJsonPreservesCellAndRecordLocation()
        {
            const string input = "{\"success\":false,\"diagnostics\":[{\"Code\":\"MissingReference\","
                + "\"Message\":\"模板缺失\",\"Table\":\"ActorProfile\",\"RecordId\":\"npc_207\","
                + "\"FieldPath\":\"battleTemplateId\",\"Workbook\":\"ActorProfile角色档案配置表.xlsx\","
                + "\"Worksheet\":\"ActorProfile\",\"Cell\":\"K7\"}]}";
            var diagnostic = JsonUtility.FromJson<ActorAuthoringSnapshot>(input).diagnostics[0];
            Assert.That(diagnostic.Code, Is.EqualTo("MissingReference"));
            Assert.That(diagnostic.RecordId, Is.EqualTo("npc_207"));
            Assert.That(diagnostic.FieldPath, Is.EqualTo("battleTemplateId"));
            Assert.That(diagnostic.Workbook, Is.EqualTo("ActorProfile角色档案配置表.xlsx"));
            Assert.That(diagnostic.Worksheet, Is.EqualTo("ActorProfile"));
            Assert.That(diagnostic.Cell, Is.EqualTo("K7"));
        }

        /// <summary>构造最小有效战斗角色，复用只读 H01/E01 模板且不依赖真实 Excel。</summary>
        private static ActorAuthoringDocument CreateDocument()
        {
            var document = new ActorAuthoringDocument();
            document.Accept(new ActorAuthoringSnapshot
            {
                success = true,
                revision = "hash-01",
                profiles = new[]
                {
                    new ActorProfileRow
                    {
                        id = "actor_109",
                        name = "角色一",
                        combat = true,
                        battleTemplateId = "H01",
                        presentationId = "H01"
                    }
                },
                battleTemplates = new[]
                {
                    new ActorBattleTemplateOption
                    {
                        id = "H01",
                        name = "英雄",
                        presentationId = "H01"
                    },
                    new ActorBattleTemplateOption
                    {
                        id = "E01",
                        name = "敌人",
                        presentationId = "E01"
                    }
                },
                presentations = new[] { "H01", "E01" }
            });
            return document;
        }
    }
}
