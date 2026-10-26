# Animancer + Spine 动画开发指南

## 概述

角色通过 `SpineCharacterView` 请求语义动作，Animancer 7.3 管理真实 PlayableGraph 的状态、时间、倍率、淡变和事件；Spine 3.6 采样原始骨骼时间线并生成网格。探索、战斗和角色预览统一使用这条链路。

参考捣蛋鹅的“代码请求动作 → Animancer 状态 → 播放回调”方式。保留现有九名 Spine 角色、Prefab GUID、语义映射和材质；没有复制鹅的 MotionKit、HSM、IK 或 Avatar 配置。

## 架构

```mermaid
flowchart LR
    Gameplay[探索 / 战斗表现] --> View[SpineCharacterView]
    Profile[CharacterAnimationProfile] --> Driver[SpineAnimancerDriver]
    View --> Driver
    Driver --> Graph[AnimancerPlayable / SpineAnimancerState]
    Graph -->|时间与权重| Sampling[Spine.Animation.Apply]
    Sampling --> Mesh[SkeletonAnimation.LateUpdate 网格]
    Graph -->|完成 / 视觉提示| Handle[单次播放句柄]
```

`ATFramework.Presentation` 引用 Animancer 与 Spine，不引用战斗核心。每个角色独占一个手动求值图，运行时复用或添加一个无 Controller、无 Root Motion 的 Animator 作为图输出目标。原 `SkeletonAnimation` 组件被禁用，旧 `AnimationState` 清空，不再拥有播放时钟。

> Animancer 官方没有现成的 Spine 集成。本项目用自定义 `AnimancerState` 承载图时间，再采样 Spine；这不是将 Spine 自动转换成 Unity AnimationClip。参见[官方说明](https://kybernetik.com.au/animancer/docs/samples/integration/spine/)。

## 使用动作播放

### Step 1: 请求动作并选择是否重播

```csharp
// 文件：Assets/unPack/Script/Presentation/SpineCharacterView.cs
using ATFramework.Presentation;

// 输入持续为移动时不反复归零；攻击指令可显式从头开始。
view.Play(CharacterMotion.Walk, restart: false);
var playback = view.Play(CharacterMotion.Attack, restart: true);
playback.Finished += finished =>
{
    if (finished.Status == CharacterAnimationPlaybackStatus.Completed)
        view.Play(CharacterMotion.Idle, restart: false);
};
view.SetFacing(left: true);
```

单参数 `Play(motion)` 为兼容原接口，始终重播。非循环动作完成后保持末帧，由调用方选择后续动作；循环动作只在打断或取消时结束。不要在受击等短动作的更新循环中反复使用 `restart: true`。

### Step 2: 配置映射和视觉时标

在角色 `_Motion.asset` 中配置以下字段：

| 字段 | 单位与作用 |
|---|---|
| Motion / Animation | 语义动作与原始 Spine 动画名 |
| Loop | 是否循环，通常 Idle / Walk / Run 为真 |
| Speed | 动作倍率，有限正数 |
| MixDuration | 新动作淡变秒数，有限非负数 |
| VisualImpactNormalizedTime | 原动作归一化时标；`-1` 不发提示，`0..1` 发视觉提示 |

初始化校验重复语义与参数范围；播放时校验选中动作是否存在及其时长，保留 `BattleDemoActor` 对缺失动作的显式降级策略。配置应在初始化前准备；运行时换角色或配置，使用 `Configure(profile, renderer)` 释放旧图和旧代句柄。已有状态会缓存动画与循环方式，直接改共享资产不能替代重配。

`Driver.VisualImpact` 和 `Driver.AnimationEvent` 分别转发 Animancer 视觉提示和原 Spine EventTimeline 事件。它们仅供声音、特效等表现使用；淡出旧动作不再发事件，回调重入播放后停止发送旧代剩余 Spine 事件。

> 当前九名角色未补录新的命中时标。Demo 的攻击、受击、吟唱阶段仍使用现有表现策略时长；动画完成或视觉事件不决定伤害、死亡、AT、行动完成或胜负。

### Step 3: 暂停、倍率和生命周期

```csharp
// 文件：Assets/unPack/Script/Presentation/SpineCharacterView.cs
view.PlaybackSpeed = 0.5f;
view.SetPaused(true);
view.SetPaused(false);
```

自动推进使用非缩放帧时间，每帧上限 `MaximumAnimationStepSeconds = 0.05s`，避免卡顿后单帧大幅跳动。倍率同时作用于图时间、淡变和骨骼附件时间；暂停不会改变倍率。停用 GameObject 会停止 View 的更新，重新启用继续播放；销毁角色销毁图并取消当前句柄。

截图或离线采样使用 `AdvanceAnimation(seconds)`。不要同时手动推进和让自动 Update 在同一帧推进；确定性采样时先关闭 View 的自动更新。`Animation` 属性保留给材质、网格和数据访问，不再通过它的 `timeScale`、`AnimationState.SetAnimation` 或 `Update` 控制播放。

## 接口速查

| 接口 | 用途 |
|---|---|
| `Play(motion, restart)` | 返回本次播放句柄；不重播同动作时复用句柄 |
| `CurrentAnimationName` / `CurrentAnimationDurationSeconds` | 原动画名与原始秒数，时长不含倍率和淡变 |
| `Driver.CurrentState` / `Driver.Graph` | 调试真实 Animancer 时间、速度和权重；不要并行改图的层结构 |
| `PlaybackSpeed` / `SetPaused` | 全图倍率与暂停 |
| `AdvanceAnimation` | 手动采样并更新网格 |
| `Finished` | 一次性终态：Completed / Interrupted / Cancelled |
| `VisualImpact` / `AnimationEvent` | 视觉通知，不是战斗结算入口 |

## 支持范围与来源

| 项目 | 范围 |
|---|---|
| 角色播放 | 单层全身语义状态与淡变；Spine 3.6 原始骨骼时间线 |
| 混合 | 按 Animancer 权重归一采样，离散附件和绘制顺序由后采样状态覆盖 |
| 不支持 | Goose 的 AvatarMask / IK、Spine 多轨叠加、Unity Clip 和 Spine 状态互混、原 SkeletonAnimation 更新回调链 |
| 插件来源 | 本机捣蛋鹅工程 `Assets/Plugins/Animancer`，7.3.0 源码，保留原许可证 |
| 本地位置 | `Assets/unPack/ThirdParty/Animancer`，来源散列与兼容差异见 `source-manifest.json` |
| Unity 6.6 适配 | `AnimatePhysics` 改为 `Fixed`；Editor 对象序列化改用 EntityId；移除无法解析的来源程序集 GUID 引用；不导入闲置 Lite DLL；`.gitattributes` 保留插件原始字节，避免换行转换破坏散列 |

升级 Unity 或 Animancer 后重跑桥接契约、九角色动作、战斗回归和 Player 构建。当前桥接针对本项目素材，不宣称与 Spine 官方多轨 AnimationState 的混合规则逐项等价。

## 验证

`SpineAnimancerTests` 检查真实图时钟、骨骼参考姿态、倍率、暂停、淡变权重、单次终态、视觉时标、跨圈 Spine 事件、重入、重配、非法参数和销毁清理。`PrincessConnectPlaybackTests` 覆盖九角色八动作全时段采样及网格有限值。

2026-10-26 在 Unity `6000.6.6f1` 的隔离副本验证，接入相关源码、插件、测试与主工程逐文件一致。副本去除开发期 Hot Reload 依赖，主工程开发工具配置未改。

| 检查 | 结果 |
|---|---|
| CR 后全量 PlayMode | 81/81 通过，包含九角色全部动作、探索、战斗、桥接与新增边界回归 |
| CR 后全量 EditMode | 108/108 通过 |
| 接入阶段定向回归 | 18/18 通过，桥接契约与战斗播放，补查缺失可选动作不阻断待机 |
| macOS Mono Development Player | 最终构建 `Build Finished, Result: Success` |
| 正常图形窗口 Player 烟测 | PASS，普通／先制、胜利恢复、失败重试、原始快照恢复 |
| 离屏画面 | 探索／战斗角色网格、朝向与材质检查；不是人工动作衔接验收 |

产物位于 `/Users/wepie/Documents/ChatGPT/framework/work/`：`animancer-cr-playmode.xml`、`animancer-cr-editmode.xml`、`animancer-cr-repro.xml`、`animancer-cr-player-smoke/result.txt`。隔离工程为其下 `animancer-spine-integration`，构建日志在该副本 `Logs/animancer-cr-player-build.log`。

接入阶段首次以 Player batchmode 运行时，屏幕截图失败导致烟测 FAIL；随后改为正常图形窗口运行，结果 PASS。CR 修正后的构建与正常图形窗口烟测也已重新验证通过。没有把该失败轮计作成功。移动设备、IL2CPP、性能压测与逐动作人工混合验收未覆盖。

### 本次 CR 修正

- 手动推进中，视觉回调可同步重配角色；新增用例先复现 `AdvanceAnimation` 空引用，再以回调后的当前播放器更新网格。
- 在修改图时间和骨骼附件时间前检查步长与倍率的乘积，拒绝两个有限参数相乘产生的无穷值。
- 为 Animancer 添加与 Spine 一致的原始字节保留规则；核对暂存区 172 个插件文件散列，避免 `core.autocrlf=input` 改写换行。

自有差异通过空白检查；第三方原有空白格式保留，并与来源逐项核对，未通过重排源码消除来源差异。

## 最佳实践

1. 通过语义动作请求播放，让表现适配处理动作选择和优先级。
2. 保持一个角色只有一个时钟，禁止原 Spine AnimationState 与 Animancer 同时推进。
3. 只用动画事件触发表现，保留战斗核心的事实来源和代际门禁。
4. 使用独立配置重配角色，避免在运行时修改共享角色资产。
5. 对新角色的附件切换、变形、绘制顺序和长技能逐一验收。
