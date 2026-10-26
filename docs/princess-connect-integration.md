# 公主连结 Spine 角色接入指南

## 概述

已接入用户提供的 9 名角色／形态：每人包含骨骼、图集、PMA 纹理、URP 材质、动作配置和 Prefab，并提供九宫格预览场景。本页记录资源与预览；探索和战斗通过同一套角色表现接口播放，动画核心现为 Animancer + Spine 桥接，见[动画开发指南](animancer-spine-animation.md)。

| 角色 | 素材 ID | 基础动作前缀 | 胜利 / 技能动作前缀 |
|---|---|---|---|
| 怜 | `100361` | `04` | `100301` |
| 优衣 | `100261` | `07` | `100201` |
| 蕾姆 | `109731` | `24` | `109701` |
| 拉姆 | `109831` | `24` | `109801` |
| 爱蜜莉雅 | `109931` | `23` | `109901` |
| 夏日佩可 | `107531` | `05` | `107501` |
| 夏日可可萝 | `107631` | `06` | `107601` |
| 凯露（夏日），夏日黑猫 | `107831` | `07` | `107801` |
| 凯露（新年），春黑 | `112031` | `21` | `112001` |

**爱梅斯待素材：** 现有骨骼包目录未找到该角色，尚未接入。包内 `106831 晶` 是独立条目，未将其作为爱梅斯替代。

| 项目 | 配置 |
|---|---|
| Unity | `6000.6.6f1`，URP 17.6 |
| 素材 | 本地 `公主合集 spine文件.7z`，骨骼导出版本 `3.6.39` |
| Spine 官方源码 | [EsotericSoftware/spine-runtimes，3.6 分支](https://github.com/EsotericSoftware/spine-runtimes/tree/3.6)，固定 Commit `654c20e5b0e523040b6366bbd1042510d2645134` |
| 运行库位置 | `Assets/unPack/ThirdParty/Spine36/` |
| 资源位置 | `Assets/Load/Characters/PrincessConnect/<角色名>_<素材ID>/` |
| 来源校验 | [素材清单与 SHA-256](princess-connect-assets.json) |

Spine 二进制需要对应版本运行库，不能只修改文件中的版本号升级。见[官方兼容说明](https://esotericsoftware.com/spine-unity-download#Compatibility)。本项目将 `.skel`、`.atlas` 分别改为 Unity 可识别的 `.skel.bytes`、`.atlas.txt`，文件内容保持不变。

官方运行库的许可证保存在 `Spine36/LICENSE` 及各运行库子目录，源码保留原始声明。角色素材来自用户提供的资源包；本次接入未取得或声明商业发行授权。

## 架构

```text
Assets/
├── Load/Characters/PrincessConnect/
│   ├── 怜_100361/
│   ├── 优衣_100261/
│   ├── 蕾姆_109731/、拉姆_109831/、爱蜜莉雅_109931/
│   ├── 佩可（夏日）_107531/、可可萝（夏日）_107631/
│   ├── 凯露（夏日）_107831/
│   └── 凯露（新年）_112031/
│       ├── <ID>.skel.bytes             原始骨骼二进制
│       ├── <ID>.atlas.txt / <ID>.png    原始图集与纹理
│       ├── <角色名>_Material.mat        URP PMA 材质
│       ├── <角色名>_Atlas.asset         Spine 图集绑定
│       ├── <角色名>_SkeletonData.asset  骨骼解析配置
│       ├── <角色名>_Motion.asset        语义动作映射
│       └── <角色名>.prefab             根对象 + Visual 子对象
└── unPack/
    ├── Script/Presentation/            表现程序集和 URP Shader
    ├── Editor/PrincessConnect/         资源生成与验证截图工具
    ├── Scene/PrincessConnectPreview.unity
    └── ThirdParty/Spine36/             固定版本官方运行库
```

```mermaid
flowchart LR
    Logic[探索 / 战斗表现适配] -->|语义动作与朝向| View[SpineCharacterView]
    Profile[CharacterAnimationProfile] --> View
    View --> Driver[SpineAnimancerDriver / AnimancerPlayable]
    Driver --> Renderer[Spine 采样 / 网格]
    Data[SkeletonData + Atlas + Material] --> Renderer
    Logic -->|权威位置| Root[角色根 Transform]
    Root --> Renderer
```

`ATFramework.Presentation` 依赖 Animancer、Spine 运行库和 Unity，没有引用 QF、应用状态或战斗程序集。根对象由外部逻辑定位；`SetFacing` 仅翻转骨骼，内部动作不会修改根 Transform。动画事件与播放完成都不执行伤害或 AT 结算。

## 使用预览场景

### Step 1: 打开并运行

执行菜单 `ATFramework > 美术 > 打开公主连结预览场景`，点击 Play。

就绪后 Console 输出：

```text
[ATFramework] Princess Connect preview ready.
```

场景循环展示 8 个动作，每个动作先右向、再左向，各展示 1.5 秒。行走和跑步保持原地，目的是检查素材播放与翻转。

九宫格从左到右、从上到下为：怜、优衣、蕾姆；拉姆、爱蜜莉雅、夏日佩可；夏日可可萝、夏日黑猫、春黑。三层展示台仅用于资源预览，不作为游戏地图。

预览场景位于 `unPack/Scene`，没有加入正式 Build Settings。原入口场景和应用启动方式保持可用。

### Step 2: 在自己的场景复用角色

从 `Load/Characters/PrincessConnect/<角色名>_<ID>/<角色名>.prefab` 拖入场景，例如 `蕾姆_109731/蕾姆.prefab`。调用程序集引用 `ATFramework.Presentation`；直接操作 Spine 类型时再引用 `Spine36.Unity` 和 `Spine36.CSharp`。

目录使用“角色名＋素材 ID”；Prefab、Hierarchy 和生成配置资产使用角色名。`CharacterAnimationProfile.DisplayName` 保存显示名，`CharacterId` 保留稳定素材 ID。原始骨骼、图集、纹理及骨骼内动画名保留来源编号，方便图集匹配与校验。文件迁移保留原 `.meta` 和 GUID。

角色名使用中文，资源类型后缀统一使用英文：`蕾姆.prefab`、`蕾姆_Motion.asset`、`蕾姆_SkeletonData.asset`、`蕾姆_Atlas.asset`、`蕾姆_Material.mat`。夏日黑猫显示为“凯露（夏日）”，春黑显示为“凯露（新年）”；素材 ID 保持 `107831`、`112031`。

命名迁移验证：9 项角色资源检查及 1 项覆盖九名角色全部动作的 PlayMode 检查通过。原 GUID、Prefab 内部对象 ID 与源文件校验值保留；场景仅更新角色显示名。

```csharp
using ATFramework.Presentation;

// 由自己的组件持有实例上的 SpineCharacterView。
view.Play(CharacterMotion.Run);
view.SetFacing(left: true);
view.Play(CharacterMotion.Attack);
```

`Play` 遇到缺失映射或不存在的动画会明确抛出异常，避免静默显示待机。当前一次性动作播完后保持其结束姿态；调用者负责决定下一动作。暂无防御、吟唱等业务状态优先级控制器。

### Step 3: 修改动作配置

选中 `<角色名>_Motion.asset`，修改动画名、Loop、Speed 和混合时间。角色动作映射不能通过素材 ID 拼接推断：怜基础动作前缀为 `04`，优衣为 `07`，技能又使用另一套 ID。

| 语义 | 怜 | 优衣 |
|---|---|---|
| Idle | `04_idle` | `07_idle` |
| Walk / Run | `04_walk` / `04_run` | `07_walk` / `07_run` |
| Attack | `04_attack` | `07_attack` |
| Hurt / Down | `04_damage` / `04_die` | `07_damage` / `07_die` |
| Victory | `100301_joyResult` | `100201_joyResult` |
| Skill，素材预览候选 | `100301_skill1` | `100201_skill1` |

Skill 仅用于展示骨骼自带动作，不代表已接入火球、伤害或独立特效。Idle / Walk / Run 循环，其余不循环。默认骨骼缩放 `0.004`、混合 `0.1s`，属于本次预览参数。

### Step 4: 重新生成和采集验证图

菜单 `ATFramework > 美术 > 生成公主连结角色与预览场景` 会更新上述 9 名角色的导入配置、生成资产及预览场景，保留已有资产 GUID。该命令会覆盖对这些生成内容的手工调整，定制参数应同步修改生成工具。

Play 中执行 `ATFramework > 美术 > 截取公主连结动作验证图`，工具仅在预览组件就绪后运行，采集 8 动作 × 2 朝向，共 16 张 Game View 图；遇到新增 Error 会终止。输出目录为忽略的 `work/princess-connect/visual/`，结束后角色保持右向待机；退出并重新进入 Play 可恢复自动轮播。

## 材质、脚底与运行库速查

| 项目 | 当前处理 |
|---|---|
| 透明混合 | 原始 PMA 纹理，`Blend One OneMinusSrcAlpha`，网格 PMA 顶点色 |
| URP | 源角色／独立角色预览使用 `ATFramework/Spine36 Unlit URP`，双面透明；森林场景通过实例材质替换接入官方 Spine URP 3D 受光、投影和深度，见[探索 3C 调校指南](exploration-3c.md) |
| 纹理 | 无压缩、Clamp、Bilinear、无 Mipmap、sRGB；关闭 Unity 透明扩色 |
| 脚底 | 用待机姿态的可见脚部附件确定 Visual 固定偏移；排除透明附件和 1×1 占位图块 |
| 内部位移 | 保留素材的骨骼运动，不逐帧强行归零；逻辑根与网格内部运动分开 |
| 官方运行库范围 | 导入 spine-csharp 与世界骨骼所需 Unity 核心目录；未导入旧 Editor、Examples 和可选 Modules |
| 程序集 | `Spine36.CSharp` 无 Unity 引用；通过 `InternalsVisibleTo` 允许 `Spine36.Unity` 使用官方内部优化字段 |
| Unity 6.6 兼容 | `SkeletonAnimator.AnimationClipEqualityComparer` 在新版本使用 EntityId，旧版本保留原分支 |

当前没有导入原 `.spine` 工程、散件图、MP4、全部 129 个骨骼或 15,253 张图片。完整素材包仍保留在原下载目录；后续角色应按同样流程逐个验收，特殊图集复用关系需单独配置。

## 验证

| 检查 | 覆盖 |
|---|---|
| `PrincessConnectAssetTests` | 九个角色真实骨骼与图集绑定、版本、全部语义动作、材质引用 |
| `PrincessConnectPlaybackTests` | 九角色全部动作按完整时长采样、混合、翻转、重新启用、网格有限值、逻辑根固定 |
| 原有回归 | QF、资源加载、启动生命周期与 HybridCLR 程序集边界 |
| macOS Preview Player | 独立构建角色预览场景并确认运行到预览就绪 |

命令行构建预览 Player，先关闭工程 Editor：

```sh
UNITY_EDITOR='/Users/wepie/Applications/Unity/Hub/Editor/6000.6.6f1/Unity.app/Contents/MacOS/Unity'
"$UNITY_EDITOR" -batchmode -quit -projectPath "$PWD" \
  -executeMethod ATFramework.Editor.PrincessConnectAssets.BuildPreviewPlayer \
  -logFile "$PWD/Logs/PrincessConnect-build.log"
```

输出 `Builds/PrincessConnectPreview/ATFramework.app`。测试和编译日志均在忽略的 `Logs/` 目录。

2026-10-20 本机验证：EditMode 7/7、PlayMode 4/4 通过，包含原有回归；macOS Mono 预览 Player 构建并启动到角色预览就绪，无异常。交互式 Editor 两次进入并退出 Play，最终采集 16 张 `1501×989` Game View 动作图；检查角色、透明材质、脚底、左右翻转和代表动作画面，未出现新增 Error。怜的技能仍含较大内部位移，已扩大预览取景；未来接入战斗时还需按技能处理表现位移和命中时标。

同日扩充 7 名角色后的验证：EditMode 14/14、PlayMode 4/4 通过，覆盖现有 9 名角色的全部语义动作；macOS Mono Player 构建并启动就绪，无异常。由于工程中同时接入其他开发工具，视觉验收使用排除并行工具变更的独立副本；角色资产、表现代码和预览场景与主工程一致，两次进入 Play 均就绪，并采集 16 张九宫格动作与朝向图。该验证不代表并行开发工具已经验收。

其他角色、地图、独立特效、真实探索走位、移动设备和 IL2CPP 均未在本次验证。

## 最佳实践

1. 修改骨骼数据前保留原文件与校验值，升级运行库时同步验证二进制兼容性。
2. 将逻辑根、左右翻转与内部动画位移分开管理。
3. 用战斗结果驱动动作，命中和 AT 结算留在战斗逻辑中。
4. 按角色配置语义映射，技能动作、脚底与位移需要逐个确认。
5. 将防御、吟唱、受击和死亡的优先级留给后续业务表现控制器，避免当作本次已实现功能。
