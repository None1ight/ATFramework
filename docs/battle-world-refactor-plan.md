# AT 战斗框架组件化重构实施计划

日期：2026-11-09。实施基线：`9e9cf420fe8101aeb748d50af31a843d03a40a53`。
状态：已获用户授权执行；实际进度和验证候选以工作目录的 TASKS.md / VALIDATION.md 为准。

## 交付目标

保留现有 AT 战斗行为、BattleRuntime / Session 入口和事实消费语义，将内部重构为每场 BattleWorld、集中可变状态、共享领域组件、类型化效果处理器。Demo 把交互草稿和遭遇生命周期迁为独立对象，形成可沿用的编码方式。

本轮包含核心事务与组件、现有效果类型化、内容及外部扩展接入、Demo 职责迁移与回归。LuBan、正式 Buff 框架、动态实体能力、复活召唤及新玩法不在本轮范围。

## 不变契约

- Battle.Core 为纯 C#，不依赖 Unity、QFramework、Spine 或表现实现。
- 普通 Evaluate 不修改玩法；预览内部异常仍进入 Faulted，故障批次至多消费一次。
- Submit / Advance 在隔离副本完成；只有成功才接纳。拒绝不提交，异常丢弃局部玩法变化并保留原故障语义。
- 时间轴按 AT、CastComplete / StatusTick / ActorReady、ActorId、CreationSequence 排序。
- 延迟技能落地时重新选目标；保持效果先计算、顺序落地、死亡清理、胜负检查的既有时机。
- 动画、声音、UI 和播放完成回调只消费事实、解除门禁；后续仍由显式 Pump 推进。
- Retry 使用本场冻结初态和新 Session；Party 胜利写回一次；移动凭证只跳过精确匹配的 Moved 播放。

## 数据与组件

BattleWorld 显式组装并冻结组件。组件按场稳定存在，不能缓存当前 Actor、状态实例、可变集合或事务上下文。跨步骤计划使用 ActorId、DecisionToken、Revision；冻结定义可以共享。

BattleWorldData 集中拥有角色、状态、时间轴、阶段、决策权、结果、序号和待交付批次。复制入口深复制所有可变数据；Actor 索引必须指向同一份复制后角色。只读上下文服务查询，可写上下文只在当前事务内使用，不向外部 Processor 暴露。

| 组件 | 职责与写入归属 |
| --- | --- |
| BattleActorComponent | 角色查询、资源、位置朝向、防御、吟唱和就绪事实 |
| BattleTargetingComponent | 关系、范围、视线、目标集合及顺序，只读 |
| BattleActionComponent | 计划、移动扣费和施法恢复编排，通过所属组件操作 |
| BattleTimelineComponent | 排程、条目有效性、排序和 AT 推进 |
| BattleEffectComponent | 只读上下文、类型化处理器分发和结果校验 |
| BattleStatusComponent | 状态实例、周期、到期和死亡移除 |
| BattleResolutionComponent | 结果落地与死亡/胜负协调；公式和状态周期仍归所属模块 |

BattleRuntime 保持薄外观。Get<T> 用于组装和入口路由，组件方法显式接收当前上下文；不引入全局 Shortcut 或逐帧 AT 推进。

## 类型化效果与兼容

将物理、魔法、直接伤害、治疗、防御、施加状态建为不可变类型化定义，配合 IBattleEffectProcessor<TDefinition> 的 Validate / Resolve。精确类型注册，缺失和重复在准备阶段失败，开战后冻结。

保留既有标量定义与 IBattleEffectHandler 的兼容入口，准备阶段适配到统一执行路径；内置公式仅保留一份权威实现。公开的 Runtime / Session 入口保持可用，既有内容和外部构造调用由适配器保护；新内容使用类型化定义。处理器仅取得只读快照，返回伤害、治疗、防御、施加状态四类受控结果。映射冻结不代替无状态/无副作用契约。

## Demo 迁移

- BattleTurnInteraction：拥有选择、TurnDraft、输入锁、预览和提交；Controller 保留公开 UI / Debug 外观。
- BattleEncounterFlow：拥有探索接敌、部署、冻结初态、Begin、入场、回滚、Retry 和胜利交接。
- 保留既有 Playback、Exploration、Deployment 和表现注册表；Deployment 仍只规划位置。
- 每个迁出对象有清晰释放入口；保留 session / binding / batch / generation 隔离，接受提交后清理 Draft 不回拉位置。

## 实施工作包与整合顺序

| ID | 模式 | 写入范围/负责人 | 依赖与交付 |
| --- | --- | --- | --- |
| A | SERIAL | 主会话：计划、契约、任务总表、基线 | 冻结入口、所有权和验收 |
| B | PARALLEL_AFTER A | 核心执行者：BattleRuntime、World/Data/Components、核心回归 | 集中状态与事务、组件真实接入；与旧效果注册 API 兼容 |
| C | PARALLEL_AFTER A | 效果执行者：BattleAbilities、Effects、BattleContent、扩展测试与指南 | 类型化协议和旧入口适配；不修改 Runtime / 组件接线 |
| D | PARALLEL_AFTER A | Demo 执行者：Controller / Interaction、新迁出对象和相关新测试 | 交互与遭遇职责独立；不修改既有 dirty Exploration |
| E | SERIAL_AFTER B,C,D | 主会话：注册接线、工程范围、meta、整合和 CR | 核对共同候选，修正连通性，完成整体验收及本地提交 |

共享契约、程序集、项目文件、场景/Prefab、总表只有主会话写入。执行者不得提交、推送或回退他人改动。每个提交以可独立成立的语义目标组织，不拆开必须共同生效的调用点和验证。

## 验收与证据

1. 原有核心、Session、外部扩展场景继续成立；真实第三程序集能够使用新 Processor。
2. 增补事务数据隔离、故障后无部分状态、连续事务不持有旧引用的黑盒回归。
3. 保持同 AT 排序、吟唱死亡取消、有限状态周期和事件 Before/After 顺序。
4. Demo 验证自由移动、精确移动凭证、同步完成回调、超时取消、Retry、胜利写回、释放后迟到回调。
5. 核心仍无 Engine 引用；独立 Session 工程编译 glob 与新目录同步。
6. 在同一候选运行独立验证和隔离 Unity EditMode / 目标 PlayMode；结果记录候选、命令、日志与未验证边界。

已有渲染、Exploration、FollowerTests、LiveCodingKit 等未提交改动按初始哈希保留，不纳入本次提交。Unity 仅使用隔离工程验证，原工程编辑器及资产保持原所有权。范围截止本地提交，不执行推送或发布。
