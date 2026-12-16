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
        [AgentCallable("销毁真实 ET Runner GameObject，验证生产 OnDestroy 完整复位并由新 Init 重建 FairyGUI。", 240)]
        public static async UniTask RunFairyRunnerGameObjectDestroyReinitializeSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI Runner GameObject smoke test requires PlayMode.");
            }

            FairyUIManager uiManager = FairyUIManager.Instance;
            IUIManager frameworkUIManager = GameFrameworkEntry.GetModule<IUIManager>();
            if (frameworkUIManager == null)
            {
                throw new InvalidOperationException("GameFramework IUIManager is unavailable.");
            }

            FairyUIForm originalDemo = await WaitForProductionMainDemoAsync(
                frameworkUIManager);
            Init originalInit = Init.Instance;
            Component originalRunner = GetETRunnerComponent(originalInit);
            GameObject originalRunnerGameObject = originalInit?.gameObject;
            UIComponent originalOwner = GetFairyUIFormOwner(originalDemo);
            FairyDemoFormComponent originalComponent =
                originalDemo.Presenter is FairyUIFormComponent originalAdapter
                    ? originalAdapter as FairyDemoFormComponent
                    : null;
            FairyUIFormContext originalContext = originalComponent?.Context;
            UIMainView originalView = originalComponent?.View as UIMainView;
            FairyInventoryItemWidget originalWidget = originalComponent?.ItemWidget;
            FiberManager originalFiberManager = FiberManager.Instance;
            int originalFiberCount = originalFiberManager?.Count() ?? 0;
            TimeInfo originalTimeInfo = TimeInfo.Instance;
            EventSystem originalEventSystem = EventSystem.Instance;
            CodeLoaderComponent originalCodeLoader = CodeLoaderComponent.Instance;
            FairyRuntimeBaseline startupBaseline = CaptureFairyRuntimeBaseline(uiManager);
            int originalGroupCount = frameworkUIManager.UIGroupCount;
            int originalSerialId = originalDemo.SerialId;

            if (originalInit == null ||
                originalRunner == null ||
                originalRunnerGameObject == null ||
                originalOwner == null ||
                originalComponent == null ||
                originalContext == null ||
                originalView == null ||
                originalWidget == null ||
                originalFiberManager == null ||
                originalTimeInfo == null ||
                originalEventSystem == null ||
                originalCodeLoader == null ||
                startupBaseline.Package == null ||
                originalFiberCount <= 0 ||
                uiManager.GetAllLoadedUIForms().Length <= 0 ||
                uiManager.GetAllLoadingUIFormSerialIds().Length != 0)
            {
                throw new InvalidOperationException(
                    $"Runner GameObject smoke test requires one fully initialized production ET FairyGUI demo " +
                    $"(init={originalInit != null}, runner={originalRunner != null}, owner={originalOwner != null}, " +
                    $"component={originalComponent != null}, context={originalContext != null}, view={originalView != null}, " +
                    $"widget={originalWidget != null}, fiberCount={originalFiberCount}, package={startupBaseline.Package != null}, " +
                    $"loaded={uiManager.GetAllLoadedUIForms().Length}, loading={uiManager.GetAllLoadingUIFormSerialIds().Length}, " +
                    $"rootName={originalRunnerGameObject?.name}).");
            }

            int shutdownCompletedCount = 0;
            bool runnerDestroyAttempted = false;
            GameObject replacementRunnerGameObject = null;
            UIComponent replacementOwner = null;
            Action observeShutdownCompleted = () => ++shutdownCompletedCount;
            Exception primaryException = null;
            try
            {
                FairyUIManager.ETRuntimeShutdownCompleted += observeShutdownCompleted;
                runnerDestroyAttempted = true;
                UnityEngine.Object.DestroyImmediate(originalRunnerGameObject);

                AssertProductionRunnerShutdownState(
                    frameworkUIManager,
                    originalInit,
                    originalRunner,
                    originalRunnerGameObject,
                    originalFiberManager,
                    originalTimeInfo,
                    originalEventSystem,
                    originalCodeLoader,
                    originalOwner,
                    originalComponent,
                    originalContext,
                    originalView,
                    originalWidget,
                    startupBaseline,
                    shutdownCompletedCount,
                    "synchronous Runner GameObject destroy");

                await UniTask.Yield(PlayerLoopTiming.Update);
                await UniTask.Yield(PlayerLoopTiming.Update);
                AssertProductionRunnerShutdownState(
                    frameworkUIManager,
                    originalInit,
                    originalRunner,
                    originalRunnerGameObject,
                    originalFiberManager,
                    originalTimeInfo,
                    originalEventSystem,
                    originalCodeLoader,
                    originalOwner,
                    originalComponent,
                    originalContext,
                    originalView,
                    originalWidget,
                    startupBaseline,
                    shutdownCompletedCount,
                    "two frames after Runner GameObject destroy");

                replacementRunnerGameObject = new GameObject("ET");
                Init replacementInit = replacementRunnerGameObject.AddComponent<Init>();
                FairyUIForm replacementDemo = await WaitForProductionMainDemoAsync(
                    frameworkUIManager,
                    originalInit,
                    originalFiberManager);
                Component replacementRunner = GetETRunnerComponent(replacementInit);
                replacementOwner = GetFairyUIFormOwner(replacementDemo);
                FairyDemoFormComponent replacementComponent =
                    replacementDemo.Presenter is FairyUIFormComponent replacementAdapter
                        ? replacementAdapter as FairyDemoFormComponent
                        : null;
                FairyUIFormContext replacementContext = replacementComponent?.Context;
                UIMainView replacementView = replacementComponent?.View as UIMainView;
                FairyInventoryItemWidget replacementWidget = replacementComponent?.ItemWidget;
                UIPackage replacementPackage = UIPackage.GetByName("Package1");

                if (!ReferenceEquals(Init.Instance, replacementInit) ||
                    replacementRunner == null ||
                    replacementRunner.gameObject != replacementRunnerGameObject ||
                    ReferenceEquals(replacementInit, originalInit) ||
                    ReferenceEquals(replacementRunner, originalRunner) ||
                    ReferenceEquals(FiberManager.Instance, originalFiberManager) ||
                    ReferenceEquals(TimeInfo.Instance, originalTimeInfo) ||
                    ReferenceEquals(EventSystem.Instance, originalEventSystem) ||
                    ReferenceEquals(CodeLoaderComponent.Instance, originalCodeLoader) ||
                    FiberManager.Instance.Count() != originalFiberCount ||
                    replacementOwner == null ||
                    replacementOwner.IsDisposed ||
                    ReferenceEquals(replacementOwner, originalOwner) ||
                    replacementComponent == null ||
                    replacementContext == null ||
                    replacementView == null ||
                    replacementWidget == null ||
                    ReferenceEquals(replacementComponent, originalComponent) ||
                    ReferenceEquals(replacementContext, originalContext) ||
                    ReferenceEquals(replacementView, originalView) ||
                    ReferenceEquals(replacementWidget, originalWidget) ||
                    replacementDemo.SerialId == originalSerialId ||
                    replacementComponent.FairyForm != replacementDemo ||
                    replacementComponent.SerialId != replacementDemo.SerialId ||
                    !replacementContext.IsAlive ||
                    replacementContext.Form != replacementDemo ||
                    replacementContext.SerialId != replacementDemo.SerialId ||
                    replacementView.isDisposed ||
                    !replacementWidget.Opened ||
                    replacementWidget.View == null ||
                    replacementPackage == null ||
                    ReferenceEquals(replacementPackage, startupBaseline.Package) ||
                    !replacementOwner.OwnsFairyUIForm(replacementDemo.SerialId) ||
                    shutdownCompletedCount != 1 ||
                    frameworkUIManager.UIGroupCount != originalGroupCount)
                {
                    throw new InvalidOperationException(
                        $"Replacement ET Init did not build a fresh Runner, World, owner, form, and package " +
                        $"(init={ReferenceEquals(Init.Instance, replacementInit)}, runner={replacementRunner != null}, " +
                        $"runnerObject={replacementRunner?.gameObject == replacementRunnerGameObject}, " +
                        $"newInit={!ReferenceEquals(replacementInit, originalInit)}, newRunner={!ReferenceEquals(replacementRunner, originalRunner)}, " +
                        $"fiberManager={!ReferenceEquals(FiberManager.Instance, originalFiberManager)}, " +
                        $"timeInfo={!ReferenceEquals(TimeInfo.Instance, originalTimeInfo)}, " +
                        $"eventSystem={!ReferenceEquals(EventSystem.Instance, originalEventSystem)}, " +
                        $"codeLoader={!ReferenceEquals(CodeLoaderComponent.Instance, originalCodeLoader)}, " +
                        $"fiberCount={FiberManager.Instance?.Count() ?? 0}/{originalFiberCount}, " +
                        $"owner={replacementOwner != null}, ownerDisposed={replacementOwner?.IsDisposed}, " +
                        $"newOwner={!ReferenceEquals(replacementOwner, originalOwner)}, component={replacementComponent != null}, " +
                        $"context={replacementContext != null}, view={replacementView != null}, widget={replacementWidget != null}, " +
                        $"newComponent={!ReferenceEquals(replacementComponent, originalComponent)}, " +
                        $"newContext={!ReferenceEquals(replacementContext, originalContext)}, newView={!ReferenceEquals(replacementView, originalView)}, " +
                        $"newWidget={!ReferenceEquals(replacementWidget, originalWidget)}, serial={replacementDemo?.SerialId}/{originalSerialId}, " +
                        $"componentForm={replacementComponent?.FairyForm == replacementDemo}, componentSerial={replacementComponent?.SerialId}/{replacementDemo?.SerialId}, " +
                        $"contextAlive={replacementContext?.IsAlive}, contextForm={replacementContext?.Form == replacementDemo}, " +
                        $"contextSerial={replacementContext?.SerialId}/{replacementDemo?.SerialId}, viewDisposed={replacementView?.isDisposed}, " +
                        $"widgetOpened={replacementWidget?.Opened}, widgetView={replacementWidget?.View != null}, package={replacementPackage != null}, " +
                        $"newPackage={!ReferenceEquals(replacementPackage, startupBaseline.Package)}, ownerOwns={replacementOwner?.OwnsFairyUIForm(replacementDemo.SerialId)}, " +
                        $"shutdownCount={shutdownCompletedCount}, groups={frameworkUIManager.UIGroupCount}/{originalGroupCount}).");
                }

                AssertFairyRuntimeGlobalBaseline(
                    uiManager,
                    startupBaseline,
                    "replacement ET production startup",
                    requireExactPackage: false,
                    compareGeneration: false);

                int replacementSerial = replacementDemo.SerialId;
                if (!replacementOwner.CloseFairyUIForm(replacementSerial))
                {
                    throw new InvalidOperationException(
                        "Replacement ET owner could not close its production-opened FairyGUI demo.");
                }

                await WaitForUIFormClosedAsync(uiManager, replacementSerial);
                await WaitForFairyPackageDiagnosticsAsync(
                    Array.Empty<FairyPackageDiagnostic>(),
                    expectedPackageRegistered: false);
                AssertReleasedFairyComponent(
                    replacementComponent,
                    replacementContext,
                    replacementView,
                    replacementWidget,
                    1,
                    "replacement ET production demo close");
                if (replacementOwner.GetPendingFairyUIOpenCount() != 0 ||
                    replacementOwner.GetOwnedFairyUIFormCount() != 0 ||
                    uiManager.GetAllLoadedUIForms().Length != 0 ||
                    uiManager.GetAllLoadingUIFormSerialIds().Length != 0 ||
                    (GRoot.inst?.numChildren ?? 0) != startupBaseline.RootChildren)
                {
                    throw new InvalidOperationException(
                        "Replacement ET demo close did not return FairyGUI to the closed baseline.");
                }

                FairyUIForm reopenedDemo = await replacementOwner.OpenFairyUIFormAsync(
                    UGFUIFormId.FairyDemoForm,
                    replacementOwner);
                FairyDemoFormComponent reopenedComponent =
                    reopenedDemo.Presenter is FairyUIFormComponent reopenedAdapter
                        ? reopenedAdapter as FairyDemoFormComponent
                        : null;
                if (reopenedComponent == null ||
                    reopenedComponent.IsDisposed ||
                    ReferenceEquals(reopenedComponent, replacementComponent) ||
                    !replacementOwner.OwnsFairyUIForm(reopenedDemo.SerialId) ||
                    !uiManager.HasUIForm(reopenedDemo.SerialId) ||
                    shutdownCompletedCount != 1)
                {
                    throw new InvalidOperationException(
                        "Replacement ET owner could not reopen a fresh FairyGUI demo component.");
                }

                AssertFairyRuntimeGlobalBaseline(
                    uiManager,
                    startupBaseline,
                    "replacement ET demo reopen",
                    requireExactPackage: false,
                    compareGeneration: false);
            }
            catch (Exception exception)
            {
                primaryException = exception;
                throw;
            }
            finally
            {
                try
                {
                    FairyUIManager.ETRuntimeShutdownCompleted -= observeShutdownCompleted;

                    if (runnerDestroyAttempted)
                    {
                        Init currentInit = Init.Instance;
                        if (currentInit != null && GetETRunnerComponent(currentInit) == null)
                        {
                            UnityEngine.Object.DestroyImmediate(currentInit.gameObject);
                        }

                        if (ReferenceEquals(Init.Instance, null))
                        {
                            replacementRunnerGameObject = new GameObject("ET");
                            replacementRunnerGameObject.AddComponent<Init>();
                        }

                        FairyUIForm currentDemo =
                            frameworkUIManager.GetUIForm(DemoAsset) as FairyUIForm;
                        if ((replacementOwner == null || replacementOwner.IsDisposed) && currentDemo == null)
                        {
                            currentDemo = await WaitForProductionMainDemoAsync(
                                frameworkUIManager,
                                originalInit,
                                originalFiberManager);
                        }

                        if (replacementOwner == null || replacementOwner.IsDisposed)
                        {
                            replacementOwner = GetFairyUIFormOwner(currentDemo);
                        }
                        if (currentDemo == null && replacementOwner != null && !replacementOwner.IsDisposed)
                        {
                            currentDemo = await replacementOwner.OpenFairyUIFormAsync(
                                UGFUIFormId.FairyDemoForm,
                                replacementOwner);
                        }

                        if (currentDemo == null ||
                            replacementOwner == null ||
                            replacementOwner.IsDisposed ||
                            !replacementOwner.OwnsFairyUIForm(currentDemo.SerialId))
                        {
                            throw new InvalidOperationException(
                                "Failed to restore the replacement ET runtime demo after Runner testing.");
                        }
                    }
                }
                catch (Exception restorationException)
                {
                    if (primaryException == null)
                    {
                        throw;
                    }

                    Debug.LogException(restorationException);
                }
            }
        }
    }
}

