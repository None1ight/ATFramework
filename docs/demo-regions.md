# 连通 Demo 地图使用指南

## 概述

可玩 Demo 由森林营地、琥珀小镇和回声遗迹组成。三张地图共用现有 Spine 队伍与 AT 战斗流程，各自拥有规则障碍、调查文本、遭遇和光照配置。小镇建筑与遗迹模型由本项目 writer 生成，植被复用已入库的 Kenney Nature Kit；当前为低多边形原型美术。

## 架构

```text
ATBattleDemo（森林营地） ←→ ATTownDemo（琥珀小镇） ←→ ATRuinsDemo（回声遗迹）
          F 在出口切图；同一 Run / Party，按区域记录调查和清敌进度

BattleDemoRegion → 平面导航 / 规则墙 / 出生点 / 出口 / 调查文案
BattleDemoRegionAssets → 布景 Prefab、区域配置和三个场景
ExplorationVisualSettings → 镜头、景深、环境光、雾和太阳光
```

## 运行与重新生成

### Step 1: 从森林开始

打开 `Assets/BasePack/Scene/ATBattleDemo.unity` 后进入 Play。也可以单独打开另外两张地图，它们会从新旅程开始。MCP 使用已打开的 ATFramework Unity 6 实例；包依赖固定在 `Packages/manifest.json` 和 `Packages/packages-lock.json`，无需把本机端口加入项目。

### Step 2: 探索并切换地图

| 操作 | 行为 |
|---|---|
| WASD / Shift | 移动 / 跑步 |
| E | 在路牌附近阅读本地图记录 |
| J | 原野先制攻击，沿用既有战斗流程 |
| F | 在出口附近前往对应地图，HUD 会显示目的地 |
| F5 | 确认后重置当前地图，并创建新 Run、清除整次旅程的地图记录 |

森林出口在东南方向 `(10, -3)`；小镇西侧 `(-10, 0)` 返回森林，东南侧 `(10, -3)` 前往遗迹；遗迹西侧返回小镇。坐标使用世界空间 X/Z，单位米。每个出口的可交互半径为 1.6 米。

切图只在可交互、未暂停、未攻击的探索阶段接纳。队伍 HP/EP、同一 Run 内的持久成长与记录随图保留；胜利后返回已清理区域，敌人保持隐藏。切图不是存档，退出 Play 后结束旅程。

### Step 3: 生成区域资产

先退出 Play 并保存所有打开的场景，再执行：

`ATFramework > Battle Demo > Build Connected Regions`

writer 只更新区域配置、布景、三个场景和 Build Settings 的地图条目，保留其他构建场景。重新生成会按代码布局覆盖 Region 的几何、出口与文本，因此调整布局应修改 writer；已有 `*ExplorationVisualSettings.asset` 与材质资产保留 Inspector 调校值。不要手改生成的 YAML。

现有 `Create Or Update Demo` / `Update Forest Scene Art Only` 会在重建森林时恢复已生成的森林区域和出口绑定；不会自动重建另外两张地图。UI 继续通过原有 UIKit 面板加载器打开同一个 `BattleDemoPanel.prefab`，本功能只修改区域标题、调查文本和出口提示。

## 配置与资源速查

| 文件或目录 | 用途 |
|---|---|
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoRegion.cs` | 区域规则与到达坐标配置 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoRegionTravel.cs` | 出口门禁与异步加载 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoJourney.cs` | 同次 Play 的 Run、Party 和地图进度交接 |
| `Assets/unPack/Editor/Battle/BattleDemoRegionAssets.cs` | 唯一区域 writer 与原创模块模型 |
| `Assets/Load/Environments/Regions/` | 配置、独立光照/景深、材质、屋顶网格和布景 Prefab |
| `Assets/BasePack/Scene/ATTownDemo.unity` | 小镇场景 |
| `Assets/BasePack/Scene/ATRuinsDemo.unity` | 遗迹场景 |

## 验证

2026-11-12 在已打开的 Unity `6000.6.6f1` 中通过：

- `BattleDemoRegionAssetTests`：3 项，校验几何、出生点、双向出口、构建场景、组件绑定和脚本完整性。
- `BattleDemoRegionTravelTests`：3 项，覆盖暂停/攻击/战斗拒绝切图，两轮完整往返，Run 身份与 HP/EP 保留、调查恢复、重置新旅程，以及新图战斗入场、遗迹胜利后清敌进度保留。
- 运行时实际 Game View 核对三图视觉与 HUD。截图与测试输出位于本机 `work/scene-expansion/`，不属于发布资产。

尚未执行独立 Player 构建、设备验收或性能测量；三张地图使用同一遭遇模板，未增加新的敌人或剧情系统。

## 最佳实践

1. 将墙体包围盒作为导航和逻辑碰撞来源；布景不另外增加不可见碰撞。
2. 保持通道平坦。当前导航共享固定角色半径，不支持真实多层地形。
3. 在修改出口后同时校验到达队伍站位，避免贴墙、队员重叠或与敌人重叠。
4. 使用 `ExplorationVisualSettings` 调镜头与氛围，避免在运行时和生成器中重复硬编码。
5. 验证 UI 时使用完整 Game View；单独 Camera.Render 可能漏掉 Overlay HUD。
