# 历史文档归档

本目录存放项目早期的设计提案、初版策划案以及阶段性的重构、CR 和验收记录，保留用于追溯设计演进过程。

**这些文档不再反映当前代码的最新实现**。查看现行架构与开发方式，请直接阅读上级目录中的 [系统架构说明](../architecture.md) 与各模块指南。

| 文件 | 原用途 | 说明 |
|---|---|---|
| [continuous-space-at-battle-framework-design-v0.1.md](continuous-space-at-battle-framework-design-v0.1.md) | 初版框架设计稿（v0.1） | 提出连续空间 + AT 时间轴的基本方向与边界 |
| [demo-requirements-v0.1.md](demo-requirements-v0.1.md) | 初版 Demo 需求策划案（v0.1） | 首版单图探索与原地 2v2 AT 战斗的详细玩法与验收规格 |
| [battle-framework-cr-2026-10-22.md](battle-framework-cr-2026-10-22.md) | 2026-10-22 首次框架 CR 记录 | 记录首版实现期的 8 项缺陷、魔法数字整理与修复顺序 |
| [battle-framework-validation.md](battle-framework-validation.md) | 2026-10-22 阶段验收记录 | 首版及首次 CR 后的用例追踪与本机测试记录 |
| [battle-domain-refactor-2026-10-24.md](battle-domain-refactor-2026-10-24.md) | 2026-10-24 领域扩展重构记录 | 将硬编码技能改为通用技能/效果目录、引入 `PartyState` 与事务副本 |
| [battle-refactor-before-after.md](battle-refactor-before-after.md) | 2026-10-26 重构前后对照 | 解释领域扩展重构前后的开发差异（写于正式 Buff 系统落地之前） |
| [battle-world-refactor-plan.md](battle-world-refactor-plan.md) | 2026-11-09 组件化重构实施计划 | 将 `BattleRuntime` 内部拆分为 `BattleWorld` 组件与类型化效果的实施计划（已完成落地） |
| [timeline-and-effect-refactor-plan.md](timeline-and-effect-refactor-plan.md) | 2026-12 抽象时间线与效果参数化重构计划 | 落地五元组抽象时间线（`AtSchedulePolicy` / `RoundSchedulePolicy`）、宿主参数化纯行为 Effect、LuBan v2 11 表管线与旧 `Status` 清理（Phase 0–5 全部完成落地） |
