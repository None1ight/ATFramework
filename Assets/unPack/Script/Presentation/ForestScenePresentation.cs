using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace ATFramework.Presentation
{
    /// <summary>将森林美术绑定到场景逻辑对象，不添加碰撞、导航或战斗规则。</summary>
    public sealed class ForestScenePresentation : MonoBehaviour
    {
        public GameObject SceneryPrefab;
        public GameObject RockPrefab;
        public GameObject InvestigationSignPrefab;
        public ExplorationVisualSettings VisualSettings;
        public Volume DepthOfFieldVolume;
        public Material[] CharacterLitMaterials;
        public bool AuthoredObstacleVisuals;
        private const float ObstacleSegmentLengthMeters = 1;
        private const float ObstacleWidthCoverage = 0.98f;
        private const float ObstacleDepthCoverage = 0.98f;
        private const float InvestigationAnchorHeightMeters = 0.45f;
        private const float SignHeightMeters = 1.2f;

        public void CreateScenery(Transform parent)
        {
            if (!SceneryPrefab) throw new InvalidOperationException("森林布景 Prefab 缺失，请重新生成 Demo。");
            Instantiate(SceneryPrefab, parent, false).name = "ForestClearingScenery";
        }

        public void DressObstacle(GameObject logicalVisual)
        {
            var renderer = logicalVisual.GetComponent<Renderer>();
            var bounds = renderer.bounds;
            renderer.enabled = false;
            if (AuthoredObstacleVisuals)
            {
                return;
            }

            var segments = Mathf.Max(1, Mathf.CeilToInt(bounds.size.z / ObstacleSegmentLengthMeters));
            var segmentDepth = bounds.size.z / segments;
            for (var index = 0; index < segments; index++)
            {
                var rock = Instantiate(RockPrefab, logicalVisual.transform.parent, false);
                rock.name = "CentralRockBarrierSegment";
                var source = BoundsOf(rock);
                rock.transform.localScale = Vector3.Scale(rock.transform.localScale, new Vector3(bounds.size.x * ObstacleWidthCoverage / source.size.x,
                    bounds.size.y / source.size.y, segmentDepth * ObstacleDepthCoverage / source.size.z));
                rock.transform.position = new Vector3(bounds.center.x, bounds.min.y, bounds.min.z + (index + 0.5f) * segmentDepth);
            }
        }

        public void DressInvestigation(GameObject anchor)
        {
            anchor.GetComponent<Renderer>().enabled = false;
            var sign = Instantiate(InvestigationSignPrefab, anchor.transform, false);
            sign.name = "InvestigationTrailSign";
            var bounds = BoundsOf(sign);
            sign.transform.localScale *= SignHeightMeters / bounds.size.y;
            sign.transform.localPosition = Vector3.down * InvestigationAnchorHeightMeters;
        }

        public void BindCharacter(SpineCharacterView view)
        {
            view.Animation.Initialize(false);
            view.Animation.addNormals = false;
            view.Animation.LateUpdate();
            // 始终从原图集取材质；Renderer 在上次绑定后已经指向受光材质。
            var atlasMaterials = view.Animation.skeletonDataAsset.atlasAssets.SelectMany(atlas => atlas.materials).Distinct().ToArray();
            var litMaterials = atlasMaterials.Select(atlas => CharacterLitMaterials.FirstOrDefault(
                material => material && material.mainTexture == atlas.mainTexture)).ToArray();
            if (litMaterials.Any(material => !material))
                throw new InvalidOperationException(view.Profile.DisplayName + " 缺少森林受光材质。");
            var binding = view.GetComponent<SpineLitMaterialBinding>();
            if (!binding) binding = view.gameObject.AddComponent<SpineLitMaterialBinding>();
            binding.Configure(view.Animation, atlasMaterials, litMaterials, VisualSettings);
            view.Animation.LateUpdate();
        }

        public void FollowFocus(Camera camera, Transform target)
        {
            var focus = camera.GetComponent<ExplorationDepthOfFieldFocus>();
            if (!focus) focus = camera.gameObject.AddComponent<ExplorationDepthOfFieldFocus>();
            focus.Configure(camera, target, DepthOfFieldVolume);
        }

        private static Bounds BoundsOf(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) throw new InvalidOperationException(root.name + " 无模型 Renderer。");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }
    }
}
