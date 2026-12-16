using System.Collections.Immutable;
using ET.Analyzer;
using ET.Analyzer.Custom;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ET.Analyzer.Tests;

/// <summary>
/// 无外部测试框架依赖的分析器回归测试。
/// 用法：dotnet run --project Share/Analyzer.Tests/Share.Analyzer.Tests.csproj
/// 退出码 0 表示全部通过；任何断言失败返回 1，可直接作为 CI 门禁。
/// </summary>
internal static class Program
{
    private const string Stubs = """
        namespace FairyGUI
        {
            public delegate void EventCallback0();
            public delegate void EventCallback1(EventContext context);
            public class EventContext { }
            public class EventListener
            {
                public void Add(EventCallback0 callback) { }
                public void Add(EventCallback1 callback) { }
                public void Remove(EventCallback0 callback) { }
                public void Remove(EventCallback1 callback) { }
            }
            public static class UIPackage
            {
                public static void AddPackage(string packageName) { }
                public static void RemovePackage(string packageName) { }
                public static object CreateObject(string packageName, string componentName) { return null!; }
                public static object CreateObjectFromURL(string url) { return null!; }
                public static object GetItemAsset(string packageName, string resName) { return null!; }
                public static string GetName(string packageName) { return packageName; }
            }
            public static class EventBinder
            {
                public static void Listen(EventListener listener, EventCallback0 callback) { }
            }
        }
        namespace UnityEngine
        {
            public class Object { }
            public class Component : Object { }
            public class GameObject : Object
            {
                public static GameObject Find(string name) { return null!; }
                public static GameObject FindWithTag(string tag) { return null!; }
                public static GameObject[] FindGameObjectsWithTag(string tag) { return null!; }
                public T AddComponent<T>() where T : Component, new() { return new T(); }
            }
            public static class Resources
            {
                public static Object Load(string path) { return null!; }
                public static Object LoadAsync(string path) { return null!; }
                public static Object[] LoadAll(string path) { return null!; }
                public static void UnloadAsset(Object asset) { }
            }
            public static class Debug
            {
                public static void Log(object message) { }
            }
            public struct Color { }
        }
        namespace UnityEngine.UI
        {
            public class Button : UnityEngine.Component { }
            public class Image : UnityEngine.Component { }
        }
        namespace UnityEngine.EventSystems
        {
            public class EventSystem : UnityEngine.Component { }
        }
        namespace TMPro
        {
            public class TMP_Text : UnityEngine.Component { }
        }
        namespace Game
        {
            public static class GameEntry { public static int Camera; }
        }
        namespace UnityGameFramework.Runtime
        {
            public static class GameEntry { public static int Camera; }
        }
        """;

    private static readonly string[] GuardedUiDiagnosticPrefixes = ["ET07", "ET08"];
    private static readonly MetadataReference[] References = CreateReferences();
    private static int s_Failures;

    private static async Task<int> Main()
    {
        // ET0700：UI/业务程序集禁止引用 UGUI/TMPro。
        await Run(
            "ET0700: using UnityEngine.UI is rejected in UI assembly",
            "Game.ET.Code.HotfixView",
            "ET0700Test.cs",
            "using UnityEngine.UI;\npublic class View { }",
            ["ET0700"]);

        await Run(
            "ET0700: qualified UGUI type usage is rejected",
            "Game",
            "ET0700Test.cs",
            "public class View { public UnityEngine.UI.Image Image; }",
            ["ET0700"]);

        await Run(
            "ET0700: TMPro is rejected in business assembly",
            "Game.ET.Code.ModelView",
            "ET0700Test.cs",
            "public class View { public TMPro.TMP_Text Label; }",
            ["ET0700"]);

        await Run(
            "ET0700: UnityEngine.EventSystems is rejected",
            "Game.Hot.Code",
            "ET0700Test.cs",
            "using UnityEngine.EventSystems;\npublic class View { }",
            ["ET0700"]);

        await Run(
            "ET0700: non-UI Unity and FairyGUI types stay allowed",
            "Game.ET.Code.ModelView",
            "ET0700Test.cs",
            "public class View { public UnityEngine.Color Color; public FairyGUI.EventListener Listener = null!; }",
            []);

        await Run(
            "ET0700: editor assembly is outside the UI rule scope",
            "Game.Editor",
            "ET0700Test.cs",
            "using UnityEngine.UI;\npublic class EditorTool { }",
            []);

        await Run(
            "ET0700: generated Model/Generate path is ignored",
            "Game.ET.Code.Model",
            "Unity/Assets/Scripts/Game/ET/Code/Model/Generate/Client/Generated.cs",
            "using UnityEngine.UI;\npublic class GeneratedView { }",
            []);

        // ET0701：业务程序集禁止绕过 FairyUIManager 直调 UIPackage 生命周期、对象创建与资产提取。
        await Run(
            "ET0701: AddPackage and RemovePackage are rejected",
            "Game.ET.Code.ModelView",
            "ET0701Test.cs",
            "public static class PackageTest { public static void Run() { FairyGUI.UIPackage.AddPackage(\"pkg\"); FairyGUI.UIPackage.RemovePackage(\"pkg\"); } }",
            ["ET0701", "ET0701"]);

        await Run(
            "ET0701: CreateObject/CreateObjectFromURL/GetItemAsset are rejected",
            "Game.ET.Code.ModelView",
            "ET0701Test.cs",
            "public static class PackageTest { public static void Run() { FairyGUI.UIPackage.CreateObject(\"pkg\", \"comp\"); FairyGUI.UIPackage.CreateObjectFromURL(\"url\"); FairyGUI.UIPackage.GetItemAsset(\"pkg\", \"comp\"); } }",
            ["ET0701", "ET0701", "ET0701"]);

        await Run(
            "ET0701: unrelated UIPackage query stays allowed",
            "Game.ET.Code.HotfixView",
            "ET0701Test.cs",
            "public static class PackageTest { public static string Run() { return FairyGUI.UIPackage.GetName(\"pkg\"); } }",
            []);

        // ET0702：业务程序集禁止隐式查找和资源加载。
        await Run(
            "ET0702: GameObject.Find* and Resources.Load* are rejected",
            "Game.Hot.Code",
            "ET0702Test.cs",
            """
            public static class LookupTest
            {
                public static void Run()
                {
                    UnityEngine.GameObject.Find("a");
                    UnityEngine.GameObject.FindWithTag("a");
                    UnityEngine.GameObject.FindGameObjectsWithTag("a");
                    UnityEngine.Resources.Load("a");
                    UnityEngine.Resources.LoadAsync("a");
                    UnityEngine.Resources.LoadAll("a");
                }
            }
            """,
            ["ET0702", "ET0702", "ET0702", "ET0702", "ET0702", "ET0702"]);

        await Run(
            "ET0702: AddComponent and UnloadAsset stay allowed",
            "Game.Hot.Code",
            "ET0702Test.cs",
            "public static class LookupTest { public static void Run() { new UnityEngine.GameObject().AddComponent<UnityEngine.Component>(); UnityEngine.Resources.UnloadAsset(null!); } }",
            []);

        await Run(
            "ET0702: HotfixView is covered as a business assembly",
            "Game.ET.Code.HotfixView",
            "ET0702Test.cs",
            "public static class LookupTest { public static void Run() { UnityEngine.GameObject.Find(\"a\"); } }",
            ["ET0702"]);

        // ET0800：Hotfix 程序集禁止裸调 EventListener.Add/Remove。
        await Run(
            "ET0800: direct EventListener.Add/Remove is rejected in HotfixView",
            "Game.ET.Code.HotfixView",
            "ET0800Test.cs",
            """
            public class EventTest
            {
                public void Run(FairyGUI.EventListener listener)
                {
                    FairyGUI.EventCallback0 callback = null!;
                    listener.Add(callback);
                    listener.Remove(callback);
                }
            }
            """,
            ["ET0800", "ET0800"]);

        await Run(
            "ET0800: Hotfix assembly is covered",
            "Hotfix",
            "ET0800Test.cs",
            "public class EventTest { public void Run(FairyGUI.EventListener listener) { FairyGUI.EventCallback1 callback = null!; listener.Add(callback); } }",
            ["ET0800"]);

        await Run(
            "ET0800: helper wrapper is allowed",
            "Game.ET.Code.HotfixView",
            "ET0800Test.cs",
            "public class EventTest { public void Run(FairyGUI.EventListener listener) { FairyGUI.EventCallback0 callback = null!; FairyGUI.EventBinder.Listen(listener, callback); } }",
            []);

        await Run(
            "ET0800: ModelView is not a Hotfix assembly",
            "Game.ET.Code.ModelView",
            "ET0800Test.cs",
            "public class EventTest { public void Run(FairyGUI.EventListener listener) { FairyGUI.EventCallback0 callback = null!; listener.Add(callback); } }",
            []);

        // ET0703-ET0799：禁止 SuppressMessage 压制硬规则。
        await Run(
            "ET0703: suppressing ET0700 triggers the guard",
            "Game.ET.Code.ModelView",
            "ET0703Test.cs",
            """
            using System.Diagnostics.CodeAnalysis;
            using UnityEngine.UI;
            [SuppressMessage("Custom", "ET0700")]
            public class SuppressedView { }
            """,
            ["ET0700", "ET0703"]);

        await Run(
            "ET0703: suppressing ET0800 triggers the guard",
            "Game.ET.Code.HotfixView",
            "ET0703Test.cs",
            """
            using System.Diagnostics.CodeAnalysis;
            [SuppressMessage("Custom", "ET0800")]
            public class EventTest
            {
                public void Run(FairyGUI.EventListener listener) { FairyGUI.EventCallback0 callback = null!; listener.Add(callback); }
            }
            """,
            ["ET0703"]);

        await Run(
            "ET0799: suppressing ET0700, ET0703 and ET0704 falls through to ET0705",
            "Game.ET.Code.ModelView",
            "ET0703Test.cs",
            """
            using System.Diagnostics.CodeAnalysis;
            using UnityEngine.UI;
            [SuppressMessage("Custom", "ET0700")]
            [SuppressMessage("Custom", "ET0703")]
            [SuppressMessage("Custom", "ET0704")]
            public class SuppressedView { }
            """,
            ["ET0700", "ET0705", "ET0705", "ET0705"]);

        await Run(
            "ET0703: unrelated SuppressMessage does not trigger the guard",
            "Game.ET.Code.ModelView",
            "ET0703Test.cs",
            "using System.Diagnostics.CodeAnalysis;\n[SuppressMessage(\"Custom\", \"ET0502\")]\npublic class SuppressedOther { }",
            []);

        await Run(
            "ET0700: pragma cannot silence the hard rule",
            "Game.ET.Code.ModelView",
            "ET0700Test.cs",
            "#pragma warning disable ET0700\nusing UnityEngine.UI;\n#pragma warning restore ET0700\npublic class View { }",
            ["ET0700"]);

        // ET0801：Hotfix/HotfixView 禁止直接访问宿主 GameEntry。
        await Run(
            "ET0801: HotfixView direct Game.GameEntry access is rejected",
            "Game.ET.Code.HotfixView",
            "ET0801Test.cs",
            "using Game;\npublic static class Probe { public static int Run() { return GameEntry.Camera; } }",
            ["ET0801"]);

        await Run(
            "ET0801: UnityGameFramework.Runtime.GameEntry is rejected in Hotfix",
            "Game.ET.Code.Hotfix",
            "ET0801Test.cs",
            "public static class Probe { public static int Run() { return UnityGameFramework.Runtime.GameEntry.Camera; } }",
            ["ET0801"]);

        await Run(
            "ET0801: ModelView GameEntry access stays allowed",
            "Game.ET.Code.ModelView",
            "ET0801Test.cs",
            "using Game;\npublic static class Probe { public static int Run() { return GameEntry.Camera; } }",
            []);

        await Run(
            "ET0801: Editor GameEntry access stays allowed",
            "Game.Editor",
            "ET0801Test.cs",
            "using Game;\npublic static class Probe { public static int Run() { return GameEntry.Camera; } }",
            []);

        await Run(
            "ET0703: suppressing ET0801 triggers the guard",
            "Game.ET.Code.HotfixView",
            "ET0801Test.cs",
            "using System.Diagnostics.CodeAnalysis;\nusing Game;\n[SuppressMessage(\"Custom\", \"ET0801\")]\npublic static class Probe { public static int Run() { return GameEntry.Camera; } }",
            ["ET0703"]);

        // ET0502/ET0505/ET0506：移除旧豁免特性后，命名/日志/字符串拼接规则不可被特性绕过。
        await Run(
            "ET0505: legacy IgnoreLogMethod on class no longer suppresses Debug.Log",
            "Game",
            "ET0505LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method)]
                public sealed class IgnoreLogMethodAttribute : System.Attribute { }
                [IgnoreLogMethod]
                public static class Probe { public static void Run() { UnityEngine.Debug.Log("x"); } }
            }
            """,
            ["ET0505"],
            new CustomLogMethodAnalyzer(),
            ["ET05"]);

        await Run(
            "ET0505: legacy IgnoreLogMethod on method no longer suppresses Debug.Log",
            "Game",
            "ET0505LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Method)]
                public sealed class IgnoreLogMethodAttribute : System.Attribute { }
                public static class Probe { [IgnoreLogMethod] public static void Run() { UnityEngine.Debug.Log("x"); } }
            }
            """,
            ["ET0505"],
            new CustomLogMethodAnalyzer(),
            ["ET05"]);

        await Run(
            "ET0506: legacy IgnoreStringConcat on method no longer suppresses string +",
            "Game",
            "ET0506LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Method)]
                public sealed class IgnoreStringConcatAttribute : System.Attribute { }
                public static class Probe { [IgnoreStringConcat] public static string Run() { return "a" + "b"; } }
            }
            """,
            ["ET0506"],
            new CustomStringConcatAnalyzer(),
            ["ET05"]);

        await Run(
            "ET0506: legacy IgnoreStringConcat on class no longer suppresses string.Format",
            "Game",
            "ET0506LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method)]
                public sealed class IgnoreStringConcatAttribute : System.Attribute { }
                [IgnoreStringConcat]
                public static class Probe { public static string Run() { return string.Format("{0}", 1); } }
            }
            """,
            ["ET0506"],
            new CustomStringConcatAnalyzer(),
            ["ET05"]);

        await Run(
            "ET0502: legacy IgnoreFieldDeclaration no longer suppresses field naming",
            "Game",
            "ET0502LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Field)]
                public sealed class IgnoreFieldDeclarationAttribute : System.Attribute { }
                public static class Probe { [IgnoreFieldDeclaration] public static int badName; }
            }
            """,
            ["ET0502"],
            new CustomDeclarationAnalyzer(),
            ["ET05"]);

        await Run(
            "ET0502: legacy IgnorePropertyDeclaration no longer suppresses property naming",
            "Game",
            "ET0502LegacyTest.cs",
            """
            namespace Game
            {
                [System.AttributeUsage(System.AttributeTargets.Property)]
                public sealed class IgnorePropertyDeclarationAttribute : System.Attribute { }
                public static class Probe { [IgnorePropertyDeclaration] public static int badName { get; set; } }
            }
            """,
            ["ET0502"],
            new CustomDeclarationAnalyzer(),
            ["ET05"]);

        Console.WriteLine();
        Console.WriteLine(s_Failures == 0 ? "ALL ANALYZER TESTS PASSED" : $"ANALYZER TEST FAILURES: {s_Failures}");
        return s_Failures == 0 ? 0 : 1;
    }

    private static async Task Run(
        string name,
        string assemblyName,
        string filePath,
        string source,
        string[] expectedDiagnosticIds,
        DiagnosticAnalyzer? analyzer = null,
        string[]? diagnosticPrefixes = null)
    {
        SyntaxTree[] trees =
        [
            CSharpSyntaxTree.ParseText(Stubs, new CSharpParseOptions(LanguageVersion.CSharp9), path: "Stubs.cs"),
            CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp9), path: filePath),
        ];

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));

        Diagnostic[] compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (compileErrors.Length > 0)
        {
            Fail(name, "test source does not compile:\n" + string.Join("\n", compileErrors.Select(e => "  " + e)));
            return;
        }

        analyzer ??= new CustomUiBoundaryAnalyzer();
        diagnosticPrefixes ??= GuardedUiDiagnosticPrefixes;
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(analyzer));
        ImmutableArray<Diagnostic> diagnostics = await withAnalyzers.GetAllDiagnosticsAsync();
        Diagnostic[] actual = diagnostics
            .Where(d => diagnosticPrefixes.Any(prefix => d.Id.StartsWith(prefix, StringComparison.Ordinal)))
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ThenBy(d => d.Location.SourceSpan.Start)
            .ToArray();

        string[] expected = expectedDiagnosticIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        string[] actualIds = actual.Select(d => d.Id).ToArray();
        if (!expected.SequenceEqual(actualIds))
        {
            Fail(name, $"expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actualIds)}]\n"
                + string.Join("\n", actual.Select(d => $"  {d.Id} {d.Severity} suppressed={d.IsSuppressed}: {d.GetMessage()}")));
            return;
        }

        foreach (Diagnostic diagnostic in actual)
        {
            if (diagnostic.Severity != DiagnosticSeverity.Error || diagnostic.IsSuppressed)
            {
                Fail(name, $"{diagnostic.Id} must be an unsuppressed Error, got {diagnostic.Severity}, IsSuppressed={diagnostic.IsSuppressed}");
                return;
            }
        }

        Console.WriteLine($"PASS {name} -> [{string.Join(", ", actualIds)}]");
    }

    private static void Fail(string name, string message)
    {
        s_Failures++;
        Console.WriteLine($"FAIL {name}\n{message}");
    }

    private static MetadataReference[] CreateReferences()
    {
        string trustedPlatformAssemblies = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is unavailable.");
        return trustedPlatformAssemblies
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();
    }
}
