# Actor 系统与配置工作台指南

Actor 系统用一套统一的模板和生命周期机制管理场景里的四类角色：玩家角色（`Character`）、普通 NPC（`Npc`）、AI 敌人（`Enemy`）和 Boss（`Boss`）。它把角色种类、阵营、默认控制方式和能力拆开配置，避免用“是不是敌人”去硬编码能不能移动或受谁控制。

战斗过程中的 HP、EP、Buff 和逻辑站位仍然完全归 `BattleWorld` 管理，Actor 系统不维护第二份战斗数值。

## 整体结构

```text
Unity 编辑器：ATFramework > Actor > 配置工作台
    ├── 配置草稿 → Tools/BattleContent/actor_authoring.py → ActorProfile角色档案配置表.xlsx
    │                                                           │  LuBan 导表
    │                                                           ▼
    │                                                Generated 代码 / bytes / 来源坐标
    │                                                           │  BattleContentLoader
    │                                                           ▼
    │                                              冻结的 ActorCatalog + 战斗内容
    └── 表现草稿 → Assets/BasePack/Configs/Actors/ActorPresentations.asset（PresentationId → Prefab）
                                                                │
                                                                ▼
                                                 ActorRegistry + ActorUnityHost
                                                    ├── 实例注册、持久身份与控制权租约
                                                    ├── 移动 / 交互应用端口
                                                    └── 具备 Combat 能力时按需生成 BattleActor
```

| 层 | 持有内容 | 变更时机 |
|---|---|---|
| `ActorProfile角色档案配置表.xlsx` | 种类、阵营、默认控制、能力开关、战斗模板引用、探索速度 | 在工作台或 Excel 中编辑保存 |
| `ActorCatalog` / `ActorTemplate` | 深拷贝后的只读角色模板 | 每次加载冻结内容时创建 |
| `ActorRegistry` / `ActorInstance` | 活跃实例 ID、持久 ID、当前控制模式与租约版本 | Spawn / 控制切换 / Despawn |
| `ActorUnityHost` | 自己实例化的 Prefab 克隆及其绑定关系 | 创建 / 重建视图 / Dispose |
| `BattleWorld` | 单场战斗中的 HP、EP、Buff、逻辑位置与决策 | 战斗规则推进 |

同一个 `ActorTemplate` 可以创建任意多个 `ActorInstance`；切换控制权或重建 Prefab 视图不会复制出第二份战斗状态。

## 1. 使用可视化配置工作台

打开菜单：`ATFramework > Actor > 配置工作台`。

工作台直接读写仓库中的权威 Excel 工作簿，支持按名称搜索、按种类筛选、编辑字段，以及在隔离场景中实时预览绑定的 Prefab。工程内置 6 份初始模板：`hero.front`、`hero.mage`、`enemy.front`、`enemy.ranged`、`npc.villager`、`boss.ruins`。

### 环境依赖与注意事项

- 写表与导表需要本机具备 Python 3.9+、.NET 8 运行时（运行 LuBan）、.NET SDK（6/8/9/10，用于独立五库验证编译）以及仓库内锁定的 LuBan（位于 `Tools/BattleContent/Vendor/Luban/`）。
- 如果 Unity 从桌面图标启动导致缺少终端 `PATH`，工作台会自动从 `BATTLE_CONTENT_PYTHON` / `BATTLE_CONTENT_DOTNET`、`DOTNET_ROOT` 以及 Windows/macOS/Linux 标准安装路径探测解释器（Windows 下自动避开 Store 占位桩）。
- **跨平台支持**：`Tools/BattleContent/platform_fs.py` 已统一适配 macOS（`fcntl` + `renameatx_np`）、Linux（`fcntl` + `renameat2`）与 Windows（`msvcrt.locking` + Win32 `ReplaceFileW` 原子交换并保留被替换副本），三端行为一致。

### 编辑与导出流程

1. **新建或修改模板**：填写唯一模板 ID 与显示名，分别勾选种类、阵营、默认控制和能力。
   - 勾选 `Combat` 时必须选择有效的 `BattleTemplateId`；关闭 `Combat` 时留空（普通 NPC 不需要伪造战斗模板）。
   - 勾选 `Interaction` 时填写 `InteractionKey`（如 `demo.villager.greeting`），具体对话或事件由业务应用层解释。
   - 选择 `PresentationId` 并拖入 Project 中的 Prefab，在右侧预览窗检查朝向与尺寸。
2. **分别保存两份草稿**：
   - 配置草稿写入 `Content/Battle/Data/ActorProfile角色档案配置表.xlsx`；
   - 表现绑定写入 `Assets/BasePack/Configs/Actors/ActorPresentations.asset`。
   窗口会分别标出两者的脏状态。正式导出前需先保存草稿。
3. **校验与正式导出**：
   - 保存时按 Excel 的 `##var` 列定位写入并做逐字段往返核对；若检测到外部修改导致来源摘要冲突，会报 `SourceConflict` 并在 `Content/.actor-save-*/` 保留备份副本以便合并。
   - 校验在临时目录运行真实 LuBan 和内容冻结检查；全部通过后才原子替换 `Generated/`，失败时保留上一次可用的导出结果。
4. **生效时机**：已创建的运行时角色和进行中的 Run 会继续使用开局捕获的旧冻结目录，不会中途串表；重建会话或开启新 Run 后加载新配置。

## 2. 沙盒组件快速体验

在任意测试场景的空节点上挂载 `ActorSandbox` 组件并进入 Play，组件会通过 `ActorUnityHost` 一次性生成全部 6 份初始模板（故意使用稀疏的实例 ID 以验证非连续编号支持）。

- 可在 Inspector 的 `Spawns` 列表中调整模板、出生坐标、实例 ID 和战斗阵营。
- 在组件右键菜单中可直接测试：`Actors/所选角色转玩家`、`Actors/所选角色转AI`、`Actors/与所选NPC交互`（需先在 Inspector 中设置 `SelectedInstanceId` / `InteractionTargetId`）。
- 禁用组件会释放全部由它创建的克隆对象，重新启用时重新装配。

## 3. 代码接入示例

下列调用在 Unity 主线程执行，需引用 `ATFramework.Actors` 与 `ATFramework.Unity.Actors`：

```csharp
// content 来自 BattleContentLoader.Load(...)
// presentations 为 ActorPresentations.asset，parent 为场景挂载根节点
var registry = new ActorRegistry(content.Actors);
var host = new ActorUnityHost(content.Actors, registry, presentations, parent);

// 实例 ID 须为正数，允许稀疏，不要当作数组下标
var hero = host.Spawn("hero.front", instanceId: 101, persistentId: "party.front", controllerId: "local");
var npc  = host.Spawn("npc.villager", instanceId: 907);
var boss = host.Spawn("boss.ruins", instanceId: 2401);

// 获取控制租约并执行受授权保护的移动与交互
var lease = registry.AcquireControl(hero.Instance.InstanceId);
host.TryMove(lease, delta, (root, movement) => root.transform.position += movement);
if (host.TryInteract(lease, npc.Instance.InstanceId, out var interactionKey))
{
    // 由业务层解释 interactionKey，如触发对话
}

// 原子切换玩家控制权：将 boss 切换为本地玩家控制，原玩家角色释放为 AI
// 切换后旧 lease 自动失效，排队中的旧输入会被拒绝
registry.TransferPlayerControl(boss.Instance.InstanceId, "local", ActorControlMode.AI);

// 需要让具备 Combat 能力的实例进入战斗时，显式指定本场 ActorId 和阵营
var bossBattleDef = content.CreateBattleActor(boss.Instance, actorId: 2401, team: BattleTeam.Enemy);

// 清理：先释放所有 Host，再归还动态加载的 ActorPresentationResources
host.Despawn(npc.Instance.InstanceId);
host.Dispose();
```

使用时的几条约束：

- **同一控制端单主控**：同一个 `controllerId` 同时至多控制一个 `Player` 实例；`TransferPlayerControl` 会先校验双方合法性再原子交接，失败时不改任何一方状态。
- **控制模式独立于阵营**：敌人或 Boss 也可以临时移交给玩家控制，不与 `Faction` 绑定。
- **所有权清晰**：`ActorUnityHost.Dispose()` 只销毁自己创建的实例和 Prefab 克隆，不会误删共享 `ActorRegistry` 中由其他宿主管理的角色；若视图实例化失败会自动回滚当次注册。
- **战斗位置归核心管**：探索阶段可通过 `host.TryMove` 驱动 Transform，进入战斗后逻辑位置必须经由 `BattleWorld` 提交。

## 字段与常用接口速查

| 配置字段 | 说明 |
|---|---|
| `Kind` | `Character` / `Npc` / `Enemy` / `Boss` |
| `Faction` | `Player` / `Neutral` / `Enemy` |
| `DefaultControl` | `None` / `Player` / `Follow` / `AI` |
| `Capabilities` | 可多选组合：`Movement` / `Combat` / `Interaction` |
| `AiStrategy` | 战斗决策策略：`FullCandidates` / `StationaryFirst` |
| `BattleTemplateId` | 开启 `Combat` 时必填，指向 `Actor` 战斗模板表；否则留空 |
| `PresentationId` | 必填，对应 `ActorPresentations.asset` 中的 Prefab 键 |
| `WalkSpeedMetersPerSecond` | 有限非负数；开启 `Movement` 时必须大于 0 |
| `InteractionKey` | 开启 `Interaction` 时必填，供上层业务解释 |

| 核心接口 | 用途 |
|---|---|
| `ActorRegistry.Spawn / Get / Despawn / Clear` | 实例注册、查询与注销 |
| `ActorRegistry.SetControl / TransferPlayerControl` | 单体控制模式设置 / 原子玩家主控交接 |
| `ActorRegistry.AcquireControl / TryAuthorize` | 获取输入租约 / 校验租约与能力权限 |
| `ActorUnityHost.Spawn / RecreateView / Dispose` | 装配 Prefab、仅重建表现视图、释放自有实例 |
| `ActorUnityHost.TryMove / TryInteract` | 带租约门禁的移动与交互读取 |
| `BattleFrozenContent.CreateBattleActor` | 将具备战斗能力的 Actor 实例转为本场 `ActorDefinition` |

## 测试入口

```bash
# Python 写表桥与真实导表自检（macOS/Linux）
python3 Tools/BattleContent/test_actor_authoring.py

# 纯 C# 内容与 Actor 契约测试
dotnet run --configuration Release \
  --project Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj -- \
  test Assets/unPack/Script/BattleContent/Generated \
  Tools/BattleContent/Results/actor-content-tests.json
```

Unity 内对应测试位于 `Assets/unPack/Tests/Actors/`，可在 Test Runner 的 EditMode 与 PlayMode 中直接运行。

## 关键文件索引

| 文件 / 目录 | 说明 |
|---|---|
| `Assets/unPack/Script/Actors/` | 纯 C# 模板、目录、实例注册表与控制租约 |
| `Assets/unPack/Script/Unity/Actors/` | `ActorUnityHost`、表现映射资产、`ActorSandbox` |
| `Assets/unPack/Editor/Actors/` | 可视化配置工作台、异步桥与 Prefab 预览 |
| `Content/Battle/Data/ActorProfile角色档案配置表.xlsx` | 角色档案权威配置表 |
| `Tools/BattleContent/actor_authoring.py` | 工作簿读写、冲突检测与导表脚本 |
| `Assets/unPack/Script/BattleContent/Luban/ActorContentProfiles.cs` | 冻结 `ActorCatalog` 适配与来源诊断 |
