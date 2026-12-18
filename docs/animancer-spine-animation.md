# Animancer + Spine 动画指南

项目使用 **Animancer 7.3.0** 驱动 **Spine 3.6** 骨骼动画：业务代码通过 `SpineCharacterView` 请求语义动作（如 `Walk`、`Attack`），Animancer 的 `PlayableGraph` 统一管理时间、倍率、淡变权重与回调，再由自定义桥接层调用 Spine 采样并生成网格。探索、战斗和角色预览场景全部走同一套链路。

> Animancer 官方不自带 Spine 集成，也不把 Spine 自动转换成 Unity `AnimationClip`。本项目是通过自定义 `SpineAnimancerState` 承载 PlayableGraph 时钟，再驱动 `Spine.Animation.Apply` 完成采样。

## 调用链与隔离边界

```mermaid
flowchart LR
    Gameplay["探索 / 战斗表现适配"] --> View["SpineCharacterView"]
    Profile["CharacterAnimationProfile"] --> Driver["SpineAnimancerDriver"]
    View --> Driver
    Driver --> Graph["AnimancerPlayable / SpineAnimancerState"]
    Graph -->|时间与归一化权重| Sampling["Spine.Animation.Apply"]
    Sampling --> Mesh["SkeletonAnimation.LateUpdate 网格"]
    Graph -->|完成 / 视觉事件| Handle["CharacterAnimationPlayback 句柄"]
```

- `ATFramework.Presentation` 只依赖 Animancer、Spine 和 Unity，不依赖战斗核心或 QFramework。
- 每个角色实例独占一个手动求值的 `AnimancerPlayable` 图（挂载无 Controller、无 Root Motion 的 `Animator` 作为输出宿主）。原 `SkeletonAnimation` 组件处于禁用状态且清空 `AnimationState`，确保同一角色只有一个时钟，不会出现两套系统抢着推进动画。
- 动画完成或视觉事件**只用于驱动表现**（切换待机、播音效/特效），绝不直接触发伤害、死亡、AT 推进或胜负判定。

## 基本用法

### 播放语义动作与监听结束

```csharp
using ATFramework.Presentation;

// 持续移动时传 restart: false，避免每帧从头归零；重复出招时传 restart: true
view.Play(CharacterMotion.Walk, restart: false);

var playback = view.Play(CharacterMotion.Attack, restart: true);
playback.Finished += finished =>
{
    if (finished.Status == CharacterAnimationPlaybackStatus.Completed)
    {
        view.Play(CharacterMotion.Idle, restart: false);
    }
};

view.SetFacing(left: true);
```

- 单参数重载 `Play(motion)` 保留兼容行为，默认等同 `restart: true`。
- 非循环动作播完后停留在末帧，由上层决定切回什么动作；循环动作只在被打断或取消时触发 `Finished`。
- `Finished` 状态为一次性终态：`Completed`、`Interrupted` 或 `Cancelled`。

### 动作配置（`_Motion.asset`）

选中角色目录下的 `<角色名>_Motion.asset`（`CharacterAnimationProfile`）可调整各项参数：

| 字段 | 说明 |
|---|---|
| `Motion` / `Animation` | 语义动作枚举与原始 Spine 动画名 |
| `Loop` | 是否循环（通常 `Idle` / `Walk` / `Run` 开启） |
| `Speed` | 播放倍率（有限正数） |
| `MixDuration` | 切换到该动作的淡变秒数（有限非负数） |
| `VisualImpactNormalizedTime` | 视觉命中提示的归一化时标；`-1` 关闭，`0..1` 在经过该比例时触发 `Driver.VisualImpact` |

- `Driver.VisualImpact` 和 `Driver.AnimationEvent` 分别转发归一化视觉提示与原 Spine `EventTimeline` 事件。正在淡出的旧动作不再触发事件；若回调中重入播放新动作，会立即停止派发旧动作剩余事件。
- 运行时更换角色或动作配置时，必须调用 `Configure(profile, renderer)` 释放旧图并取消旧句柄，不要在运行时直接修改共享的 Profile 资产。

### 倍率、暂停与离线采样

```csharp
view.PlaybackSpeed = 0.5f;   // 同时缩放图时间、淡变与骨骼附件时间
view.SetPaused(true);        // 暂停推进，不改变 PlaybackSpeed
view.SetPaused(false);
```

- 自动更新使用非缩放帧时间，单帧步长上限为 `0.05s`，防止卡顿后大幅跳帧。
- 停用 GameObject 会暂停更新，重新启用后继续；销毁对象时自动销毁图并取消当前播放句柄。
- 截图或单元测试需要确定性推进时，可关闭自动更新并手动调用 `view.AdvanceAnimation(seconds)`。注意不要在同一帧同时开启自动 Update 和手动推进。
- `view.Animation` 仅保留给材质、网格与骨骼数据读取，不要再直接操作其 `timeScale` 或 `AnimationState`。

## 常用接口速查

| 接口 | 说明 |
|---|---|
| `Play(motion, restart)` | 播放动作并返回本次句柄；同动作且 `restart == false` 时复用原句柄 |
| `CurrentAnimationName` / `CurrentAnimationDurationSeconds` | 当前 Spine 动画名与原始时长（不含倍率与淡变） |
| `Driver.CurrentState` / `Driver.Graph` | 调试查看实时状态、时间和权重（不要外部私自改图结构） |
| `PlaybackSpeed` / `SetPaused` | 全局播放倍率与暂停控制 |
| `AdvanceAnimation(seconds)` | 手动按指定秒数采样并刷新网格 |
| `Driver.VisualImpact` / `Driver.AnimationEvent` | 仅用于视觉与音效回调 |

## 支持边界与第三方来源

- **支持**：单层全身语义动作与淡变、Spine 3.6 骨骼时间线采样（混合按 Animancer 权重归一，离散附件与绘制顺序由后采样状态覆盖）。
- **不支持**：AvatarMask / IK、Spine 多轨叠加、Unity AnimationClip 与 Spine 状态互混、原 `SkeletonAnimation` 更新回调链。
- **第三方来源**：Animancer `7.3.0` 源码位于 `Assets/unPack/ThirdParty/Animancer/`，保留原许可证，来源散列与 Unity 6.6 适配差异（如 `AnimatePhysics → Fixed`、Editor 序列化改用 `EntityId`）记录在同目录的 `source-manifest.json`。`.gitattributes` 已对该目录锁定原始换行字节。

## 测试入口

Unity Test Runner（PlayMode）中运行：

- `SpineAnimancerTests`：覆盖图时钟、倍率、暂停、淡变权重、单次终态、视觉时标、跨圈 Spine 事件、重入重配与销毁清理。
- `PrincessConnectPlaybackTests`：覆盖全部 9 名角色 8 个语义动作的全时段采样与网格有效性。
