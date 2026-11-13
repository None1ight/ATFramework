# Actor 系统开发指南

## 概述

Actor 系统用一套模板与创建流程描述玩家角色、普通 NPC、AI 敌人和 Boss。角色种类、阵营、控制方式与能力分别配置；Unity 工作台编辑真实 Excel，并用 PresentationId 关联 Prefab。战斗 HP、Buff 与逻辑位置继续由 BattleWorld 管理。

## 架构

```text
Unity：ATFramework > Actor > 配置工作台
    ├─ 配置草稿 → actor_authoring.py → ActorProfile角色档案配置表.xlsx
    │                                 ↓ 真实 Luban 导表
    │                       Generated 代码 / bytes / 来源坐标
    │                                 ↓ BattleContentLoader
    │                       冻结 ActorCatalog + 战斗内容
    └─ 表现草稿 → ActorPresentations.asset（ID → Prefab）
                                      ↓
                         ActorRegistry + ActorUnityHost
                            ├─ 身份、控制租约、对象生命周期
                            ├─ 移动 / 交互应用端口
                            └─ 有 Combat 能力 → BattleWorld
```

| 层 | 拥有的内容 | 修改时机 |
| --- | --- | --- |
| ActorProfile角色档案配置表.xlsx | 类型、阵营、默认控制、能力、引用、探索速度 | 编辑器保存配置草稿 |
| ActorCatalog / ActorTemplate | 深度复制后的只读模板 | 加载一份内容时冻结 |
| ActorRegistry / ActorInstance | 实例与持久身份、当前控制来源、租约版本 | 创建、切换、释放 |
| ActorUnityHost | 自己创建的 Prefab 克隆和绑定 | 创建、重建表现、释放 |
| BattleWorld | 战斗 HP、EP、Buff、逻辑位置与决策 | 战斗规则推进 |

> 同模板可创建多个实例。切换控制或重建视图都不创建第二份战斗状态。

## 使用可视化配置工作台

### Step 1: 打开并选中模板

打开 `ATFramework > Actor > 配置工作台`。窗口读取源工作簿，提供搜索、筛选、模板列表、详情及 Prefab 隔离预览。首版包含 `hero.front`、`hero.mage`、`enemy.front`、`enemy.ranged`、`npc.villager`、`boss.ruins` 六份模板。

本机需有 `python3`、.NET SDK 9/运行时8及工程内已锁定的 Luban；完整工具验证另需 SDK10。bridge 当前使用 macOS/Linux 的文件锁与原子发布，尚未适配 Windows。

Unity 从桌面启动时可能没有终端的 PATH。工作台导表会从 PATH、`DOTNET_ROOT` 及常见安装位置查找已安装的 `dotnet`；自定义安装可在启动 Unity 前设置 `BATTLE_CONTENT_DOTNET` 为可执行文件绝对路径。工具不会自动安装 SDK。

### Step 2: 创建或调整角色

1. 使用新建或复制，填写唯一模板 ID 与显示名。
2. 分别选择种类、阵营、默认控制和能力；种类不隐式决定控制与阵营。
3. 启用 Combat 时选择现有战斗模板；关闭时清空该引用。
4. 启用 Interaction 时填写交互键；移动速度使用米/秒。
5. 选择 PresentationId，为该 ID 拖入 Project 中的 Prefab，并检查预览。

普通村民示例关闭 Combat、默认控制为 None，启用 Interaction。玩家请求交互后得到 `demo.villager.greeting`，由应用解释该键。Boss 示例复用现有敌人战斗模板；阶段、机制与专属技能需要后续业务扩展。

### Step 3: 保存并导出

配置保存写入 `Content/Battle/Data/ActorProfile角色档案配置表.xlsx`；表现绑定保存写入 `Assets/BasePack/Configs/Actors/ActorPresentations.asset`。两份草稿分别保存，窗口显示各自 dirty 状态。正式导出前先处理草稿并保存绑定。

校验执行临时目录中的真实 Luban 和内容冻结检查；正式导出成功后才替换 `Generated`。失败会保留上次已发布内容。错误信息保留工作簿、字段、引用链与可用单元格坐标。

保存按 Excel 的实际 `##var` 列位置写入，并逐字段往返校验。来源摘要变化会拒绝旧草稿。最后发布使用系统原子交换，实际被替换的工作簿始终保留在 `Content/.actor-save-*/ActorProfile角色档案配置表.xlsx`，路径可在完整诊断中查到；这些恢复副本不进入 Git，请在确认内容后手动管理。

外部 Excel 不参与 bridge 文件锁。若它恰好在最后校验之后保存，交换后会报告 `SourceConflict` 并锁定继续保存：此时源路径可能已经是本次草稿，外部版本保留在诊断指定的恢复路径。先复制并比较当前源、草稿 JSON 与恢复副本，完成合并后再重新读取，不能把失败理解成源文件一定未改动。系统或文件系统不支持原子交换时拒绝保存；Linux 分支尚未经真实 Linux 主机验证。导表后台运行期间窗口锁定相关操作，程序集重载等到作业结束。

### Step 4: 在新实例中使用配置

已创建角色捕获当前冻结目录。编辑表和导出不会修改存活角色；重建应用会话或重新加载内容后，新实例使用新配置。跨地图 Run 继续使用原内容版本，避免中途混用配置。

### Step 5: 使用六模板运行沙盒

在测试场景空节点添加 `ActorSandbox` 组件，按需指定表现目录，再进入 Play。组件会通过同一 Host 创建六份模板，实例 ID 刻意采用稀疏编号。Inspector 的 Spawns 可修改模板、出生位置、实例 ID 与本场战斗阵营。

组件右键菜单 `Actors/所选角色转玩家`、`Actors/所选角色转AI`、`Actors/与所选NPC交互` 演示控制交接和交互键；先设置 SelectedInstanceId/InteractionTargetId。禁用组件会释放全部自有对象，再启用重新创建。沙盒负责装配和输入门禁；实际 AT 战斗规则在现有 Battle Demo 中验证。

## 创建与控制 Actor

### Step 1: 加载并创建

下列代码在 Unity 主线程执行；`content` 是 `BattleContentLoader.Load` 返回值，`presentations` 是表现目录资产，`parent` 是应用拥有的 Transform。

```csharp
var registry = new ActorRegistry(content.Actors);
var host = new ActorUnityHost(content.Actors, registry, presentations, parent);
var hero = host.Spawn("hero.front", 101, "party.front", "local");
var npc = host.Spawn("npc.villager", 907);
var boss = host.Spawn("boss.ruins", 2401);
```

使用命名空间 `ATFramework.Actors`、`ATFramework.Unity.Actors`。实例 ID 是正数且允许稀疏；不要把它当数组下标。非空 PersistentId 在同 Registry 内唯一，适合关联 Party 等持久身份。

### Step 2: 绑定输入并处理切换

```csharp
var lease = registry.AcquireControl(hero.Instance.InstanceId);
var moved = host.TryMove(lease, delta, (root, movement) => root.transform.position += movement);
var interacted = host.TryInteract(lease, npc.Instance.InstanceId, out var interactionKey);
registry.TransferPlayerControl(boss.Instance.InstanceId, "local", ActorControlMode.AI);
```

上例移动委托适用于探索原型；战斗位置提交给 BattleWorld，不能直接用 Transform 改战斗事实。输入排队时保存租约，执行时使用原租约。切换后重新获取租约，旧玩家/AI 的排队输入会被拒绝。

同一个 controllerId 同时最多有一个 Player。`TransferPlayerControl` 先验证目标和被释放角色，再一次切换；失败不改双方状态。控制模式不是阵营，敌人也可临时转为 Player。

### Step 3: 按需加入战斗并释放

```csharp
var bossDefinition = content.CreateBattleActor(boss.Instance, 2401, BattleTeam.Enemy);
host.Despawn(npc.Instance.InstanceId);
host.Dispose();
```

使用 `ATFramework.Battle` 中的 `BattleTeam`。战斗 ActorId 与 Team 由调用者显式传入。无 Combat、已释放实例、其他加载批次的模板会被拒绝；组装出的定义交给现有 BattleDefinition/BattleWorld 流程。

Host 只释放自己创建的实例与克隆，不清空共享 Registry 的其他角色。动态租借表现资源时先 Dispose 所有 Host，再归还 `ActorPresentationResources`；视图初始化失败会撤销本次注册。

## 字段与接口速查

| 配置项 | 选项 / 规则 |
| --- | --- |
| Kind | Character / Npc / Enemy / Boss，内容分类 |
| Faction | Player / Neutral / Enemy，配置身份 |
| DefaultControl | None / Player / Follow / AI |
| Capabilities | Movement / Combat / Interaction，可组合 |
| AiStrategy | FullCandidates / StationaryFirst，供战斗 Demo 决策选择 |
| BattleTemplateId | Combat 必须有有效引用；无 Combat 时为空 |
| PresentationId | 不为空，必须在表现目录中有有效 Prefab |
| WalkSpeedMetersPerSecond | 有限且非负；Movement 需要正速度 |
| InteractionKey | Interaction 必填，交给应用解释 |

| 接口 | 用途 |
| --- | --- |
| Registry.Spawn / Get / Despawn / Clear | 核心注册与身份查询 |
| Registry.SetControl / TransferPlayerControl | 单实例绑定 / 原子玩家切换 |
| Registry.AcquireControl / TryAuthorize | 输入租约与能力门禁 |
| Host.Spawn / RecreateView | 创建 / 只重建表现 |
| Host.TryMove / TryInteract | 应用移动端口 / 读取交互键 |
| FrozenContent.CreateBattleActor | 从通用实例生成本场战斗定义 |

## 验证

```sh
cd /Users/wepie/UnityProjects/ATFramework
python3 Tools/BattleContent/test_actor_authoring.py
dotnet run --configuration Release \
  --project Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj -- \
  test Assets/unPack/Script/BattleContent/Generated \
  Tools/BattleContent/Results/actor-content-tests.json
```

独立测试覆盖四种角色、稀疏身份、控制冲突/旧租约拒绝、失败切换回滚、真实 HP/Buff 隔离、冻结内容隔离，以及临时工作簿的真实保存→导出→加载。Unity Editor/PlayMode 与视觉检查记录在本次任务验收记录中；独立测试不能替代 Player/设备验证。

2026-11-13 本地终验结果：

| 验证 | 结果 |
| --- | --- |
| 独立内容与 Actor 契约 | 36/36 通过 |
| Python 写表与真实导出 | 17/17 通过 |
| Unity Actor 与 Demo EditMode | 90/90 通过 |
| Unity Demo PlayMode | 100/100 通过 |
| 新增代码 scope 风格 | 22 文件，0 项问题 |
| 工作台真实闭环 | 修改村民名→保存 Excel→正式导出→检查生成结果→还原并再次导出 |
| 视觉与清理 | 宽/窄工作台及实际 Prefab 预览；两次运行就绪，四个 Actor；关闭后预览克隆为 0 |

完整运行截图保存在 `Captures/ActorSystemVerification/actor-game-view-final.png`，实际 1409×1290。MCP 截图插件发生帧末时序错误并回退到相机图后，改用 Unity 原生异步截图核对了头顶血条、探索提示和队伍栏；未观察到新增玩法错误。验收后已退出本次启动的 Play，保留原场景。

历史 `verify.py` 全量夹具在当前工程中存在 Buff/Reaction/Ability 依赖未同步的问题：部分夹具重写旧表后漏掉当前 Demo 记录，先在 Structure 阶段报缺引用，未到预期负例阶段。本次保留失败证据，Actor 的定向验证与正式生产导出单独记录，不把全量夹具失败写成通过。

## 最佳实践

1. 通过工作台或 Excel 改权威源，使用真实导表器生成代码与字节。
2. 给新表现 ID 配齐 Prefab；保留资产 `.meta`，引用用稳定 ID。
3. 保持控制与阵营独立，业务输入先验证租约，再验证当前领域规则。
4. 让普通 NPC 只装配实际需要的能力，不给它伪造 HP、技能或战斗状态。
5. 用应用解释交互键、寻路策略和 Boss 机制；首版未实现对话树、任务系统、HTN/行为树编辑器及 Boss 阶段编辑器。
6. 使用当前会话的冻结配置，重新加载时创建新的会话，避免旧实例绑定新模板。

### 关键文件索引

| 文件 | 职责 |
| --- | --- |
| `Assets/unPack/Script/Actors/` | 纯 C# 模板、实例、注册表与租约 |
| `Assets/unPack/Script/Unity/Actors/` | Unity 表现目录、装配与资源生命周期 |
| `Assets/unPack/Editor/Actors/` | 可视化编辑、异步 bridge、独立预览 |
| `Content/Battle/Data/ActorProfile角色档案配置表.xlsx` | 六份初始模板的权威源 |
| `Tools/BattleContent/actor_authoring.py` | 工作簿读写、冲突检查与导表桥 |
| `Assets/unPack/Script/BattleContent/Luban/ActorContentProfiles.cs` | 生成内容冻结与来源诊断 |
| `Tests/Standalone/Battle.Content.Tests/ActorSystemTests.cs` | 纯核心与真实战斗隔离验证 |
