using Microsoft.CodeAnalysis;

namespace ET.Analyzer.Custom
{
    public static class CustomOnlyUniTaskAnalyzerRule
    {
        private const string Title = "请使用UniTask，不要使用其他Task";

        private const string MessageFormat = "请使用UniTask，不要使用其他Task";

        private const string Description = "请使用UniTask，不要使用其他Task.";

        public static readonly DiagnosticDescriptor Rule =
                new DiagnosticDescriptor(CustomDiagnosticIds.OnlyUniTaskAnalyzerRuleId,
                    Title,
                    MessageFormat,
                    DiagnosticCategories.Custom,
                    DiagnosticSeverity.Error,
                    true,
                    Description);
    }

    public static class CustomDeclarationUpperAnalyzerRule
    {
        private const string Title = "{0} '{1}' 命名开头需要大写";

        private const string MessageFormat = "{0} '{1}' 命名开头需要大写";

        private const string Description = "{0} '{1}' 命名开头需要大写.";

        public static readonly DiagnosticDescriptor Rule =
                new DiagnosticDescriptor(CustomDiagnosticIds.DeclarationUpperAnalyzerRuleId,
                    Title,
                    MessageFormat,
                    DiagnosticCategories.Custom,
                    DiagnosticSeverity.Error,
                    true,
                    Description);
    }

    public static class CustomDeclarationLowerAnalyzerRule
    {
        private const string Title = "{0} '{1}' 命名开头需要小写";

        private const string MessageFormat = "{0} '{1}' 命名开头需要小写";

        private const string Description = "{0} '{1}' 命名开头需要小写.";

        public static readonly DiagnosticDescriptor Rule =
                new DiagnosticDescriptor(CustomDiagnosticIds.DeclarationLowerAnalyzerRuleId,
                    Title,
                    MessageFormat,
                    DiagnosticCategories.Custom,
                    DiagnosticSeverity.Error,
                    true,
                    Description);
    }

    public static class CustomDeclarationEndCant_AnalyzerRule
    {
        private const string Title = "{0} '{1}' 命名不能'_'结尾";

        private const string MessageFormat = "{0} '{1}' 命名不能'_'结尾";

        private const string Description = "{0} '{1}' 命名不能'_'结尾.";

        public static readonly DiagnosticDescriptor Rule =
                new DiagnosticDescriptor(CustomDiagnosticIds.DeclarationEndCant_AnalyzerRuleId,
                    Title,
                    MessageFormat,
                    DiagnosticCategories.Custom,
                    DiagnosticSeverity.Error,
                    true,
                    Description);
    }

    public static class CustomLogMethodAnalyzerRule
    {
        private const string Title = "请使用UnityGameFramework.Runtime.Log，不要使用UnityEngine.Debug";
        private const string MessageFormat = "请使用UnityGameFramework.Runtime.Log，不要使用UnityEngine.Debug";
        private const string Description = "请使用UnityGameFramework.Runtime.Log，不要使用UnityEngine.Debug.";
        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.LogMethodAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description);
    }

    public static class CustomStringConcatAnalyzerRule
    {
        private const string Title = "请使用GameFramework.Utility.Text.Format，不要使用'+'、'string.Format'、'string.Concat'";
        private const string MessageFormat = "请使用GameFramework.Utility.Text.Format，不要使用'{0}'";
        private const string Description = "请使用GameFramework.Utility.Text.Format，不要使用'+'、'string.Format'、'string.Concat'.";
        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.StringConcatAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description);
    }

    public static class CustomUiSuppressionGuardAnalyzerRule
    {
        public const int GuardRuleCount = 97;

        private const string Title = "禁止压制 FairyGUI UI 硬规则";
        private const string MessageFormat = "检测到 SuppressMessage 试图压制 FairyGUI UI 硬规则（{0}）；该规则为不可 suppress 的硬规则";
        private const string Description = "ET0700-ET0702、ET0800、ET0801 为不可 suppress 的硬规则，任何 SuppressMessage 压制尝试都会触发 ET0703-ET0799 中未被压制的硬错误.";

        public static readonly DiagnosticDescriptor Rule = CreateRule(CustomDiagnosticIds.UiSuppressionGuardAnalyzerRuleId);

        public static readonly DiagnosticDescriptor[] Rules = CreateRules();

        private static DiagnosticDescriptor[] CreateRules()
        {
            DiagnosticDescriptor[] rules = new DiagnosticDescriptor[GuardRuleCount];
            for (int i = 0; i < rules.Length; i++)
            {
                rules[i] = CreateRule($"ET{703 + i:0000}");
            }

            return rules;
        }

        private static DiagnosticDescriptor CreateRule(string id)
        {
            return new DiagnosticDescriptor(id,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
        }
    }

    public static class CustomUiForbiddenSourceUsageAnalyzerRule
    {
        private const string Title = "UI/业务代码禁止使用 UGUI/TMPro 类型";
        private const string MessageFormat = "禁止使用 UGUI/TMPro 类型 '{0}'；FairyGUI 是唯一 UI 后端，请改用 FairyGUI";
        private const string Description = "Game 与业务程序集禁止在源码中引用 UnityEngine.UI、UnityEngine.EventSystems、TMPro 命名空间下的任何类型（含 using），防止 UGUI/TMPro 回流.";
        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.UiForbiddenSourceUsageAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
    }

    public static class CustomUiDirectPackageLifecycleAnalyzerRule
    {
        private const string Title = "禁止业务代码绕过 FairyGUI 包管理器";
        private const string MessageFormat = "禁止业务代码直接调用 FairyGUI.UIPackage.{0}；包生命周期与对象创建只能由 FairyUIManager 统一管理";
        private const string Description = "业务程序集禁止直调 UIPackage 的 AddPackage/RemovePackage/CreateObject/GetItemAsset 系列方法，避免绕过资源租约、引用计数与统一销毁.";
        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.UiDirectPackageLifecycleAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
    }

    public static class CustomBusinessForbiddenRuntimeLookupAnalyzerRule
    {
        private const string Title = "业务代码禁止隐式运行时查找与资源加载";
        private const string MessageFormat = "业务代码禁止调用 '{0}'；请通过显式注入/资源组件获取依赖";
        private const string Description = "业务程序集禁止调用 GameObject.Find* 与 Resources.Load*，避免隐式场景/资源耦合.";
        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.BusinessForbiddenRuntimeLookupAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
    }

    public static class CustomUiRawEventListenerAnalyzerRule
    {
        private const string Title = "Hotfix 程序集禁止直接调用 FairyGUI.EventListener.Add/Remove";

        private const string MessageFormat = "禁止直接调用 {0} 的 {1}；请在界面组件上使用 Listen(...)，由界面生命周期统一解绑";

        private const string Description = "Hotfix/HotfixView 直接调用 FairyGUI.EventListener.Add/Remove 会绕过 FairyUIFormComponent 的生命周期解绑，容易产生事件泄漏与野指针回调.";

        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.UiRawEventListenerAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
    }

    public static class CustomHotfixForbiddenGameEntryAnalyzerRule
    {
        private const string Title = "Hotfix 程序集禁止直接访问 GameEntry";

        private const string MessageFormat = "禁止在 Hotfix/HotfixView 中直接访问 {0}；请在 ModelView Component 暴露方法后调用";

        private const string Description = "GameEntry 是 Unity 主工程侧的全局入口，Hotfix/HotfixView 直接访问会让热更代码耦合到不可热更的宿主程序集；框架服务访问须封装在 ModelView Component 方法中.";

        public static readonly DiagnosticDescriptor Rule =
            new DiagnosticDescriptor(CustomDiagnosticIds.HotfixForbiddenGameEntryAnalyzerRuleId,
                Title,
                MessageFormat,
                DiagnosticCategories.Custom,
                DiagnosticSeverity.Error,
                true,
                Description,
                customTags: WellKnownDiagnosticTags.NotConfigurable);
    }
}
