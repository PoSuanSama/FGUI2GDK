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
        [AgentCallable("ET owner 在 OnViewReady 完成且 GF serial 尚未分配时销毁：断言业务 OnClose 恰好一次并回到资源基线。", 120)]
        public static async UniTask RunFairyPreSerialOwnerDestroySmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI pre-serial owner destroy smoke test requires PlayMode.");
            }

            await ET.Client.FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            UIComponent mainOwner = null;
            int mainDemoSerial = 0;
            if (mainDemo?.Presenter is FairyUIFormComponent mainAdapter && !mainAdapter.IsDisposed)
            {
                mainOwner = mainAdapter.Parent as UIComponent;
            }

            int originalLoadedForms = uiManager.GetAllLoadedUIForms().Length;
            int originalLoadingForms = uiManager.GetAllLoadingUIFormSerialIds().Length;
            int originalRootChildren = GRoot.inst?.numChildren ?? 0;
            bool originalPackageRegistered = UIPackage.GetByName("Package1") != null;
            IReadOnlyList<FairyPackageDiagnostic> originalPackageDiagnostics =
                FairyPackageManager.GetDiagnostics();
            bool restoreMainDemo = mainOwner != null &&
                mainDemo != null &&
                mainOwner.OwnsFairyUIForm(mainDemo.SerialId);
            if (mainDemo != null && !restoreMainDemo)
            {
                throw new InvalidOperationException(
                    "The existing FairyGUI demo is not owned by a live ET UIComponent.");
            }

            if (restoreMainDemo)
            {
                mainDemoSerial = mainDemo.SerialId;
                if (!mainOwner.CloseFairyUIForm(mainDemoSerial))
                {
                    throw new InvalidOperationException(
                        "Failed to close the main owner demo before the pre-serial timing test.");
                }

                await WaitForUIFormClosedAsync(uiManager, mainDemoSerial);
            }

            int baselineLoadedForms = uiManager.GetAllLoadedUIForms().Length;
            int baselineLoadingForms = uiManager.GetAllLoadingUIFormSerialIds().Length;
            int baselineRootChildren = GRoot.inst?.numChildren ?? 0;
            UIPackage baselinePackage = UIPackage.GetByName("Package1");
            bool baselinePackageRegistered = baselinePackage != null;
            IReadOnlyList<FairyPackageDiagnostic> baselinePackageDiagnostics =
                FairyPackageManager.GetDiagnostics();
            int fiberId = 0;
            try
            {
                fiberId = await FiberManager.Instance.Create(
                    SchedulerType.Main,
                    0,
                    SceneType.NetClient,
                    "FairyPreSerialOwnerDestroyTest");
                Scene root = GetFiber(FiberManager.Instance, fiberId).Root;
                int rootComponentBaseline = root.ComponentsCount();
                UIComponent owner = root.AddComponent<UIComponent>();

                FairyDemoFormComponent component = null;
                FairyUIFormContext context = null;
                UIMainView view = null;
                FairyInventoryItemWidget widget = null;
                CancellationToken lifetimeToken = default;
                int cancellationCallbackCount = 0;
                int onCloseCountWhenLifetimeCanceled = -1;
                int cancellationThreadId = -1;
                int viewReadyHookCount = 0;
                bool canceled = false;
                try
                {
                    await owner.OpenFairyUIFormAfterViewReadyForTestingAsync(
                        UGFUIFormId.FairyDemoForm,
                        owner,
                        candidate =>
                        {
                            int hookThreadId = Thread.CurrentThread.ManagedThreadId;
                            if (!PlayerLoopHelper.IsMainThread)
                            {
                                throw new InvalidOperationException(
                                    "The pre-serial timing hook did not run on the Unity main thread.");
                            }

                            ++viewReadyHookCount;
                            component = candidate as FairyDemoFormComponent
                                ?? throw new InvalidOperationException(
                                    "The pre-serial timing hook did not receive a FairyDemoFormComponent.");
                            context = component.Context;
                            view = component.View as UIMainView;
                            widget = component.ItemWidget;
                            if (context == null || view == null || widget == null)
                            {
                                throw new InvalidOperationException(
                                    "OnViewReady did not finish creating the ET view state before the timing hook.");
                            }

                            lifetimeToken = context.LifetimeToken;
                            if (lifetimeToken.IsCancellationRequested ||
                                context.Form != null || context.SerialId != 0 || component.SerialId != 0)
                            {
                                throw new InvalidOperationException(
                                    "The timing hook ran after GF assigned a FairyGUI serial.");
                            }

                            if (owner.GetPendingFairyUIOpenCount() != 1 ||
                                owner.GetOwnedFairyUIFormCount() != 0 ||
                                owner.ChildrenCount() != 1 ||
                                uiManager.GetAllLoadedUIForms().Length != baselineLoadedForms ||
                                uiManager.GetAllLoadingUIFormSerialIds().Length != baselineLoadingForms ||
                                UIPackage.GetByName("Package1") == null)
                            {
                                throw new InvalidOperationException(
                                    "The timing hook did not stop at the expected pending-open ownership boundary.");
                            }

                            if (component.OnCloseCount != 0 ||
                                component.OnOpenCount != 0 ||
                                component.OpenInventoryClick == null ||
                                component.RefreshClick == null ||
                                view.OpenInventoryButton.onClick.isEmpty ||
                                view.RefreshButton.onClick.isEmpty ||
                                !widget.Opened ||
                                widget.View == null)
                            {
                                throw new InvalidOperationException(
                                    "OnViewReady subscriptions or Widget state were incomplete before owner destroy.");
                            }

                            using CancellationTokenRegistration cancellationRegistration =
                                lifetimeToken.Register(() =>
                                {
                                    ++cancellationCallbackCount;
                                    onCloseCountWhenLifetimeCanceled = component.OnCloseCount;
                                    cancellationThreadId = Thread.CurrentThread.ManagedThreadId;
                                });
                            owner.Dispose();

                            if (cancellationCallbackCount != 1 ||
                                onCloseCountWhenLifetimeCanceled != 0 ||
                                component.OnCloseCount != 1 ||
                                component.OnOpenCount != 0 ||
                                cancellationThreadId != hookThreadId)
                            {
                                throw new InvalidOperationException(
                                    $"Expected lifetime cancellation before exactly one pre-serial business OnClose, " +
                                    $"actual callbacks/cancel-close/close/open/thread={cancellationCallbackCount}/" +
                                    $"{onCloseCountWhenLifetimeCanceled}/{component.OnCloseCount}/" +
                                    $"{component.OnOpenCount}/{cancellationThreadId}, hook thread={hookThreadId}.");
                            }

                            if (!lifetimeToken.IsCancellationRequested ||
                                component.OpenInventoryClick != null ||
                                component.RefreshClick != null ||
                                !view.OpenInventoryButton.onClick.isEmpty ||
                                !view.RefreshButton.onClick.isEmpty ||
                                owner.ChildrenCount() != 0)
                            {
                                throw new InvalidOperationException(
                                    "Owner destroy did not cancel lifetime and remove OnViewReady subscriptions synchronously.");
                            }
                        });

                    throw new InvalidOperationException(
                        "The pre-serial FairyGUI open unexpectedly completed after owner destroy.");
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }

                await WaitForFairyPackageDiagnosticsAsync(
                    baselinePackageDiagnostics,
                    baselinePackageRegistered);
                await UniTask.Yield(PlayerLoopTiming.Update);

                if (!ReferenceEquals(UIPackage.GetByName("Package1"), baselinePackage))
                {
                    throw new InvalidOperationException(
                        "The pre-serial owner destroy path did not restore the exact Package1 registration baseline.");
                }

                if (!canceled || viewReadyHookCount != 1 || component == null || context == null)
                {
                    throw new InvalidOperationException(
                        "The pre-serial owner destroy path did not cancel through one deterministic timing hook.");
                }

                if (!component.IsDisposed ||
                    component.OnCloseCount != 1 ||
                    component.OnOpenCount != 0 ||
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
                        "The canceled pre-serial open did not release its Component, Context, view, or Widget exactly once.");
                }

                if (!owner.IsDisposed ||
                    owner.GetPendingFairyUIOpenCount() != 0 ||
                    owner.GetOwnedFairyUIFormCount() != 0 ||
                    root.ComponentsCount() != rootComponentBaseline ||
                    uiManager.GetAllLoadedUIForms().Length != baselineLoadedForms ||
                    uiManager.GetAllLoadingUIFormSerialIds().Length != baselineLoadingForms ||
                    (GRoot.inst?.numChildren ?? 0) != baselineRootChildren)
                {
                    throw new InvalidOperationException(
                        "The pre-serial owner destroy path did not return ET, GF, or GRoot state to baseline.");
                }
            }
            finally
            {
                if (fiberId != 0)
                {
                    await FiberManager.Instance.Remove(fiberId);
                }

                if (restoreMainDemo && mainOwner != null && !mainOwner.IsDisposed)
                {
                    FairyUIForm restored = await mainOwner.OpenFairyUIFormAsync(
                        UGFUIFormId.FairyDemoForm,
                        mainOwner);
                    if (!mainOwner.OwnsFairyUIForm(restored.SerialId) ||
                        !uiManager.HasUIForm(restored.SerialId))
                    {
                        throw new InvalidOperationException(
                            "Failed to restore the main owner demo after the pre-serial timing test.");
                    }
                }

                await WaitForFairyPackageDiagnosticsAsync(
                    originalPackageDiagnostics,
                    originalPackageRegistered,
                    compareGeneration: false);
                if (uiManager.GetAllLoadedUIForms().Length != originalLoadedForms ||
                    uiManager.GetAllLoadingUIFormSerialIds().Length != originalLoadingForms ||
                    (GRoot.inst?.numChildren ?? 0) != originalRootChildren)
                {
                    throw new InvalidOperationException(
                        "The pre-serial timing test did not restore the original FairyGUI runtime baseline.");
                }
            }
        }

        [AgentCallable("ET FairyGUI owner 取消/Destroy 100 次压力矩阵：覆盖 pending open、owner Dispose、Fiber Remove 与完整资源基线。", 600)]
        public static async UniTask RunFairyOwnerLifecyclePressureSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI owner lifecycle pressure smoke test requires PlayMode.");
            }

            await ET.Client.FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            UIComponent mainOwner = null;
            if (mainDemo?.Presenter is FairyUIFormComponent mainAdapter && !mainAdapter.IsDisposed)
            {
                mainOwner = mainAdapter.Parent as UIComponent;
            }

            bool restoreMainDemo = mainDemo != null &&
                mainOwner != null &&
                !mainOwner.IsDisposed &&
                mainOwner.OwnsFairyUIForm(mainDemo.SerialId);
            if (mainDemo != null && !restoreMainDemo)
            {
                throw new InvalidOperationException(
                    "The existing FairyGUI demo is not owned by a live ET UIComponent.");
            }

            FairyRuntimeBaseline originalBaseline = CaptureFairyRuntimeBaseline(uiManager);
            if (restoreMainDemo)
            {
                int serialId = mainDemo.SerialId;
                if (!mainOwner.CloseFairyUIForm(serialId))
                {
                    throw new InvalidOperationException(
                        "Failed to close the main owner demo before the ET owner pressure matrix.");
                }

                await WaitForUIFormClosedAsync(uiManager, serialId);
                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            FairyRuntimeBaseline baseline = CaptureFairyRuntimeBaseline(uiManager);
            try
            {
                for (int iteration = 0; iteration < OwnerLifecyclePressureRepeatCount; iteration++)
                {
                    await RunPendingOwnerDestroyPressureIterationAsync(
                        uiManager,
                        baseline,
                        iteration);
                    await RunOpenedOwnerDestroyPressureIterationAsync(
                        uiManager,
                        baseline,
                        iteration,
                        removeFiber: iteration % 2 == 1);
                }
            }
            finally
            {
                if (restoreMainDemo && mainOwner != null && !mainOwner.IsDisposed)
                {
                    FairyUIForm restored = await mainOwner.OpenFairyUIFormAsync(
                        UGFUIFormId.FairyDemoForm,
                        mainOwner);
                    if (!mainOwner.OwnsFairyUIForm(restored.SerialId) ||
                        !uiManager.HasUIForm(restored.SerialId))
                    {
                        throw new InvalidOperationException(
                            "Failed to restore the main owner demo after the ET owner pressure matrix.");
                    }
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
                await WaitForFairyPackageDiagnosticsAsync(
                    originalBaseline.PackageDiagnostics,
                    originalBaseline.Package != null,
                    compareGeneration: false);
                AssertFairyRuntimeGlobalBaseline(
                    uiManager,
                    originalBaseline,
                    "pressure matrix finalization",
                    requireExactPackage: false,
                    compareGeneration: false);
            }
        }
    }
}

