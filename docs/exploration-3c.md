# 探索 3C 调校指南

## 概述

森林预览场景现在提供单角色试走，用于调整 Character、Camera、Control 的关系。主角使用现有怜的 Spine 动作；相机参考[八方旅人Ⅱ官方场景图](https://www.jp.square-enix.com/octopathtraveler2/about/)的低斜视、角色可读性与前后景构图。下列数值是本 Demo 的试调值，不是原作内部参数。

参考资料：[开发者公开讲演（2018，初代）](https://www.docswell.com/s/EpicGamesJapan/KXPWY5-UE4_UFE2018_ACQUIRE_OCTOPATHTRAVELER)第 15 页讨论视野、房屋比例和高低差；第 45～48 页说明按地图调整的后处理与 Bokeh 景深；第 71～73 页说明略带斜角的战斗镜头、灯光及动态景深。不能据此将原作描述为“正交固定 45°”，也不能把初代实现参数直接视为Ⅱ代规格。本 Demo 已接入 URP Bokeh 景深，战斗运镜尚未实现。

## 架构

| 组件／源文件 | 职责 |
|---|---|
| `Presentation/PlanarExplorationController.cs` | Input System 键盘输入、平面方向、CharacterController 避障、地图边界、走跑与左右朝向 |
| `Presentation/ExplorationCameraRig.cs` | 固定方向透视、逻辑根跟随、死区、缓动与取景中心限制 |
| `Presentation/ExplorationVisualSettings.cs` | 镜头、景深、角色轮廓深度、雾与太阳光的统一配置 |
| `Presentation/SpineCameraBillboard.cs` | 专用表现 pivot 与相机成像面平行，保持原始比例；脚底与碰撞根独立 |
| `Presentation/SpineLitMaterialBinding.cs` | 仅替换本场景角色材质，启用官方 URP 3D 受光、轮廓投影和有序深度 |
| `Presentation/ExplorationDepthOfFieldFocus.cs` | 相机跟随完成后，以逻辑脚底的相机空间深度更新 Bokeh 焦平面 |
| `Editor/Environment/ForestEnvironmentAssets.cs` | 权威场景生成器，保存上述组件和场地布景 |

代码路径均位于 `Assets/unPack/Script` 或 `Assets/unPack` 下；场景仍是 `Assets/unPack/Scene/ForestEnvironmentPreview.unity`。角色源 Prefab 未修改，3C 组件只挂在本场景实例上。

## 试走和调参

### Step 1: 打开场景

执行 `ATFramework > 美术 > 打开原型森林预览场景`，点击 Play 并使 Game View 获得焦点。

| 输入 | 行为 |
|---|---|
| WASD | 屏幕方向映射到地面；斜向归一化 |
| Shift＋WASD | 跑步 |
| 松开按键 | 停止移动并返回待机 |
| 窗口失去焦点 | 停止读取移动，回到待机；恢复时不补算长距离位移 |

目前只有 H01 可控制。H02、E01、E02 保留为比例和遮挡参照，不包含队伍跟随、调查、遇敌或战斗流程。相机始终固定方向，不允许玩家旋转或缩放。

### Step 2: 调镜头

打开 `Assets/Load/Environments/KenneyNature/Rendering/ForestExplorationVisualSettings.asset` 调整。镜头直接读取配置；景深、材质和环境参数在执行森林生成菜单后应用。已有配置不会被生成器重新设为默认值。Main Camera 的兼容字段仅在没有绑定配置时使用，已有场景通过序列化迁移保留原值。

生成前校验有限值、参数区间和边界关系；雾结束距离须大于开始距离，远裁面须大于跟随距离。非法配置不会继续生成场景。

| 参数 | 当前默认值 | 影响 |
|---|---|---|
| 俯视角 Pitch | 22° | 降低俯视，减少角色与场景之间的俯仰落差 |
| 垂直视野 | 25° | 减弱透视下的近大远小，保留纵深 |
| 跟随距离 | 22.8 米 | 配合收窄视野，维持近似原有角色屏占比 |
| 构图偏移 | （0，0.65，1.1）米 | 领队脚底略低于画面中心，留出前方视野 |
| 死区 | X 0.65、Z 0.4 米 | 小范围移动不立即推动镜头 |
| 缓动时间 | 0.22 秒 | 超出死区后平滑追赶 |
| 取景中心限制 | X −8～8、Z −4.5～4.5 米 | 接近边缘时限制镜头继续平移 |

镜头只跟随角色逻辑根，Spine 出招时的身体偏移不会拖动相机。角色逻辑根与 CharacterController 保持竖直；`CharacterBillboardPivot` 的旋转与相机一致，缩放保持（1，1，1），原 Spine 节点的比例不改。面片上的点保持相同相机深度，避免头脚深度差引起梯形透视。不要逐角色 LookAt 相机位置，否则画面边缘会出现不同的面片转角。

旧版“世界竖直面片＋Y 轴拉伸”只能近似补偿中心高度，不能消除透视变形，现已移除。面片绕逻辑脚底旋转，脚底圈仍贴地；表现面倾斜不参与逻辑移动或碰撞。

### Step 3: 检查移动与场景

- 步行 2.5 米／秒、跑步 4 米／秒，长帧最多模拟 0.05 秒移动。
- 地面为 XZ 平面。逻辑活动范围仍限制在原 24×16 米场地，角色中心内缩到 X ±11.55、Z ±7.55 米。
- 主角 CharacterController 半径 0.35 米，关闭跨台阶；中央墙体与已有场景 Collider 阻挡移动。
- 横向移动改变左右朝向；纯纵深移动保留上一次朝向。被墙挡住且无实际位移时返回待机。
- 脚底参考圈跟随角色根移动。地面外围增加无碰撞装饰延伸与远景树，用于隐藏低斜视下可见的台面边沿，不扩大可走范围。
- 高大树木移至可走区外围与后景，保留角色活动视野；尚未实现移动过程中的自动遮挡淡出。森林调色版的线性雾距离为 35～72 米。
- 森林使用 Bokeh 景深和线性雾；原始角色 Prefab／Atlas 材质保持 Unlit，只有森林场景实例替换为受光材质。

### Step 4: 调受光和景深

资源位于 `Assets/Load/Environments/KenneyNature/Rendering`。

资产名称按职责区分：`ForestExplorationVisualSettings.asset` 是调校入口，`ForestForwardRenderer.asset` 是渲染器，`ForestDepthOfFieldProfile.asset` 是生成的 Volume Profile，`怜_100361_SceneLit.mat` 等材质包含角色显示名、稳定身份和用途。运行时节点为 `ExplorationCharacters`、`CharacterBillboardPivot`、`ForestDepthOfFieldVolume` 和 `ForestSunlight`。

| 设置 | 当前值／行为 |
|---|---|
| 角色 Shader | 官方 `Universal Render Pipeline/Spine/Sprite`，使用 3D Forward Renderer，PMA 混合、双面显示 |
| 深度 | AlphaTest 队列、ZWrite On、透明裁剪 0.05；Spine 部件间距 −0.001 米，保留顺序并避免共面深度冲突 |
| 投影 | MeshRenderer TwoSided，官方 ShadowCaster 按 alpha 裁剪 0.1；阴影来自动画轮廓，仍不是立体体积角色 |
| 相机 Renderer | `ForestForwardRenderer.asset`；PC／Mobile 管线仅追加该 Renderer，原默认索引不改 |
| Volume | `ForestDepthOfFieldProfile.asset`，Bokeh、焦距参数 200 mm、光圈 f/2、六叶片；这些是美术试调值，与相机 FOV 独立 |
| 对焦 | `dot(领队逻辑脚底 − 相机位置, 相机forward)`；运行时改 Volume 实例，保留共享 Profile |

对焦组件负责释放自己创建的运行时 Profile 和其中的克隆组件；外部分配的 Profile 仍归分配方管理。

可玩 `ATBattleDemo` 通过 `ForestScenePresentation` 复用同一布景、渲染器、Volume 和角色材质绑定，使用自己的 `BattleDemoCameraRig` 读取同一美术配置。入场回滚重建角色、失败重试、胜利恢复和更换领队时重新绑定表现及焦点，不改变战斗数值。固定面法线材质不需要 Spine 生成逐顶点法线，`addNormals` 保持关闭，避免旧运行库在动作顶点数变化时发生法线数组越界。

`Sprite Lit` 的 2D Renderer 版本不能用于当前 3D 场景。官方 Shader 采用固定面法线，支持灯光着色，但不会自动生成角色的立体法线；素材的原有手绘阴影仍然保留。深度裁剪会损失极低透明度边缘，新增半透明特效需单独评估，不能直接沿用当前身体深度材质。

官方 Shader 固定来自 `EsotericSoftware/spine-runtimes` 的提交 `e7dc1435fa4a0083ab431f1b28e083c14a1f5c68`，仅导入需要的 Shader／include，保留 Spine 3.6 运行库。包含路径已改为本地，省略依赖新版运行库的材质编辑器；来源、哈希、许可证见 `Assets/unPack/ThirdParty/SpineURPShaders`。不安装 Spriter 或其他角色动画运行库。

## 验证速查

PlayMode 测试类：`ATFramework.Tests.Exploration3CTests`。

| 验证项 | 方法 |
|---|---|
| 镜头与角色姿态 | 检查透视、俯视角、主角画面位置及逻辑根竖直 |
| 面片投影比例 | 在中心和地图边缘、左右朝向与重复刷新后，检查单位正方形投影无拉伸、梯形及倾斜 |
| 操作方向与速度 | 校验斜向归一化、实际行走／跑步距离与动画 |
| 障碍与边界 | 用真实 CharacterController 靠墙与向地图边缘移动，确认不能穿越 |
| 跟随对象 | 改变 Spine 内部位置不拖镜头；越过死区后相机缓动，方向保持固定 |
| 键盘与失焦 | Input System 注入 D／Shift＋W，经真实 Update 验证走跑、避障和失焦停步 |
| 受光与投影 | 对比点光源开关，以及只投影／关闭投影时的实际渲染像素 |
| 景深 | 对比 Bokeh 开关的像素变化，检查领队附近误差，并在地图边缘验证相机空间焦距与共享 Profile 未被修改 |

验证输出在 `work/3c`，日志在 `Logs/3C-*.log`。运行中相机离屏图不包含 Overlay UI，不等同于手动 Game View 手感验收。未进入测试的战斗与队伍行为不能据此标为已实现。

2026-10-22 批处理 PlayMode 验证：面片修正前 5 项通过，结果为 `work/3c/playmode-final.xml`；修正后 6 项通过、0 项失败，结果为 `work/3c/playmode-billboard.xml`（UTC 03:25:11 开始）。随后仅将出生点前景树移至左侧并成功重新生成／渲染场景；这次场景复测在进入测试前，被工作区新增的 `Application/Battle/IBattleSessionSystem.cs` 缺少 `ATFramework.Battle` 引用的编译错误阻断，日志为 `Logs/3C-billboard-playmode.log`。该日志对应后一次失败，XML 对应前一次通过，不能合并为当前整工程通过。

测试中的键盘输入路由设置只作用于测试并在结束时恢复，不修改生产 Input Settings。面片修正前后初始镜头对比见 `work/3c/before-billboard-after-camera.png`、`work/3c/after-billboard.png`；运行时横向／纵深移动的相机离屏图见 `work/3c/play-side.png`、`work/3c/play-depth.png`。尚未进行人工 Game View 手感验收或 Player 验证。

受光／景深接入使用独立验证工程 `framework/work/forest-lighting-validation`，复制本工程的角色、森林、表现组件、生成器、Spine 运行库、URP 配置与专用测试，排除并行开发中的战斗模块。2026-10-22 12:11（新加坡）9 项 PlayMode 通过，结果为 `work/3c/playmode-lighting.xml`，日志为 `Logs/3C-lighting-isolated-playmode.log`。点光源开关改变 11,407 个像素；只投影／关闭投影改变 14,626 个像素；Bokeh 开关改变 143,926 个像素，领队区域平均通道差为 0.002／255。生成资产已同步回主工程；这些结果证明隔离范围内的渲染与行为，不代表当前完整战斗工程验收。

最新画面为 `work/3c/after-lighting-dof.png`；同一姿态景深开关对比为 `dof-on.png`／`dof-off.png`，点光源与投影对比及统计也在 `work/3c`。所有画面均为相机离屏渲染，不是人工 Game View 截图。

同步后在主工程再次尝试执行专用测试，仍在进入测试前受战斗模块编译阻断：`BattleDemoFeedback.cs` 调用的 `BattleDemoPanel.ShowDamage`／`ClearDamageNumbers` 尚不存在，详见 `Logs/3C-lighting-main-playmode.log`。未修改这些并行开发中的战斗文件，也没有把隔离测试通过写成主工程通过。

2026-10-22 命名与参数整理：独立工程 10 项 PlayMode 通过，结果为 `work/3c/playmode-naming.xml`，日志为 `Logs/3C-naming-playmode.log`。新增检查确认镜头实际读取指定的美术配置；原有面片比例、灯光、投影、景深和移动检查继续通过。3 个脚本改名保留原 `.meta`，6 个渲染资产改名保留 GUID，序列化字段使用迁移标记。主工程被其他 Unity 实例占用，本轮未操作其 Play 状态；生成场景和资产已同步回主工程。命名与调校约定见仓库根目录 `AGENTS.md`。

提交前 CR 修复运行时景深 Profile 缺少释放路径、配置未验证边界关系的问题，并检查受光材质数量不匹配时的错误处理。独立工程 12 项 PlayMode 全部通过，覆盖新增的资源释放及非法配置回归，结果为 `work/3c/playmode-cr.xml`、日志为 `Logs/3C-cr-isolated-playmode.log`。主工程批处理因已有 Unity 实例占用而退出，见 `Logs/3C-cr-playmode.log`；本轮没有主工程 Play／Player 验收。

## 最佳实践

1. 先调角度、距离和角色比例，再评估灯光和景深；不要用模糊掩盖站位问题。
2. 通过表现 pivot 调整角色，不旋转逻辑根或放大碰撞半径补画面。
3. 试走通过后，再把控制权交接到探索／战斗状态机；当前组件不决定行动权和伤害。
