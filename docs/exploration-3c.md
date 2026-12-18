# 探索 3C 与视觉调校指南

本文说明森林预览场景与可玩 Demo 共用的探索 3C（Character、Camera、Control）机制，以及角色受光、轮廓阴影和 Bokeh 景深的调校方式。

视觉构图参考了低斜视 2.5D 透视风格，下列参数均为本项目实调试出的默认值。独立预览入口为 `ATFramework > 美术 > 打开原型森林预览场景`（场景位于 `Assets/unPack/Scene/ForestEnvironmentPreview.unity`），进入 Play 后可用 `WASD / Shift` 控制 H01 试走（其余角色仅作站位和遮挡参照，不含战斗流程）。

## 组件划分

全部组件位于 `Assets/unPack/Script/Presentation/`，仅挂在场景实例上，不改动角色源 Prefab：

| 脚本 | 职责 |
|---|---|
| `PlanarExplorationController.cs` | 读取 Input System 键盘输入、按屏幕方向投影到 XZ 平面、`CharacterController` 避障、场地边界限制与左右朝向 |
| `ExplorationCameraRig.cs` | 固定方向透视镜头、跟随逻辑根、死区、缓动与取景中心边界限制 |
| `ExplorationVisualSettings.cs` | 统一保存镜头、Bokeh 景深、角色轮廓深度、雾效与太阳光配置 |
| `SpineCameraBillboard.cs` | 让角色表现 pivot 与相机成像面保持平行，避免头脚深度差引起梯形变形 |
| `SpineLitMaterialBinding.cs` | 在场景实例上替换为官方 Spine URP 3D 受光材质，启用受光、轮廓阴影与有序深度 |
| `ExplorationDepthOfFieldFocus.cs` | 每帧相机跟随完毕后，按领队逻辑脚底的相机空间深度更新 Bokeh 对焦距离 |

可玩 Demo（`ATBattleDemo` 等）通过 `ForestScenePresentation` 和 `BattleDemoCameraRig` 复用同一套 `ExplorationVisualSettings`、渲染器、Volume 和角色受光绑定，保证探索预览与正式战斗的视觉风格一致。

## 镜头与姿态参数

调校入口资产：`Assets/Load/Environments/KenneyNature/Rendering/ForestExplorationVisualSettings.asset`（三图连通 Demo 的独立视觉资产位于 `Assets/Load/Environments/Regions/`）。

- 镜头参数运行时直接从资产读取；景深、受光材质和环境光/雾效在执行场景生成菜单后同步应用，生成器不会把已有的调校值覆盖回默认值。
- 生成前会校验所有参数合法性（例如雾效结束距离必须大于开始距离，相机远裁面必须大于跟随距离），非法配置会被直接拒绝。

| 参数 | 森林默认值 | 说明 |
|---|---|---|
| `PitchDegrees`（俯视角） | `22°` | 降低俯视感，拉近角色与地形的视觉落差 |
| `VerticalFovDegrees`（垂直 FOV） | `25°` | 收窄透视，减少近大远小同时保留纵深 |
| `DistanceMeters`（跟随距离） | `22.8 m` | 配合 25° FOV 维持合适的角色屏占比 |
| `FramingOffsetMeters`（构图偏移） | `(0, 0.65, 1.1) m` | 让领队脚底略低于画面中心，留出前方视野 |
| `DeadZoneMeters`（死区） | `X 0.65 / Z 0.4 m` | 小幅走动不立刻拽动镜头 |
| `SmoothTimeSeconds`（缓动时间） | `0.22 s` | 超出死区后的平滑追赶时间 |
| `FocusBounds`（取景中心范围） | `X -8~8 / Z -4.5~4.5 m` | 接近地图边缘时限制镜头继续外移 |

角色朝向与面片处理的两个关键原则：

1. **逻辑根与表现面分离**：相机只跟随角色逻辑根，Spine 出招时的内部骨骼位移不会晃动相机；逻辑根和 `CharacterController` 始终保持竖直。
2. **与相机成像面平行，而非逐角色 LookAt**：`CharacterBillboardPivot` 绕逻辑脚底旋转以与相机平面平行、缩放保持 `(1, 1, 1)`，避免画面边缘角色出现不同的偏转角或梯形透视变形；脚底参考圈仍然平贴地面。

## 移动与避障参数

- 步行速度 `2.5 m/s`，跑步速度 `4.0 m/s`，单帧位移步长上限 `0.05 s`；窗口失焦时立刻停止输入并回到待机，恢复时不补算长距离位移。
- 逻辑活动区为 `24 × 16 m` 平面，角色中心约束在 `X ±11.55 / Z ±7.55 m`；主角 `CharacterController` 半径 `0.35 m`，关闭自动跨台阶。
- 横向移动才切换左右朝向，纯纵深移动维持当前朝向；顶墙无实际位移时自动切回待机。
- 可走区外围的延伸地面与远景树林均为无碰撞装饰，用于遮挡低斜视视角下的场地边缘，不会扩大可走范围。当前尚未实现角色被前景树遮挡时的自动半透明淡出。

## 角色受光、投影与 Bokeh 景深

相关渲染资产位于 `Assets/Load/Environments/KenneyNature/Rendering/`：

| 项 | 配置与实现说明 |
|---|---|
| 角色 Shader | 官方 `Universal Render Pipeline/Spine/Sprite`（3D Forward Renderer、PMA 混合、双面显示），仅替换场景实例材质，不改动源 Prefab 的 Unlit 材质 |
| 深度与部件排序 | `AlphaTest` 队列、开启 `ZWrite`、裁剪阈值 `0.05`；Spine 部件 Z 间距 `-0.001 m` 保持正确层次并避免共面闪烁 |
| 轮廓投影 | `MeshRenderer` 启用双面投影，官方 `ShadowCaster` 按 alpha 裁剪 `0.1`（注意这是基于 2D 轮廓的阴影，不是立体体积） |
| 法线设置 | 采用固定面法线，保持 `addNormals` 关闭，避免 Spine 3.6 在动作顶点数变化时出现法线数组越界 |
| 相机 Renderer | 使用专用 `ForestForwardRenderer.asset`（追加在 PC/Mobile URP 管线中，不改变默认 Renderer 索引） |
| 景深 Volume | `ForestDepthOfFieldProfile.asset`：URP Bokeh，默认焦距 `200 mm`、光圈 `f/2`、6 叶片；雾效为线性雾 `35~72 m` |
| 动态对焦 | 按 `dot(领队逻辑脚底 - 相机位置, 相机前向)` 更新运行时克隆的 Volume Profile，不污染共享资产；组件销毁时自动释放克隆实例 |

官方 Spine URP 3D Shader 固定取自 `EsotericSoftware/spine-runtimes`（Commit `e7dc1435fa4a0083ab431f1b28e083c14a1f5c68`），保留在 `Assets/unPack/ThirdParty/SpineURPShaders/`，包含路径已改为本地以兼容 Spine 3.6。注意 2D Renderer 版的 Sprite Lit 不能用于本项目的 3D URP 场景；由于身体材质开启了深度裁剪，若后续新增半透明特效，需要单独评估材质，不要直接套用角色受光材质。

## 测试入口

Unity Test Runner（PlayMode）中运行 `ATFramework.Tests.Exploration3CTests`，覆盖：

- 镜头俯视角、透视与逻辑根竖直约束
- 角色面片在地图中心和边缘的单位正方形无变形投影校验
- 键盘注入下的斜向归一化移动、走跑速度、避障、边界阻挡与失焦停步
- 跟随死区与 Spine 内部位移不拖镜头校验
- 点光源开关、轮廓投影开关与 Bokeh 景深像素变化及运行时 Profile 释放校验
