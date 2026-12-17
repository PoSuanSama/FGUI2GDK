using System;
using Cysharp.Threading.Tasks;
using Game;
using Game.FairyGUI;

namespace ET.Client
{
    public static class FairyGUIBootstrap
    {
        [global::ET.StaticField]
        private static bool s_Initialized;

        [global::ET.StaticField]
        private static readonly Action<FairyUIFormDescriptor> s_PreparePackage = PreparePackage;

        public static UniTask InitializeAsync()
        {
            if (s_Initialized)
            {
                return UniTask.CompletedTask;
            }

            FairyUIManager.ETRuntimeShutdownCompleted -= HandleETRuntimeShutdownCompleted;
            FairyUIManager.ETRuntimeShutdownCompleted += HandleETRuntimeShutdownCompleted;

            // UI ID -> Component 工厂由 ui_config.json 生成：ComponentType 写错会在编译期失败。
            FairyUIFormComponentRegistryGenerated.RegisterAll();

            // ET 全部界面走 Component/System 打开链(per-open 工厂),不再注册类 Presenter;
            // 未命中注册表的打开会由 FairyUIManager 直接报稳定错误。
            FairyUIPackageRegistry.PreparePackage = s_PreparePackage;

            FairyUIManager uiManager = FairyUIManager.Instance;
            uiManager.Initialize();
            // 声音桥:按钮/transition 播放统一重定向到 GDK Sound 组。
            FairySound.Initialize();
            // 输入/焦点/手柄桥:方向导航 + 确认/取消映射。
            FairyInputService.Instance.Initialize();

            EnsureGroup(uiManager, "Default", 0);
            EnsureGroup(uiManager, "Pop", 100);
            EnsureGroup(uiManager, "Message", 200);
            EnsureGroup(uiManager, "Guide", 300);
            EnsureGroup(uiManager, "RuntimeInspector", 400);

            s_Initialized = true;
            return UniTask.CompletedTask;
        }

        private static void PreparePackage(FairyUIFormDescriptor descriptor)
        {
            FairyPackageBinderRegistryGenerated.BindAllPackages(descriptor);
        }

        private static void HandleETRuntimeShutdownCompleted()
        {
            s_Initialized = false;
            FairyUIFormComponentRegistry.Clear();
            UIComponentFairyUIBridge.Reset();
            if (FairyUIPackageRegistry.PreparePackage == s_PreparePackage)
            {
                FairyUIPackageRegistry.PreparePackage = null;
            }

            FairyDialogFormComponent.ResetPauseOwnershipForRuntimeShutdown();
        }

        private static void EnsureGroup(FairyUIManager uiManager, string name, int depth)
        {
            if (uiManager.HasUIGroup(name))
            {
                return;
            }

            if (!uiManager.AddUIGroup(name, depth))
            {
                throw new InvalidOperationException($"Failed to add FairyGUI UI group '{name}'.");
            }
        }
    }
}
