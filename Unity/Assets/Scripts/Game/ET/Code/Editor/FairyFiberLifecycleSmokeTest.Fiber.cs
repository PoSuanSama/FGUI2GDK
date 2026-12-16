using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using GameFramework;
using GameFramework.UI;
using UnityEditor;
using UnityEngine;

namespace ET
{
    public static partial class FairyFiberLifecycleSmokeTest
    {
        [AgentCallable("ET Fiber Remove 生命周期验证:独立 fiber 打开 FairyGUI 窗体后 Remove,断言窗体与 Widget 全清理。", 120)]
        public static async UniTask RunFairyFiberLifecycleSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI fiber lifecycle smoke test requires PlayMode.");
            }

            await ET.Client.FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;

            // Demo 窗体是单实例,入口流程已为主 owner 打开;先记录并关闭,
            // 测试结束后重开,保证运行时回到基线。
            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            UIComponent mainOwner = null;
            int mainDemoSerial = 0;
            if (mainDemo?.Presenter is FairyUIFormComponent mainAdapter && !mainAdapter.IsDisposed)
            {
                mainOwner = mainAdapter.Parent as UIComponent;
            }

            if (mainOwner != null && mainOwner.OwnsFairyUIForm(mainDemo.SerialId))
            {
                mainDemoSerial = mainDemo.SerialId;
                mainOwner.CloseFairyUIForm(mainDemoSerial);
                await UniTask.Yield(PlayerLoopTiming.Update);
                if (uiManager.HasUIForm(mainDemoSerial))
                {
                    throw new InvalidOperationException("Failed to close the main owner demo before the fiber test.");
                }
            }

            int baselineForms = uiManager.GetAllLoadedUIForms().Length;

            int fiberId = await FiberManager.Instance.Create(
                SchedulerType.Main,
                0,
                SceneType.NetClient,
                "FairyFiberTest");
            Scene root = GetFiber(FiberManager.Instance, fiberId).Root;

            FairyUIForm demoForm = null;
            Game.FairyInventoryItemWidget demoWidget = null;
            try
            {
                UIComponent owner = root.AddComponent<UIComponent>();
                demoForm = await owner.OpenFairyUIFormAsync(
                    UGFUIFormId.FairyDemoForm,
                    owner);
                if (!owner.OwnsFairyUIForm(demoForm.SerialId) ||
                    !uiManager.HasUIForm(demoForm.SerialId))
                {
                    throw new InvalidOperationException(
                        "Fiber UI owner did not open and own the FairyGUI demo serial.");
                }

                if (uiManager.GetAllLoadedUIForms().Length != baselineForms + 1)
                {
                    throw new InvalidOperationException(
                        "Fiber demo open did not add exactly one loaded UI form.");
                }

                FairyDemoFormComponent demoComponent =
                    demoForm.Presenter is FairyUIFormComponent adapter
                        ? adapter as FairyDemoFormComponent
                        : null;
                demoWidget = demoComponent?.ItemWidget;
                if (demoWidget == null || demoWidget.Opened == false)
                {
                    throw new InvalidOperationException(
                        "Fiber demo widget was not created through the host context.");
                }
            }
            catch
            {
                await FiberManager.Instance.Remove(fiberId);
                throw;
            }

            await FiberManager.Instance.Remove(fiberId);
            await UniTask.Yield(PlayerLoopTiming.Update);

            if (uiManager.HasUIForm(demoForm.SerialId))
            {
                throw new InvalidOperationException(
                    "Fiber Remove left the owned FairyGUI serial open.");
            }

            if (demoWidget.Opened || demoWidget.View != null)
            {
                throw new InvalidOperationException(
                    "Fiber Remove did not recycle the demo widget through the host context.");
            }

            if (uiManager.GetAllLoadedUIForms().Length != baselineForms)
            {
                throw new InvalidOperationException(
                    "Fiber Remove did not return loaded UI forms to baseline.");
            }

            // 恢复主 owner 的 Demo 窗体基线。
            if (mainOwner != null && mainDemoSerial != 0)
            {
                FairyUIForm restored = await mainOwner.OpenFairyUIFormAsync(
                    UGFUIFormId.FairyDemoForm,
                    mainOwner);
                if (!mainOwner.OwnsFairyUIForm(restored.SerialId) ||
                    !uiManager.HasUIForm(restored.SerialId))
                {
                    throw new InvalidOperationException(
                        "Failed to restore the main owner demo after the fiber test.");
                }
            }
        }

        [AgentCallable("ET FairyGUI Runner shutdown 后复位静态注册并重复初始化，再由新 owner 打开关闭窗体。", 180)]
        public static async UniTask RunFairyBootstrapShutdownReinitializeSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI bootstrap shutdown smoke test requires PlayMode.");
            }

            await FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;
            IUIManager frameworkUIManager = GameFrameworkEntry.GetModule<IUIManager>();
            if (frameworkUIManager == null)
            {
                throw new InvalidOperationException("GameFramework IUIManager is unavailable.");
            }

            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            UIComponent mainOwner = mainDemo?.Presenter is FairyUIFormComponent mainAdapter &&
                !mainAdapter.IsDisposed
                    ? mainAdapter.Parent as UIComponent
                    : null;
            bool restoreMainDemo = mainDemo != null &&
                mainOwner != null &&
                !mainOwner.IsDisposed &&
                mainOwner.OwnsFairyUIForm(mainDemo.SerialId);
            if (mainDemo != null && !restoreMainDemo)
            {
                throw new InvalidOperationException(
                    "The main ET FairyGUI demo is not owned by a live UIComponent.");
            }

            int originalDemoSerial = restoreMainDemo ? mainDemo.SerialId : 0;
            int originalGroupCount = frameworkUIManager.UIGroupCount;
            int fiberId = 0;
            FairyRuntimeBaseline baseline = default;
            try
            {
                if (restoreMainDemo)
                {
                    if (!mainOwner.CloseFairyUIForm(originalDemoSerial))
                    {
                        throw new InvalidOperationException(
                            "Failed to close the main demo before ET bootstrap shutdown.");
                    }

                    await WaitForUIFormClosedAsync(uiManager, originalDemoSerial);
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
                if (uiManager.GetAllLoadedUIForms().Length != 0 ||
                    uiManager.GetAllLoadingUIFormSerialIds().Length != 0)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI bootstrap shutdown test requires an otherwise idle UI manager.");
                }

                baseline = CaptureFairyRuntimeBaseline(uiManager);
                if (!FairyUIFormComponentRegistry.TryGet(
                        UGFUIFormId.FairyDemoForm,
                        out _) ||
                    !IsFairyBootstrapPreparePackageRegistered() ||
                    UIComponentFairyUIBridge.Open == null ||
                    UIComponentFairyUIBridge.Close == null ||
                    UIComponentFairyUIBridge.Refocus == null)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI bootstrap was not fully registered before shutdown.");
                }

                try
                {
                    uiManager.Shutdown();
                }
                finally
                {
                    FairyUIManager.NotifyETRuntimeShutdownCompleted();
                }

                if (FairyUIFormComponentRegistry.TryGet(UGFUIFormId.FairyDemoForm, out _) ||
                    IsFairyBootstrapPreparePackageRegistered() ||
                    UIComponentFairyUIBridge.Open != null ||
                    UIComponentFairyUIBridge.Close != null ||
                    UIComponentFairyUIBridge.Refocus != null)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI shutdown left bootstrap factories, delegates, or table provider registered.");
                }

                if (frameworkUIManager.GetAllLoadedUIForms().Length != 0 ||
                    frameworkUIManager.GetAllLoadingUIFormSerialIds().Length != 0)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI shutdown left a loaded or loading GF form.");
                }

                await WaitForFairyPackageDiagnosticsAsync(
                    Array.Empty<FairyPackageDiagnostic>(),
                    expectedPackageRegistered: false);
                if ((GRoot.inst?.numChildren ?? 0) != baseline.RootChildren)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI shutdown changed the root child baseline after the demo was closed.");
                }

                await FairyGUIBootstrap.InitializeAsync();
                await FairyGUIBootstrap.InitializeAsync();
                if (!FairyUIFormComponentRegistry.TryGet(UGFUIFormId.FairyDemoForm, out _) ||
                    !IsFairyBootstrapPreparePackageRegistered() ||
                    FairyUIFormConfigRegistry.GetOrDefault(UGFUIFormId.FairyDemoForm) == null ||
                    frameworkUIManager.UIGroupCount != originalGroupCount)
                {
                    throw new InvalidOperationException(
                        "Repeated ET FairyGUI bootstrap initialization did not restore one stable registration set.");
                }

                if (UIComponentFairyUIBridge.Open != null ||
                    UIComponentFairyUIBridge.Close != null ||
                    UIComponentFairyUIBridge.Refocus != null)
                {
                    throw new InvalidOperationException(
                        "ET FairyGUI bridge was rebound before a new owner initialized.");
                }

                fiberId = await FiberManager.Instance.Create(
                    SchedulerType.Main,
                    0,
                    SceneType.NetClient,
                    "FairyBootstrapShutdownReinitializeTest");
                Scene root = GetFiber(FiberManager.Instance, fiberId).Root;
                UIComponent owner = root.AddComponent<UIComponent>();
                if (UIComponentFairyUIBridge.Open == null ||
                    UIComponentFairyUIBridge.Close == null ||
                    UIComponentFairyUIBridge.Refocus == null)
                {
                    throw new InvalidOperationException(
                        "A new ET UIComponent did not bind the FairyGUI bridge after bootstrap reinitialization.");
                }

                FairyUIForm form = await owner.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, owner);
                int serialId = form.SerialId;
                if (!owner.OwnsFairyUIForm(serialId) ||
                    !uiManager.HasUIForm(serialId) ||
                    uiManager.GetAllLoadedUIForms().Length != baseline.LoadedForms + 1)
                {
                    throw new InvalidOperationException(
                        "A new ET owner could not open a form after bootstrap shutdown and reinitialization.");
                }

                if (!owner.CloseFairyUIForm(serialId))
                {
                    throw new InvalidOperationException(
                        "A new ET owner could not close its form after bootstrap reinitialization.");
                }

                await WaitForUIFormClosedAsync(uiManager, serialId);
                await FiberManager.Instance.Remove(fiberId);
                fiberId = 0;
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                AssertFairyRuntimeGlobalBaseline(
                    uiManager,
                    baseline,
                    "bootstrap shutdown/reinitialize smoke test",
                    requireExactPackage: true);
            }
            finally
            {
                if (fiberId != 0)
                {
                    await FiberManager.Instance.Remove(fiberId);
                }

                await FairyGUIBootstrap.InitializeAsync();
                if (restoreMainDemo && mainOwner != null && !mainOwner.IsDisposed &&
                    uiManager.GetUIForm(DemoAsset) == null)
                {
                    if (UIComponentFairyUIBridge.Open == null)
                    {
                        int bridgeFiberId = await FiberManager.Instance.Create(
                            SchedulerType.Main,
                            0,
                            SceneType.NetClient,
                            "FairyBootstrapBridgeRestore");
                        GetFiber(FiberManager.Instance, bridgeFiberId).Root.AddComponent<UIComponent>();
                        await FiberManager.Instance.Remove(bridgeFiberId);
                    }

                    FairyUIForm restored = await mainOwner.OpenFairyUIFormAsync(
                        UGFUIFormId.FairyDemoForm,
                        mainOwner);
                    if (!mainOwner.OwnsFairyUIForm(restored.SerialId) ||
                        !uiManager.HasUIForm(restored.SerialId))
                    {
                        throw new InvalidOperationException(
                            "Failed to restore the main ET demo after bootstrap shutdown testing.");
                    }
                }
            }
        }
    }
}

