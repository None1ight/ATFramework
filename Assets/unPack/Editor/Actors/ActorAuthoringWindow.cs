using System;
using System.IO;
using System.Linq;
using ATFramework.Unity.Actors;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Actors
{
    /// <summary>
    /// Actor 配置工作台的生命周期与写入门禁；IMGUI 布局在同名 partial 中。
    /// 工作簿草稿、表现绑定和隔离预览分别拥有，不反写冻结内容或战斗模板数值。
    /// </summary>
    public sealed partial class ActorAuthoringWindow : EditorWindow
    {
        private const string ProfileWorkbook = "Content/Battle/Data/ActorProfile角色档案配置表.xlsx";
        private const string BattleWorkbook = "Content/Battle/Data/Actor角色配置表.xlsx";

        // 角色工作簿草稿和保存基线，随窗口序列化保留。
        [SerializeField] private ActorAuthoringDocument document = new ActorAuthoringDocument();
        // 独立表现目录草稿，使用单独保存入口。
        [SerializeField] private ActorPresentationDraft presentations = new ActorPresentationDraft();
        // 当前选中角色在整表草稿中的索引，负值表示未选择。
        [SerializeField] private int selectedIndex = -1;
        // 进入当前行时的内容用于换行保护；保留到其他行不会清除整表 dirty。
        [SerializeField] private string rowAtSelection = "";
        // 列表搜索文本，支持标识和名称检索。
        [SerializeField] private string search = "";
        // 种类筛选索引，零表示不过滤。
        [SerializeField] private int kindFilter;
        // 宽窗口左侧列表占工作区宽度的比例。
        [SerializeField] private float horizontalSplit = 0.29f;
        // 窄窗口上方列表占工作区高度的比例。
        [SerializeField] private float verticalSplit = 0.35f;
        // 列表区域的独立滚动位置。
        [SerializeField] private Vector2 listScroll;
        // 当前角色表单的独立滚动位置。
        [SerializeField] private Vector2 detailScroll;
        // 诊断文本区域的独立滚动位置。
        [SerializeField] private Vector2 diagnosticScroll;
        // 最近操作的用户可读结果。
        [SerializeField] private string message = "正在准备读取权威配置…";
        // 最近操作的提示级别。
        [SerializeField] private MessageType messageType = MessageType.Info;
        // 格式化后的字段校验和工作簿来源诊断。
        [SerializeField] private string diagnosticText = "";
        // 最近后台作业的完整输出及退出信息。
        [SerializeField] private string rawDiagnostic = "";
        // 是否展开诊断面板。
        [SerializeField] private bool showDiagnostics;
        // 是否展开原始输出以便复制排查。
        [SerializeField] private bool showRawDiagnostic;
        // 来源摘要变化后锁定保存，直到成功重新读取。
        [SerializeField] private bool sourceConflict;
        // 仅记录本窗口完成的验证与导出，不冒称磁盘现有内容已经匹配草稿。
        [SerializeField] private string validatedRevision = "";
        // 本窗口最近正式导出的来源摘要，与保存状态分别记录。
        [SerializeField] private string exportedRevision = "";
        // 窗口独占的隔离预览资源，禁用或切换时释放。
        private ActorPrefabPreview preview;
        // 关闭对话框触发的保存链，成功完成后才真正关闭。
        private bool closeAfterSave;
        // 关闭保存链是否还需要落盘独立表现目录。
        private bool saveBindingsAfterProfile;
        // 下次后台进度重绘的编辑器秒数，避免高频重绘。
        private double nextProgressRepaint;
        // 首次读取等待编辑器空闲；一旦真正尝试启动就清除，失败后由用户显式重试。
        private bool initialReadPending;

        /// <summary>从 Assets 路径解析工程根目录，作为后台命令的工作目录。</summary>
        private string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        /// <summary>角色表格或表现绑定是否含尚未保存的内容。</summary>
        private bool HasDrafts => document.IsDirty || presentations.IsDirty;
        /// <summary>后台空闲且编辑器没有运行、编译或导入时才允许编辑。</summary>
        private bool CanEdit => !ActorAuthoringBridge.IsBusy && !EditorApplication.isPlayingOrWillChangePlaymode
            && !EditorApplication.isCompiling && !EditorApplication.isUpdating;
        /// <summary>读取当前有效角色行，索引失效时返回空。</summary>
        private ActorProfileRow Selected => document.IsLoaded && selectedIndex >= 0
            && selectedIndex < document.Snapshot.profiles.Length ? document.Snapshot.profiles[selectedIndex] : null;

        /// <summary>从 Actor 菜单打开并复用配置工作台窗口。</summary>
        [MenuItem("ATFramework/Actor/配置工作台")]
        public static void Open()
        {
            GetWindow<ActorAuthoringWindow>("Actor 配置工作台");
        }

        /// <summary>恢复序列化草稿、建立预览所有权并注册主线程回调。</summary>
        private void OnEnable()
        {
            minSize = new Vector2(460, 520);
            preview = new ActorPrefabPreview();
            ActorAuthoringBridge.Completed += OnProcessCompleted;
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (!presentations.IsLoaded)
            {
                TryAction(presentations.Load);
            }

            UpdateUnsavedState();
            initialReadPending = !document.IsLoaded;
        }

        /// <summary>注销窗口回调并释放隔离预览，后台作业仍由 bridge 独立持有。</summary>
        private void OnDisable()
        {
            ActorAuthoringBridge.Completed -= OnProcessCompleted;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            preview?.Dispose();
            preview = null;
        }

        /// <summary>首次打开后持续等待编辑器空闲，再尝试读取一次；兼容已手动启动的读取。</summary>
        private void ReadOnFirstOpen()
        {
            if (!initialReadPending)
            {
                return;
            }

            if (document.IsLoaded)
            {
                initialReadPending = false;
                return;
            }

            if (!CanEdit)
            {
                return;
            }

            initialReadPending = false;
            StartCommand("read");
        }

        /// <summary>同步关闭保护并限频重绘后台作业进度。</summary>
        private void OnEditorUpdate()
        {
            ReadOnFirstOpen();
            UpdateUnsavedState();
            if (ActorAuthoringBridge.IsBusy && EditorApplication.timeSinceStartup >= nextProgressRepaint)
            {
                nextProgressRepaint = EditorApplication.timeSinceStartup + 0.2;
                Repaint();
            }
        }

        /// <summary>编辑器运行状态切换时释放预览场景，避免残留克隆。</summary>
        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            preview?.Dispose();
            Repaint();
        }

        /// <summary>将两份草稿和后台作业同步到 Unity 的关闭保护状态。</summary>
        private void UpdateUnsavedState()
        {
            hasUnsavedChanges = HasDrafts || ActorAuthoringBridge.IsBusy;
            saveChangesMessage = ActorAuthoringBridge.IsBusy
                ? "Actor 后台作业仍在运行，请等待结果后再关闭窗口。"
                : "存在未保存的 Actor 配置或表现绑定。保存会分别写入 ActorProfile角色档案配置表.xlsx 与表现目录；不会自动导出。";
        }

        /// <summary>
        /// Unity 的关闭对话框要求同步返回；异步保存期间保持 dirty，阻止窗口提前销毁。
        /// 只有主线程收齐成功结果、保存独立绑定后，才清除关闭门禁。
        /// </summary>
        public override void SaveChanges()
        {
            if (!CanEdit)
            {
                SetMessage("当前无法保存；请等待后台作业、编译或 Play 结束后重试关闭。", MessageType.Warning);
                UpdateUnsavedState();
                return;
            }

            closeAfterSave = true;
            saveBindingsAfterProfile = presentations.IsDirty;
            if (document.IsDirty)
            {
                if (!SaveProfiles())
                {
                    closeAfterSave = false;
                    saveBindingsAfterProfile = false;
                }
            }
            else
            {
                FinishCloseSave();
            }
        }

        /// <summary>丢弃只恢复内存草稿；作业运行时禁止用关闭对话框绕过 writer 门禁。</summary>
        public override void DiscardChanges()
        {
            if (ActorAuthoringBridge.IsBusy)
            {
                throw new InvalidOperationException("Actor 后台作业仍在运行，请等待结果后再关闭窗口。");
            }

            document.Discard();
            presentations.Discard();
            base.DiscardChanges();
        }

        /// <summary>角色保存成功后继续保存独立绑定，两者完成才结束关闭保护。</summary>
        private void FinishCloseSave()
        {
            if (saveBindingsAfterProfile && !SavePresentations())
            {
                closeAfterSave = false;
                saveBindingsAfterProfile = false;
                UpdateUnsavedState();
                return;
            }

            saveBindingsAfterProfile = false;
            base.SaveChanges();
            if (closeAfterSave)
            {
                closeAfterSave = false;
                EditorApplication.delayCall += CloseAfterSave;
            }
        }

        /// <summary>延迟确认没有草稿和后台作业后关闭窗口。</summary>
        private void CloseAfterSave()
        {
            if (this != null && !HasDrafts && !ActorAuthoringBridge.IsBusy)
            {
                Close();
            }
        }

        /// <summary>先检查本地字段及来源冲突，再提交整表保存，失败保持草稿。</summary>
        private bool SaveProfiles()
        {
            if (!CanEdit || !document.IsLoaded || sourceConflict)
            {
                SetMessage("无法保存：请先读取最新来源并处理冲突。草稿仍保留。", MessageType.Warning);
                return false;
            }

            var errors = document.ValidateFields();
            if (errors.Count > 0)
            {
                diagnosticText = string.Join("\n", errors);
                showDiagnostics = true;
                SetMessage("字段检查未通过，未启动写表。请查看诊断并修正。", MessageType.Error);
                return false;
            }

            return StartCommand("save", document.BuildSaveJson());
        }

        /// <summary>显式保存独立表现目录，不改变角色保存和正式导出状态。</summary>
        private bool SavePresentations()
        {
            if (!CanEdit)
            {
                return false;
            }

            return TryAction(() =>
            {
                presentations.Save();
                SetMessage("Unity 表现目录已单独保存；Excel 配置和正式导出状态不变。", MessageType.Info);
                UpdateUnsavedState();
            });
        }

        /// <summary>通过统一门禁启动后台协议命令并更新用户状态。</summary>
        private bool StartCommand(string command, string input = null)
        {
            if (!CanEdit)
            {
                SetMessage("请等待当前后台作业、资源导入、编译或 Play 结束。", MessageType.Warning);
                return false;
            }

            return TryAction(() =>
            {
                ActorAuthoringBridge.Start(ProjectRoot, command, input);
                SetMessage("正在" + CommandLabel(command) + "；后台进程退出后将在编辑器主线程处理结果。", MessageType.Info);
                UpdateUnsavedState();
            });
        }

        /// <summary>重新读取前保护整表草稿，并允许复制 JSON 后再替换。</summary>
        private void ReloadProfiles()
        {
            if (document.IsDirty)
            {
                var decision = EditorUtility.DisplayDialogComplex("重新读取配置", "成功读取后将替换整表草稿。"
                    + "来源冲突时，可先复制草稿 JSON 再对照合并；失败时保留草稿。",
                    "重新读取并丢弃草稿", "取消", "复制草稿并重新读取");
                if (decision == 1)
                {
                    return;
                }

                if (decision == 2)
                {
                    EditorGUIUtility.systemCopyBuffer = document.BuildSaveJson();
                }
            }

            StartCommand("read");
        }

        /// <summary>重新读取独立表现目录前确认丢弃绑定草稿，角色表格保持不变。</summary>
        private void ReloadPresentations()
        {
            if (presentations.IsDirty && !EditorUtility.DisplayDialog("重新读取表现目录",
                "将丢弃尚未保存的 Prefab 绑定；角色表格草稿保留。", "丢弃绑定并读取", "取消"))
            {
                return;
            }

            if (TryAction(presentations.Load))
            {
                preview.Dispose();
                SetMessage("已重新读取 Unity 表现目录。", MessageType.Info);
                UpdateUnsavedState();
            }
        }

        /// <summary>确认后恢复角色表格保存基线，同时释放已切换的预览。</summary>
        private void DiscardProfiles()
        {
            if (!EditorUtility.DisplayDialog("丢弃角色表格草稿", "将恢复最后一次读取或保存的 ActorProfile 整表。"
                + "表现绑定草稿保留。", "丢弃表格草稿", "取消"))
            {
                return;
            }

            document.Discard();
            selectedIndex = document.Snapshot.profiles.Length > 0 ? 0 : -1;
            rowAtSelection = Selected == null ? "" : JsonUtility.ToJson(Selected);
            preview.Dispose();
            UpdateUnsavedState();
        }

        /// <summary>当前行有修改时确认保留整表草稿再换行，取消则停留当前角色。</summary>
        private bool ConfirmRowChange()
        {
            if (Selected == null || JsonUtility.ToJson(Selected) == rowAtSelection)
            {
                return true;
            }

            return EditorUtility.DisplayDialog("切换角色", "当前角色有修改。切换后仍保留在整表草稿中，"
                + "请使用“保存角色表格”统一写入。", "保留草稿并切换", "留在当前角色");
        }

        /// <summary>保护当前行后切换索引、焦点和滚动，并释放旧预览。</summary>
        private void SelectRow(int index)
        {
            if (index == selectedIndex || !ConfirmRowChange())
            {
                return;
            }

            selectedIndex = index;
            rowAtSelection = Selected == null ? "" : JsonUtility.ToJson(Selected);
            detailScroll = Vector2.zero;
            GUI.FocusControl(null);
            preview.Dispose();
        }

        /// <summary>保护当前行后创建或复制角色，重置筛选以显示新草稿。</summary>
        private void AddRow(bool copy)
        {
            if (!ConfirmRowChange())
            {
                return;
            }

            selectedIndex = document.Add(copy ? Selected : null);
            rowAtSelection = "";
            search = "";
            kindFilter = 0;
            detailScroll = Vector2.zero;
            preview.Dispose();
            GUI.FocusControl(null);
            UpdateUnsavedState();
        }

        /// <summary>确认后仅从整表草稿删除角色，保留共享表现目录。</summary>
        private void DeleteRow()
        {
            if (Selected == null || !EditorUtility.DisplayDialog("删除角色配置", "从整表草稿删除「"
                + Selected.name + " / " + Selected.id + "」？保存后才会写入 Excel；表现目录中的共享绑定会保留。",
                "删除配置", "取消"))
            {
                return;
            }

            document.Remove(selectedIndex);
            selectedIndex = Math.Min(selectedIndex, document.Snapshot.profiles.Length - 1);
            rowAtSelection = Selected == null ? "" : JsonUtility.ToJson(Selected);
            preview.Dispose();
            UpdateUnsavedState();
        }

        /// <summary>仅由 bridge 的 Editor update 回调调用；失败不替换 revision 或草稿。</summary>
        private void OnProcessCompleted(ActorAuthoringProcessResult result)
        {
            rawDiagnostic = "命令：" + result.Command + "\n退出码：" + result.ExitCode
                + "\n\nstdout\n" + result.StandardOutput + "\n\nstderr\n" + result.StandardError
                + "\n\n进程诊断\n" + result.Failure + "\n" + result.Warning;
            try
            {
                var response = JsonUtility.FromJson<ActorAuthoringSnapshot>(result.StandardOutput);
                diagnosticText = FormatDiagnostics(response);
                var succeeded = result.ExitCode == 0 && string.IsNullOrEmpty(result.Failure)
                    && response != null && response.success;
                if (!succeeded)
                {
                    sourceConflict = sourceConflict || (response?.diagnostics != null
                        && response.diagnostics.Any(diagnostic => diagnostic != null && diagnostic.Code == "SourceConflict"));
                    var reason = response?.message ?? result.Failure;
                    SetMessage(string.IsNullOrEmpty(reason) ? "bridge 执行失败；请查看完整诊断。" : reason, MessageType.Error);
                    showDiagnostics = true;
                    closeAfterSave = false;
                    saveBindingsAfterProfile = false;
                    return;
                }

                if (result.Command == "read" || result.Command == "save")
                {
                    var selectedId = Selected?.id;
                    document.Accept(response);
                    selectedIndex = Array.FindIndex(document.Snapshot.profiles, profile => profile.id == selectedId);
                    if (selectedIndex < 0 && response.profiles.Length > 0)
                    {
                        selectedIndex = 0;
                    }

                    sourceConflict = false;
                    rowAtSelection = Selected == null ? "" : JsonUtility.ToJson(Selected);
                    preview.Dispose();
                }
                else if (response.revision != document.Snapshot.revision)
                {
                    sourceConflict = true;
                    SetMessage("磁盘来源已经变化；本次操作针对磁盘配置完成。请重新读取后继续编辑。", MessageType.Warning);
                    return;
                }

                if (result.Command == "validate")
                {
                    validatedRevision = response.revision;
                }
                else if (result.Command == "export")
                {
                    exportedRevision = response.revision;
                }

                var completionMessage = response.message ?? "作业完成。";
                if (!string.IsNullOrEmpty(result.Warning))
                {
                    completionMessage += "\n" + result.Warning;
                }

                SetMessage(completionMessage, string.IsNullOrEmpty(result.Warning) ? MessageType.Info : MessageType.Warning);
                if (result.Command == "save" && closeAfterSave)
                {
                    FinishCloseSave();
                }
            }
            catch (Exception exception)
            {
                SetMessage("无法接纳 bridge 结果：" + exception.Message + " 草稿已保留，请查看原始输出。", MessageType.Error);
                showDiagnostics = true;
                showRawDiagnostic = true;
                closeAfterSave = false;
                saveBindingsAfterProfile = false;
            }
            finally
            {
                UpdateUnsavedState();
                Repaint();
            }
        }

        /// <summary>展示逻辑表和记录字段，以及工作簿、工作表、单元格的完整来源。</summary>
        private static string FormatDiagnostics(ActorAuthoringSnapshot response)
        {
            if (response == null)
            {
                return "没有可读取的 JSON 结果。请展开原始输出。";
            }

            var lines = response.diagnostics == null ? new string[0] : response.diagnostics
                .Where(diagnostic => diagnostic != null)
                .Select(diagnostic => "[" + diagnostic.Code + "] " + diagnostic.Message
                    + "\n  " + diagnostic.Table + " / " + diagnostic.RecordId + " / " + diagnostic.FieldPath
                    + "\n  " + diagnostic.Workbook + " / " + diagnostic.Worksheet + " / " + diagnostic.Cell).ToArray();
            return string.Join("\n\n", lines) + (string.IsNullOrEmpty(response.log) ? "" : "\n\n" + response.log);
        }

        /// <summary>更新用户提示级别并请求窗口重绘。</summary>
        private void SetMessage(string text, MessageType type)
        {
            message = text;
            messageType = type;
            Repaint();
        }

        /// <summary>执行窗口操作并将异常转换为可读提示，返回是否成功。</summary>
        private bool TryAction(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception)
            {
                SetMessage(exception.Message, MessageType.Error);
                return false;
            }
        }

        /// <summary>将后台协议命令转换为对应的中文操作名称。</summary>
        private static string CommandLabel(string command)
        {
            switch (command)
            {
                case "read":
                    return "读取工作簿";
                case "save":
                    return "保存角色表格";
                case "validate":
                    return "临时真实导表校验";
                case "export":
                    return "正式导出";
                default:
                    return command;
            }
        }
    }
}
