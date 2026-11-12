using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>地面范围的渐变填充、双层描边与刻度；尺寸只接受调用方提供的真实规则半径。</summary>
    internal sealed class BattleDemoRangeIndicator : IDisposable
    {
        private const int CircleSegments = 192;
        private const int TickCount = 48;
        private const float OutlineWidthMetres = 0.045f;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();
        private readonly List<Color> colors = new List<Color>();
        private readonly bool targeting;
        private float radius = -1;
        private Color tint;
        public GameObject gameObject { get; }

        public BattleDemoRangeIndicator(string name, Transform parent, Material template, Color color, bool target)
        {
            targeting = target;
            tint = color;
            gameObject = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            gameObject.transform.SetParent(parent, false);
            mesh = new Mesh
            {
                name = name + "_FeatheredMesh"
            };
            gameObject.GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(template)
            {
                name = name + "_Transparent",
                color = Color.white
            };
            material.SetFloat("_Surface", 1);
            material.SetFloat("_ZWrite", 0);
            material.SetFloat("_Cull", 0);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent + 5;
            var renderer = gameObject.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        public void SetCircle(Vector3 center, float value)
        {
            gameObject.transform.localPosition = center;
            value = Mathf.Max(0, value);
            if (Mathf.Approximately(radius, value))
            {
                return;
            }

            radius = value;
            Rebuild();
        }

        public void SetColor(Color value)
        {
            if (tint == value)
            {
                return;
            }

            tint = value;
            if (radius >= 0)
            {
                Rebuild();
            }
        }

        private void Rebuild()
        {
            vertices.Clear();
            triangles.Clear();
            colors.Clear();
            var width = Mathf.Min(OutlineWidthMetres, radius * 0.12f);
            AddBand(0, 0.02f, radius * 0.72f, targeting ? 0.055f : 0.018f);
            AddBand(radius * 0.72f, targeting ? 0.055f : 0.018f,
                Mathf.Max(radius * 0.72f, radius - width * 4), targeting ? 0.14f : 0.065f);
            AddBand(Mathf.Max(0, radius - width * 4), targeting ? 0.14f : 0.065f, radius - width * 2, 0.04f);
            AddBand(radius - width * 2, 0.04f, radius - width, 0.85f);
            AddBand(radius - width, 0.85f, radius, 0.2f);
            AddBand(radius, 0.2f, radius + width, 0);
            AddBand(Mathf.Max(0, radius - width * 6), 0, Mathf.Max(0, radius - width * 5), 0.25f);
            AddBand(Mathf.Max(0, radius - width * 5), 0.25f, Mathf.Max(0, radius - width * 4.5f), 0);
            for (var index = 0; index < TickCount; index++)
            {
                var major = index % 12 == 0;
                var angle = index * Mathf.PI * 2 / TickCount;
                AddArc(radius + width * 2, radius + width * (major ? 6 : 3.4f),
                    angle - (major ? 0.018f : 0.006f), angle + (major ? 0.018f : 0.006f),
                    major ? 0.85f : 0.38f);
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetColors(colors);
            mesh.RecalculateBounds();
        }

        private void AddBand(float innerRadius, float innerAlpha, float outerRadius, float outerAlpha)
        {
            for (var segment = 0; segment < CircleSegments; segment++)
            {
                var startAngle = segment * Mathf.PI * 2 / CircleSegments;
                var endAngle = (segment + 1) * Mathf.PI * 2 / CircleSegments;
                AddQuad(innerRadius, outerRadius, startAngle, endAngle, innerAlpha, outerAlpha);
            }
        }

        private void AddArc(float innerRadius, float outerRadius, float startAngle, float endAngle, float alpha)
        {
            AddQuad(innerRadius, outerRadius, startAngle, endAngle, alpha, alpha);
        }

        private void AddQuad(float innerRadius, float outerRadius, float startAngle, float endAngle,
            float innerAlpha, float outerAlpha)
        {
            var first = vertices.Count;
            vertices.Add(Point(innerRadius, startAngle));
            vertices.Add(Point(outerRadius, startAngle));
            vertices.Add(Point(outerRadius, endAngle));
            vertices.Add(Point(innerRadius, endAngle));
            colors.Add(new Color(tint.r, tint.g, tint.b, innerAlpha * tint.a));
            colors.Add(new Color(tint.r, tint.g, tint.b, outerAlpha * tint.a));
            colors.Add(new Color(tint.r, tint.g, tint.b, outerAlpha * tint.a));
            colors.Add(new Color(tint.r, tint.g, tint.b, innerAlpha * tint.a));
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }

        private static Vector3 Point(float distance, float angle)
        {
            return new Vector3(Mathf.Cos(angle) * distance, 0, Mathf.Sin(angle) * distance);
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(gameObject);
            UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(material);
        }
    }
}
