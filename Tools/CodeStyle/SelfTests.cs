namespace ATFramework.CodeStyle
{
    /// <summary>用固定小样例验证误报边界；无需第三方测试框架或业务程序集。</summary>
    internal static class SelfTests
    {
        /// <summary>运行工具契约自检，并返回可用于自动化的退出码。</summary>
        internal static int Run()
        {
            int failed = 0;
            failed += AssertRules("合法 for 和字符串分号", """
                /// <summary>合法样例。</summary>
                public class Sample
                {
                    /// <summary>演示合法循环。</summary>
                    public void Run()
                    {
                        for (int left = 0, right = 3; left < right; left++)
                        {
                            System.Console.WriteLine("a;b;c");
                        }
                    }
                }
                """, []);
            failed += AssertRules("压行和多变量", """
                class Sample
                {
                    void Run()
                    {
                        int left = 0, right = 1;
                        left++; right++;
                    }
                }
                """, ["LAY002", "LAY004", "DOC001"]);
            failed += AssertRules("缺少完整执行体", """
                class Sample
                {
                    void Run(bool ready)
                    {
                        if (ready)
                            System.Console.WriteLine("ready");
                    }
                }
                """, ["LAY003", "DOC001"]);
            failed += AssertRules("错误 XML", """
                /// <summary>错误闭合。</remarks>
                class Sample
                {
                }
                """, ["DOC004", "DOC001"]);
            failed += AssertRules("错误参数和返回标签", """
                /// <summary>参数校验样例。</summary>
                class Sample
                {
                    /// <summary>执行操作。</summary>
                    /// <param name="missing">不存在的参数。</param>
                    /// <returns>无返回值。</returns>
                    public void Run(int value)
                    {
                    }
                }
                """, ["DOC005"]);
            failed += AssertRules("字段中文说明", """
                /// <summary>字段校验样例。</summary>
                class Sample
                {
                    private int value;
                }
                """, ["DOC002"]);
            failed += AssertRules("排版阶段跳过文档", """
                class Sample
                {
                    public void Run()
                    {
                    }
                }
                """, [], layoutOnly: true);
            failed += AssertRules("嵌套三元", """
                class Sample
                {
                    private int Value => true ? (false ? 1 : 2) : 3;
                }
                """, ["LAY007", "DOC001"]);
            failed += AssertRules("语法错误", """
                class Sample
                {
                    void Run(
                }
                """, ["SYN001", "DOC001"]);
            failed += AssertSnapshots();
            Console.WriteLine($"自检完成，失败 {failed} 项。");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>比较规则集合，并确保没有未声明的额外误报。</summary>
        private static int AssertRules(
            string name,
            string source,
            IReadOnlyList<string> expected,
            bool layoutOnly = false)
        {
            SourceFile file = new SourceFile("Fixture.cs", source + "\n");
            string[] actual = new StyleChecker(layoutOnly).Check(file)
                .Select(diagnostic => diagnostic.Rule).Distinct().Order(StringComparer.Ordinal).ToArray();
            string[] sortedExpected = expected.Order(StringComparer.Ordinal).ToArray();
            bool passed = actual.SequenceEqual(sortedExpected, StringComparer.Ordinal);
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}: {string.Join(", ", actual)}");
            return passed ? 0 : 1;
        }

        /// <summary>验证拆文件和方法体改动不影响 API，机械展开得到同一语法快照。</summary>
        private static int AssertSnapshots()
        {
            SourceFile before = new SourceFile("Before.cs", """
                namespace Example;
                public class Sample
                {
                    public int Left = 0, Right = 1;
                    public int Run(bool ready) => ready ? 1 : 0;
                }
                """);
            SourceFile after = new SourceFile("Moved/After.cs", """
                namespace Example;
                public class Sample
                {
                    public int Left = 0;
                    public int Right = 1;

                    public int Run(bool ready)
                    {
                        return ready ? 1 : 0;
                    }
                }
                """);
            bool apiPassed = Snapshots.CreateApiManifest([before]).SequenceEqual(Snapshots.CreateApiManifest([after]));
            bool syntaxPassed = Snapshots.Create([before]).Syntax[0].Sha256 == Snapshots.Create([after]).Syntax[0].Sha256;
            Console.WriteLine($"{(apiPassed ? "PASS" : "FAIL")} API 忽略路径、注释、声明展开和方法体");
            Console.WriteLine($"{(syntaxPassed ? "PASS" : "FAIL")} 机械展开语法快照");
            return (apiPassed ? 0 : 1) + (syntaxPassed ? 0 : 1);
        }
    }
}
