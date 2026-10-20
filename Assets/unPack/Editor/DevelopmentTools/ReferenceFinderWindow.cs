using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ATFramework.Editor.DevelopmentTools
{
    // IMGUI toolbar/tree interaction adapted from hwgamemain ReferenceFinderWindow.
    public sealed class ReferenceFinderWindow : EditorWindow
    {
        private readonly ReferenceFinderData data = new ReferenceFinderData();
        [SerializeField] private TreeViewState<int> treeState;
        [SerializeField] private bool dependencies;
        private AssetTreeView tree;
        private bool scanned;
        private bool truncated;
        private const int MaxRows = 10000;

        [MenuItem("ATFramework/工具/资源引用查看器")]
        [MenuItem("Assets/ATFramework/查看资源引用", false, 25)]
        public static void Open()
        {
            var window = GetWindow<ReferenceFinderWindow>("资源引用");
            window.minSize = new Vector2(560, 260);
            window.Show();
            window.RefreshGraph();
        }

        private void OnEnable() => Selection.selectionChanged += UpdateSelection;
        private void OnDisable() => Selection.selectionChanged -= UpdateSelection;

        public void RefreshGraph()
        {
            if (!data.CollectDependenciesInfo()) return;
            scanned = true;
            UpdateSelection();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("刷新引用图", EditorStyles.toolbarButton)) RefreshGraph();
                var mode = GUILayout.Toolbar(dependencies ? 1 : 0,
                    new[] { "谁引用了它", "它依赖什么" }, EditorStyles.toolbarButton);
                if (dependencies != (mode == 1))
                {
                    dependencies = mode == 1;
                    UpdateSelection();
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("展开", EditorStyles.toolbarButton)) tree?.ExpandAll();
                if (GUILayout.Button("折叠", EditorStyles.toolbarButton)) tree?.CollapseAll();
            }
            GUILayout.Label(truncated ? "显示已达上限，请缩小选择范围。" :
                "选择 Project 中的资源或目录；双击定位。修改资产后刷新。动态字符串加载需另查。",
                EditorStyles.miniLabel);
            if (tree != null)
                tree.OnGUI(new Rect(0, 42, position.width, Mathf.Max(0, position.height - 42)));
        }

        private void UpdateSelection()
        {
            if (!scanned) return;
            var guids = Selection.assetGUIDs.SelectMany(g =>
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                return AssetDatabase.IsValidFolder(path) ? AssetDatabase.FindAssets("", new[] { path }) : new[] { g };
            }).Distinct();
            var root = new AssetViewItem { id = 0, depth = -1, displayName = "Root" };
            var nextId = 0;
            truncated = false;
            foreach (var guid in guids)
            {
                var child = CreateTree(guid, 0, ref nextId, new HashSet<string>());
                if (child != null) root.AddChild(child);
                if (truncated) break;
            }
            if (!root.hasChildren) root.children = new List<TreeViewItem<int>>();
            if (tree == null)
                tree = new AssetTreeView(treeState ?? (treeState = new TreeViewState<int>()),
                    new MultiColumnHeader(AssetTreeView.CreateDefaultMultiColumnHeaderState(position.width)));
            tree.assetRoot = root;
            tree.Reload();
            Repaint();
        }

        private AssetViewItem CreateTree(string guid, int depth, ref int id, HashSet<string> branch)
        {
            if (id >= MaxRows || depth >= 64) { truncated = true; return null; }
            if (!data.assetDict.TryGetValue(guid, out var item) || !branch.Add(guid)) return null;
            data.UpdateAssetState(guid);
            var node = new AssetViewItem { id = ++id, depth = depth, displayName = item.name, data = item };
            foreach (var childGuid in dependencies ? item.dependencies : item.references)
            {
                var child = CreateTree(childGuid, depth + 1, ref id, branch);
                if (child != null) node.AddChild(child);
                if (id >= MaxRows) break;
            }
            branch.Remove(guid);
            return node;
        }
    }
}
