using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AgentBridge;
using Cysharp.Threading.Tasks;
using FairyGUI;
using GameFramework;
using GameFramework.UI;
using UnityEditor;
using UnityEngine;
using UnityGameFramework.Editor.ResourceTools;
using UnityGameFramework.Extension;
using UnityGameFramework.Extension.Editor;
using UnityGameFramework.Runtime;

namespace Game.Editor
{
    /// <summary>
    /// Editor 侧工程与资源入口：切换运行模式、配置 FairyGUI 资源规则与构建 Player。
    /// 旧的无主 Presenter 校验已移除；UI 行为验收走 ET PlayMode 测试。
    /// </summary>
    public static class FairyGUIDemoAgent
    {
        private const string FairyGUIResourceDirectory = "Assets/Res/UI/FairyGUI";
        private const string FairyGUIResourceName = "UI.FairyGUI";
        private const string ResourceCollectionPath = "Assets/Res/Editor/Config/ResourceCollection.xml";

        [AgentCallable("Switch GDK to GameHot mode through the repository's Define Symbol menu.", 60)]
        public static void SwitchToGameHot()
        {
            if (!EditorApplication.ExecuteMenuItem("Game/Define Symbol/Add UNITY_GAMEHOT"))
            {
                throw new InvalidOperationException("Unable to execute the GameHot define-symbol menu item.");
            }
        }

        [AgentCallable("Switch GDK to ET mode through the repository's Define Symbol menu.", 60)]
        public static void SwitchToET()
        {
            if (!EditorApplication.ExecuteMenuItem("Game/Define Symbol/Add UNITY_ET"))
            {
                throw new InvalidOperationException("Unable to execute the ET define-symbol menu item.");
            }
        }

        [AgentCallable("Switch Standalone to dual-symbol mode (UNITY_ET + UNITY_GAMEHOT) so ET validation can run alongside the GameHot GameEntry flow.", 60)]
        public static void SwitchToDualSymbols()
        {
            // 仓库的 Add UNITY_ET / Add UNITY_GAMEHOT 菜单互相移除对方(且内部 domain reload
            // 会中断后续符号写入),无法产生双符号状态;ET 冒烟需要 GameHot 流程初始化
            // GameEntry 组件 + ET 流程跑 UI,因此直接给 Standalone 写入两个符号。
            UnityGameFramework.Editor.ScriptingDefineSymbols.AddScriptingDefineSymbol(
                BuildTargetGroup.Standalone, "UNITY_ET");
            UnityGameFramework.Editor.ScriptingDefineSymbols.AddScriptingDefineSymbol(
                BuildTargetGroup.Standalone, "UNITY_GAMEHOT");
        }

        [AgentCallable("Restore the repository's default per-platform symbol layout: client platforms (Android/Standalone/WebGL/WSA/iPhone) carry UNITY_GAMEHOT, Server carries UNITY_ET.", 60)]
        public static void RestoreDefaultSymbols()
        {
            // 与仓库 DefineSymbolTool 菜单同源的分平台写法(菜单已验证可写;
            // PlayerSettings.SetScriptingDefineSymbols 在本机静默无效,不要用它)。
            // helper 的 BuildTargetGroups 不含 Server,默认布局自动保持 Server=UNITY_ET。
            BuildTargetGroup[] clientGroups =
            {
                BuildTargetGroup.Standalone,
                BuildTargetGroup.iOS,
                BuildTargetGroup.Android,
                BuildTargetGroup.WSA,
                BuildTargetGroup.WebGL,
            };
            foreach (BuildTargetGroup group in clientGroups)
            {
                UnityGameFramework.Editor.ScriptingDefineSymbols.RemoveScriptingDefineSymbol(
                    group, "UNITY_ET");
                UnityGameFramework.Editor.ScriptingDefineSymbols.AddScriptingDefineSymbol(
                    group, "UNITY_GAMEHOT");
            }
        }

        [AgentCallable("Add the FairyGUI directory to GameHot and ET resource rules, regenerate each collection, and verify every runtime asset is collected.", 120)]
        public static void ConfigureFairyGUIResourceRules()
        {
            string[] ruleConfigPaths =
            {
                ResourceRuleTool.ResourceRuleAsset_GameHot,
                ResourceRuleTool.ResourceRuleAsset_ET,
            };

            foreach (string configPath in ruleConfigPaths)
            {
                EnsureFairyGUIResourceRule(configPath);
            }

            AssetDatabase.SaveAssets();
            foreach (string configPath in ruleConfigPaths)
            {
                ResourceRuleEditorUtility.RefreshResourceCollectionWithOptimize(configPath);
                VerifyFairyGUIResourceCollection(configPath);
            }

            ResourceRuleEditorUtility.RefreshResourceCollectionWithOptimize(
                ResourceRuleTool.ResourceRuleAsset_GameHot);
            VerifyFairyGUIResourceCollection(ResourceRuleTool.ResourceRuleAsset_GameHot);
            AssetDatabase.ImportAsset(ResourceCollectionPath, ImportAssetOptions.ForceUpdate);
        }

        [AgentCallable("Build the Windows64 IL2CPP Player package: HybridCLR Do All -> resource build -> Launcher-scene Player build (standard one-click build flow).", 3600)]
        public static void BuildWindows64PlayerPkg()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("Windows64 Player build requires EditMode.");
            }

            // 与 Book/一键打包.md 相同的标准流程:
            // 0. 首次构建前必须安装 HybridCLR(克隆 hybridclr/il2cpp_plus 到本机
            //    HybridCLRData,gitignored;CheckSettings 会拦截未安装状态);
            // 1. 资源规则补齐(否则 HotEntry.prefab 等热更入口不进包);
            // 2. HybridCLR 准备(Define Symbol Refresh + GameHot Compile Dll + Generate/All + CopyAotDlls);
            // 3. BuildHelper.BuildPkg(资源收集 + AssetBundle 构建 + Launcher 场景 Player 构建)。
            HybridCLR.Editor.Installer.InstallerController installer =
                new HybridCLR.Editor.Installer.InstallerController();
            if (!installer.HasInstalledHybridCLR())
            {
                Log.Info("HybridCLR is not initialized; installing from the configured repos first.");
                installer.InstallDefaultHybridCLR();
            }

            EnsureGameHotHotEntryResourceRule();
            HybridCLREditor.HybridCLRDoAll();
            BuildHelper.BuildPkg(Platform.Windows64);
        }

        [AgentCallable("Add the GameHot.Prefab resource rule for Assets/Res/Hot root prefabs (HotEntry.prefab was not collected by any rule).", 60)]
        public static void EnsureGameHotHotEntryResourceRule()
        {
            const string RuleName = "GameHot.Prefab";
            const string ConfigPath = "Assets/Res/Editor/Config/ResourceRuleEditor_GameHot.asset";

            UnityGameFramework.Extension.Editor.ResourceRuleEditorData data =
                AssetDatabase.LoadAssetAtPath<UnityGameFramework.Extension.Editor.ResourceRuleEditorData>(
                    ConfigPath);
            if (data == null)
            {
                throw new InvalidOperationException($"GameHot resource rule asset is missing: {ConfigPath}");
            }

            if (data.Rules.Exists(rule =>
                    string.Equals(rule.Name, RuleName, StringComparison.Ordinal)))
            {
                Log.Info($"{RuleName} resource rule already exists.");
                return;
            }

            data.Rules.Add(new UnityGameFramework.Extension.Editor.ResourceRule
            {
                Valid = true,
                Name = RuleName,
                FileSystem = "GameData",
                AssetsDirectoryPath = "Assets/Res/Hot",
                LoadType = UnityGameFramework.Editor.ResourceTools.LoadType.LoadFromFile,
                Packed = false,
                // SearchPatterns 只匹配 prefab:Hot 根下只有 HotEntry.prefab,
                // Code/Luban 子目录里是 dll.bytes/luban bytes,不会被 *.prefab 命中,
                // 与 GameHot.Code/GameHot.Luban 规则无重复收集。
                FilterType = UnityGameFramework.Extension.Editor.ResourceFilterType.Root,
                SearchPatterns = "*.prefab",
            });
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Log.Info($"Added {RuleName} resource rule for Assets/Res/Hot root prefabs.");
        }

        [AgentCallable("Remove the UI.UXTool rule entry from the GameHot and ET resource rule assets (the UXTool asset directory was deleted in the zero-UGUI cleanup).", 60)]
        public static void RemoveObsoleteUXToolResourceRule()
        {
            string[] ruleConfigPaths =
            {
                ResourceRuleTool.ResourceRuleAsset_GameHot,
                ResourceRuleTool.ResourceRuleAsset_ET,
            };

            foreach (string configPath in ruleConfigPaths)
            {
                UnityGameFramework.Extension.Editor.ResourceRuleEditorData data =
                    AssetDatabase.LoadAssetAtPath<UnityGameFramework.Extension.Editor.ResourceRuleEditorData>(
                        configPath);
                if (data == null)
                {
                    throw new InvalidOperationException($"Resource rule asset is missing: {configPath}");
                }

                int removed = data.Rules.RemoveAll(rule =>
                    string.Equals(rule.Name, "UI.UXTool", StringComparison.Ordinal));
                EditorUtility.SetDirty(data);
                Log.Info($"Removed {removed} obsolete UI.UXTool rule from {configPath}.");
            }

            AssetDatabase.SaveAssets();
        }

        private static void EnsureFairyGUIResourceRule(string configPath)
        {
            ResourceRuleEditorData ruleData =
                AssetDatabase.LoadAssetAtPath<ResourceRuleEditorData>(configPath);
            if (ruleData == null)
            {
                throw new InvalidOperationException($"Resource rule config does not exist: {configPath}");
            }

            ResourceRule fairyRule = null;
            foreach (ResourceRule rule in ruleData.Rules)
            {
                bool matchesName = string.Equals(rule.Name, FairyGUIResourceName, StringComparison.Ordinal);
                bool matchesDirectory = string.Equals(
                    rule.AssetsDirectoryPath,
                    FairyGUIResourceDirectory,
                    StringComparison.Ordinal);
                if (!matchesName && !matchesDirectory)
                {
                    continue;
                }

                if (!matchesName || !matchesDirectory || fairyRule != null)
                {
                    throw new InvalidOperationException(
                        $"Resource rule config '{configPath}' has a conflicting FairyGUI rule.");
                }

                fairyRule = rule;
            }

            Undo.RecordObject(ruleData, "Configure FairyGUI resource rule");
            if (fairyRule == null)
            {
                fairyRule = new ResourceRule();
                ruleData.Rules.Add(fairyRule);
            }

            fairyRule.Valid = true;
            fairyRule.Name = FairyGUIResourceName;
            fairyRule.Variant = null;
            fairyRule.FileSystem = string.Empty;
            fairyRule.Groups = string.Empty;
            fairyRule.AssetsDirectoryPath = FairyGUIResourceDirectory;
            fairyRule.LoadType = LoadType.LoadFromFile;
            fairyRule.Packed = false;
            fairyRule.FilterType = ResourceFilterType.Root;
            fairyRule.SearchPatterns = "*.*";
            EditorUtility.SetDirty(ruleData);
        }

        private static void VerifyFairyGUIResourceCollection(string configPath)
        {
            ResourceCollection resourceCollection = new ResourceCollection();
            if (!resourceCollection.Load())
            {
                throw new InvalidOperationException(
                    $"Unable to read ResourceCollection after refreshing '{configPath}'.");
            }

            Resource resource = resourceCollection.GetResource(FairyGUIResourceName, null);
            if (resource == null)
            {
                throw new InvalidOperationException(
                    $"Resource collection generated from '{configPath}' has no '{FairyGUIResourceName}' resource.");
            }

            string[] requiredRuntimeAssets =
            {
                "Assets/Res/UI/FairyGUI/FairyDemoForm.json",
                "Assets/Res/UI/FairyGUI/GDKFairyManifest.json",
                "Assets/Res/UI/FairyGUI/Package1_fui.bytes",
            };
            foreach (string requiredAsset in requiredRuntimeAssets)
            {
                VerifyFairyGUIResourceAsset(resourceCollection, resource, configPath, requiredAsset);
            }

            string[] assetGuids = AssetDatabase.FindAssets(string.Empty, new[] { FairyGUIResourceDirectory });
            foreach (string assetGuid in assetGuids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(assetGuid);
                if (!AssetDatabase.IsValidFolder(assetPath))
                {
                    VerifyFairyGUIResourceAsset(resourceCollection, resource, configPath, assetPath);
                }
            }
        }

        private static void VerifyFairyGUIResourceAsset(
            ResourceCollection resourceCollection,
            Resource expectedResource,
            string configPath,
            string assetPath)
        {
            string assetGuid = AssetDatabase.AssetPathToGUID(assetPath);
            Asset asset = resourceCollection.GetAsset(assetGuid);
            if (string.IsNullOrEmpty(assetGuid) || asset == null || asset.Resource != expectedResource)
            {
                throw new InvalidOperationException(
                    $"Resource collection generated from '{configPath}' did not collect '{assetPath}' " +
                    $"into '{FairyGUIResourceName}'.");
            }
        }
    }
}
