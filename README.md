# ATFramework

面向 Unity 的连续空间、AT 时间轴驱动的战术战斗框架。

已实现纯 C# 战斗核心、QF 会话门禁、Unity 导航适配和可运行的独立战斗 Demo，入口见文末「AT 战斗样例」。

已接入免登录下载的 Kenney Nature Kit 原型森林素材，提供 18 个模型的 URP Prefab 与独立场景，见 [原型森林素材接入指南](docs/forest-environment-integration.md)。场景提供 H01 的 WASD／Shift 试走、避障与低斜视镜头跟随，并接入角色受光、投影和景深，见 [探索 3C 调校指南](docs/exploration-3c.md)；该预览场景尚未接入遇敌和战斗流程。

已接入怜、优衣、蕾姆、拉姆、爱蜜莉雅、夏日佩可、夏日可可萝、夏日黑猫和春黑，共 9 名 Spine 2D 角色／形态及 URP 预览场景。爱梅斯待提供素材，操作见 [角色素材接入指南](docs/princess-connect-integration.md)。

角色播放已接入 Animancer `7.3.0`，通过自定义 Spine 桥接统一管理播放时间、淡变与回调，操作和边界见 [动画开发指南](docs/animancer-spine-animation.md)。

已接入 QFramework `v1.0.246` 官方工具集，提供应用入口与资源、UI、音频等基础能力。
使用方式、版本来源和兼容修改见 [QFramework 接入指南](docs/qframework-integration.md)。

已接入资源引用与目录依赖检查、DOTween、ProBuilder 和 Memory Profiler，入口与用法见 [开发工具指南](docs/development-tools.md)。

已接入开发期 Hot Reload `1.13.25`，支持 Play 中修改已有方法并保留运行状态；使用范围、实测结果与 Debug 配置见 [开发期热重载指南](docs/hot-reload-development.md)。

已预接入 HybridCLR `9.0.3`，建立独立业务程序集与反射入口，可在 Editor / Mono 下开发和编译 DLL。
当前 Unity `6000.6.6f1` 不在该版本原生安装器支持列表中，IL2CPP 热更新尚未启用。
配置、边界和剩余条件见 [HybridCLR 接入指南](docs/hybridclr-integration.md)。

## 开发环境与打开方法

- Unity：`6000.6.6f1`（Unity 6.6）
- 模板：官方 3D URP 空白模板
- 渲染管线：Universal Render Pipeline（URP）
- 工程目录：本仓库根目录（包含 `Assets/`、`Packages/`、`ProjectSettings/`）

在 Unity Hub 中选择“添加磁盘中的项目”，选中仓库根目录，并使用对应版本的编辑器打开。首次打开需等待包解析和资源导入，然后打开 `Assets/BasePack/Scene/SampleScene.unity`。

点击 Play 后会自动创建 `ATFramework.Application`，Console 输出
`[ATFramework] QFramework application ready.`。当前要求 Play 时启用 Domain Reload；项目设置已配置。

提交项目资源、`.meta`、包清单与锁文件以及项目设置；`Library/`、`Temp/`、`Logs/` 和个人 IDE 设置由 `.gitignore` 忽略。

## 工程目录

本工程以 `Assets` 作为单游戏根目录，参考捣蛋鹅游戏目录内按用途分类的方式。

```text
Assets/
├── BasePack/         基础包内容：入口场景、Input 与 Rendering 配置
├── Load/             后续运行时按需加载的发布资源
├── unPack/           Script、Editor、Tests、ThirdParty 等开发内容
└── QFrameworkData/   QF 工具约定的自动配置目录
```

新增文件的放置规则与目录迁移说明见 [工程目录指南](docs/project-structure.md)。

## 设计文档

- [初版框架设计](docs/continuous-space-at-battle-framework-design-v0.1.md)
- [Demo 需求策划案](docs/demo-requirements-v0.1.md)

Demo 的范围和玩家行为以需求策划案为准，框架设计稿用于架构参考。

## AT 战斗样例

打开 `Assets/BasePack/Scene/ATBattleDemo.unity` 进入 Play。样例包含探索、原地 2v2、四种指令、AT、先制、胜利恢复与失败重试。

- [框架开发指南与操作方法](docs/battle-framework.md)
- [技能、效果与状态扩展](docs/battle-extension-guide.md)
- [本轮重构前后对照与设计原因](docs/battle-refactor-before-after.md)
- [实际验证记录与待人工验收项](docs/battle-framework-validation.md)
