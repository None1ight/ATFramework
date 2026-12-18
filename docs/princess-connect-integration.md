# Spine 角色素材说明

项目当前已接入 9 名 Spine 2D 角色/形态（骨骼导出版本 `3.6.39`），全部配置了骨骼数据、图集、PMA 纹理、URP 材质、动作映射与 Prefab，并提供九宫格预览场景。运行期统一由 Animancer 桥接驱动，播放接口与回调说明见 [Animancer + Spine 动画指南](animancer-spine-animation.md)。

## 已接入角色清单

| 角色显示名 | 素材 ID | 目录名 | 基础动作前缀 | 技能/胜利动作前缀 |
|---|---|---|---|---|
| 怜 | `100361` | `怜_100361` | `04` | `100301` |
| 优衣 | `100261` | `优衣_100261` | `07` | `100201` |
| 蕾姆 | `109731` | `蕾姆_109731` | `24` | `109701` |
| 拉姆 | `109831` | `拉姆_109831` | `24` | `109801` |
| 爱蜜莉雅 | `109931` | `爱蜜莉雅_109931` | `23` | `109901` |
| 佩可（夏日） | `107531` | `佩可（夏日）_107531` | `05` | `107501` |
| 可可萝（夏日） | `107631` | `可可萝（夏日）_107631` | `06` | `107601` |
| 凯露（夏日） | `107831` | `凯露（夏日）_107831` | `07` | `107801` |
| 凯露（新年） | `112031` | `凯露（新年）_112031` | `21` | `112001` |

> 爱梅斯因当前素材包中未包含对应骨骼文件，暂未接入（未用其他角色替代）。素材来源校验清单见 [princess-connect-assets.json](princess-connect-assets.json)。角色素材仅用于本项目学习与框架验证，不代表已取得商业发行授权。

## 资源与目录结构

每个角色位于 `Assets/Load/Characters/PrincessConnect/<角色名>_<素材ID>/`，内部遵循统一命名规范：

```text
<角色名>_<素材ID>/
├── <ID>.skel.bytes             原始 Spine 3.6 骨骼二进制（重命名后缀供 Unity 识别，字节不变）
├── <ID>.atlas.txt              原始图集描述
├── <ID>.png                    原始 PMA 纹理
├── <角色名>_Material.mat       URP PMA Unlit 材质
├── <角色名>_Atlas.asset        Spine 图集资产
├── <角色名>_SkeletonData.asset Spine 骨骼配置资产
├── <角色名>_Motion.asset       语义动作映射（CharacterAnimationProfile）
└── <角色名>.prefab             根对象（挂 SpineCharacterView）+ Visual 子对象
```

- Spine 3.6 官方运行库位于 `Assets/unPack/ThirdParty/Spine36/`（取自 `EsotericSoftware/spine-runtimes` 3.6 分支 Commit `654c20e5b0e523040b6366bbd1042510d2645134`，仅保留 `spine-csharp` 与核心 Unity 运行库，许可证保留于同目录）。
- Spine 二进制强绑定对应版本运行库，不能通过直接改文件头版本号升级。为兼容 Unity 6.6，`SkeletonAnimator.AnimationClipEqualityComparer` 已按条件编译改用 `EntityId`。

## 预览与复用方式

### 九宫格预览场景

执行菜单 `ATFramework > 美术 > 打开公主连结预览场景`（场景位于 `Assets/unPack/Scene/PrincessConnectPreview.unity`，不加入正式 Build Settings），点击 Play，Console 输出 `[ATFramework] Princess Connect preview ready.` 后即自动循环展示全部 9 名角色的 8 个语义动作（每动作右向、左向各展示 1.5 秒）。

相关编辑器菜单：

- `ATFramework > 美术 > 生成公主连结角色与预览场景`：按生成脚本刷新全部 9 名角色的导入配置、资产与预览场景（保留资产 GUID；手工调整会被覆盖，持久化修改应同步改 `PrincessConnectAssets.cs`）。
- `ATFramework > 美术 > 截取公主连结动作验证图`：在预览场景 Play 就绪后执行，自动采集 8 动作 × 2 朝向共 16 张 Game View 截图到被忽略的 `work/princess-connect/visual/` 目录。

### 在场景中使用角色

从 `Assets/Load/Characters/PrincessConnect/<角色名>_<ID>/<角色名>.prefab` 拖入场景，在脚本中引用 `ATFramework.Presentation` 并通过 `SpineCharacterView` 控制播放：

```csharp
using ATFramework.Presentation;

view.Play(CharacterMotion.Run, restart: false);
view.SetFacing(left: true);
view.Play(CharacterMotion.Attack, restart: true);
```

- 角色动作名不能靠素材 ID 机械拼接（如怜的基础动作前缀是 `04`，技能前缀是 `100301`），必须通过 `<角色名>_Motion.asset` 显式映射。若请求的语义动作缺少映射或骨骼中找不到动画名，`Play` 会抛出异常，避免静默回退到待机。
- 根 Transform 由外部游戏逻辑定位；`SetFacing` 仅翻转骨骼，骨骼动作本身的内部位移不会改写根 Transform。

## 渲染、纹理与脚底处理细节

- **透明混合与纹理**：源素材为预乘 Alpha（PMA）纹理，材质使用 `ATFramework/Spine36 Unlit URP`（`Blend One OneMinusSrcAlpha`，双面透明）；纹理导入配置为无压缩、Clamp、Bilinear、关闭 Mipmap 与透明扩色、sRGB。森林与战斗场景中会通过 `SpineLitMaterialBinding` 在实例上替换为官方 Spine URP 3D 受光材质，不修改源 Prefab。
- **脚底对齐**：生成工具按待机姿态的可见脚部附件自动计算 `Visual` 子节点的固定偏移（排除透明附件和 1×1 占位块），默认骨骼缩放 `0.004`、动作默认混合时间 `0.1s`。

## 测试入口

Unity Test Runner 中运行：

- EditMode `PrincessConnectAssetTests`：校验全部 9 名角色的骨骼/图集绑定、版本、全部语义动作映射和材质引用。
- PlayMode `PrincessConnectPlaybackTests`：校验全部 9 名角色 8 个动作的全时段采样、混合、翻转、重启用和逻辑根固定。
- 独立预览 Player 构建入口：`ATFramework.Editor.PrincessConnectAssets.BuildPreviewPlayer`（输出到被忽略的 `Builds/PrincessConnectPreview/`）。
