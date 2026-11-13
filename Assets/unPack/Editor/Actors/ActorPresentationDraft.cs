using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATFramework.Unity.Actors;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Actors
{
    /// <summary>
    /// 表现目录的本地编辑副本，与 ActorProfile 工作簿分别保存。
    /// 只保存 PresentationId → Prefab，不持有任何角色或战斗数值。
    /// </summary>
    [Serializable]
    internal sealed class ActorPresentationDraft
    {
        /// <summary>草稿条目不直接复用运行时条目，避免引用类型造成未保存的资产写穿。</summary>
        [Serializable]
        private sealed class Entry
        {
            // 表现目录中共享的稳定表现标识。
            public string Id;
            // 绑定的持久化 Prefab 资产，禁止场景实例。
            public GameObject Prefab;
        }

        // 可变绑定草稿，与运行时目录条目保持独立所有权。
        [SerializeField] private List<Entry> entries = new List<Entry>();
        // 最后读取或保存的独立基线，用于恢复和脏状态比较。
        [SerializeField] private List<Entry> savedEntries = new List<Entry>();
        // 读取时的目录内容，用于拒绝覆盖外部变更。
        [SerializeField] private string sourceJson = "";
        // 是否完成表现目录的读取。
        [SerializeField] private bool loaded;
        // 读取时表现目录是否存在，用于识别外部创建或删除。
        [SerializeField] private bool sourceExisted;

        /// <summary>是否已经初始化独立表现草稿。</summary>
        public bool IsLoaded => loaded;
        /// <summary>返回当前绑定草稿中可供选择的表现标识。</summary>
        public IEnumerable<string> Ids => entries.Select(entry => entry.Id);
        /// <summary>当前绑定是否偏离最后读取或保存的基线。</summary>
        public bool IsDirty => !AreEqual(entries, savedEntries);

        /// <summary>读取独立表现目录为本地副本并建立冲突基线，不改动原始资产。</summary>
        public void Load()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ActorPresentationCatalog>(ActorPresentationCatalog.DefaultAssetPath);
            sourceExisted = catalog != null;
            sourceJson = catalog == null ? "" : EditorJsonUtility.ToJson(catalog);
            entries.Clear();
            if (catalog != null && catalog.Bindings != null)
            {
                foreach (var binding in catalog.Bindings)
                {
                    if ((object)binding == null)
                    {
                        continue;
                    }

                    entries.Add(new Entry
                    {
                        Id = binding.PresentationId,
                        Prefab = binding.Prefab
                    });
                }
            }

            savedEntries = CopyEntries(entries);
            loaded = true;
        }

        /// <summary>从本地草稿查找表现 Prefab，缺失绑定时返回空。</summary>
        public GameObject Resolve(string id)
        {
            return entries.FirstOrDefault(entry => entry.Id == id)?.Prefab;
        }

        /// <summary>修改本地绑定；清空对象即移除条目，拒绝场景对象和空标识。</summary>
        public void Set(string id, GameObject prefab)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("请先填写表现 ID。");
            }

            if (prefab != null && (!EditorUtility.IsPersistent(prefab) || !PrefabUtility.IsPartOfPrefabAsset(prefab)))
            {
                throw new ArgumentException("表现对象必须是 Project 中的 Prefab 资产。");
            }

            var entry = entries.FirstOrDefault(candidate => candidate.Id == id);
            if (entry == null)
            {
                if (prefab != null)
                {
                    entries.Add(new Entry
                    {
                        Id = id,
                        Prefab = prefab
                    });
                }
            }
            else
            {
                if (prefab == null)
                {
                    entries.Remove(entry);
                }
                else
                {
                    entry.Prefab = prefab;
                }
            }
        }

        /// <summary>恢复表现绑定基线，不影响角色表格草稿。</summary>
        public void Discard()
        {
            entries = CopyEntries(savedEntries);
        }

        /// <summary>
        /// 显式保存独立表现资产；资产在外部发生变化时拒绝覆盖。
        /// SaveAssetIfDirty 仅落盘此目录，不保存用户的其他 dirty 资产或场景。
        /// </summary>
        public void Save()
        {
            if (!loaded)
            {
                throw new InvalidOperationException("尚未读取表现目录。");
            }

            var duplicated = entries.GroupBy(entry => entry.Id, StringComparer.Ordinal)
                .FirstOrDefault(group => string.IsNullOrWhiteSpace(group.Key) || group.Count() > 1);
            if (entries.Count == 0 || duplicated != null)
            {
                throw new InvalidOperationException("表现目录不能为空，且不能包含空或重复 ID：" + duplicated?.Key);
            }

            foreach (var entry in entries)
            {
                if (entry.Id != entry.Id.Trim() || entry.Prefab == null
                    || !EditorUtility.IsPersistent(entry.Prefab) || !PrefabUtility.IsPartOfPrefabAsset(entry.Prefab))
                {
                    throw new InvalidOperationException("表现 ID 不得含首尾空格，且每项都必须绑定有效 Prefab：" + entry.Id);
                }
            }

            var path = ActorPresentationCatalog.DefaultAssetPath;
            var catalog = AssetDatabase.LoadAssetAtPath<ActorPresentationCatalog>(path);
            if ((catalog != null) != sourceExisted
                || (catalog != null && EditorJsonUtility.ToJson(catalog) != sourceJson))
            {
                throw new InvalidOperationException("表现目录来源已变化。请保留草稿并核对外部改动，再重新读取目录。");
            }

            if (catalog == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(path) != null || File.Exists(path))
                {
                    throw new InvalidOperationException("表现目录路径已被其他资产占用：" + path);
                }

                EnsureAssetFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                catalog = ScriptableObject.CreateInstance<ActorPresentationCatalog>();
                AssetDatabase.CreateAsset(catalog, path);
            }

            Undo.RecordObject(catalog, "保存 Actor 表现绑定");
            catalog.Bindings = entries.Select(entry => new ActorPresentationBinding
            {
                PresentationId = entry.Id,
                Prefab = entry.Prefab
            }).ToArray();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(catalog);
            sourceJson = EditorJsonUtility.ToJson(catalog);
            sourceExisted = true;
            savedEntries = CopyEntries(entries);
        }

        /// <summary>递归创建表现资产所需目录，创建失败时停止本次保存。</summary>
        private static void EnsureAssetFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureAssetFolder(parent);
            var guid = AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            if (string.IsNullOrEmpty(guid))
            {
                throw new IOException("无法创建表现目录：" + path);
            }
        }

        /// <summary>复制条目容器，保留持久 Prefab 引用但不共享可变条目。</summary>
        private static List<Entry> CopyEntries(IEnumerable<Entry> source)
        {
            return source.Select(entry => new Entry
            {
                Id = entry.Id,
                Prefab = entry.Prefab
            }).ToList();
        }

        /// <summary>按条目次序比较标识和 Prefab 引用，用于精确判定绑定脏状态。</summary>
        private static bool AreEqual(IReadOnlyList<Entry> left, IReadOnlyList<Entry> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var index = 0; index < left.Count; index++)
            {
                if (left[index].Id != right[index].Id || left[index].Prefab != right[index].Prefab)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
