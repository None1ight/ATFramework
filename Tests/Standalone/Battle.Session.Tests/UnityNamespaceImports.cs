// QFramework.cs imports these namespaces unconditionally, but wraps its actual Unity adapters in
// UNITY_5_6_OR_NEWER. This runner deliberately defines no Unity symbols and uses only QF's BCL code.
// Empty namespace anchors resolve the unused imports; no Unity type or method is simulated.
namespace UnityEngine { internal static class UnusedNamespaceImport { } }
namespace UnityEngine.SceneManagement { internal static class UnusedNamespaceImport { } }
