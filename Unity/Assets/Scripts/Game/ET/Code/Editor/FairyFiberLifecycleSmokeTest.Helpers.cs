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
        private static Component GetETRunnerComponent(Init init)
        {
            if (init == null)
            {
                return null;
            }

            Type runnerType = typeof(Init).GetNestedType("Runner", BindingFlags.NonPublic);
            return runnerType == null ? null : init.GetComponent(runnerType);
        }

        private static UIComponent GetFairyUIFormOwner(FairyUIForm form)
        {
            return form?.Presenter is FairyUIFormComponent adapter && !adapter.IsDisposed
                ? adapter.Parent as UIComponent
                : null;
        }

        private static async UniTask<FairyUIForm> WaitForProductionMainDemoAsync(
            IUIManager frameworkUIManager,
            Init previousInit = null,
            FiberManager previousFiberManager = null)
        {
            // FairyUIManager 在 Shutdown 到新 Bootstrap.Initialize 之间会主动拒绝查询；
            // GF IUIManager 跨 ET 代次存活，可安全轮询生产入口重新打开的窗体。
            for (int frame = 0; frame < 600; frame++)
            {
                Init currentInit = Init.Instance;
                FiberManager currentFiberManager = FiberManager.Instance;
                FairyUIForm form = frameworkUIManager.GetUIForm(DemoAsset) as FairyUIForm;
                UIComponent owner = GetFairyUIFormOwner(form);
                bool isNewRuntime = previousInit == null ||
                    (!ReferenceEquals(currentInit, previousInit) &&
                     !ReferenceEquals(currentFiberManager, previousFiberManager));
                if (currentInit != null &&
                    GetETRunnerComponent(currentInit) != null &&
                    currentFiberManager != null &&
                    TimeInfo.Instance != null &&
                    EventSystem.Instance != null &&
                    CodeLoaderComponent.Instance != null &&
                    isNewRuntime &&
                    form != null &&
                    owner != null &&
                    !owner.IsDisposed &&
                    owner.OwnsFairyUIForm(form.SerialId) &&
                    FairyUIFormComponentRegistry.TryGet(UGFUIFormId.FairyDemoForm, out _) &&
                    IsFairyBootstrapPreparePackageRegistered() &&
                    UIComponentFairyUIBridge.Open != null &&
                    UIComponentFairyUIBridge.Close != null &&
                    UIComponentFairyUIBridge.Refocus != null &&
                    UIPackage.GetByName("Package1") != null)
                {
                    return form;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            Init lastInit = Init.Instance;
            FiberManager lastFiberManager = FiberManager.Instance;
            FairyUIForm lastForm = frameworkUIManager.GetUIForm(DemoAsset) as FairyUIForm;
            UIComponent lastOwner = GetFairyUIFormOwner(lastForm);
            throw new InvalidOperationException(
                $"Production ET Init did not reach a fully owned FairyGUI demo within 600 frames " +
                $"(init={lastInit != null}, runner={GetETRunnerComponent(lastInit) != null}, " +
                $"fiber={lastFiberManager != null}, fiberCount={lastFiberManager?.Count() ?? 0}, " +
                $"form={lastForm != null}, owner={lastOwner != null}, ownerDisposed={lastOwner?.IsDisposed ?? true}, " +
                $"componentRegistry={FairyUIFormComponentRegistry.TryGet(UGFUIFormId.FairyDemoForm, out _)}, " +
                $"prepare={IsFairyBootstrapPreparePackageRegistered()}, config={FairyUIFormConfigRegistry.GetOrDefault(UGFUIFormId.FairyDemoForm) != null}, " +
                $"bridge={UIComponentFairyUIBridge.Open != null}/{UIComponentFairyUIBridge.Close != null}/{UIComponentFairyUIBridge.Refocus != null}, " +
                $"package={UIPackage.GetByName("Package1") != null}).");
        }

        private static void AssertProductionRunnerShutdownState(
            IUIManager frameworkUIManager,
            Init originalInit,
            Component originalRunner,
            GameObject originalRunnerGameObject,
            FiberManager originalFiberManager,
            TimeInfo originalTimeInfo,
            EventSystem originalEventSystem,
            CodeLoaderComponent originalCodeLoader,
            UIComponent originalOwner,
            FairyDemoFormComponent originalComponent,
            FairyUIFormContext originalContext,
            UIMainView originalView,
            FairyInventoryItemWidget originalWidget,
            FairyRuntimeBaseline startupBaseline,
            int shutdownCompletedCount,
            string phase)
        {
            if (shutdownCompletedCount != 1 ||
                !ReferenceEquals(Init.Instance, null) ||
                originalInit != null ||
                originalRunner != null ||
                originalRunnerGameObject != null ||
                FiberManager.Instance != null ||
                TimeInfo.Instance != null ||
                EventSystem.Instance != null ||
                CodeLoaderComponent.Instance != null ||
                !originalFiberManager.IsDisposed() ||
                !originalTimeInfo.IsDisposed() ||
                !originalEventSystem.IsDisposed() ||
                !originalCodeLoader.IsDisposed())
            {
                throw new InvalidOperationException(
                    $"{phase} did not clear the production Runner, Init, and ET singleton generation exactly once.");
            }

            if (!originalOwner.IsDisposed ||
                originalOwner.GetPendingFairyUIOpenCount() != 0 ||
                originalOwner.GetOwnedFairyUIFormCount() != 0 ||
                originalOwner.ChildrenCount() != 0)
            {
                throw new InvalidOperationException(
                    $"{phase} left the original ET FairyGUI owner state alive.");
            }

            AssertReleasedFairyComponent(
                originalComponent,
                originalContext,
                originalView,
                originalWidget,
                1,
                phase);

            if (FairyUIFormComponentRegistry.TryGet(UGFUIFormId.FairyDemoForm, out _) ||
                IsFairyBootstrapPreparePackageRegistered() ||
                UIComponentFairyUIBridge.Open != null ||
                UIComponentFairyUIBridge.Close != null ||
                UIComponentFairyUIBridge.Refocus != null ||
                frameworkUIManager.GetAllLoadedUIForms().Length != 0 ||
                frameworkUIManager.GetAllLoadingUIFormSerialIds().Length != 0 ||
                FairyPackageManager.GetDiagnostics().Count != 0 ||
                UIPackage.GetByName("Package1") != null ||
                (GRoot.inst?.numChildren ?? 0) != startupBaseline.RootChildren)
            {
                throw new InvalidOperationException(
                    $"{phase} left FairyGUI factories, delegates, forms, package state, or root state behind.");
            }
        }

        private static bool IsFairyBootstrapPreparePackageRegistered()
        {
            Action<FairyUIFormDescriptor> preparePackage = FairyUIPackageRegistry.PreparePackage;
            return preparePackage != null &&
                preparePackage.Method.DeclaringType == typeof(FairyGUIBootstrap);
        }

        private static async UniTask RunPendingOwnerDestroyPressureIterationAsync(
            FairyUIManager uiManager,
            FairyRuntimeBaseline baseline,
            int iteration)
        {
            int fiberId = 0;
            Scene root = null;
            UIComponent owner = null;
            int rootComponentBaseline = 0;
            FairyDemoFormComponent component = null;
            FairyUIFormContext context = null;
            UIMainView view = null;
            FairyInventoryItemWidget widget = null;
            bool canceled = false;

            try
            {
                fiberId = await FiberManager.Instance.Create(
                    SchedulerType.Main,
                    0,
                    SceneType.NetClient,
                    $"FairyOwnerPendingPressure-{iteration}");
                root = GetFiber(FiberManager.Instance, fiberId).Root;
                rootComponentBaseline = root.ComponentsCount();
                owner = root.AddComponent<UIComponent>();
                if (owner.ChildrenCount() != 0 ||
                    owner.GetPendingFairyUIOpenCount() != 0 ||
                    owner.GetOwnedFairyUIFormCount() != 0)
                {
                    throw new InvalidOperationException(
                        $"Pending pressure iteration {iteration} started with a non-empty ET owner.");
                }

                try
                {
                    await owner.OpenFairyUIFormAfterViewReadyForTestingAsync(
                        UGFUIFormId.FairyDemoForm,
                        owner,
                        candidate =>
                        {
                            component = candidate as FairyDemoFormComponent
                                ?? throw new InvalidOperationException(
                                    $"Pending pressure iteration {iteration} did not create FairyDemoFormComponent.");
                            context = component.Context;
                            view = component.View as UIMainView;
                            widget = component.ItemWidget;
                            if (context == null || view == null || widget == null)
                            {
                                throw new InvalidOperationException(
                                    $"Pending pressure iteration {iteration} did not finish OnViewReady.");
                            }

                            if (context.Form != null ||
                                context.SerialId != 0 ||
                                component.SerialId != 0 ||
                                owner.GetPendingFairyUIOpenCount() != 1 ||
                                owner.GetOwnedFairyUIFormCount() != 0 ||
                                owner.ChildrenCount() != 1 ||
                                root.ComponentsCount() != rootComponentBaseline + 1 ||
                                uiManager.GetAllLoadedUIForms().Length != baseline.LoadedForms ||
                                uiManager.GetAllLoadingUIFormSerialIds().Length != baseline.LoadingForms ||
                                UIPackage.GetByName("Package1") == null)
                            {
                                throw new InvalidOperationException(
                                    $"Pending pressure iteration {iteration} did not stop at the pending ownership boundary.");
                            }

                            CancellationToken lifetimeToken = context.LifetimeToken;
                            owner.Dispose();

                            if (!lifetimeToken.IsCancellationRequested ||
                                !owner.IsDisposed ||
                                owner.ChildrenCount() != 0 ||
                                owner.GetPendingFairyUIOpenCount() != 0 ||
                                owner.GetOwnedFairyUIFormCount() != 0)
                            {
                                throw new InvalidOperationException(
                                    $"Pending pressure iteration {iteration} did not synchronously cancel and detach the owner.");
                            }

                            if (!component.IsDisposed ||
                                component.OnCloseCount != 1 ||
                                component.OnOpenCount != 0 ||
                                component.Context != null ||
                                component.View != null ||
                                component.FairyForm != null)
                            {
                                throw new InvalidOperationException(
                                    $"Pending pressure iteration {iteration} did not synchronously release its ET Component.");
                            }
                        });

                    throw new InvalidOperationException(
                        $"Pending pressure iteration {iteration} unexpectedly completed after owner disposal.");
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                AssertReleasedFairyComponent(
                    component,
                    context,
                    view,
                    widget,
                    0,
                    $"pending pressure iteration {iteration} completion");
                AssertFairyRuntimeBaseline(
                    uiManager,
                    baseline,
                    root,
                    owner,
                    rootComponentBaseline,
                    $"pending pressure iteration {iteration}");

                if (!canceled)
                {
                    throw new InvalidOperationException(
                        $"Pending pressure iteration {iteration} did not finish with OperationCanceledException.");
                }
            }
            finally
            {
                if (fiberId != 0)
                {
                    await FiberManager.Instance.Remove(fiberId);
                }
            }
        }

        private static async UniTask RunOpenedOwnerDestroyPressureIterationAsync(
            FairyUIManager uiManager,
            FairyRuntimeBaseline baseline,
            int iteration,
            bool removeFiber)
        {
            int fiberId = 0;
            Scene root = null;
            UIComponent owner = null;
            int rootComponentBaseline = 0;
            FairyUIForm form = null;
            FairyDemoFormComponent component = null;
            FairyUIFormContext context = null;
            UIMainView view = null;
            FairyInventoryItemWidget widget = null;
            int serialId = 0;

            try
            {
                fiberId = await FiberManager.Instance.Create(
                    SchedulerType.Main,
                    0,
                    SceneType.NetClient,
                    $"FairyOwnerOpenedPressure-{iteration}");
                root = GetFiber(FiberManager.Instance, fiberId).Root;
                rootComponentBaseline = root.ComponentsCount();
                owner = root.AddComponent<UIComponent>();
                form = await owner.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, owner);
                serialId = form.SerialId;
                component = form.Presenter is FairyUIFormComponent adapter
                    ? adapter as FairyDemoFormComponent
                    : null;
                context = component?.Context;
                view = component?.View as UIMainView;
                widget = component?.ItemWidget;
                if (component == null || context == null || view == null || widget == null)
                {
                    throw new InvalidOperationException(
                        $"Opened pressure iteration {iteration} did not create the complete ET FairyGUI state.");
                }

                if (!owner.OwnsFairyUIForm(serialId) ||
                    owner.GetPendingFairyUIOpenCount() != 0 ||
                    owner.GetOwnedFairyUIFormCount() != 1 ||
                    owner.ChildrenCount() != 1 ||
                    root.ComponentsCount() != rootComponentBaseline + 1 ||
                    !uiManager.HasUIForm(serialId) ||
                    uiManager.GetAllLoadedUIForms().Length != baseline.LoadedForms + 1 ||
                    uiManager.IsLoadingUIForm(serialId) ||
                    !context.IsAlive ||
                    context.Form != form ||
                    context.SerialId != serialId ||
                    component.SerialId != serialId ||
                    !widget.Opened ||
                    widget.View == null ||
                    UIPackage.GetByName("Package1") == null)
                {
                    throw new InvalidOperationException(
                        $"Opened pressure iteration {iteration} did not establish the expected owned state.");
                }

                if (removeFiber)
                {
                    await FiberManager.Instance.Remove(fiberId);
                    fiberId = 0;
                }
                else
                {
                    owner.Dispose();
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                AssertReleasedFairyComponent(
                    component,
                    context,
                    view,
                    widget,
                    1,
                    $"opened pressure iteration {iteration} ({(removeFiber ? "Fiber Remove" : "owner Dispose")})");
                AssertFairyRuntimeBaseline(
                    uiManager,
                    baseline,
                    root,
                    owner,
                    rootComponentBaseline,
                    $"opened pressure iteration {iteration} ({(removeFiber ? "Fiber Remove" : "owner Dispose")})",
                    removeFiber);

                if (uiManager.HasUIForm(serialId) || uiManager.IsLoadingUIForm(serialId))
                {
                    throw new InvalidOperationException(
                        $"Opened pressure iteration {iteration} left serial {serialId} in GF loaded/loading state.");
                }
            }
            finally
            {
                if (fiberId != 0)
                {
                    await FiberManager.Instance.Remove(fiberId);
                }
            }
        }

        private static FairyRuntimeBaseline CaptureFairyRuntimeBaseline(FairyUIManager uiManager)
        {
            return new FairyRuntimeBaseline(
                uiManager.GetAllLoadedUIForms().Length,
                uiManager.GetAllLoadingUIFormSerialIds().Length,
                GRoot.inst?.numChildren ?? 0,
                UIPackage.GetByName("Package1"),
                FairyPackageManager.GetDiagnostics(),
                FairyInventoryFlow.OpenDetailCount);
        }

        private static void AssertFairyRuntimeBaseline(
            FairyUIManager uiManager,
            FairyRuntimeBaseline baseline,
            Scene root,
            UIComponent owner,
            int rootComponentBaseline,
            string phase,
            bool rootRemoved = false)
        {
            if (owner == null ||
                !owner.IsDisposed ||
                owner.GetPendingFairyUIOpenCount() != 0 ||
                owner.GetOwnedFairyUIFormCount() != 0 ||
                owner.ChildrenCount() != 0)
            {
                throw new InvalidOperationException(
                    $"{phase} left ET owner pending/owned/child state behind.");
            }

            if (rootRemoved)
            {
                if (root == null || !root.IsDisposed)
                {
                    throw new InvalidOperationException(
                        $"{phase} did not dispose the ET fiber root.");
                }
            }
            else if (root == null || root.IsDisposed || root.ComponentsCount() != rootComponentBaseline)
            {
                throw new InvalidOperationException(
                    $"{phase} changed the ET root component count from {rootComponentBaseline} to " +
                    $"{root?.ComponentsCount() ?? -1}.");
            }

            AssertFairyRuntimeGlobalBaseline(uiManager, baseline, phase);
        }

        private static void AssertFairyRuntimeGlobalBaseline(
            FairyUIManager uiManager,
            FairyRuntimeBaseline baseline,
            string phase,
            bool requireExactPackage = true,
            bool compareGeneration = true)
        {
            UIPackage currentPackage = UIPackage.GetByName("Package1");
            bool packageMatches = requireExactPackage
                ? ReferenceEquals(currentPackage, baseline.Package)
                : (currentPackage != null) == (baseline.Package != null);
            if (uiManager.GetAllLoadedUIForms().Length != baseline.LoadedForms ||
                uiManager.GetAllLoadingUIFormSerialIds().Length != baseline.LoadingForms ||
                (GRoot.inst?.numChildren ?? 0) != baseline.RootChildren ||
                FairyInventoryFlow.OpenDetailCount != baseline.DetailCount ||
                !packageMatches ||
                !FairyPackageDiagnosticsMatch(
                    baseline.PackageDiagnostics,
                    FairyPackageManager.GetDiagnostics(),
                    compareGeneration))
            {
                IReadOnlyList<FairyPackageDiagnostic> diagnostics = FairyPackageManager.GetDiagnostics();
                throw new InvalidOperationException(
                    $"{phase} did not return FairyGUI global state to baseline: " +
                    $"loaded/loading/root/detail={uiManager.GetAllLoadedUIForms().Length}/" +
                    $"{uiManager.GetAllLoadingUIFormSerialIds().Length}/{GRoot.inst?.numChildren ?? 0}/" +
                    $"{FairyInventoryFlow.OpenDetailCount}, package-ref=" +
                    $"{packageMatches}, " +
                    $"diagnostics={diagnostics.Count}/{baseline.PackageDiagnostics.Count}.");
            }
        }

        private static void AssertReleasedFairyComponent(
            FairyDemoFormComponent component,
            FairyUIFormContext context,
            UIMainView view,
            FairyInventoryItemWidget widget,
            int expectedOnOpenCount,
            string phase)
        {
            if (component == null ||
                context == null ||
                view == null ||
                widget == null ||
                !component.IsDisposed ||
                component.OnCloseCount != 1 ||
                component.OnOpenCount != expectedOnOpenCount ||
                component.Context != null ||
                component.View != null ||
                component.FairyForm != null ||
                context.IsAlive ||
                context.Form != null ||
                context.SerialId != 0 ||
                !view.isDisposed ||
                widget.Opened ||
                widget.View != null)
            {
                throw new InvalidOperationException(
                    $"{phase} did not release ET Component, Context, view, and Widget exactly once.");
            }

            try
            {
                _ = context.LifetimeToken;
                throw new InvalidOperationException(
                    $"{phase} left Context.LifetimeToken accessible after cleanup.");
            }
            catch (ObjectDisposedException)
            {
                // Expected: Context access is invalid immediately after owner/form cleanup.
            }
        }

        private sealed class FairyRuntimeBaseline
        {
            internal FairyRuntimeBaseline(
                int loadedForms,
                int loadingForms,
                int rootChildren,
                UIPackage package,
                IReadOnlyList<FairyPackageDiagnostic> packageDiagnostics,
                int detailCount)
            {
                LoadedForms = loadedForms;
                LoadingForms = loadingForms;
                RootChildren = rootChildren;
                Package = package;
                PackageDiagnostics = packageDiagnostics;
                DetailCount = detailCount;
            }

            internal int LoadedForms { get; }
            internal int LoadingForms { get; }
            internal int RootChildren { get; }
            internal UIPackage Package { get; }
            internal IReadOnlyList<FairyPackageDiagnostic> PackageDiagnostics { get; }
            internal int DetailCount { get; }
        }

        private static Fiber GetFiber(FiberManager manager, int fiberId)
        {
            // FiberManager.Get 是 internal;测试专用反射访问,与运行时流程同源。
            MethodInfo getMethod = typeof(FiberManager).GetMethod(
                "Get",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (getMethod == null)
            {
                throw new InvalidOperationException(
                    "FiberManager internal Get method is not available for the fiber lifecycle test.");
            }

            return getMethod.Invoke(manager, new object[] { fiberId }) as Fiber
                ?? throw new InvalidOperationException(
                    $"Fiber '{fiberId}' is not available after creation.");
        }

        private static async UniTask WaitForUIFormClosedAsync(FairyUIManager uiManager, int serialId)
        {
            for (int frame = 0; frame < 120; frame++)
            {
                if (!uiManager.HasUIForm(serialId) && !uiManager.IsLoadingUIForm(serialId))
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new InvalidOperationException(
                $"FairyGUI serial '{serialId}' did not close before the timing test.");
        }

        private static async UniTask WaitForFairyPackageDiagnosticsAsync(
            IReadOnlyList<FairyPackageDiagnostic> expected,
            bool expectedPackageRegistered,
            bool compareGeneration = true)
        {
            for (int frame = 0; frame < 300; frame++)
            {
                if (FairyPackageDiagnosticsMatch(
                        expected,
                        FairyPackageManager.GetDiagnostics(),
                        compareGeneration) &&
                    (UIPackage.GetByName("Package1") != null) ==
                    (expectedPackageRegistered || FairyPackageManager.IsPackageWarm("Package1")))
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            IReadOnlyList<FairyPackageDiagnostic> remaining = FairyPackageManager.GetDiagnostics();
            throw new InvalidOperationException(
                $"FairyGUI package diagnostics did not return to the timing-test baseline. " +
                $"Expected entries/registered={expected.Count}/{expectedPackageRegistered}, " +
                $"actual entries/registered={remaining.Count}/{UIPackage.GetByName("Package1") != null}.");
        }

        private static bool FairyPackageDiagnosticsMatch(
            IReadOnlyList<FairyPackageDiagnostic> expected,
            IReadOnlyList<FairyPackageDiagnostic> actual,
            bool compareGeneration = true)
        {
            // 常驻包在窗体全部关闭后仍留在诊断里，不参与基线比较。
            List<FairyPackageDiagnostic> expectedItems =
                expected.Where(item => !item.IsPinned).ToList();
            List<FairyPackageDiagnostic> actualItems =
                actual.Where(item => !item.IsPinned).ToList();

            if (expectedItems.Count != actualItems.Count)
            {
                return false;
            }

            for (int i = 0; i < expectedItems.Count; i++)
            {
                FairyPackageDiagnostic expectedItem = expectedItems[i];
                FairyPackageDiagnostic actualItem = actualItems[i];
                if (!string.Equals(expectedItem.Name, actualItem.Name, StringComparison.Ordinal) ||
                    expectedItem.Status != actualItem.Status ||
                    (compareGeneration && expectedItem.Generation != actualItem.Generation) ||
                    expectedItem.ReferenceCount != actualItem.ReferenceCount ||
                    expectedItem.LoadedAssetCount != actualItem.LoadedAssetCount ||
                    !string.Equals(expectedItem.LastError, actualItem.LastError, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

