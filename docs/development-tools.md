# 开发工具汇总

本页汇总项目已接入的编辑器扩展、第三方包和仓库级 CLI 工具，方便快速找到入口和边界。

## 工具一览

| 工具 | 位置 / 来源 | 用途 |
|---|---|---|
| 资源引用查看器 & 目录外部依赖检查 | `Assets/unPack/Editor/DevelopmentTools/` | 排查资产引用关系、反向查找和打包依赖边界（仅 Editor 编译） |
| DOTween `1.3.045`（基础免费版） | `Assets/unPack/ThirdParty/Demigiant/DOTween/` | UI 和表现补间动画 |
| ProBuilder `6.1.3` | `Packages/manifest.json` | 关卡几何原型搭建 |
| Memory Profiler `1.1.12` | `Packages/manifest.json` | 采集与对比 Editor / Player 内存快照 |
| Unity MCP (`com.coplaydev.unity-mcp`) | `Packages/manifest.json` | 面向 Unity 6 的 MCP 编辑器桥接 |
| LuBan `4.5.0` 导表工具链 | `Tools/BattleContent/` | 12 张 Excel 配置表导出、校验与 Actor 写表桥（详见 [工具 README](../Tools/BattleContent/README.md)） |
| C# 代码规范检查器 | `Tools/CodeStyle/` | 基于 Roslyn 的排版与中文 XML 注释检查（详见 [工具 README](../Tools/CodeStyle/README.md)） |
| 原生分配采集探针 | `Tools/BattlePerformance/` | macOS arm64 下的 `GC.Alloc` 同步分配统计插件（详见 [工具 README](../Tools/BattlePerformance/README.md)） |

## 1. 资源引用与目录外部依赖检查

### 查看资源引用（正/反向）

1. 在 Project 窗口选中任意资产或目录。
2. 打开 `ATFramework > 工具 > 资源引用查看器`，或右键 `ATFramework > 查看资源引用`。
3. 可切换“谁引用了它”和“它依赖什么”，双击树节点定位资产；移动或增删文件后点击“刷新引用图”。

引用图仅驻留内存，按需完整重建（基于 Unity `AssetDatabase` 直接依赖），遇到循环引用自动停止展开，显示上限 10,000 行 / 64 层。

### 检查目录外部依赖

1. 在 Project 窗口选中一个或多个目录。
2. 右键 `ATFramework > 检查目录外部依赖`，在 Console 查看排序后的外部依赖路径。

同时选中多个目录时会把它们视为同一集合，相互之间的引用不报为外部依赖。注意外部依赖不等于错误（例如 `Load` 引用公共 Shader 很正常），且字符串路径、反射或运行时加载不会被静态依赖扫描完全覆盖，不要直接据此删资源。

## 2. DOTween

- **程序集引用**：业务 `.asmdef` 需要 uGUI 等模块扩展方法时引用 `DOTween.Modules`；若开启了 `Override References`，同时添加 `DOTween.dll`。官方设置面板位于 `Tools > Demigiant > DOTween Utility Panel`；如需重置 DLL 导入平台设置，可执行 `ATFramework > 工具 > 配置 DOTween 导入`。
- **生命周期约定**：UI 补间建议配合 `.SetUpdate(true)`（允许暂停时继续播放）与 `.SetLink(gameObject, LinkBehaviour.KillOnDestroy)`，并在 `OnDisable` 中 `Kill()` 防止残留。不要依赖 Tween 的时长或完成回调驱动战斗逻辑结算。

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
        canvasGroup.alpha = 0f;
        tween = canvasGroup.DOFade(1f, 0.2f)
            .SetUpdate(true)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy);
    }

    private void OnDisable() => tween?.Kill();
}
```

## 3. ProBuilder 与 Memory Profiler

- **ProBuilder**：入口 `Tools > ProBuilder`，仅用于快速搭建白盒墙体、地面和通道。搭建后需检查 Collider 是否符合导航与规则墙约定。
- **Memory Profiler**：入口 `Window > Analysis > Memory Profiler`，建议在真实 Player 中分别采集进入战斗前、退出战斗后和多次重试后的快照做对比，排查资源或表现对象泄漏。

## 相关测试

Unity Test Runner 中的 `Assets/unPack/Tests/DevelopmentTools/` 覆盖了目录依赖边界、引用图刷新、ProBuilder 几何与 DOTween 暂停/销毁清理检查。
