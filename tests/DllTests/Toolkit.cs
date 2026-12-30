using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Xunit;

/// <summary>The built ModdingToolkit.dll of one edition: net472 (Steam) or net6.0 (Game Pass).</summary>
internal static class Toolkit
{
    public static readonly TheoryData<string> Editions = new TheoryData<string> { "net472", "net6.0" };

    private static readonly Dictionary<string, ModuleDefinition> read = new Dictionary<string, ModuleDefinition>();

    private static string Source([CallerFilePath] string path = null) => path;

    public static ModuleDefinition Dll(string edition)
    {
        lock (read)
        {
            if (read.TryGetValue(edition, out var module)) return module;
            var dll = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Source()), "../../src/ModdingToolkit/bin/Release", edition, "ModdingToolkit.dll"));
            Assert.True(File.Exists(dll), "build the toolkit first: " + dll);
            return read[edition] = ModuleDefinition.ReadModule(dll);
        }
    }

    public static TypeDefinition Type(string edition, string name)
    {
        var type = Dll(edition).GetType("ModdingToolkit." + name);
        Assert.True(type != null, "no type " + name);
        return type;
    }

    /// <summary>"Type::Member" of everything a method of this name calls or reads, its lambdas not included.</summary>
    public static List<string> Uses(string edition, string type, string method)
    {
        var methods = Type(edition, type).Methods.Where(m => m.Name == method && m.HasBody).ToList();
        Assert.True(methods.Count > 0, $"no method {type}.{method}");
        return methods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MemberReference>()
            .Where(r => r.DeclaringType != null).Select(r => r.DeclaringType.Name + "::" + r.Name).ToList();
    }
}
