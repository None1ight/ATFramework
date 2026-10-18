# ATFramework

面向 Unity 的连续空间、AT 时间轴驱动的战术战斗框架。

已初始化 Unity 3D URP 空白工程，战斗核心尚未实现。

## 开发环境与打开方法

- Unity：`6000.6.6f1`（Unity 6.6）
- 模板：官方 3D URP 空白模板
- 渲染管线：Universal Render Pipeline（URP）
- 工程目录：本仓库根目录（包含 `Assets/`、`Packages/`、`ProjectSettings/`）

在 Unity Hub 中选择“添加磁盘中的项目”，选中仓库根目录，并使用对应版本的编辑器打开。首次打开需等待包解析和资源导入，然后打开 `Assets/Scenes/SampleScene.unity`。

提交项目资源、`.meta`、包清单与锁文件以及项目设置；`Library/`、`Temp/`、`Logs/` 和个人 IDE 设置由 `.gitignore` 忽略。

## 设计文档

- [初版框架设计](docs/continuous-space-at-battle-framework-design-v0.1.md)
- [Demo 需求策划案](docs/demo-requirements-v0.1.md)

Demo 的范围和玩家行为以需求策划案为准，框架设计稿用于架构参考。
