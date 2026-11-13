using System;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Actors
{
    /// <summary>
    /// 拥有独立 PreviewScene、克隆体和相机的 Prefab 预览；不向用户场景实例化对象。
    /// 切换目标和窗口关闭都释放整套资源，不调用运行时 Actor 创建路径。
    /// </summary>
    internal sealed class ActorPrefabPreview : IDisposable
    {
        // 拥有隔离预览场景、相机和渲染资源的工具。
        private PreviewRenderUtility utility;
        // 当前绑定的原始 Prefab 资产，用于识别预览切换。
        private GameObject source;
        // 仅存在于隔离预览场景的克隆，由预览工具统一清理。
        private GameObject instance;
        // 可见渲染器的世界包围盒，用于相机取景。
        private Bounds bounds;
        // 预览相机的水平和俯仰角度，单位为度。
        private Vector2 orbit = new Vector2(150, 12);
        // 在自动取景距离上的缩放倍率。
        private float zoom = 1;
        // 当前预览初始化或渲染失败的可读原因。
        private string failure = "";

        /// <summary>读取隔离克隆以验证场景所有权和清理生命周期。</summary>
        internal GameObject Instance => instance;

        /// <summary>切换真实绑定 Prefab，先释放旧预览并在隔离场景建立克隆。</summary>
        public void SetTarget(GameObject prefab)
        {
            if (source == prefab && (prefab == null || utility != null || failure.Length > 0))
            {
                return;
            }

            Dispose();
            source = prefab;
            zoom = 1;
            orbit = new Vector2(150, 12);
            if (prefab == null)
            {
                return;
            }

            try
            {
                utility = new PreviewRenderUtility();
                instance = utility.InstantiatePrefabInScene(prefab);
                instance.name = prefab.name + "（Actor 隔离预览）";
                foreach (var transform in instance.GetComponentsInChildren<Transform>(true))
                {
                    transform.gameObject.hideFlags = HideFlags.HideAndDontSave;
                }

                // 只展示静态实际 Prefab；不推进控制、声音或玩法脚本。
                foreach (var behaviour in instance.GetComponentsInChildren<Behaviour>(true))
                {
                    behaviour.enabled = false;
                }

                instance.SetActive(true);
                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                bounds = new Bounds(instance.transform.position, Vector3.one);
                var hasBounds = false;
                foreach (var renderer in renderers)
                {
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    if (!hasBounds)
                    {
                        bounds = renderer.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }

                if (!hasBounds)
                {
                    failure = "Prefab 没有可见 Renderer；请检查子物体激活状态与资源导入。";
                }

                utility.camera.fieldOfView = 30;
                utility.camera.clearFlags = CameraClearFlags.Color;
                utility.camera.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 1);
                utility.lights[0].intensity = 1.2f;
                utility.lights[0].transform.rotation = Quaternion.Euler(35, 35, 0);
                utility.lights[1].intensity = 0.6f;
                utility.ambientColor = new Color(0.4f, 0.4f, 0.4f);
            }
            catch (Exception exception)
            {
                Dispose();
                source = prefab;
                failure = "隔离预览不可用：" + exception.Message;
            }
        }

        /// <summary>按包围盒和窗口纵横比渲染隔离预览，仅在重绘事件提交渲染。</summary>
        public void Draw(Rect rectangle)
        {
            if (rectangle.width < 1 || rectangle.height < 1)
            {
                return;
            }

            if (utility == null || !string.IsNullOrEmpty(failure))
            {
                GUI.Label(rectangle, string.IsNullOrEmpty(failure) ? "选择已绑定的 Prefab 后显示隔离预览" : failure,
                    EditorStyles.wordWrappedLabel);
                return;
            }

            HandleInput(rectangle);
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            var radius = Mathf.Max(bounds.extents.magnitude, 0.05f);
            var aspect = rectangle.width / rectangle.height;
            var halfFov = utility.camera.fieldOfView * Mathf.Deg2Rad * 0.5f;
            var fitAngle = Mathf.Atan(Mathf.Tan(halfFov) * Mathf.Min(1, aspect));
            var distance = radius / Mathf.Sin(fitAngle) * zoom * 1.15f;
            var rotation = Quaternion.Euler(orbit.y, orbit.x, 0);
            utility.camera.transform.SetPositionAndRotation(bounds.center - rotation * Vector3.forward * distance,
                rotation);
            utility.camera.nearClipPlane = Mathf.Max(0.001f, distance - radius * 2);
            utility.camera.farClipPlane = distance + radius * 4 + 10;

            try
            {
                utility.BeginPreview(rectangle, GUIStyle.none);
                Texture texture;
                try
                {
                    utility.Render(true);
                }
                finally
                {
                    texture = utility.EndPreview();
                }

                GUI.DrawTexture(rectangle, texture, ScaleMode.StretchToFill, false);
            }
            catch (Exception exception)
            {
                failure = "预览渲染失败：" + exception.Message;
                GUI.Label(rectangle, failure, EditorStyles.wordWrappedLabel);
            }
        }

        /// <summary>Cleanup 负责 PreviewScene 和渲染资源；重复释放保持安全。</summary>
        public void Dispose()
        {
            if (utility != null)
            {
                utility.Cleanup();
                utility = null;
            }

            instance = null;
            source = null;
            failure = "";
        }

        /// <summary>仅在预览区域响应拖拽旋转和滚轮缩放，不改变源 Prefab。</summary>
        private void HandleInput(Rect rectangle)
        {
            var current = Event.current;
            var controlId = GUIUtility.GetControlID(FocusType.Passive, rectangle);
            if (current.type == EventType.MouseDown && current.button == 0 && rectangle.Contains(current.mousePosition))
            {
                GUIUtility.hotControl = controlId;
                current.Use();
            }

            if (current.type == EventType.MouseDrag && GUIUtility.hotControl == controlId)
            {
                orbit.x += current.delta.x * 0.5f;
                orbit.y = Mathf.Clamp(orbit.y + current.delta.y * 0.5f, -80, 80);
                current.Use();
                GUI.changed = true;
            }

            if (current.type == EventType.MouseUp && GUIUtility.hotControl == controlId)
            {
                GUIUtility.hotControl = 0;
                current.Use();
            }

            if (current.type == EventType.ScrollWheel && rectangle.Contains(current.mousePosition))
            {
                zoom = Mathf.Clamp(zoom * Mathf.Exp(current.delta.y * 0.05f), 0.5f, 5);
                current.Use();
                GUI.changed = true;
            }
        }
    }
}
