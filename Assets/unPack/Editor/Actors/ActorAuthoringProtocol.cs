using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace ATFramework.Editor.Actors
{
    /// <summary>
    /// Actor bridge v1 的行协议；字段大小写与工作簿 bridge 完全一致。
    /// 枚举保留字符串，避免 Unity 的枚举整数序列化改变 Python 协议。
    /// </summary>
    [Serializable]
    internal sealed class ActorProfileRow
    {
        // 角色配置的稳定标识，保存时要求整表唯一。
        public string id = "";
        // 供策划识别的角色显示名称。
        public string name = "";
        // 角色种类的协议枚举名称。
        public string kind = "Character";
        // 角色阵营的协议枚举名称。
        public string faction = "Player";
        // 默认控制模式的协议枚举名称。
        public string defaultControl = "Player";
        // 是否启用移动能力。
        public bool movement = true;
        // 是否启用战斗能力，须同时引用战斗模板。
        public bool combat;
        // 是否启用交互能力，须同时指定交互键。
        public bool interaction;
        // 独立 Unity 表现目录中的共享表现标识。
        public string presentationId = "";
        // 权威 Actor角色配置表.xlsx 的战斗模板引用。
        public string battleTemplateId = "";
        // 候选选择策略的协议枚举名称。
        public string aiStrategy = "FullCandidates";
        // 行走速度，单位为米每秒，启用移动时必须为有限正数。
        public double walkSpeedMetersPerSecond = 3;
        // 交互内容的稳定键，未启用交互时为空。
        public string interactionKey = "";

        /// <summary>复制完整行协议，避免复制角色共享可变草稿。</summary>
        public ActorProfileRow Copy()
        {
            return JsonUtility.FromJson<ActorProfileRow>(JsonUtility.ToJson(this));
        }
    }

    /// <summary>Actor角色配置表.xlsx 的只读引用信息；不在 Unity 资产中复制战斗数值。</summary>
    [Serializable]
    internal sealed class ActorBattleTemplateOption
    {
        // 角色配置的稳定标识，保存时要求整表唯一。
        public string id;
        // 供策划识别的角色显示名称。
        public string name;
        // 独立 Unity 表现目录中的共享表现标识。
        public string presentationId;
    }

    /// <summary>read/save 的完整快照；缺失数组不能被误认为空表并写回。</summary>
    [Serializable]
    internal sealed class ActorAuthoringSnapshot
    {
        // 后台命令是否完成业务操作。
        public bool success;
        // 后台命令返回的可读状态说明。
        public string message;
        // 全部权威来源的并发摘要，保存时原样提交。
        public string revision;
        // 整张角色配置表的可编辑行。
        public ActorProfileRow[] profiles;
        // 权威战斗模板的只读引用选项。
        public ActorBattleTemplateOption[] battleTemplates;
        // 来源中已知的表现标识选项。
        public string[] presentations;
        // 包含来源定位信息的结构化诊断。
        public ActorAuthoringDiagnostic[] diagnostics;
        // 校验或导表工具的原始日志。
        public string log;
    }

    /// <summary>导表诊断采用主会话确定的大写字段；原始 JSON 另行保留供排查未知字段。</summary>
    [Serializable]
    internal sealed class ActorAuthoringDiagnostic
    {
        // 诊断代码，来源冲突通过此字段识别。
        public string Code;
        // 诊断对应的可读错误原因。
        public string Message;
        // 诊断所属逻辑表名称。
        public string Table;
        // 诊断对应的记录标识。
        public string RecordId;
        // 诊断对应的字段路径。
        public string FieldPath;
        // 产生诊断的工作簿路径。
        public string Workbook;
        // 产生诊断的工作表名称。
        public string Worksheet;
        // 产生诊断的单元格地址，例如 A1。
        public string Cell;
    }

    /// <summary>save 唯一的 stdin 载荷，来源 revision 随整表一起提交。</summary>
    [Serializable]
    internal sealed class ActorAuthoringSaveRequest
    {
        // 全部权威来源的并发摘要，保存时原样提交。
        public string revision;
        // 整张角色配置表的可编辑行。
        public ActorProfileRow[] profiles;
    }

    /// <summary>
    /// 窗口拥有的可序列化草稿，原始快照只在成功 read/save 后更新。
    /// 以实际字段比较脏状态，修改后改回原值也能恢复为干净状态。
    /// </summary>
    [Serializable]
    internal sealed class ActorAuthoringDocument
    {
        // 窗口独占的可变快照，只有完整成功结果才能替换。
        [SerializeField] private ActorAuthoringSnapshot snapshot;
        // 最后接纳的保存协议，用于恢复草稿和精确判定脏状态。
        [SerializeField] private string savedRequest = "";

        /// <summary>返回窗口拥有的当前快照；其角色行由表单直接编辑。</summary>
        public ActorAuthoringSnapshot Snapshot => snapshot;
        /// <summary>是否已接纳完整的来源快照。</summary>
        public bool IsLoaded => snapshot != null;
        /// <summary>实际内容是否偏离最后接纳或保存的基线。</summary>
        public bool IsDirty => IsLoaded && BuildSaveJson() != savedRequest;

        /// <summary>只接纳完整成功快照；协议损坏时保留当前草稿与来源摘要。</summary>
        public void Accept(ActorAuthoringSnapshot incoming)
        {
            if (incoming == null || !incoming.success || string.IsNullOrEmpty(incoming.revision)
                || incoming.profiles == null || incoming.battleTemplates == null || incoming.presentations == null
                || incoming.profiles.Any(profile => profile == null)
                || incoming.battleTemplates.Any(template => template == null))
            {
                throw new ArgumentException("bridge 没有返回完整的成功快照；已保留当前草稿。");
            }

            snapshot = JsonUtility.FromJson<ActorAuthoringSnapshot>(JsonUtility.ToJson(incoming));
            savedRequest = BuildSaveJson();
        }

        /// <summary>生成带来源摘要的整表保存载荷，未读取来源时拒绝保存。</summary>
        public string BuildSaveJson()
        {
            if (!IsLoaded)
            {
                throw new InvalidOperationException("尚未读取 ActorProfile角色档案配置表.xlsx。");
            }

            return JsonUtility.ToJson(new ActorAuthoringSaveRequest
            {
                revision = snapshot.revision,
                profiles = snapshot.profiles
            });
        }

        /// <summary>恢复最后一次已读取或已保存的整表，引用选项保持当前快照。</summary>
        public void Discard()
        {
            if (!IsLoaded)
            {
                return;
            }

            var original = JsonUtility.FromJson<ActorAuthoringSaveRequest>(savedRequest);
            snapshot.revision = original.revision;
            snapshot.profiles = original.profiles;
        }

        /// <summary>创建角色或深复制指定角色，分配唯一标识并返回新行索引。</summary>
        public int Add(ActorProfileRow source = null)
        {
            var profile = source == null ? new ActorProfileRow() : source.Copy();
            var prefix = source == null ? "actor_new" : source.id + "_copy";
            profile.id = UniqueId(prefix);
            profile.name = source == null ? "新角色" : source.name + "（副本）";
            var profiles = snapshot.profiles.ToList();
            profiles.Add(profile);
            snapshot.profiles = profiles.ToArray();
            return snapshot.profiles.Length - 1;
        }

        /// <summary>按当前快照索引删除角色，实际工作簿仅在显式保存时更新。</summary>
        public void Remove(int index)
        {
            var profiles = snapshot.profiles.ToList();
            profiles.RemoveAt(index);
            snapshot.profiles = profiles.ToArray();
        }

        /// <summary>执行快速字段检查；真实跨表校验仍由 bridge 的完整导表流程负责。</summary>
        public List<string> ValidateFields()
        {
            var errors = new List<string>();
            if (!IsLoaded)
            {
                errors.Add("尚未读取权威工作簿。");
                return errors;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var profile in snapshot.profiles)
            {
                var label = string.IsNullOrWhiteSpace(profile.id) ? "（空 ID）" : profile.id;
                if (string.IsNullOrWhiteSpace(profile.id) || profile.id != profile.id.Trim()
                    || !seenIds.Add(profile.id))
                {
                    errors.Add(label + "：ID 必须非空、无首尾空格且唯一。");
                }

                if (string.IsNullOrWhiteSpace(profile.name) || string.IsNullOrWhiteSpace(profile.presentationId))
                {
                    errors.Add(label + "：名称和表现 ID 不能为空。");
                }

                CheckEnum<ATFramework.Actors.ActorKind>(profile.kind, label, "种类", errors);
                CheckEnum<ATFramework.Actors.ActorFaction>(profile.faction, label, "阵营", errors);
                CheckEnum<ATFramework.Actors.ActorControlMode>(profile.defaultControl, label, "控制方式", errors);
                CheckEnum<ATFramework.Actors.ActorAiStrategy>(profile.aiStrategy, label, "AI 策略", errors);

                if (double.IsNaN(profile.walkSpeedMetersPerSecond)
                    || double.IsInfinity(profile.walkSpeedMetersPerSecond)
                    || profile.walkSpeedMetersPerSecond < 0
                    || (profile.movement && profile.walkSpeedMetersPerSecond <= 0))
                {
                    errors.Add(label + "：行走速度必须有限且非负，启用移动时必须大于零（米/秒）。");
                }

                if (profile.combat != !string.IsNullOrEmpty(profile.battleTemplateId))
                {
                    errors.Add(label + "：战斗能力和 BattleTemplate 必须同时启用或同时为空。");
                }

                if (!string.IsNullOrEmpty(profile.battleTemplateId)
                    && !snapshot.battleTemplates.Any(template => template.id == profile.battleTemplateId))
                {
                    errors.Add(label + "：战斗模板不存在：" + profile.battleTemplateId);
                }

                if (profile.interaction != !string.IsNullOrEmpty(profile.interactionKey))
                {
                    errors.Add(label + "：交互能力和交互内容键必须同时启用或同时为空。");
                }

                if (profile.defaultControl == "Follow" && !profile.movement)
                {
                    errors.Add(label + "：Follow 控制需要移动能力。");
                }

                if (profile.defaultControl == "AI" && !profile.movement && !profile.combat)
                {
                    errors.Add(label + "：AI 控制需要移动或战斗能力。");
                }
            }

            return errors;
        }

        /// <summary>在当前草稿中寻找未被占用的稳定标识，不修改已有角色。</summary>
        private string UniqueId(string prefix)
        {
            var candidate = prefix;
            var suffix = 2;
            while (snapshot.profiles.Any(profile => profile.id == candidate))
            {
                candidate = prefix + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            return candidate;
        }

        /// <summary>只接纳显式枚举名称，将未知值记录为可修正诊断。</summary>
        private static void CheckEnum<T>(string value, string label, string field, List<string> errors)
            where T : struct
        {
            if (value == null || !Enum.GetNames(typeof(T)).Contains(value))
            {
                errors.Add(label + "：未知" + field + "「" + value + "」，请显式修正后保存。");
            }
        }
    }
}
