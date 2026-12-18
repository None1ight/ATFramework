# 原型森林素材说明

原型场地使用 CC0 许可的 **Kenney Nature Kit 2.1** 中的 18 个低多边形模型，用于验证 24×16 米场地布局、碰撞规则和 Spine 角色比例。

- 想看可玩的森林/小镇/遗迹三图连通 Demo，请看 [连通 Demo 与地图说明](demo-regions.md)。
- 想调森林的镜头、角色受光、投影与景深，请看 [探索 3C 与视觉调校指南](exploration-3c.md)。

## 目录与文件归属

| 内容 | 路径 |
|---|---|
| 原始模型、色表、URP 材质、Prefab 与 CC0 许可 | `Assets/Load/Environments/KenneyNature/` |
| 共用森林空地布景（派生林地配色、道路、缓坡与无碰撞植被） | `Assets/Load/Environments/KenneyNature/ForestClearing/` |
| 森林 3C 渲染配置、Forward Renderer 与受光材质 | `Assets/Load/Environments/KenneyNature/Rendering/` |
| 编辑器导入与场景生成器 | `Assets/unPack/Editor/Environment/` |
| 独立原型预览场景 | `Assets/unPack/Scene/ForestEnvironmentPreview.unity` |
| 模型原文件来源与 SHA-256 校验清单 | [forest-environment-assets.json](forest-environment-assets.json) |

## 常用编辑器菜单

退出 Play 后按需执行：

| 菜单路径 | 说明 |
|---|---|
| `ATFramework > 美术 > 打开原型森林预览场景` | 打开独立预览场景，Play 下可控制 H01 试走并查看 4 名角色比例与中央障碍 |
| `ATFramework > 美术 > 生成原型森林资源与预览场景` | 重建模型材质、Prefab、共用空地布景及预览场景（保留已有资产 GUID，不改动原始 FBX 和角色源 Prefab） |
| `ATFramework > Battle > Update Forest Scene Art Only` | 修改 `ForestClearing/ForestClearingSettings.asset` 并重新生成森林预览后，用此菜单把新布景和材质同步到可玩战斗 Demo，同时保留玩法配置和 UI Prefab |

命令行批量生成与结构校验入口为 `ATFramework.Editor.Environment.ForestEnvironmentAssets.BuildAndCapture`（运行时需先关闭占用本工程的 Unity Editor）。

## 模型分类与碰撞原则

核心原则是**“逻辑阻挡用规则碰撞体，美术模型只负责外观”**，防止树冠、花草或石缝意外卡死角色与导航：

| 分类 | 导入数量 | 碰撞处理 |
|---|---|---|
| 地面（草地、直路、十字路） | 3 | 模型本身不带 Collider；统一由平坦的规则地面 BoxCollider 承担 |
| 树木（橡树、圆形松树、默认树） | 3 | 仅树干放简化 BoxCollider，树冠不阻挡移动和导航 |
| 岩石（大石 A/B、小石、高石、立石） | 5 | 简化包围盒，摆放到关卡时需核对通道宽度 |
| 道具（路牌、树桩、倒木、灌木、草、花、帐篷） | 7 | 草和花无碰撞，其余为简化包围盒 |
| 中央障碍 | 大石组合 | 关闭子岩石碰撞，改用统一的 `1 × 1.3 × 4 m` BoxCollider（可玩 Demo 按其 `1 × 2 × 4 m` 规则墙生成等高外观，逻辑墙体保持独立） |

- 模型根位置统一在脚底中心，FBX 原始网格不修改；由配套 MTL 色值生成共享 URP Lit 材质。
- 独立森林预览与可玩 Demo 共用 `ForestClearingScenery.prefab`；该布景内的路面、远景缓坡、营地、灌木和外围树林均**不含碰撞体**，不扩大可走范围，也不参与导航或射线检测。
- 预览场景里的 `LayoutMarkers_TransformsOnly` 仅作视觉与站位参考，未绑定战斗逻辑。

## 素材来源与许可

- 来源：[Kenney Nature Kit](https://kenney.nl/assets/nature-kit)（`kenney_nature-kit.zip`，Nature Kit 2.1，原包 SHA-256：`fa7974a0d342bfe63c38664ba9f8ec1a4aab8ea25f099bdc56870e33588c4d9d`）。
- 仅从原包 329 个 FBX 中挑选了当前 Demo 所需的 18 个，未导入全量素材库。
- CC0 许可原文保存在 `Assets/Load/Environments/KenneyNature/` 目录内，允许个人、教育和商业使用。
