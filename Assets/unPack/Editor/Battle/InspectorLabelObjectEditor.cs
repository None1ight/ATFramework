using System;
using System.Collections.Generic;
using System.Reflection;
using ATFramework.Presentation;
using ATFramework.Unity.Actors;
using ATFramework.Unity.Battle.Demo;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Battle
{
    /// <summary>
    /// 通用配置资产中文检视器基类：按字段上的 InspectorLabelAttribute 替换显示标签，
    /// 完整保留 Unity 原生的 Range / Min / TextArea / Header / Tooltip、多选编辑、Undo 以及嵌套结构与数组支持。
    /// </summary>
    public abstract class InspectorLabelObjectEditor : UnityEditor.Editor
    {
        private sealed class FieldMeta
        {
            internal FieldInfo Field;
            internal string Label;
            internal string Tooltip;
            internal string[] Headers;
            internal bool HasNestedLabels;
            internal Type ElementType;
        }

        private static readonly Dictionary<Type, Dictionary<string, FieldMeta>> TypeCache =
            new Dictionary<Type, Dictionary<string, FieldMeta>>();

        private static readonly Dictionary<Type, bool> HasAnyLabelCache =
            new Dictionary<Type, bool>();

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawScriptReference();

            var targetType = target.GetType();
            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.propertyPath == "m_Script")
                {
                    continue;
                }

                DrawProperty(iterator.Copy(), targetType);
            }

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawScriptReference()
        {
            var scriptProperty = serializedObject.FindProperty("m_Script");
            if (scriptProperty == null)
            {
                return;
            }

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(scriptProperty, new GUIContent("脚本"));
            }
        }

        private static void DrawProperty(SerializedProperty property, Type ownerType)
        {
            var meta = ResolveFieldMeta(ownerType, property.name);
            var labelText = meta != null && !string.IsNullOrEmpty(meta.Label)
                ? meta.Label
                : property.displayName;
            var tooltipText = meta != null && !string.IsNullOrEmpty(meta.Tooltip)
                ? meta.Tooltip
                : string.Empty;
            var content = new GUIContent(labelText, tooltipText);

            var isArray = property.isArray && property.propertyType != SerializedPropertyType.String;
            if (isArray && meta != null && meta.ElementType != null && HasAnyInspectorLabel(meta.ElementType))
            {
                DrawHeaders(meta);
                DrawLabeledObjectArray(property, content, meta.ElementType);
                return;
            }

            if (!isArray && property.propertyType == SerializedPropertyType.Generic
                && meta != null && meta.HasNestedLabels)
            {
                DrawHeaders(meta);
                DrawLabeledNestedObject(property, content, meta.Field.FieldType);
                return;
            }

            EditorGUILayout.PropertyField(property, content, includeChildren: true);
        }

        private static void DrawHeaders(FieldMeta meta)
        {
            if (meta?.Headers == null || meta.Headers.Length == 0)
            {
                return;
            }

            foreach (var header in meta.Headers)
            {
                EditorGUILayout.Space(8f);
                EditorGUILayout.LabelField(header, EditorStyles.boldLabel);
            }
        }

        private static void DrawLabeledNestedObject(SerializedProperty property, GUIContent content, Type fieldType)
        {
            property.isExpanded = EditorGUILayout.Foldout(property.isExpanded, content, true);
            if (!property.isExpanded)
            {
                return;
            }

            EditorGUI.indentLevel++;
            DrawDirectChildren(property, fieldType);
            EditorGUI.indentLevel--;
        }

        private static void DrawLabeledObjectArray(SerializedProperty arrayProperty, GUIContent content, Type elementType)
        {
            EditorGUILayout.BeginHorizontal();
            arrayProperty.isExpanded = EditorGUILayout.Foldout(arrayProperty.isExpanded, content, true);
            var previousMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = arrayProperty.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            var nextSize = EditorGUILayout.DelayedIntField(arrayProperty.arraySize, GUILayout.Width(54f));
            if (EditorGUI.EndChangeCheck())
            {
                arrayProperty.arraySize = Mathf.Max(0, nextSize);
            }

            EditorGUI.showMixedValue = previousMixed;
            EditorGUILayout.EndHorizontal();
            if (!arrayProperty.isExpanded)
            {
                return;
            }

            if (arrayProperty.hasMultipleDifferentValues)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.HelpBox("多选资产的列表长度不一致，请先统一条目数量后再逐项编辑。", MessageType.Info);
                EditorGUI.indentLevel--;
                return;
            }

            EditorGUI.indentLevel++;
            var removeIndex = -1;
            for (var index = 0; index < arrayProperty.arraySize; index++)
            {
                var element = arrayProperty.GetArrayElementAtIndex(index);
                var elementTitle = BuildElementSummary(element, index);
                EditorGUILayout.BeginHorizontal();
                element.isExpanded = EditorGUILayout.Foldout(element.isExpanded, elementTitle, true);
                if (GUILayout.Button("删除", GUILayout.Width(44f)))
                {
                    removeIndex = index;
                }

                EditorGUILayout.EndHorizontal();
                if (element.isExpanded)
                {
                    EditorGUI.indentLevel++;
                    DrawDirectChildren(element, elementType);
                    EditorGUI.indentLevel--;
                    EditorGUILayout.Space(2f);
                }
            }

            if (removeIndex >= 0)
            {
                var beforeSize = arrayProperty.arraySize;
                arrayProperty.DeleteArrayElementAtIndex(removeIndex);
                if (arrayProperty.arraySize == beforeSize && removeIndex < arrayProperty.arraySize)
                {
                    arrayProperty.DeleteArrayElementAtIndex(removeIndex);
                }
            }

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(EditorGUI.indentLevel * 15f);
            if (GUILayout.Button("新增条目", GUILayout.Width(84f)))
            {
                arrayProperty.InsertArrayElementAtIndex(arrayProperty.arraySize);
            }

            EditorGUILayout.EndHorizontal();
            EditorGUI.indentLevel--;
        }

        private static void DrawDirectChildren(SerializedProperty parentProperty, Type ownerType)
        {
            var iterator = parentProperty.Copy();
            var end = parentProperty.GetEndProperty();
            var childDepth = parentProperty.depth + 1;
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren)
                && !SerializedProperty.EqualContents(iterator, end)
                && iterator.depth == childDepth)
            {
                enterChildren = false;
                DrawProperty(iterator.Copy(), ownerType);
            }
        }

        private static string BuildElementSummary(SerializedProperty element, int index)
        {
            var prefix = "条目 " + index;
            if (element.propertyType != SerializedPropertyType.Generic)
            {
                return prefix;
            }

            var displayName = ReadSummaryProperty(element, "DisplayName")
                ?? ReadSummaryProperty(element, "PresentationId")
                ?? ReadSummaryProperty(element, "ProfileId")
                ?? ReadSummaryProperty(element, "Motion")
                ?? ReadSummaryProperty(element, "Destination");
            if (string.IsNullOrEmpty(displayName))
            {
                return prefix;
            }

            return prefix + " · " + displayName;
        }

        private static string ReadSummaryProperty(SerializedProperty parent, string childName)
        {
            var child = parent.FindPropertyRelative(childName);
            if (child == null)
            {
                return null;
            }

            switch (child.propertyType)
            {
                case SerializedPropertyType.String:
                    return string.IsNullOrWhiteSpace(child.stringValue) ? null : child.stringValue;
                case SerializedPropertyType.Enum:
                    return child.enumDisplayNames != null && child.enumValueIndex >= 0
                        && child.enumValueIndex < child.enumDisplayNames.Length
                        ? child.enumDisplayNames[child.enumValueIndex]
                        : null;
                case SerializedPropertyType.ObjectReference:
                    return child.objectReferenceValue != null ? child.objectReferenceValue.name : null;
                default:
                    return null;
            }
        }

        private static FieldMeta ResolveFieldMeta(Type ownerType, string fieldName)
        {
            if (ownerType == null || string.IsNullOrEmpty(fieldName))
            {
                return null;
            }

            var map = GetFieldMap(ownerType);
            return map.TryGetValue(fieldName, out var meta) ? meta : null;
        }

        private static Dictionary<string, FieldMeta> GetFieldMap(Type type)
        {
            if (TypeCache.TryGetValue(type, out var cached))
            {
                return cached;
            }

            var map = new Dictionary<string, FieldMeta>(StringComparer.Ordinal);
            var current = type;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            while (current != null && current != typeof(object) && current != typeof(ScriptableObject))
            {
                foreach (var field in current.GetFields(flags))
                {
                    if (map.ContainsKey(field.Name))
                    {
                        continue;
                    }

                    var labelAttr = field.GetCustomAttribute<InspectorLabelAttribute>();
                    var tooltipAttr = field.GetCustomAttribute<TooltipAttribute>();
                    var headerAttrs = field.GetCustomAttributes<HeaderAttribute>();
                    var headers = new List<string>();
                    foreach (var header in headerAttrs)
                    {
                        if (!string.IsNullOrEmpty(header.header))
                        {
                            headers.Add(header.header);
                        }
                    }

                    var elementType = ResolveCollectionElementType(field.FieldType);
                    var hasNestedLabels = elementType == null && HasAnyInspectorLabel(field.FieldType);
                    map.Add(field.Name, new FieldMeta
                    {
                        Field = field,
                        Label = labelAttr?.Label,
                        Tooltip = !string.IsNullOrEmpty(labelAttr?.Tooltip) ? labelAttr.Tooltip : tooltipAttr?.tooltip,
                        Headers = headers.Count > 0 ? headers.ToArray() : null,
                        HasNestedLabels = hasNestedLabels,
                        ElementType = elementType
                    });
                }

                current = current.BaseType;
            }

            TypeCache[type] = map;
            return map;
        }

        private static bool HasAnyInspectorLabel(Type type)
        {
            if (type == null || type.IsPrimitive || type.IsEnum || type == typeof(string)
                || typeof(UnityEngine.Object).IsAssignableFrom(type)
                || type.Namespace != null && type.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal))
            {
                return false;
            }

            if (HasAnyLabelCache.TryGetValue(type, out var cached))
            {
                return cached;
            }

            // 防止自引用类型导致递归死循环，先占位再计算。
            HasAnyLabelCache[type] = false;
            var map = GetFieldMap(type);
            var found = false;
            foreach (var meta in map.Values)
            {
                if (!string.IsNullOrEmpty(meta.Label)
                    || meta.HasNestedLabels
                    || (meta.ElementType != null && HasAnyInspectorLabel(meta.ElementType)))
                {
                    found = true;
                    break;
                }
            }

            HasAnyLabelCache[type] = found;
            return found;
        }

        private static Type ResolveCollectionElementType(Type fieldType)
        {
            if (fieldType.IsArray)
            {
                return fieldType.GetElementType();
            }

            if (fieldType.IsGenericType && fieldType.GetGenericTypeDefinition() == typeof(List<>))
            {
                return fieldType.GetGenericArguments()[0];
            }

            return null;
        }
    }

    [CustomEditor(typeof(CharacterAnimationProfile)), CanEditMultipleObjects]
    internal sealed class CharacterAnimationProfileEditor : InspectorLabelObjectEditor
    {
    }

    [CustomEditor(typeof(ExplorationVisualSettings)), CanEditMultipleObjects]
    internal sealed class ExplorationVisualSettingsEditor : InspectorLabelObjectEditor
    {
    }

    [CustomEditor(typeof(ForestClearingSettings)), CanEditMultipleObjects]
    internal sealed class ForestClearingSettingsEditor : InspectorLabelObjectEditor
    {
    }

    [CustomEditor(typeof(ActorPresentationCatalog)), CanEditMultipleObjects]
    internal sealed class ActorPresentationCatalogEditor : InspectorLabelObjectEditor
    {
    }

    [CustomEditor(typeof(BattleDemoRegion)), CanEditMultipleObjects]
    internal sealed class BattleDemoRegionEditor : InspectorLabelObjectEditor
    {
    }

    [CustomEditor(typeof(BattleDemoConfiguration)), CanEditMultipleObjects]
    internal sealed class BattleDemoConfigurationEditor : InspectorLabelObjectEditor
    {
    }
}
