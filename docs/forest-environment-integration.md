# 原型森林素材接入指南

## 概述

练习 Demo 使用 Kenney **Nature Kit 2.1** 的 18 个模型，来源为作者官网免登录下载，包内许可为 CC0。原先推荐的 RPG Tiny Fantasy Forest PBR 尚未取得，本次使用的是替代素材。低多边形森林用于验证场地布局与 Spine 角色比例，不代表最终八方旅人风格已确定。

可玩战斗 Demo 的森林、小镇、遗迹连通入口见 [连通 Demo 地图使用指南](demo-regions.md)；本文的独立森林预览仍用于素材和 3C 调校。

## 架构

| 内容 | 位置 | 用途 |
|---|---|---|
| 模型、颜色表、URP 材质、Prefab、许可 | `Assets/Load/Environments/KenneyNature` | 原型环境发布资源 |
| 生成与校验工具 | `Assets/unPack/Editor/Environment` | Editor 独立程序集 |
| 独立预览场景 | `Assets/unPack/Scene/ForestEnvironmentPreview.unity` | 地面、障碍、树木和四名 Spine 角色比例参考 |
| 共用森林空地 | `Assets/Load/Environments/KenneyNature/ForestClearing` | 两个 Demo 的派生配色、平滑道路、后景缓坡与无碰撞布景 |
| 来源与 SHA-256 清单 | `docs/forest-environment-assets.json` | 追溯模型原文件 |
| 原始下载包与验证输出 | `work/forest-environment` | 本机审查文件，不入库 |

## 查看和重新生成

### Step 1: 打开预览

使用工程当前的 Unity `6000.6.6f1`／URP，执行菜单：

`ATFramework > 美术 > 打开原型森林预览场景`

场景保留 24×16 米平坦地面，中央障碍在 X＝0～1、Z＝−2～2，两侧可以绕行；外围为树木、营地和岩石。调查路牌位于（−8，−4），四名角色用于观察显示比例和左右朝向。角色圆形脚底标记仅为参考，不承担碰撞。

2026-10-22 起，按 Play 可用 WASD／Shift 控制 H01 试走，镜头平滑跟随；其余角色为显示参照，见 [探索 3C 调校指南](exploration-3c.md)。场景尚未添加遇敌、调查、队伍跟随、AT 战斗或 NavMesh 行为；路牌和站位标记都是后续接入用的场景对象。SampleScene 启动入口和 Build Settings 不变。

### Step 2: 重新生成资源

退出 Play，执行：

`ATFramework > 美术 > 生成原型森林资源与预览场景`

工具重新生成本模块的材质、Prefab 和预览场景；手工调整预览场景前先另存副本。重复生成复用已有资产 GUID，不修改官方 FBX 文件和已有角色 Prefab。角色通过 `CharacterAnimationProfile.CharacterId` 查找唯一 Prefab，支持中文目录和显示名调整。交互式调用会先询问是否保存当前场景修改。

两个场景的布景共用 `ForestClearingScenery.prefab`。调整 `ForestClearing/ForestClearingSettings.asset` 的林地配色、道路节点／宽度、林带间距与高度后，先生成森林预览，再执行 `ATFramework > Battle > Update Forest Scene Art Only` 更新可玩场景。后一个菜单保留玩法配置与界面 Prefab，不重建按钮和绑定。

### Step 3: 查看结构与相机预览校验

命令行入口：`ATFramework.Editor.Environment.ForestEnvironmentAssets.BuildAndCapture`。

它生成资源，检查 18 个模型 Prefab 的材质、Shader 和依赖范围，检查四名角色与中央障碍，并输出相机离屏预览。输出位置：

```text
work/forest-environment/validation.txt
work/forest-environment/forest-camera-preview.png
Logs/KenneyNature-integration.log
```

命令行调用不能与同一工程的其他 Editor 同时运行。离屏预览是指定相机的编辑器渲染，不是 Game View，也不证明玩法、运行时导航或 Player 性能通过。

## 模型与碰撞速查

| 分类 | 本次导入 | 碰撞处理 |
|---|---|---|
| 地面 | 草地、直路、十字路共 3 个模型 | 平面模型不附带 Collider；预览统一地面由单独 BoxCollider 承担 |
| 树木 | 橡树、圆形松树、默认树共 3 个模型 | 树干使用简化 BoxCollider，树冠不阻挡移动 |
| 岩石 | 大石 A／B、小石、高石、立石共 5 个模型 | 简化包围盒，摆放到真实关卡时需核对通道宽度 |
| 道具 | 路牌、树桩、倒木、灌木、草、花、帐篷共 7 个模型 | 草花不阻挡，其他为原型包围盒 |
| 中央障碍 | 使用大石外观组合 | 使用 1×1.3×4 米统一 BoxCollider，关闭子石头 Collider，避免外观间隙改变预定阻挡 |

美术根位置统一为脚底中心，FBX 网格不改写。官方 OBJ 配套 MTL 中的 `Kd` 色值转换为共享 URP Lit 材质；所有地面、树、石头保留原有材质分区。使用树木模型时不要把整个树冠变成导航障碍。

`LayoutMarkers_TransformsOnly` 中的出生、交战边界、展开候选点仅为 Transform 标记，没有与战斗规则绑定。外围装饰不自动等同于游戏边界。

3C 调校后增加无碰撞远景地面与树木，隐藏低斜视下可见的场地边沿；可走范围仍由试走控制器限制为原 24×16 米区域。主角脚底标记现在随逻辑根移动。

2026-10-23 起，两个 Demo 使用独立的自然林地派生材质，源色表和模型 Prefab 保持原样。上表的碰撞说明针对源模型 Prefab；`ForestClearing` 布景及派生岩石／路牌 Prefab 不含碰撞体。路面、坡地、营地、灌木和远景树林均是装饰，不扩大地图，也不参与射线或导航。森林预览的中央障碍仍为 1×1.3×4 米；可玩 Demo 按其 1×2×4 米规则墙生成等高岩石外观，逻辑墙和地面碰撞保持独立。

森林相机使用独立 Forward Renderer、URP Bokeh Volume 和逻辑根深度对焦；四名场景角色使用官方 Spine URP 3D 材质接收灯光、投射轮廓阴影并写入深度。`Rendering` 目录保存这些生成资产，PC／Mobile 管线仅追加 Renderer，不更换默认 Renderer，原始角色 Prefab 和图集不改。参数与验证口径见[探索 3C 调校指南](exploration-3c.md)。

## 来源与许可

- [作者 Nature Kit 页面](https://kenney.nl/assets/nature-kit)
- 来源文件：`kenney_nature-kit.zip`，包内 `License.txt` 标记 Nature Kit 2.1。
- 原包 SHA-256：`fa7974a0d342bfe63c38664ba9f8ec1a4aab8ea25f099bdc56870e33588c4d9d`。
- 原包有 329 个 FBX，本次按 Demo 需要选入 18 个；未导入重复格式、等角截图或完整素材库。
- 许可原文保存在资源目录，允许个人、教育和商业项目使用；本次未从第三方镜像取得 Unity 商店素材。

## 验证记录

2026-10-23 场景优化：在 `framework/work/demo-scene-polish` 的独立工程快照中重新生成两个场景，40 项 PlayMode 与 31 项 EditMode 通过。覆盖探索／入场／战斗／恢复、原有 3C 测试、生成场景无缺失脚本、布景无 Collider、中央岩石等高及所有角色受光绑定。原主工程的 UI 与输入逻辑有并行修改，本次同步只包含美术生成资产，没有覆盖其面板 Prefab、玩法配置或全局渲染设置。

证据为 `work/scene-polish/playmode-results.xml`、`editmode-results.xml`；前后对比为 `before-exploration.png`／`after-exploration.png` 与 `before-battle.png`／`after-battle.png`；森林预览为 `after-forest-preview.png`。截图均为离屏相机渲染，不包含 Overlay HUD，不代表主工程人工 Game View、Player 或性能验收。

提交前 CR 已补齐非法配色和相邻重复道路节点校验、重复角色材质绑定的幂等处理，以及资产 writer 在写入前保存／取消未保存场景的保护。新增回归后独立工程 41 项 PlayMode、31 项 EditMode 通过，结果为 `work/scene-polish/cr-playmode-results.xml`、`cr-editmode-results.xml`。提交只包含美术模块，工作区并行的目标切换、键位、按钮文案和全局工程设置不在本次范围内。

2026-10-20：使用 Unity `6000.6.6f1`／URP 完成以下验证：

- 18 个 FBX 与官方包逐字节一致，14 项源颜色已抽取；所有资源和元文件 GUID 已生成。
- C# 编译和 18 个 Prefab 材质／Shader／依赖范围检查通过。
- 独立场景生成成功，包含四名已有 Spine 角色与 1×1.3×4 米中央障碍 Collider。
- 1440×900 相机离屏渲染成功，人工查看模型颜色、角色、脚底标记、树木和障碍同框；保留原包的青绿色调，未进行最终美术调色。
- 未执行该场景的 PlayMode、Player、导航、遇敌或 AT 测试；相机渲染结果不能据此标为玩法通过。

## 最佳实践

1. 先在此场景核对角色尺寸、地面选点与遮挡，再接入探索和战斗系统。
2. 使用规则碰撞表达阻挡，模型只负责外观；不要让树冠或装饰小石意外封路。
3. 保留平坦主地面；山坡、桥梁和真实高度差不属于当前 Demo 范围。
4. 更换最终美术时保留场地尺寸与逻辑脚底，重新核对碰撞和路径，不用景深掩盖错误。
