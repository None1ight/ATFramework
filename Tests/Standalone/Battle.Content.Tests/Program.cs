using System;
using System.IO;
using System.Text.Json;
using ATFramework.Battle.Content;

internal static class Program
{
    private static int Main(string[] arguments)
    {
        if (arguments.Length >= 3 && arguments[0] == "test")
        {
            return ContentTests.Run(arguments[1], arguments[2]);
        }

        if (arguments.Length >= 5 && arguments[0] == "smoke")
        {
            return ContentTests.Smoke(arguments[1], arguments[2], arguments[3], int.Parse(arguments[4]));
        }

        if (arguments.Length >= 3 && arguments[0] == "conditions")
        {
            return ContentTests.ConditionSmoke(arguments[1], arguments[2]);
        }

        if (arguments.Length >= 3 && arguments[0] == "remove-buff")
        {
            return ContentTests.RemoveBuffSmoke(arguments[1], arguments[2]);
        }

        if (arguments.Length >= 3 && arguments[0] == "validate")
        {
            try
            {
                var content = Load(arguments[1]);
                Write(arguments[2], new { Success = true, content.ContentHash, Diagnostics = Array.Empty<object>(), Encounters = content.EncounterIds });
                return 0;
            }
            catch (BattleContentLoadException exception)
            {
                Write(arguments[2], new { Success = false, exception.Diagnostics });
                return 1;
            }
            catch (Exception exception)
            {
                Write(arguments[2], new
                {
                    Success = false,
                    Diagnostics = new[] { new BattleContentDiagnostic("AdapterFailure", new BattleContentSource("", "", "", "", "", ""), exception.ToString(), Array.Empty<string>()) }
                });
                return 1;
            }
        }

        Console.Error.WriteLine("使用 validate|test|conditions|remove-buff <Generated目录> <结果JSON> 或 smoke <Generated目录> <结果JSON> <能力ID> <预期伤害>");
        return 2;
    }

    internal static BattleFrozenContent Load(string directory)
    {
        return BattleContentLoader.Load(name => File.ReadAllBytes(Path.Combine(directory, "Bin", name + ".bytes")));
    }

    internal static void Write(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}
