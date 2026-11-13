using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATFramework.Actors;
using ATFramework.Unity.Actors;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Actors
{
    /// <summary>工作台的列表、字段、诊断与窄窗口布局；所有持久写入集中在窗口命令层。</summary>
    public sealed partial class ActorAuthoringWindow
    {
        private const float SplitterSize = 5;
        private const float NarrowWindowWidth = 740;

        // BeginArea 在 Layout 时固定布局边界，必须复用上次重绘得到的真实工作区，不能使用 GetRect 的占位值。
        private Rect workspaceRectangle;

        /// <summary>绘制状态、工作区及诊断，并在退出绘制时恢复全局标签宽度。</summary>
        private void OnGUI()
        {
            var previousLabelWidth = EditorGUIUtility.labelWidth;
            try
            {
                DrawHeader();
                var body = GUILayoutUtility.GetRect(0, 100000, 120, 100000,
                    GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                if (workspaceRectangle.width <= 0 || workspaceRectangle.height <= 0)
                {
                    workspaceRectangle = new Rect(0, 220, position.width, Mathf.Max(120, position.height - 260));
                }

                DrawWorkspace(workspaceRectangle);
                DrawDiagnostics();
                UpdateUnsavedState();
                if (Event.current.type == EventType.Repaint && body.width > 0 && body.height > 0
                    && workspaceRectangle != body)
                {
                    workspaceRectangle = body;
                    Repaint();
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = previousLabelWidth;
            }
        }

        /// <summary>分别展示来源保存和正式导出状态，集中绘制命令按钮与运行门禁。</summary>
        private void DrawHeader()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Actor 配置工作台", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("角色表格 → 真实导表 → 冻结内容　｜　Unity 表现目录独立保存",
                    EditorStyles.wordWrappedMiniLabel);

                using (new EditorGUI.DisabledScope(!CanEdit))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("读取表格"))
                        {
                            ReloadProfiles();
                        }

                        using (new EditorGUI.DisabledScope(!document.IsLoaded || !document.IsDirty))
                        {
                            using (new EditorGUI.DisabledScope(sourceConflict))
                            {
                                if (GUILayout.Button(new GUIContent("保存角色表格", "仅保存 ActorProfile角色档案配置表.xlsx，不执行正式导出。")))
                                {
                                    SaveProfiles();
                                }
                            }

                            if (GUILayout.Button("丢弃表格草稿"))
                            {
                                DiscardProfiles();
                            }
                        }
                    }
                }

                using (new EditorGUI.DisabledScope(!CanEdit || !document.IsLoaded || document.IsDirty || sourceConflict))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent("校验已保存源", "在临时目录完整导表并校验，不发布 Generated。")))
                        {
                            StartCommand("validate");
                        }

                        if (GUILayout.Button(new GUIContent("正式导出", "沿现有 export.py pipeline 发布；不自动保存草稿。")))
                        {
                            StartCommand("export");
                        }

                        GUILayout.Label(document.IsDirty ? "先保存表格，再校验 / 导出" : PipelineStatus(),
                            EditorStyles.miniLabel, GUILayout.MaxWidth(220));
                    }
                }

                var tableStatus = "表格：未读取";
                if (document.IsLoaded)
                {
                    tableStatus = document.IsDirty ? "表格：未保存 ●" : "表格：已同步";
                }
                var bindingStatus = presentations.IsDirty ? "表现目录：未保存 ●" : "表现目录：已同步";
                EditorGUILayout.LabelField(tableStatus + "　｜　" + bindingStatus, EditorStyles.miniLabel);
                if (document.IsLoaded)
                {
                    EditorGUILayout.SelectableLabel("来源 revision：" + document.Snapshot.revision,
                        EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                }

                if (ActorAuthoringBridge.IsBusy)
                {
                    var elapsed = ActorAuthoringBridge.ElapsedSeconds;
                    var progress = CommandLabel(ActorAuthoringBridge.Command) + "　" + elapsed.ToString("F0") + " 秒";
                    EditorGUILayout.HelpBox(progress + "。操作已锁定，仍可滚动查看。", MessageType.Info);
                    if (elapsed > 120)
                    {
                        EditorGUILayout.HelpBox("作业用时较长，仍在等待真实退出；请勿启动第二个 writer。", MessageType.Warning);
                    }
                }
                else if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling
                    || EditorApplication.isUpdating)
                {
                    EditorGUILayout.HelpBox("Play、编译或资源导入期间暂停编辑和预览。", MessageType.Warning);
                }
                else
                {
                    EditorGUILayout.HelpBox(message, messageType);
                }

                if (sourceConflict)
                {
                    EditorGUILayout.HelpBox("来源冲突：禁止覆盖。草稿仍在；复制 JSON 后重新读取并合并。",
                        MessageType.Warning);
                }
            }
        }

        /// <summary>按本窗口记录的来源摘要呈现验证和正式导出状态。</summary>
        private string PipelineStatus()
        {
            if (!document.IsLoaded)
            {
                return "尚未读取来源";
            }

            if (exportedRevision == document.Snapshot.revision)
            {
                return "当前来源已由本窗口导出";
            }

            return validatedRevision == document.Snapshot.revision ? "已校验，尚未导出" : "当前来源尚未由本窗口导出";
        }

        /// <summary>按可用宽度切换左右或上下分栏，保持列表和表单独立滚动。</summary>
        private void DrawWorkspace(Rect body)
        {
            if (position.width < NarrowWindowWidth)
            {
                var listHeight = Mathf.Clamp(body.height * verticalSplit, 110, Mathf.Max(110, body.height - 130));
                var splitter = new Rect(body.x, body.y + listHeight, body.width, SplitterSize);
                DrawList(new Rect(body.x, body.y, body.width, listHeight));
                DrawSplitter(splitter, body, false);
                DrawDetail(new Rect(body.x, splitter.yMax, body.width, Mathf.Max(1, body.yMax - splitter.yMax)));
            }
            else
            {
                var listWidth = Mathf.Clamp(body.width * horizontalSplit, 200, body.width - 320);
                var splitter = new Rect(body.x + listWidth, body.y, SplitterSize, body.height);
                DrawList(new Rect(body.x, body.y, listWidth, body.height));
                DrawSplitter(splitter, body, true);
                DrawDetail(new Rect(splitter.xMax, body.y, body.xMax - splitter.xMax, body.height));
            }
        }

        /// <summary>处理分隔条的鼠标捕获，限制列表比例并实时刷新布局。</summary>
        private void DrawSplitter(Rect splitter, Rect body, bool horizontal)
        {
            EditorGUI.DrawRect(splitter, EditorGUIUtility.isProSkin
                ? new Color(0.17f, 0.17f, 0.17f) : new Color(0.65f, 0.65f, 0.65f));
            EditorGUIUtility.AddCursorRect(splitter, horizontal ? MouseCursor.ResizeHorizontal : MouseCursor.ResizeVertical);
            var current = Event.current;
            var controlId = GUIUtility.GetControlID(FocusType.Passive, splitter);
            if (current.type == EventType.MouseDown && current.button == 0 && splitter.Contains(current.mousePosition))
            {
                GUIUtility.hotControl = controlId;
                current.Use();
            }

            if (current.type == EventType.MouseDrag && GUIUtility.hotControl == controlId)
            {
                if (horizontal)
                {
                    horizontalSplit = Mathf.Clamp((current.mousePosition.x - body.x) / body.width, 0.2f, 0.65f);
                }
                else
                {
                    verticalSplit = Mathf.Clamp((current.mousePosition.y - body.y) / body.height, 0.2f, 0.65f);
                }

                current.Use();
                Repaint();
            }

            if (current.type == EventType.MouseUp && GUIUtility.hotControl == controlId)
            {
                GUIUtility.hotControl = 0;
                current.Use();
            }
        }

        /// <summary>绘制搜索、种类筛选和草稿操作，以及可滚动角色列表。</summary>
        private void DrawList(Rect rectangle)
        {
            GUILayout.BeginArea(rectangle);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    search = EditorGUILayout.TextField(search, GUI.skin.FindStyle("ToolbarSearchTextField")
                        ?? EditorStyles.textField);
                    if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(24)))
                    {
                        search = "";
                        GUI.FocusControl(null);
                    }
                }

                var kinds = new[] { "全部种类", "角色 · Character", "NPC · Npc", "敌人 · Enemy", "首领 · Boss" };
                kindFilter = EditorGUILayout.Popup(Mathf.Clamp(kindFilter, 0, kinds.Length - 1), kinds);
                using (new EditorGUI.DisabledScope(!CanEdit || !document.IsLoaded))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("新建", EditorStyles.miniButtonLeft))
                        {
                            AddRow(false);
                        }

                        using (new EditorGUI.DisabledScope(Selected == null))
                        {
                            if (GUILayout.Button("复制", EditorStyles.miniButtonMid))
                            {
                                AddRow(true);
                            }

                            if (GUILayout.Button("删除", EditorStyles.miniButtonRight))
                            {
                                DeleteRow();
                            }
                        }
                    }
                }

                listScroll = EditorGUILayout.BeginScrollView(listScroll);
                var visible = 0;
                if (document.IsLoaded)
                {
                    var profiles = document.Snapshot.profiles;
                    for (var index = 0; index < profiles.Length; index++)
                    {
                        var profile = profiles[index];
                        if (!MatchesFilter(profile))
                        {
                            continue;
                        }

                        visible++;
                        DrawListRow(index, profile);
                    }
                }

                if (visible == 0)
                {
                    GUILayout.Label(document.IsLoaded ? "没有匹配角色。可清空搜索或新建。" : "读取工作簿后显示角色列表。",
                        EditorStyles.wordWrappedLabel);
                }

                EditorGUILayout.EndScrollView();
                var total = document.IsLoaded ? document.Snapshot.profiles.Length : 0;
                GUILayout.Label("显示 " + visible + " / " + total + "　按 ID、名称或表现 ID 搜索", EditorStyles.miniLabel);
            }

            GUILayout.EndArea();
        }

        /// <summary>按当前种类和不区分大小写的文本判断角色是否可见。</summary>
        private bool MatchesFilter(ActorProfileRow profile)
        {
            var kinds = new[] { "Character", "Npc", "Enemy", "Boss" };
            if (kindFilter > 0 && profile.kind != kinds[kindFilter - 1])
            {
                return false;
            }

            return string.IsNullOrEmpty(search)
                || (profile.id ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || (profile.name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || (profile.presentationId ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>绘制一行角色标识、名称和能力摘要，并保护行切换。</summary>
        private void DrawListRow(int index, ActorProfileRow profile)
        {
            var rectangle = GUILayoutUtility.GetRect(0, 48, GUILayout.ExpandWidth(true));
            if (index == selectedIndex)
            {
                EditorGUI.DrawRect(rectangle, EditorGUIUtility.isProSkin
                    ? new Color(0.15f, 0.3f, 0.43f) : new Color(0.65f, 0.8f, 0.93f));
            }

            var nameRect = new Rect(rectangle.x + 7, rectangle.y + 5, rectangle.width - 14, 19);
            GUI.Label(nameRect, profile.name + "   " + profile.id, EditorStyles.boldLabel);
            var description = profile.kind + " · " + profile.faction + " · " + profile.defaultControl;
            GUI.Label(new Rect(nameRect.x, nameRect.yMax + 1, nameRect.width, 18), description, EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                if (GUI.Button(rectangle, new GUIContent("", description + "\n表现：" + profile.presentationId), GUIStyle.none))
                {
                    SelectRow(index);
                }
            }
        }

        /// <summary>绘制当前角色的可滚动分组表单，受编辑器和后台作业门禁约束。</summary>
        private void DrawDetail(Rect rectangle)
        {
            GUILayout.BeginArea(rectangle);
            detailScroll = EditorGUILayout.BeginScrollView(detailScroll);
            EditorGUIUtility.labelWidth = Mathf.Clamp(rectangle.width * 0.36f, 112, 170);
            if (Selected == null)
            {
                EditorGUILayout.HelpBox("从列表选择角色，或创建一条新配置。普通 NPC 可以不具备战斗能力。", MessageType.Info);
            }
            else
            {
                using (new EditorGUI.DisabledScope(!CanEdit))
                {
                    DrawIdentity(Selected);
                    DrawCapabilities(Selected);
                    DrawPresentation(Selected);
                }

                DrawPreview(Selected);
            }

            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        /// <summary>绘制中文分组标题及其权威来源或填写说明。</summary>
        private static void GroupTitle(string title, string caption)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(caption))
            {
                EditorGUILayout.LabelField(caption, EditorStyles.wordWrappedMiniLabel);
            }
        }

        /// <summary>编辑稳定标识、名称和角色枚举，保留未知协议值供显式修正。</summary>
        private void DrawIdentity(ActorProfileRow profile)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GroupTitle("01　身份与控制", "种类、阵营与控制相互独立；ID 是稳定内容引用。修改 ID 前请核对外部引用。");
                profile.id = EditorGUILayout.TextField("角色 ID", profile.id);
                profile.name = EditorGUILayout.TextField("显示名称", profile.name);
                profile.kind = EnumPopup<ActorKind>("角色种类", profile.kind,
                    new[] { "角色", "NPC", "敌人", "首领" });
                profile.faction = EnumPopup<ActorFaction>("所属阵营", profile.faction,
                    new[] { "玩家", "中立", "敌方" });
                profile.defaultControl = EnumPopup<ActorControlMode>("默认控制", profile.defaultControl,
                    new[] { "无控制", "玩家", "跟随", "AI" });
            }
        }

        /// <summary>编辑移动、战斗和交互能力及其配套参数，不隐式推断角色行为。</summary>
        private void DrawCapabilities(ActorProfileRow profile)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GroupTitle("02　能力与引用", "关闭能力不会隐式清空字段；请明确清除对应引用或交互键后保存。");
                profile.movement = EditorGUILayout.ToggleLeft("移动能力 · Movement", profile.movement, EditorStyles.boldLabel);
                profile.walkSpeedMetersPerSecond = EditorGUILayout.DoubleField("行走速度（米/秒）", profile.walkSpeedMetersPerSecond);
                if (profile.movement && profile.walkSpeedMetersPerSecond <= 0)
                {
                    EditorGUILayout.HelpBox("启用移动能力时速度必须大于零。", MessageType.Warning);
                }

                EditorGUILayout.Space(5);
                profile.combat = EditorGUILayout.ToggleLeft("战斗能力 · Combat", profile.combat, EditorStyles.boldLabel);
                DrawBattleTemplate(profile);
                profile.aiStrategy = EnumPopup<ActorAiStrategy>("战斗 AI 策略", profile.aiStrategy,
                    new[] { "完整候选", "优先原地行动" });
                if (profile.combat != !string.IsNullOrEmpty(profile.battleTemplateId))
                {
                    EditorGUILayout.HelpBox("战斗能力与战斗模板必须同时启用，或同时关闭并清空。", MessageType.Warning);
                }

                EditorGUILayout.Space(5);
                profile.interaction = EditorGUILayout.ToggleLeft("交互能力 · Interaction", profile.interaction, EditorStyles.boldLabel);
                profile.interactionKey = EditorGUILayout.TextField(new GUIContent("交互内容键", "内容引用键，不是键盘快捷键。"),
                    profile.interactionKey);
                if (profile.interaction != !string.IsNullOrEmpty(profile.interactionKey))
                {
                    EditorGUILayout.HelpBox("交互能力与交互内容键必须同时启用，或同时关闭并清空。", MessageType.Warning);
                }
            }
        }

        /// <summary>从只读模板列表选择战斗引用，并提供权威工作簿入口。</summary>
        private void DrawBattleTemplate(ActorProfileRow profile)
        {
            var templates = document.Snapshot.battleTemplates;
            var values = new List<string> { "" };
            var captions = new List<string> { "（无战斗模板）" };
            foreach (var template in templates)
            {
                values.Add(template.id);
                captions.Add(template.id + " · " + template.name);
            }

            if (!values.Contains(profile.battleTemplateId ?? ""))
            {
                values.Add(profile.battleTemplateId);
                captions.Add("缺失引用：" + profile.battleTemplateId);
                EditorGUILayout.HelpBox("当前战斗模板已不存在，请显式选择有效引用。", MessageType.Error);
            }

            var index = values.IndexOf(profile.battleTemplateId ?? "");
            profile.battleTemplateId = values[EditorGUILayout.Popup("BattleTemplate", index, captions.ToArray())];
            var selected = templates.FirstOrDefault(template => template.id == profile.battleTemplateId);
            if (selected != null)
            {
                EditorGUILayout.LabelField("模板表现 ID", selected.presentationId ?? "（空）");
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("HP、技能等数值只在 Actor角色配置表.xlsx 编辑。", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("打开权威表", GUILayout.Width(100)))
                {
                    OpenWorkbook(BattleWorkbook);
                }
            }
        }

        /// <summary>编辑共享表现标识和本地 Prefab 草稿，提供独立保存与读取按钮。</summary>
        private void DrawPresentation(ActorProfileRow profile)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GroupTitle("03　Unity 表现绑定", "表现 ID 保存到 Excel；Prefab 映射单独保存到 Unity 目录，多个角色可复用同一 ID。");
                profile.presentationId = EditorGUILayout.TextField("表现 ID", profile.presentationId);
                var ids = document.Snapshot.presentations.Concat(presentations.Ids)
                    .Concat(document.Snapshot.profiles.Select(row => row.presentationId))
                    .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal).ToArray();
                var options = new[] { "从已知 ID 选择…" }.Concat(ids).ToArray();
                var chosen = EditorGUILayout.Popup("已知表现", 0, options);
                if (chosen > 0)
                {
                    profile.presentationId = ids[chosen - 1];
                }

                var current = presentations.Resolve(profile.presentationId);
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(profile.presentationId)))
                {
                    var candidate = (GameObject)EditorGUILayout.ObjectField("绑定 Prefab", current, typeof(GameObject), false);
                    if (candidate != current)
                    {
                        TryAction(() => presentations.Set(profile.presentationId, candidate));
                    }
                }

                var users = document.Snapshot.profiles.Count(row => row.presentationId == profile.presentationId);
                if (users > 1 && !string.IsNullOrWhiteSpace(profile.presentationId))
                {
                    EditorGUILayout.HelpBox("当前表现 ID 被 " + users + " 条角色配置复用；修改绑定会影响全部使用者。",
                        MessageType.Info);
                }

                if (presentations.Resolve(profile.presentationId) == null)
                {
                    EditorGUILayout.HelpBox("缺少实际 Prefab 绑定。请拖入 Project 中的 Prefab 并单独保存表现目录。",
                        MessageType.Warning);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!presentations.IsDirty))
                    {
                        if (GUILayout.Button("单独保存表现目录"))
                        {
                            SavePresentations();
                        }
                    }

                    if (GUILayout.Button("重读表现目录"))
                    {
                        ReloadPresentations();
                    }
                }

                EditorGUILayout.SelectableLabel(ActorPresentationCatalog.DefaultAssetPath,
                    EditorStyles.wordWrappedMiniLabel, GUILayout.Height(32));
                if (presentations.IsDirty)
                {
                    EditorGUILayout.LabelField("预览正在使用尚未保存的绑定草稿。", EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        /// <summary>根据当前绑定绘制隔离 Prefab 预览，缺资源时明确提示。</summary>
        private void DrawPreview(ActorProfileRow profile)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GroupTitle("04　实际 Prefab 隔离预览", "左键拖动旋转，滚轮缩放。只展示静态模型，不推进玩法或运行时角色。");
                var rectangle = GUILayoutUtility.GetRect(0, 220, GUILayout.ExpandWidth(true));
                if (!CanEdit)
                {
                    preview.Dispose();
                    GUI.Label(rectangle, "编辑器忙碌或 Play 期间暂停预览。", EditorStyles.centeredGreyMiniLabel);
                    return;
                }

                preview.SetTarget(presentations.Resolve(profile.presentationId));
                preview.Draw(rectangle);
                if (GUI.changed)
                {
                    Repaint();
                }
            }
        }

        /// <summary>以可滚动、可复制的文本呈现结构化诊断及完整后台输出。</summary>
        private void DrawDiagnostics()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    showDiagnostics = EditorGUILayout.Foldout(showDiagnostics, "诊断与来源", true);
                    using (new EditorGUI.DisabledScope(!document.IsLoaded))
                    {
                        if (GUILayout.Button("复制草稿 JSON", EditorStyles.miniButton, GUILayout.Width(120)))
                        {
                            EditorGUIUtility.systemCopyBuffer = document.BuildSaveJson();
                        }
                    }
                }

                if (!showDiagnostics)
                {
                    return;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("打开 ActorProfile角色档案配置表.xlsx", EditorStyles.miniButton))
                    {
                        OpenWorkbook(ProfileWorkbook);
                    }

                    showRawDiagnostic = GUILayout.Toggle(showRawDiagnostic, "原始 stdout / stderr", EditorStyles.miniButton);
                }

                diagnosticScroll = EditorGUILayout.BeginScrollView(diagnosticScroll,
                    GUILayout.Height(Mathf.Clamp(position.height * 0.2f, 90, 210)));
                var text = showRawDiagnostic ? rawDiagnostic : diagnosticText;
                if (string.IsNullOrEmpty(text))
                {
                    text = "暂无诊断。保存只更新 Excel；校验使用临时真实导表；正式导出沿项目 pipeline 发布。";
                }

                EditorGUILayout.SelectableLabel(text, EditorStyles.wordWrappedLabel,
                    GUILayout.MinHeight(EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(text), position.width - 50)));
                EditorGUILayout.EndScrollView();
            }
        }

        /// <summary>检查权威工作簿存在后交给系统打开，不复制为另一份资产源。</summary>
        private void OpenWorkbook(string relativePath)
        {
            var path = Path.Combine(ProjectRoot, relativePath);
            if (!File.Exists(path))
            {
                SetMessage("权威工作簿不存在：" + path, MessageType.Error);
                return;
            }

            EditorUtility.OpenWithDefaultApp(path);
        }

        /// <summary>使用核心枚举名称传输协议，中文标签仅用于显示且保留未知值。</summary>
        private static string EnumPopup<T>(string caption, string current, string[] translations) where T : struct
        {
            var values = Enum.GetNames(typeof(T)).ToList();
            var labels = values.Select((value, index) => translations[index] + " · " + value).ToList();
            var selected = values.IndexOf(current ?? "");
            if (selected < 0)
            {
                values.Add(current);
                labels.Add("未知值，请修正：" + current);
                selected = values.Count - 1;
            }

            return values[EditorGUILayout.Popup(caption, selected, labels.ToArray())];
        }
    }
}
