# 可玩 Demo 与连通地图说明

可玩 Demo 串联了三张连通场景：**森林营地**（`ATBattleDemo`）↔ **琥珀小镇**（`ATTownDemo`）↔ **回声遗迹**（`ATRuinsDemo`）。三张图共享同一套 Spine 队伍、UI 面板、AT 战斗核心与 Run 旅程，各自独立维护地形障碍、路牌文案、光照和景深配置。

## 1. 运行与操作方式

打开 `Assets/BasePack/Scene/ATBattleDemo.unity` 点击 Play（也可以直接从另外两张地图开始新旅程）。Console 输出 `[ATFramework] Battle Demo gameplay ready.` 且界面可见后即可操作：

### 探索阶段

| 按键 | 作用 |
|---|---|
| `WASD` / `Shift` | 行走 / 跑步，队友跟随领队移动 |
| `E` | 在路牌附近调查本地图记录 |
| `J` | 原野先制攻击（命中敌人进入先制战斗，不预先扣敌人 HP） |
| `F` | 在出口附近切换到下一张地图（HUD 显示目标地图名） |
| `F5` | 二次确认后重置当前地图，并开启新的 Run、清空整次旅程进度 |
| `F1` | 开关底部战斗事件诊断日志 |

三张图的出口坐标（世界空间 X/Z，单位米；交互半径 `1.6m`）：

- 森林营地：东南 `(10, -3)` → 琥珀小镇
- 琥珀小镇：西侧 `(-10, 0)` → 森林营地；东南 `(10, -3)` → 回声遗迹
- 回声遗迹：西侧 → 琥珀小镇

切图只在未暂停、未挥刀且处于探索阶段时生效。切图后由 `BattleDemoJourney` 在同次 Play 内保留 `RunState`、`PartyState`（当前 HP/EP、遗物）以及每张图的调查和清敌进度；清理过的区域返回后敌人保持隐藏。切图不是磁盘存档，退出 Play 即结束旅程。

### 战斗阶段

| 按键 / 控件 | 作用 |
|---|---|
| `WASD` | 在本回合可移动范围内自由试走，松手即停；范围锚定在回合起点 |
| 鼠标左键 / `Tab` / `Shift+Tab` | 选择普攻目标，按固定屏幕顺序切换；走位不会自动改目标 |
| `J` / `Enter` / 普攻按钮 | 一次原子提交“当前试走落点 + 普攻”；超距或被墙遮挡只提示，不自动追击 |
| `G` / 技能按钮 | 打开当前角色的动态技能列表（包含火球及多项 Buff/Debuff 技能） |
| 范围瞄准态 `WASD` / 左键 | 移动技能圆心（角色位置冻结），`J` / `Enter` / 施放按钮提交 |
| `Q` / `R` / 对应按钮 | 防御 / 待机，立即结束当前行动 |
| `Esc` / 返回 | 瞄准 → 技能列表 → 自由走位，逐层返回且保留当前试走站位，不扣资源 |
| 胜负结算 | 胜利写回队伍状态并恢复探索；失败可重试本场（恢复开战初态）或重开 Demo |

## 2. 自由试走与播放交接机制

玩家回合的走位体验靠 `BattleTurnInteraction`、`BattleDemoTurnDraft` 和 `BattlePresentedMovement` 协作完成：

1. 进入玩家决策后，`TurnDraft` 固定回合起点，WASD 移动只更新角色显示位置，核心坐标、AT、HP、EP 和决策令牌都保持原样。
2. 移动过程中按最高 20Hz 节流调用核心 `Evaluate`，实时刷新蓝色可达区、脚底占位提示（踩到他人占位脚底变红并禁止提交）、金色射程圈与橙色爆炸圈。
3. 往返折返不累计路程，最终移动 AT 按 `ceil(回合起点到最终落点的权威导航路径长度 × MovementAtPerMetre)` 计算。
4. 按下确认键时，交互器同步重算一次并构造 `BattlePresentedMovement` 凭证（绑定 `Session / Token / Revision / Actor / 起点 / 终点`）。提交被接纳后，播放器跳过与该凭证精确匹配的位移段，直接衔接后续出招、受击和伤害飘字，避免角色被拉回起点重新走一遍；AI 行动和失败重试照常播放完整位移。
5. 切换决策令牌、会话、状态修订号或地图版本后，旧草稿自动失效。暂停或失焦时冻结输入，恢复后需要重新按键确认。

## 3. 配置调校与生效时机

选中 `Assets/Load/Configs/Battle/ATBattleDemo.asset` 可调整角色属性、移动/射程、火球系数、探索速度、试走速度（`TacticalMoveSpeed`，默认 `4 m/s`）、表现播放速度，以及是否启用 LuBan 真实导表内容（`UseLubanContent`）。

- **准备校验**：开局前会校验所有参数为有限值且在合法区间，否则拒绝启动并指出字段路径。表现播放速度最低为 `0.1 m/s`。
- **生效时机**：
  - 在 Inspector 改动源配置，会在下次重开 Demo 时生效（当前开局始终使用独立副本）。
  - 运行中调用 `Configure(config, camera)`：处于探索或结算态时校验后立即重开；正在调查、入场或战斗中时暂存到下次重开，不污染当前战斗和失败重试。
- **固定验收局面**：`DebugLoadFixture(F18A/F18B/F19/F20/F21)` 始终使用固定数值，不受外部调参影响。
- **播放看门狗预算**：每批事件的超时上限按 `未认证为已呈现的路径长度 ÷ 播放速度 + 串行表现时长 + 帧取整余量 + 额外等待余量` 计算（普通动作额外 3 秒，火球类额外 5 秒），暂停时不计入活动时间。

## 4. 编辑器生成菜单

Demo 的场景、UI 面板、材质和三图区域资产由代码生成器统一维护，**不要手改生成的场景 YAML**。退出 Play 并保存修改后，按需执行：

| 菜单路径 | 作用 |
|---|---|
| `ATFramework > Battle > Create Or Update Demo` | 生成或更新森林营地主场景、配置资产、面板 Prefab 与共用材质（保留已有配置调参） |
| `ATFramework > Battle > Open Demo` | 打开 `ATBattleDemo.unity` |
| `ATFramework > Battle > Update Forest Scene Art Only` | 仅同步森林空地布景和受光材质，保留玩法配置与 UI Prefab |
| `ATFramework > Battle > Update Demo Panel Only` | 仅更新 `BattleDemoPanel.prefab` 的按钮布局与结构，保留 GUID 和 fileID |
| `ATFramework > Battle > Update Actor Health Bars Only` | 仅更新角色头顶血条与独立血量读数节点 |
| `ATFramework > Battle > Regenerate AT Portraits` | 重新生成战斗 AT 队列使用的角色头像贴图（位于 `Assets/Load/Textures/Battle/`） |
| `ATFramework > Battle Demo > Build Connected Regions` | 生成或更新森林、小镇、遗迹三张连通场景、区域配置、布景 Prefab 及 Build Settings（保留各图已调好的 `*ExplorationVisualSettings.asset` 与材质） |

## 5. 调试入口速查（`BattleDemoController`）

| 方法 / 属性 | 用途 |
|---|---|
| `DebugStartBattle(bool preemptive)` | 构造合法接触站位后走普通或先制入场 |
| `DebugLoadFixture(...)` | 加载 `F18A / F18B / F19 / F20 / F21` 固定火球验收局面，并关闭自动敌方决策 |
| `AutomaticPump` / `AutomaticEnemyTurns` | 关闭后可单步手工驱动时间轴与敌方回合 |
| `DebugFailNextExpansion()` | 模拟入场站位展开失败，验证探索态完整回滚 |
| `DebugMissingNextEntryView()` | 模拟入场时缺失必需角色视图，验证安全恢复 |
| `DebugSuppressNextPlaybackCompletion()` | 屏蔽下一次播放完成回调，验证活动时间看门狗兜底 |
| `DebugDeliverLateCallback(oldSessionId)` | 注入旧会话迟到回调，验证门禁隔离 |
| `DebugSetPaused(bool)` | 切换暂停状态并验证计时冻结 |

## 关键文件索引

| 文件 / 目录 | 说明 |
|---|---|
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs` | 场景入口，汇总 UI、Debug 与 Unity 生命周期 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleEncounterFlow.cs` | 探索接敌、入场展开、回滚、Retry 与胜利交接 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleTurnInteraction.cs` | 自由试走、选目标、技能瞄准与提交锁 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs` | 事件批次播放、移动凭证校验与活动时间看门狗 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoRegion.cs` | 单张地图的规则墙、出生点、出口与调查文案 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoRegionTravel.cs` | 出口交互门禁与异步切图 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoJourney.cs` | 同次 Play 内的跨图旅程状态交接 |
| `Assets/unPack/Editor/Battle/BattleDemoAssets.cs` | 主场景与面板生成器 |
| `Assets/unPack/Editor/Battle/BattleDemoRegionAssets.cs` | 三图区域配置、模块建筑网格与场景生成器 |
| `Assets/Load/Environments/Regions/` | 三张地图的区域配置、光照/景深资产与布景 Prefab |
