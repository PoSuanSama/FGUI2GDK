using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using ET.Analyzer.Custom;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ET.Analyzer
{
    /// <summary>
    /// FairyGUI 业务边界硬规则（Error，且标记 NotConfigurable）：
    /// ET0700 UI/业务程序集源码不得使用 UnityEngine.UI / UnityEngine.EventSystems / TMPro 命名空间下的类型与 using；
    /// ET0701 业务程序集不得直接调用 FairyGUI.UIPackage 的包生命周期、对象创建与资产提取 API；
    /// ET0702 业务程序集不得调用 GameObject.Find* 或 Resources.Load*；
    /// ET0800 Hotfix 程序集不得直接调用 FairyGUI.EventListener.Add/Remove，须经 FairyUIFormComponent.Listen 自动解绑；
    /// ET0801 Hotfix 程序集不得直接访问 Game.GameEntry / UnityGameFramework.Runtime.GameEntry；
    /// 以上规则若被 [SuppressMessage] 压制，由本分析器的 ET0703-ET0799 守卫反制。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class CustomUiBoundaryAnalyzer : DiagnosticAnalyzer
    {
        private const string UIPackageType = "FairyGUI.UIPackage";
        private const string EventListenerType = "FairyGUI.EventListener";
        private const string GameObjectType = "UnityEngine.GameObject";
        private const string ResourcesType = "UnityEngine.Resources";
        private const string SuppressMessageAttributeType = "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute";
        private const string HostGameEntryType = "Game.GameEntry";
        private const string FrameworkGameEntryType = "UnityGameFramework.Runtime.GameEntry";

        private static readonly ImmutableArray<string> ForbiddenUiNamespaces = ImmutableArray.Create(
            "UnityEngine.UI",
            "UnityEngine.EventSystems",
            "TMPro");

        private static readonly ImmutableArray<string> GameObjectLookupMethods = ImmutableArray.Create(
            "Find",
            "FindWithTag",
            "FindGameObjectsWithTag");

        private static readonly ImmutableArray<string> ResourcesLoadMethods = ImmutableArray.Create(
            "Load",
            "LoadAsync",
            "LoadAll");

        private static readonly ImmutableArray<string> UIPackageForbiddenMethodPrefixes = ImmutableArray.Create(
            "AddPackage",
            "RemovePackage",
            "CreateObject",
            "GetItemAsset");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            CustomUiForbiddenSourceUsageAnalyzerRule.Rule,
            CustomUiDirectPackageLifecycleAnalyzerRule.Rule,
            CustomBusinessForbiddenRuntimeLookupAnalyzerRule.Rule,
            CustomUiRawEventListenerAnalyzerRule.Rule,
            CustomHotfixForbiddenGameEntryAnalyzerRule.Rule)
            .AddRange(CustomUiSuppressionGuardAnalyzerRule.Rules);

        public override void Initialize(AnalysisContext context)
        {
            if (!AnalyzerGlobalSetting.EnableAnalyzer)
            {
                return;
            }

            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(AnalyzeCompilationStart);
        }

        private static void AnalyzeCompilationStart(CompilationStartAnalysisContext context)
        {
            string? assemblyName = context.Compilation.AssemblyName;
            bool isUiAssembly = AnalyzerHelper.IsAssemblyNeedAnalyze(assemblyName, CustomAnalyzeAssembly.Ui);
            bool isBusinessAssembly = AnalyzerHelper.IsAssemblyNeedAnalyze(assemblyName, CustomAnalyzeAssembly.Business);
            bool isHotfixAssembly = AnalyzerHelper.IsAssemblyNeedAnalyze(assemblyName, AnalyzeAssembly.AllHotfix);
            if (!isUiAssembly && !isBusinessAssembly && !isHotfixAssembly)
            {
                return;
            }

            if (isUiAssembly)
            {
                context.RegisterSyntaxNodeAction(
                    AnalyzeUiSymbolUsage,
                    SyntaxKind.IdentifierName,
                    SyntaxKind.GenericName,
                    SyntaxKind.UsingDirective);
            }

            if (isBusinessAssembly)
            {
                context.RegisterSyntaxNodeAction(AnalyzeInvocationExpression, SyntaxKind.InvocationExpression);
            }

            if (isHotfixAssembly)
            {
                context.RegisterSyntaxNodeAction(AnalyzeHotfixEventListenerInvocation, SyntaxKind.InvocationExpression);
                context.RegisterSyntaxNodeAction(AnalyzeHotfixGameEntryUsage, SyntaxKind.IdentifierName);
            }

            var suppressions = new ConcurrentBag<(Location Location, string CheckId)>();
            context.RegisterSemanticModelAction(semanticContext => AnalyzeSemanticModel(semanticContext, suppressions));
            context.RegisterCompilationEndAction(endContext => AnalyzeCompilationEnd(endContext, suppressions));
        }

        private static void AnalyzeSemanticModel(
            SemanticModelAnalysisContext context,
            ConcurrentBag<(Location Location, string CheckId)> suppressions)
        {
            SyntaxTree tree = context.SemanticModel.SyntaxTree;
            if (tree.FilePath.IsFilterPath(AnalyzerGlobalSetting.IgnorePathNames))
            {
                return;
            }

            foreach (AttributeSyntax attribute in tree.GetRoot(context.CancellationToken).DescendantNodes().OfType<AttributeSyntax>())
            {
                if (!IsSuppressMessageAttributeSyntax(attribute))
                {
                    continue;
                }

                if (context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol is not IMethodSymbol constructor ||
                    constructor.ContainingType?.ToDisplayString() != SuppressMessageAttributeType)
                {
                    continue;
                }

                if (!TryGetCheckId(attribute, context.SemanticModel, context.CancellationToken, out string checkId) ||
                    !IsGuardedRuleId(checkId))
                {
                    continue;
                }

                suppressions.Add((attribute.GetLocation(), checkId));
            }
        }

        private static void AnalyzeCompilationEnd(
            CompilationAnalysisContext context,
            ConcurrentBag<(Location Location, string CheckId)> suppressions)
        {
            if (suppressions.IsEmpty)
            {
                return;
            }

            var suppressedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach ((Location _, string checkId) in suppressions)
            {
                suppressedIds.Add(checkId);
            }

            DiagnosticDescriptor descriptor = CustomUiSuppressionGuardAnalyzerRule.Rule;
            foreach (DiagnosticDescriptor candidate in CustomUiSuppressionGuardAnalyzerRule.Rules)
            {
                if (!suppressedIds.Contains(candidate.Id))
                {
                    descriptor = candidate;
                    break;
                }
            }

            foreach ((Location location, string checkId) in suppressions)
            {
                context.ReportDiagnostic(Diagnostic.Create(descriptor, location, checkId));
            }
        }

        private static bool IsSuppressMessageAttributeSyntax(AttributeSyntax attribute)
        {
            string name = attribute.Name.ToString();
            return name.EndsWith("SuppressMessage", StringComparison.Ordinal) ||
                name.EndsWith("SuppressMessageAttribute", StringComparison.Ordinal);
        }

        private static bool TryGetCheckId(
            AttributeSyntax attribute,
            SemanticModel semanticModel,
            CancellationToken cancellationToken,
            out string checkId)
        {
            checkId = string.Empty;
            if (attribute.ArgumentList == null)
            {
                return false;
            }

            int positionalIndex = 0;
            foreach (AttributeArgumentSyntax argument in attribute.ArgumentList.Arguments)
            {
                if (argument.NameEquals != null)
                {
                    continue;
                }

                bool isCheckId = argument.NameColon != null
                    ? string.Equals(argument.NameColon.Name.Identifier.ValueText, "checkId", StringComparison.OrdinalIgnoreCase)
                    : positionalIndex == 1;
                positionalIndex++;

                if (!isCheckId)
                {
                    continue;
                }

                Optional<object?> constant = semanticModel.GetConstantValue(argument.Expression, cancellationToken);
                if (constant.HasValue && constant.Value is string value)
                {
                    checkId = value;
                    return true;
                }
            }

            return false;
        }

        private static bool IsGuardedRuleId(string checkId)
        {
            return checkId.Length == 6 &&
                (checkId.StartsWith("ET07", StringComparison.OrdinalIgnoreCase) ||
                    checkId.StartsWith("ET08", StringComparison.OrdinalIgnoreCase)) &&
                int.TryParse(checkId.Substring(2), out int number) &&
                number >= 700 && number <= 899;
        }

        private static void AnalyzeUiSymbolUsage(SyntaxNodeAnalysisContext context)
        {
            SyntaxNode node = context.Node;
            if (node.SyntaxTree.FilePath.IsFilterPath(AnalyzerGlobalSetting.IgnorePathNames))
            {
                return;
            }

            ISymbol? symbol;
            if (node is UsingDirectiveSyntax usingDirective)
            {
                if (usingDirective.Name == null)
                {
                    return;
                }

                symbol = context.SemanticModel.GetSymbolInfo(usingDirective.Name, context.CancellationToken).Symbol;
            }
            else
            {
                if (node.Ancestors().OfType<UsingDirectiveSyntax>().Any())
                {
                    return;
                }

                symbol = context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol;
                if (symbol is INamespaceSymbol)
                {
                    // 命名空间只在 using 指令处报一次，避免限定类型名（UnityEngine.UI.Button）产生重复诊断。
                    return;
                }
            }

            if (symbol == null || !IsInForbiddenUiNamespace(symbol))
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                CustomUiForbiddenSourceUsageAnalyzerRule.Rule,
                node.GetLocation(),
                symbol.ToDisplayString()));
        }

        private static bool IsInForbiddenUiNamespace(ISymbol symbol)
        {
            INamespaceSymbol? ns = symbol switch
            {
                INamespaceSymbol namespaceSymbol => namespaceSymbol,
                ITypeSymbol typeSymbol => typeSymbol.ContainingNamespace,
                _ => symbol.ContainingType?.ContainingNamespace ?? symbol.ContainingNamespace
            };

            string? nsName = ns?.ToDisplayString();
            if (string.IsNullOrEmpty(nsName))
            {
                return false;
            }

            foreach (string forbidden in ForbiddenUiNamespaces)
            {
                if (nsName == forbidden || nsName!.StartsWith(forbidden + ".", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AnalyzeInvocationExpression(SyntaxNodeAnalysisContext context)
        {
            if (context.Node.SyntaxTree.FilePath.IsFilterPath(AnalyzerGlobalSetting.IgnorePathNames))
            {
                return;
            }

            InvocationExpressionSyntax invocation = (InvocationExpressionSyntax)context.Node;
            if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
            {
                return;
            }

            string? containingType = method.ContainingType?.ToDisplayString();
            string methodName = method.Name;

            if (containingType == UIPackageType && IsForbiddenUIPackageMethod(methodName))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CustomUiDirectPackageLifecycleAnalyzerRule.Rule,
                    invocation.GetLocation(),
                    methodName));
                return;
            }

            if (containingType == GameObjectType && GameObjectLookupMethods.Contains(methodName))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CustomBusinessForbiddenRuntimeLookupAnalyzerRule.Rule,
                    invocation.GetLocation(),
                    "UnityEngine.GameObject." + methodName));
                return;
            }

            if (containingType == ResourcesType && ResourcesLoadMethods.Contains(methodName))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CustomBusinessForbiddenRuntimeLookupAnalyzerRule.Rule,
                    invocation.GetLocation(),
                    "UnityEngine.Resources." + methodName));
            }
        }

        private static bool IsForbiddenUIPackageMethod(string methodName)
        {
            foreach (string prefix in UIPackageForbiddenMethodPrefixes)
            {
                if (methodName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AnalyzeHotfixEventListenerInvocation(SyntaxNodeAnalysisContext context)
        {
            if (context.Node.SyntaxTree.FilePath.IsFilterPath(AnalyzerGlobalSetting.IgnorePathNames))
            {
                return;
            }

            InvocationExpressionSyntax invocation = (InvocationExpressionSyntax)context.Node;
            if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
            {
                return;
            }

            if (method.ContainingType?.ToDisplayString() != EventListenerType ||
                (method.Name != "Add" && method.Name != "Remove"))
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                CustomUiRawEventListenerAnalyzerRule.Rule,
                invocation.GetLocation(),
                EventListenerType,
                method.Name));
        }

        private static void AnalyzeHotfixGameEntryUsage(SyntaxNodeAnalysisContext context)
        {
            if (context.Node.SyntaxTree.FilePath.IsFilterPath(AnalyzerGlobalSetting.IgnorePathNames))
            {
                return;
            }

            if (context.Node.Ancestors().OfType<UsingDirectiveSyntax>().Any())
            {
                return;
            }

            if (context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol is not INamedTypeSymbol type)
            {
                return;
            }

            string typeName = type.ToDisplayString();
            if (typeName != HostGameEntryType && typeName != FrameworkGameEntryType)
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                CustomHotfixForbiddenGameEntryAnalyzerRule.Rule,
                context.Node.GetLocation(),
                typeName));
        }
    }
}
