# 开发工具接入与使用指南

## 概述

本工程接入资源引用查看器、目录外部依赖检查、DOTween、ProBuilder 和 Memory Profiler，分别用于素材整理、表现动画、验证地图制作和内存分析。编辑器工具独立编译，不进入 Player。

## 架构

| 内容 | 位置 | 作用范围 |
|---|---|---|
| 自有资源工具 | `Assets/unPack/Editor/DevelopmentTools` | Editor；改编自 hwgamemain 的 ReferenceFinder 与 DependenceChecker |
| DOTween 1.3.045 基础版 | `Assets/unPack/ThirdParty/Demigiant/DOTween` | 核心 DLL、独立 Modules 程序集、官方编辑器工具 |
| ProBuilder 6.1.3 | `Packages/manifest.json` | 地图原型和几何制作 |
| Memory Profiler 1.1.12 | `Packages/manifest.json` | 内存快照和对象分析 |
| ProBuilder 项目设置 | `ProjectSettings/Packages/com.unity.probuilder/Settings.json` | 官方工具自动生成的项目级默认配置 |
| 接入检查 | `Assets/unPack/Tests/DevelopmentTools` | Editor 依赖扫描检查、PlayMode 补间生命周期检查 |

DOTween 使用官方免费包，不包含 Pro。ProBuilder、Memory Profiler 由 Unity Package Manager 安装并维护锁文件。Odin、UniTask、Luban 和 Cinemachine 尚未纳入本批。

## 使用资源检查工具

### Step 1: 查看依赖与反向引用

1. 在 Project 中选中一个资源或目录。
2. 打开 `ATFramework > 工具 > 资源引用查看器`，或右键 `ATFramework > 查看资源引用`。
3. 切换“谁引用了它”和“它依赖什么”，双击树节点定位资产。
4. 修改、删除或移动资产后点击“刷新引用图”。

扫描使用 Unity AssetDatabase 的直接依赖，包含可索引的 Packages 资产。引用图只驻留内存，每次刷新完整重建，取消时保留上次成功结果；不再使用源工具的 BinaryFormatter 缓存。循环引用停止展开，树最多显示 10,000 行、64 层，超限会提示缩小选择。

### Step 2: 检查目录外部引用

1. 在 Project 中选择一个或多个目录。
2. 右键 `ATFramework > 检查目录外部依赖`。
3. 在 Console 查看排序后的外部路径。

多个选中目录视为一个整体。例如同时选中两个角色目录时，它们之间的依赖不会报告为外部依赖。目录按完整路径段判断，`A` 不会错误包含 `AB`。

> 外部依赖不等于违规依赖。`Load` 引用公共 Shader 可以是合理设计；字符串资源路径、反射和运行时下载不属于此扫描的完整覆盖范围。不要据此自动删除资源或判断最终包体。

## 使用 DOTween

### Step 1: 添加程序集引用

DOTween 核心是预编译 `DOTween.dll`，模块程序集为 `DOTween.Modules`。业务 `.asmdef` 需要 UI 等模块快捷方法时，添加 `DOTween.Modules` 引用；若该程序集启用了 Override References，还需显式添加 `DOTween.dll`。未使用补间的现有业务程序集无需添加引用。

官方设置入口为 `Tools > Demigiant > DOTween Utility Panel`。本工程已提供 Modules asmdef，并通过 Unity PluginImporter 保存运行时／Editor DLL 的平台设置；必要时可执行 `ATFramework > 工具 > 配置 DOTween 导入` 重新生成这两项设置。未导入 Pro 与示例场景。模块保持官方源文件，UIKit 所用 uGUI 支持默认启用；UI Toolkit 模块以官方宏控制，尚未启用。

### Step 2: 将补间绑定到表现对象

下面代码用于新增表现脚本，放在 `Assets/unPack/Script/Presentation`，添加上述模块引用后使用：

```csharp
using DG.Tweening;
using UnityEngine;

public sealed class PanelFade : MonoBehaviour
{
    [SerializeField] private CanvasGroup canvasGroup;
    private Tween tween;

    public void Show()
    {
        tween?.Kill();
        canvasGroup.alpha = 0;
        tween = canvasGroup.DOFade(1, 0.2f)
            .SetUpdate(true)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy);
    }

    private void OnDisable() => tween?.Kill();
}
```

`SetUpdate(true)` 让 UI 在 `Time.timeScale = 0` 时继续变化；对象隐藏时主动取消，对象销毁时由 Link 清理。伤害、逻辑位置、AT 顺序与行动完成由战斗规则决定，不能依赖 Tween 的秒数或回调作为结算权威。

## 使用地图与内存工具

| 目标 | 入口 | 操作 |
|---|---|---|
| 制作地图原型 | `Tools > ProBuilder` | 制作墙、地面、通道；根据碰撞方案检查 Collider，不假设所有 API 生成的形状都自动带碰撞体 |
| 分析内存 | `Window > Analysis > Memory Profiler` | 对同一 Player 采集进入战斗前、退出后、重复重试后的快照，比较残留对象及引用 |

ProBuilder 只制作几何，不负责移动预算、寻路和攻击视线规则。内存分析应标明 Editor 或 Player 来源；包压缩体积、内存占用和显存估算分别记录。

## 来源与本地调整

| 内容 | 来源／调整 |
|---|---|
| ReferenceFinder | hwgamemain `Assets/Editor/ReferenceFinder`；保留 IMGUI 树行与双击定位，添加命名空间、Unity 6.6 泛型 TreeView，重建引用图以避免旧缓存残留反向引用 |
| 目录检查 | hwgamemain `Assets/Editor/DependenceChecker.cs`；修正多目录合并边界、路径前缀与菜单校验 |
| DOTween | [官方 1.3.045 下载页](https://dotween.demigiant.com/download.php)；保留的官方文件保持原样，额外提供 Modules asmdef 与许可证页面副本；省略旧 `.mdb` 调试文件和一次性 DOTweenUpgradeManager 升级助手，避免新工程在无图形回归时弹迁移窗口 |
| 官方包 | [ProBuilder](https://docs.unity3d.com/Packages/com.unity.probuilder@6.1/manual/index.html)、[Memory Profiler](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html) |

## 验证记录

2026-10-20，Unity `6000.6.6f1` / macOS：

| 检查 | 结果 |
|---|---|
| 全量 EditMode | 19/19 通过；包括目录前缀、多目录边界、引用刷新与删除、窗口实例创建、ProBuilder 几何及现有应用／角色检查 |
| 全量 PlayMode | 5/5 通过；包括暂停时 UI 补间、销毁对象后清理 Tween，以及现有启动、资源和 Spine 检查 |
| macOS Mono Player | 入口 SampleScene 构建成功，实际启动输出应用就绪日志 |

日志与 NUnit XML 保存在本机 `work/tool-integration/`。批处理验证不代表交互式窗口布局、真实地图画面和 Player 内存快照已验收，这三项需在实际使用时验证。

官方 DOTween ZIP 的 SHA-256：`32eba5c48520a541775d00cb396e18975b83587ba79175dbb878d753725ba5d9`。

## 最佳实践

1. 移动资源时保留 `.meta`，移动后刷新引用图。
2. 保留 Unity 包清单、锁文件和官方插件许可证；更新时单独验证。
3. 不用 Tween、ActionKit 或真实秒数推进逻辑 AT。
4. 按会话、对象生命周期清理表现动画和资源；退出及重试后比较真实内存。
