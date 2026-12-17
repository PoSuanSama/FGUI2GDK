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
using GameFramework.Event;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityGameFramework.Extension;

namespace ET
{
    public static partial class FairyFiberLifecycleSmokeTest
    {
        private const string ABatchOverlayAsset = "Assets/Res/UI/FairyGUI/FairyInventoryOverlayForm.json";
        private const string ABatchManifestAsset = "Assets/Res/UI/FairyGUI/GDKFairyManifest.json";
        private const int ABatchEventId = 987654;
        private const int ABatchEntityEventId = 987655;

        [AgentCallable("A批01：ET owner 对直接关闭、返回键、子组件释放与多实例的所有权最终一致。", 300)]
        public static async UniTask RunFairyABatchOwnershipSmokeTest()
        {
            FairyUIManager uiManager = FairyUIManager.Instance;
            ABatchTestFixture fixture = await BeginABatchTestAsync("ownership test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            TestOwner ownerA = null;
            TestOwner ownerB = null;
            try
            {
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                ownerA = await CreateABatchOwnerAsync("FairyABatchOwnershipA");

                for (int i = 0; i < 30; i++)
                {
                    await FairyInventoryFlow.OpenOverlayAsync(ownerA.Owner);
                    FairyUIForm form = uiManager.GetUIForm(ABatchOverlayAsset);
                    if (form?.Presenter is not FairyInventoryOverlayFormComponent component)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} did not create the overlay ET presenter.");
                    }
                    UIInventoryOverlayView overlayView = component.View as UIInventoryOverlayView;
                    if (overlayView?.CloseButton == null || overlayView.CloseButton.onClick.isEmpty)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} did not register the overlay close listener.");
                    }
                    EventCallback1 staleCloseClick = component.CloseClick;

                    int serial = form.SerialId;
                    string path = (i % 4) switch
                    {
                        0 => "CancelTopForm",
                        1 => "Manager.CloseUIForm",
                        2 => "owner.CloseFairyUIForm",
                        _ => "presenter.Dispose",
                    };
                    bool closed;
                    switch (i % 4)
                    {
                        case 0:
                            closed = FairyInputService.Instance.CancelTopForm();
                            break;
                        case 1:
                            uiManager.CloseUIForm(serial);
                            closed = true;
                            break;
                        case 2:
                            closed = ownerA.Owner.CloseFairyUIForm(serial);
                            break;
                        default:
                            component.Dispose();
                            closed = true;
                            break;
                    }

                    if (!closed)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) did not accept the close request.");
                    }

                    AssertABatchReleased(uiManager, ownerA.Owner, serial, component, $"cycle {i} ({path})");
                    if (component.OnCloseCount != 1)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) dispatched business OnClose {component.OnCloseCount} times.");
                    }
                    if (!overlayView.CloseButton.onClick.isEmpty)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) left the overlay close listener bound.");
                    }
                    if (ownerA.Owner.CloseFairyUIForm(serial))
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) allowed a duplicate owner close.");
                    }
                    if (component.OnCloseCount != 1)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) dispatched business OnClose again after a duplicate close.");
                    }
                    if (staleCloseClick != null)
                    {
                        staleCloseClick(null);
                    }
                    overlayView.CloseButton.DispatchEvent("onClick");
                    if (component.OnCloseCount != 1 ||
                        uiManager.HasUIForm(serial) ||
                        !overlayView.CloseButton.onClick.isEmpty)
                    {
                        throw new InvalidOperationException(
                            $"Ownership cycle {i} ({path}) kept a stale close callback or listener after disposal.");
                    }

                    await WaitForFairyPackageDiagnosticsAsync(
                        baseline.PackageDiagnostics,
                        baseline.Package != null);
                }

                // Two live owners hold independent multi-instance detail forms.
                ownerB = await CreateABatchOwnerAsync("FairyABatchOwnershipB");
                DRInventory row = Tables.Instance.DTInventory.DataList[0];
                FairyInventoryItemData item = new FairyInventoryItemData(
                    row.Id,
                    row.Name,
                    (FairyInventoryCategory)row.Category,
                    row.Count,
                    row.Description);
                HashSet<int> before = new HashSet<int>(
                    FairyInventoryFlow.OpenDetailForms.Select(detail => detail.SerialId));
                await FairyInventoryFlow.OpenDetailAsync(ownerA.Owner, item);
                FairyUIForm detailA = FairyInventoryFlow.OpenDetailForms
                    .FirstOrDefault(detail => !before.Contains(detail.SerialId));
                await FairyInventoryFlow.OpenDetailAsync(ownerB.Owner, item);
                FairyUIForm detailB = FairyInventoryFlow.OpenDetailForms
                    .FirstOrDefault(detail => !before.Contains(detail.SerialId) &&
                        detail.SerialId != detailA?.SerialId);
                if (detailA == null || detailB == null || detailA.SerialId == detailB.SerialId)
                {
                    throw new InvalidOperationException(
                        "Two owners did not receive independent multi-instance detail forms.");
                }
                if (!ownerA.Owner.OwnsFairyUIForm(detailA.SerialId) ||
                    !ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) ||
                    ownerA.Owner.OwnsFairyUIForm(detailB.SerialId) ||
                    ownerB.Owner.OwnsFairyUIForm(detailA.SerialId))
                {
                    throw new InvalidOperationException(
                        "Multi-instance detail forms are not owned by their respective owners.");
                }

                uiManager.CloseUIForm(detailA.SerialId);
                if (uiManager.HasUIForm(detailA.SerialId) ||
                    ownerA.Owner.OwnsFairyUIForm(detailA.SerialId) ||
                    !uiManager.HasUIForm(detailB.SerialId) ||
                    !ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) ||
                    ownerB.Owner.GetOwnedFairyUIFormCount() != 1)
                {
                    throw new InvalidOperationException(
                        "Closing owner A's detail form affected owner B's live detail form.");
                }

                FairyItemDetailFormComponent detailComponent = detailB.Presenter as FairyItemDetailFormComponent;
                UIItemDetailWindow detailView = detailComponent?.View as UIItemDetailWindow;
                EventCallback1 staleDetailClose = detailComponent?.CloseClick;
                if (!ownerB.Owner.CloseFairyUIForm(detailB.SerialId))
                {
                    throw new InvalidOperationException(
                        "Owner B could not close its own detail form.");
                }
                if (uiManager.HasUIForm(detailB.SerialId) ||
                    ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) ||
                    ownerB.Owner.GetOwnedFairyUIFormCount() != 0 ||
                    ownerB.Owner.GetPendingFairyUIOpenCount() != 0 ||
                    FairyInventoryFlow.OpenDetailCount != baseline.DetailCount)
                {
                    throw new InvalidOperationException(
                        "Closing both detail owners did not restore detail ownership baseline.");
                }
                if (detailComponent == null || detailView == null ||
                    !detailComponent.IsDisposed ||
                    !detailView.CloseButton.onClick.isEmpty ||
                    !detailView.OpenOverlayButton.onClick.isEmpty ||
                    !detailView.WindowFrame.onClick.isEmpty ||
                    !detailView.WindowFrame.onDragStart.isEmpty ||
                    !detailView.WindowFrame.onDragMove.isEmpty ||
                    !detailView.WindowFrame.onDragEnd.isEmpty)
                {
                    throw new InvalidOperationException(
                        "Closing the multi-instance detail form left listeners or its presenter behind.");
                }
                if (ownerB.Owner.CloseFairyUIForm(detailB.SerialId))
                {
                    throw new InvalidOperationException(
                        "A closed detail form accepted a duplicate owner close.");
                }
                staleDetailClose?.Invoke(null);
                detailView.CloseButton.DispatchEvent("onClick");
                if (FairyInventoryFlow.OpenDetailCount != baseline.DetailCount ||
                    uiManager.HasUIForm(detailB.SerialId) ||
                    detailComponent.OnCloseCount != 1)
                {
                    throw new InvalidOperationException(
                        "A stale detail close callback changed the detail flow after disposal.");
                }

                // Owner cascade destruction closes a still-open overlay and clears its ET state.
                await FairyInventoryFlow.OpenOverlayAsync(ownerB.Owner);
                FairyUIForm cascadeForm = uiManager.GetUIForm(ABatchOverlayAsset);
                if (cascadeForm?.Presenter is not FairyInventoryOverlayFormComponent cascadeComponent ||
                    !ownerB.Owner.OwnsFairyUIForm(cascadeForm.SerialId))
                {
                    throw new InvalidOperationException(
                        "Owner B could not open the overlay for cascade destruction.");
                }
                int cascadeSerial = cascadeForm.SerialId;
                UIInventoryOverlayView cascadeView = cascadeComponent.View as UIInventoryOverlayView;
                EventCallback1 staleCascadeClose = cascadeComponent.CloseClick;
                ownerB.Owner.Dispose();
                if (uiManager.HasUIForm(cascadeSerial) ||
                    !cascadeComponent.IsDisposed ||
                    cascadeComponent.OnCloseCount != 1 ||
                    cascadeView?.CloseButton == null ||
                    !cascadeView.CloseButton.onClick.isEmpty ||
                    ownerB.Owner.GetOwnedFairyUIFormCount() != 0 ||
                    ownerB.Owner.GetPendingFairyUIOpenCount() != 0)
                {
                    throw new InvalidOperationException(
                        "Cascading owner destruction left an overlay or ET ownership behind.");
                }
                if (ownerB.Owner.CloseFairyUIForm(cascadeSerial))
                {
                    throw new InvalidOperationException(
                        "A cascaded owner accepted a duplicate close for its disposed overlay.");
                }
                staleCascadeClose?.Invoke(null);
                cascadeView.CloseButton.DispatchEvent("onClick");
                if (cascadeComponent.OnCloseCount != 1 || uiManager.HasUIForm(cascadeSerial))
                {
                    throw new InvalidOperationException(
                        "A stale overlay close callback fired again after cascading owner destruction.");
                }
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);

                // Shutdown of the runtime with a live form must notify its ET owner; bootstrap can reopen afterwards.
                await FairyInventoryFlow.OpenOverlayAsync(ownerA.Owner);
                FairyUIForm shutdownForm = uiManager.GetUIForm(ABatchOverlayAsset);
                if (shutdownForm?.Presenter is not FairyInventoryOverlayFormComponent shutdownComponent ||
                    !ownerA.Owner.OwnsFairyUIForm(shutdownForm.SerialId))
                {
                    throw new InvalidOperationException(
                        "Owner A could not open the overlay for runtime shutdown coverage.");
                }
                UIInventoryOverlayView shutdownView = shutdownComponent.View as UIInventoryOverlayView;
                EventCallback1 staleShutdownClose = shutdownComponent.CloseClick;
                int shutdownSerial = shutdownForm.SerialId;
                try
                {
                    uiManager.Shutdown();
                }
                finally
                {
                    FairyUIManager.NotifyETRuntimeShutdownCompleted();
                }
                if (uiManager.HasUIForm(shutdownSerial) ||
                    !shutdownComponent.IsDisposed ||
                    shutdownComponent.OnCloseCount != 1 ||
                    shutdownView?.CloseButton == null ||
                    !shutdownView.CloseButton.onClick.isEmpty ||
                    ownerA.Owner.OwnsFairyUIForm(shutdownSerial) ||
                    ownerA.Owner.GetOwnedFairyUIFormCount() != 0 ||
                    ownerA.Owner.GetPendingFairyUIOpenCount() != 0 ||
                    uiManager.GetAllLoadedUIForms().Length != 0 ||
                    uiManager.LoadingUIFormCount != 0 ||
                    FairyPackageManager.GetDiagnostics().Count != 0 ||
                    UIPackage.GetByName("Package1") != null)
                {
                    throw new InvalidOperationException(
                        "Shutdown did not close the live form and clear ET ownership and package references.");
                }
                staleShutdownClose?.Invoke(null);
                shutdownView.CloseButton.DispatchEvent("onClick");
                if (shutdownComponent.OnCloseCount != 1 || uiManager.HasUIForm(shutdownSerial))
                {
                    throw new InvalidOperationException(
                        "A stale overlay close callback fired again after runtime shutdown.");
                }

                await ET.Client.FairyGUIBootstrap.InitializeAsync();
                ownerB = await CreateABatchOwnerAsync("FairyABatchOwnershipReopen");
                await FairyInventoryFlow.OpenOverlayAsync(ownerB.Owner);
                FairyUIForm reopenedForm = uiManager.GetUIForm(ABatchOverlayAsset);
                if (reopenedForm?.Presenter is not FairyInventoryOverlayFormComponent reopenedComponent ||
                    !ownerB.Owner.CloseFairyUIForm(reopenedForm.SerialId))
                {
                    throw new InvalidOperationException(
                        "The runtime could not reopen and close an owner form after shutdown.");
                }
                AssertABatchReleased(uiManager, ownerB.Owner, reopenedForm.SerialId, reopenedComponent, "post-shutdown reopen");
                if (reopenedComponent.OnCloseCount != 1)
                {
                    throw new InvalidOperationException(
                        $"Post-shutdown close dispatched business OnClose {reopenedComponent.OnCloseCount} times.");
                }
                if (ownerB.Owner.CloseFairyUIForm(reopenedForm.SerialId))
                {
                    throw new InvalidOperationException(
                        "Post-shutdown closed overlay accepted a duplicate owner close.");
                }
                if (reopenedComponent.OnCloseCount != 1)
                {
                    throw new InvalidOperationException(
                        $"Post-shutdown duplicate close dispatched OnClose {reopenedComponent.OnCloseCount} times.");
                }
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
            }
            finally
            {
                await RemoveABatchOwnerAsync(ownerA);
                await RemoveABatchOwnerAsync(ownerB);
                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        [AgentCallable("A批02：业务 OnOpen 失败与 AttachToGroup 失败向调用者传播且回滚干净、原窗口恢复。", 180)]
        public static async UniTask RunFairyABatchInitializationFailureSmokeTest()
        {
            FairyUIManager uiManager = FairyUIManager.Instance;
            ABatchTestFixture fixture = await BeginABatchTestAsync("initialization failure tests");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            TestOwner owner = null;
            List<SystemObject> viewReadySystems = null;
            SystemObject poisonSystem = null;
            DisplayObject originalFocus = Stage.inst.focus;
            try
            {
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                owner = await CreateABatchOwnerAsync("FairyABatchFailure");

                await FairyInventoryFlow.OpenOverlayAsync(owner.Owner);
                FairyUIForm overlay = uiManager.GetUIForm(ABatchOverlayAsset);
                if (overlay?.Presenter is not FairyUIFormComponent overlayComponent)
                {
                    throw new InvalidOperationException("Failure test could not open its anchor overlay.");
                }
                int overlaySerial = overlay.SerialId;
                int childrenBefore = owner.Owner.ChildrenCount();
                IReadOnlyList<FairyPackageDiagnostic> packageBaseline = FairyPackageManager.GetDiagnostics();
                if (packageBaseline.Count == 0 || UIPackage.GetByName("Package1") == null)
                {
                    throw new InvalidOperationException(
                        "Failure test anchor overlay did not acquire the Package1 reference baseline.");
                }

                Exception wrongParamsFailure = null;
                FairyUIFormComponent failedDialogComponent = null;
                GComponent failedDialogView = null;
                Stage.inst.SetFocus(overlay.View.displayObject);
                DisplayObject failureFocus = Stage.inst.focus;
                FairyUIManager.AfterViewReadyForTesting = presenter =>
                {
                    failedDialogComponent = presenter as FairyUIFormComponent;
                    failedDialogView = failedDialogComponent?.Context?.View;
                };
                try
                {
                    await owner.Owner.OpenFairyUIFormAsync(UGFUIFormId.DialogForm, new object());
                }
                catch (Exception exception)
                {
                    wrongParamsFailure = exception;
                }

                if (wrongParamsFailure is not InvalidOperationException wrongParams ||
                    wrongParams.Message != "FairyGUI dialog requires DialogParams.")
                {
                    throw new InvalidOperationException(
                        "Dialog OnOpen failure did not propagate the original InvalidOperationException.",
                        wrongParamsFailure);
                }
                AssertABatchFailureState(
                    uiManager,
                    owner.Owner,
                    overlaySerial,
                    overlayComponent,
                    childrenBefore,
                    "wrong DialogParams",
                    failureFocus,
                    packageBaseline,
                    failedDialogComponent,
                    failedDialogView);
                if (failedDialogComponent is not FairyDialogFormComponent failedDialogPresenter ||
                    ReferenceEquals(failedDialogComponent, overlayComponent) ||
                    failedDialogPresenter.ButtonClick != null ||
                    failedDialogView is not UIDialog failedDialog ||
                    !failedDialogView.isDisposed ||
                    !failedDialog.ConfirmButton.onClick.isEmpty ||
                    !failedDialog.CancelButton.onClick.isEmpty ||
                    !failedDialog.OtherButton.onClick.isEmpty)
                {
                    throw new InvalidOperationException(
                        "Rejected Dialog open left its presenter, view, callbacks or button listeners behind.");
                }

                DialogParams dialogParams = new DialogParams
                {
                    Mode = 1,
                    Title = "A-batch dialog",
                    Message = "Recovery after rejected open",
                    UserData = "A-batch",
                };
                FairyUIForm dialog = await FairyDialogFlow.OpenAsync(owner.Owner, dialogParams);
                if (dialog == null ||
                    !owner.Owner.OwnsFairyUIForm(dialog.SerialId) ||
                    !uiManager.HasUIForm(dialog.SerialId))
                {
                    throw new InvalidOperationException("Dialog could not reopen with valid DialogParams.");
                }
                if (!owner.Owner.CloseFairyUIForm(dialog.SerialId) ||
                    !uiManager.HasUIForm(overlaySerial) ||
                    !owner.Owner.OwnsFairyUIForm(overlaySerial) ||
                    !overlayComponent.Context.IsAlive ||
                    !overlay.View.visible ||
                    !overlay.View.touchable)
                {
                    throw new InvalidOperationException(
                        "Closing the recovered dialog did not preserve the anchor overlay.");
                }

                // Real ET OnViewReady failure: append a throwing system to the existing demo system list.
                InvalidOperationException expected = new InvalidOperationException("A-batch real OnViewReady failure.");
                viewReadySystems = EntitySystemSingleton.Instance.TypeSystems.GetSystems(
                    typeof(FairyDemoFormComponent),
                    typeof(IFairyUIFormOnViewReadySystem));
                if (viewReadySystems == null)
                {
                    throw new InvalidOperationException("FairyDemoFormComponent has no OnViewReady system list.");
                }
                poisonSystem = new ThrowOnViewReadyABatchSystem(expected);
                viewReadySystems.Add(poisonSystem);
                Stage.inst.SetFocus(overlay.View.displayObject);
                failureFocus = Stage.inst.focus;

                Exception viewReadyFailure = null;
                try
                {
                    await owner.Owner.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, owner.Owner);
                }
                catch (Exception exception)
                {
                    viewReadyFailure = exception;
                }
                finally
                {
                    viewReadySystems.Remove(poisonSystem);
                }

                ThrowOnViewReadyABatchSystem poison = (ThrowOnViewReadyABatchSystem)poisonSystem;
                if (!ReferenceEquals(viewReadyFailure, expected))
                {
                    throw new InvalidOperationException(
                        "Real ET OnViewReady system failure was not propagated unchanged.",
                        viewReadyFailure);
                }
                AssertABatchFailureState(
                    uiManager,
                    owner.Owner,
                    overlaySerial,
                    overlayComponent,
                    childrenBefore,
                    "OnViewReady exception",
                    failureFocus,
                    packageBaseline,
                    poison.CapturedComponent,
                    poison.CapturedView);
                if (poison.CapturedComponent is not FairyDemoFormComponent poisonComponent ||
                    poisonComponent.OnCloseCount != 1 ||
                    poison.CapturedView is not UIMainView poisonView ||
                    !poisonView.RefreshButton.onClick.isEmpty ||
                    !poisonView.OpenInventoryButton.onClick.isEmpty ||
                    !poisonView.OpenSettingsButton.onClick.isEmpty ||
                    !poisonView.OpenAchievementButton.onClick.isEmpty ||
                    !poisonView.OpenHudButton.onClick.isEmpty)
                {
                    throw new InvalidOperationException(
                        "OnViewReady failure left the demo presenter, view or button listeners behind.");
                }
                if (FairyUIManager.AfterViewReadyForTesting != null)
                {
                    throw new InvalidOperationException(
                        "OnViewReady failure left the Editor after-view hook installed.");
                }

                // Exercise the original window through its real close button before the next failure case.
                if (overlay.View is not UIInventoryOverlayView overlayControl ||
                    overlayControl.CloseButton == null ||
                    overlayControl.CloseButton.onClick.isEmpty)
                {
                    throw new InvalidOperationException(
                        "Anchor overlay has no bound CloseButton for the real interaction recovery check.");
                }
                overlayControl.CloseButton.onClick.Call();
                if (uiManager.HasUIForm(overlaySerial) ||
                    owner.Owner.OwnsFairyUIForm(overlaySerial) ||
                    overlayComponent is not FairyInventoryOverlayFormComponent closedOverlay ||
                    !closedOverlay.IsDisposed ||
                    closedOverlay.OnCloseCount != 1 ||
                    !overlayControl.CloseButton.onClick.isEmpty)
                {
                    throw new InvalidOperationException(
                        "Clicking the anchor overlay's real CloseButton did not close it cleanly after an initialization failure.");
                }
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                await FairyInventoryFlow.OpenOverlayAsync(owner.Owner);
                overlay = uiManager.GetUIForm(ABatchOverlayAsset);
                if (overlay?.Presenter is not FairyUIFormComponent reopenedOverlayComponent ||
                    !overlay.View.visible ||
                    !overlay.View.touchable)
                {
                    throw new InvalidOperationException(
                        "Anchor overlay could not be reopened after its real CloseButton interaction.");
                }
                overlayComponent = reopenedOverlayComponent;
                overlaySerial = overlay.SerialId;
                childrenBefore = owner.Owner.ChildrenCount();
                packageBaseline = FairyPackageManager.GetDiagnostics();

                // Real AttachToGroup failure: pre-attach the same view during the view-ready hook.
                FieldInfo groupsField = typeof(FairyUIManager).GetField(
                    "m_Groups",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Dictionary<string, FairyUIGroup> groups = groupsField?.GetValue(uiManager) as
                    Dictionary<string, FairyUIGroup>;
                if (groups == null ||
                    !groups.TryGetValue("Default", out FairyUIGroup defaultGroup))
                {
                    throw new InvalidOperationException("Could not resolve the Default FairyGUI UI group.");
                }
                GComponent mountedView = null;
                FairyUIFormComponent mountedComponent = null;
                Exception mountFailure = null;
                Stage.inst.SetFocus(overlay.View.displayObject);
                failureFocus = Stage.inst.focus;
                try
                {
                    await owner.Owner.OpenFairyUIFormAfterViewReadyForTestingAsync(
                        UGFUIFormId.FairyDemoForm,
                        owner.Owner,
                        component =>
                        {
                            mountedComponent = component;
                            mountedView = component.Context.View;
                            defaultGroup.Helper.AddForm(mountedView, 0, attachToSafeArea: false);
                        });
                }
                catch (Exception exception)
                {
                    mountFailure = exception;
                }
                finally
                {
                    FairyUIManager.AfterViewReadyForTesting = null;
                }

                if (mountFailure is not InvalidOperationException ||
                    !mountFailure.Message.Contains("is already attached to UI group"))
                {
                    throw new InvalidOperationException(
                        "AttachToGroup failure did not propagate its original invalid-operation error.",
                        mountFailure);
                }
                AssertABatchFailureState(
                    uiManager,
                    owner.Owner,
                    overlaySerial,
                    overlayComponent,
                    childrenBefore,
                    "AttachToGroup failure",
                    failureFocus,
                    packageBaseline,
                    mountedComponent,
                    mountedView);
                if (mountedComponent == null || !mountedComponent.IsDisposed ||
                    mountedView == null || !mountedView.isDisposed)
                {
                    throw new InvalidOperationException(
                        "AttachToGroup rollback leaked the failed presenter or pre-attached view.");
                }
                FairyUIGroup overlayGroup = uiManager.GetUIForm(overlaySerial)?.UIGroup;
                if (overlayGroup == null ||
                    overlayGroup.UIFormCount != 1 ||
                    defaultGroup.UIFormCount != 0)
                {
                    throw new InvalidOperationException(
                        $"AttachToGroup rollback left Pop/Default forms={overlayGroup?.UIFormCount}/{defaultGroup.UIFormCount}; expected the anchor overlay in Pop and no failed form in Default.");
                }
            }
            finally
            {
                if (viewReadySystems != null && poisonSystem != null)
                {
                    viewReadySystems.Remove(poisonSystem);
                }
                FairyUIManager.AfterViewReadyForTesting = null;
                if (originalFocus != null && !originalFocus.isDisposed)
                {
                    Stage.inst.SetFocus(originalFocus);
                }
                else
                {
                    Stage.inst.SetFocus(null);
                }
                await RemoveABatchOwnerAsync(owner);
                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        [AgentCallable("A批03：界面容器真实开关 30 轮与实体回收均归还事件/资源容器引用池。", 240)]
        public static async UniTask RunFairyABatchContainerPoolSmokeTest()
        {
            FairyUIManager uiManager = FairyUIManager.Instance;
            ABatchTestFixture fixture = await BeginABatchTestAsync("container pool test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            TestOwner owner = null;
            TestOwner replacementOwner = null;
            List<ResourceContainer> parkedResources = new List<ResourceContainer>();
            try
            {
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                owner = await CreateABatchOwnerAsync("FairyABatchContainerPool");
                ReferencePoolInfo eventsBefore = FindABatchPool(typeof(EventContainer));
                ReferencePoolInfo resourcesBefore = FindABatchPool(typeof(ResourceContainer));
                EventHandler<GameEventArgs> handler = (_, _) => { };

                for (int i = 0; i < 30; i++)
                {
                    FairyUIForm form = await owner.Owner.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, owner.Owner);
                    if (form.Presenter is not FairyDemoFormComponent component ||
                        component.Context == null)
                    {
                        throw new InvalidOperationException(
                            $"Container cycle {i} did not create a live FairyDemoFormComponent.");
                    }
                    FairyUIFormContext context = component.Context;
                    context.Events.Subscribe(ABatchEventId, handler);
                    if (!GameEntry.Event.Check(ABatchEventId, handler))
                    {
                        throw new InvalidOperationException(
                            $"Container cycle {i} did not register its event subscription.");
                    }
                    TextAsset asset = await context.Resources.LoadAssetAsync<TextAsset>(DemoAsset);
                    if (asset == null)
                    {
                        throw new InvalidOperationException(
                            $"Container cycle {i} did not load the external resource into its context.");
                    }
                    if (!owner.Owner.CloseFairyUIForm(form.SerialId))
                    {
                        throw new InvalidOperationException(
                            $"Container cycle {i} could not close the form through its owner.");
                    }
                    if (uiManager.HasUIForm(form.SerialId) ||
                        owner.Owner.OwnsFairyUIForm(form.SerialId) ||
                        GameEntry.Event.Check(ABatchEventId, handler) ||
                        !component.IsDisposed ||
                        context.IsAlive)
                    {
                        throw new InvalidOperationException(
                            $"Container cycle {i} left a form, subscription or context alive.");
                    }
                    await WaitForFairyPackageDiagnosticsAsync(
                        baseline.PackageDiagnostics,
                        baseline.Package != null);
                }

                ReferencePoolInfo eventsAfter = FindABatchPool(typeof(EventContainer));
                ReferencePoolInfo resourcesAfter = FindABatchPool(typeof(ResourceContainer));
                AssertABatchPoolDelta(
                    eventsBefore,
                    eventsAfter,
                    "EventContainer after 30 UI cycles");
                AssertABatchPoolDelta(
                    resourcesBefore,
                    resourcesAfter,
                    "ResourceContainer after 30 UI cycles");

                // A reused EventContainer must not deliver the previous owner's subscription or duplicate the new one.
                int oldEventCount = 0;
                int newEventCount = 0;
                EventHandler<GameEventArgs> oldEvent = (_, _) => oldEventCount++;
                EventHandler<GameEventArgs> newEvent = (_, _) => newEventCount++;
                EventContainer reusedEvents = EventContainer.Create(owner.Owner);
                reusedEvents.Subscribe(ABatchEntityEventId, oldEvent);
                reusedEvents.UnsubscribeAll();
                if (GameEntry.Event.Check(ABatchEntityEventId, oldEvent))
                {
                    throw new InvalidOperationException("EventContainer unsubscribe left the old handler registered.");
                }
                ReferencePool.Release(reusedEvents);
                EventContainer reusedEventsAgain = EventContainer.Create(owner.Owner);
                if (!ReferenceEquals(reusedEvents, reusedEventsAgain))
                {
                    throw new InvalidOperationException("EventContainer pool did not reuse the released instance.");
                }
                reusedEventsAgain.Subscribe(ABatchEntityEventId, newEvent);
                GameEntry.Event.FireNow(owner.Owner, ReferencePool.Acquire<ABatchEventArgs>());
                if (oldEventCount != 0 ||
                    newEventCount != 1 ||
                    GameEntry.Event.Check(ABatchEntityEventId, oldEvent) ||
                    !GameEntry.Event.Check(ABatchEntityEventId, newEvent))
                {
                    throw new InvalidOperationException(
                        $"Reused EventContainer delivered old/new handlers {oldEventCount}/{newEventCount} times.");
                }
                reusedEventsAgain.UnsubscribeAll();
                ReferencePool.Release(reusedEventsAgain);

                // A late response from the released container must not pollute the replacement owner or its asset list.
                replacementOwner = await CreateABatchOwnerAsync("FairyABatchContainerReplacement");
                if (ReferenceEquals(replacementOwner.Owner, owner.Owner))
                {
                    throw new InvalidOperationException(
                        "Container reuse fixture did not create a distinct replacement owner.");
                }
                int unusedResources = (int)FindABatchPool(typeof(ResourceContainer)).UnusedReferenceCount;
                for (int i = 0; i < unusedResources; i++)
                {
                    parkedResources.Add(ReferencePool.Acquire<ResourceContainer>());
                }
                bool createdSeed = parkedResources.Count == 0;
                ResourceContainer seed = createdSeed
                    ? ReferencePool.Acquire<ResourceContainer>()
                    : parkedResources[0];
                if (!createdSeed)
                {
                    parkedResources.RemoveAt(0);
                }
                ReferencePool.Release(seed);
                ReferencePoolInfo reuseResourcesBefore = FindABatchPool(typeof(ResourceContainer));
                UniTaskCompletionSource<bool> gate = new UniTaskCompletionSource<bool>();
                UniTaskCompletionSource<bool> hookEntered = new UniTaskCompletionSource<bool>();
                TextAsset staleLoadedAsset = null;
                List<UnityEngine.Object> staleUnloads = new List<UnityEngine.Object>();
                ResourceContainer staleContainer = ResourceContainer.Create(owner.Owner);
                ResourceContainer replacementContainer = null;
                bool staleReleased = false;
                bool replacementReleased = false;
                ResourceContainer.AssetUnloadedForTesting = asset => staleUnloads.Add(asset);
                ResourceContainer.BeforeAsyncVersionCheckForTesting = loaded =>
                {
                    staleLoadedAsset = loaded as TextAsset;
                    hookEntered.TrySetResult(true);
                    return gate.Task;
                };
                try
                {
                    UniTask<TextAsset> staleLoad = staleContainer.LoadAssetAsync<TextAsset>(DemoAsset);
                    for (int i = 0; i < 600 && hookEntered.Task.Status != UniTaskStatus.Succeeded; i++)
                    {
                        await UniTask.Yield();
                    }
                    if (hookEntered.Task.Status != UniTaskStatus.Succeeded)
                    {
                        throw new InvalidOperationException(
                            "ResourceContainer's old async load did not reach the test gate before its version check.");
                    }
                    staleContainer.UnloadAllAssets(false);
                    ReferencePool.Release(staleContainer);
                    staleReleased = true;
                    if (staleContainer.Owner != null)
                    {
                        throw new InvalidOperationException(
                            "ResourceContainer pool did not clear the owner when the released container returned to the pool.");
                    }
                    ResourceContainer.BeforeAsyncVersionCheckForTesting = null;
                    replacementContainer = ResourceContainer.Create(replacementOwner.Owner);
                    if (!ReferenceEquals(staleContainer, replacementContainer) ||
                        !ReferenceEquals(replacementContainer.Owner, replacementOwner.Owner))
                    {
                        throw new InvalidOperationException(
                            "ResourceContainer pool did not reuse the released instance for the replacement owner: " +
                            $"sameInstance={ReferenceEquals(staleContainer, replacementContainer)}, " +
                            $"replacementOwnerMatches={ReferenceEquals(replacementContainer.Owner, replacementOwner.Owner)}, " +
                            $"replacementOwnerWasStaleOwner={ReferenceEquals(replacementContainer.Owner, owner.Owner)}.");
                    }
                    TextAsset replacementAsset = await replacementContainer.LoadAssetAsync<TextAsset>(DemoAsset);
                    if (replacementAsset == null)
                    {
                        throw new InvalidOperationException(
                            "ResourceContainer replacement owner could not load its asset.");
                    }
                    gate.TrySetResult(true);
                    TextAsset lateAsset = await staleLoad;
                    FieldInfo assetsField = typeof(ResourceContainer).GetField(
                        "m_Assets",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    List<UnityEngine.Object> replacementAssets =
                        assetsField?.GetValue(replacementContainer) as List<UnityEngine.Object>;
                    if (lateAsset != null ||
                        !ReferenceEquals(replacementContainer.Owner, replacementOwner.Owner) ||
                        staleLoadedAsset == null ||
                        staleUnloads.Count != 1 ||
                        !ReferenceEquals(staleUnloads[0], staleLoadedAsset) ||
                        replacementAssets == null ||
                        replacementAssets.Count != 1 ||
                        !ReferenceEquals(replacementAssets[0], replacementAsset))
                    {
                        throw new InvalidOperationException(
                            $"Released ResourceContainer's late load polluted its replacement owner: " +
                            $"lateAsset={lateAsset != null}, staleLoaded={staleLoadedAsset != null}, unloads={staleUnloads.Count}, " +
                            $"replacementAssets=[{string.Join(", ", replacementAssets?.Select(asset => asset?.name ?? "<null>") ?? Array.Empty<string>())}].");
                    }
                    replacementContainer.UnloadAllAssets(false);
                    ReferencePool.Release(replacementContainer);
                    replacementReleased = true;
                    if (staleUnloads.Count != 2)
                    {
                        throw new InvalidOperationException(
                            $"Stale ResourceContainer release expected one stale and one replacement unload, observed {staleUnloads.Count}.");
                    }
                    AssertABatchPoolDelta(
                        reuseResourcesBefore,
                        FindABatchPool(typeof(ResourceContainer)),
                        "stale ResourceContainer load after release/reuse",
                        expectedAcquires: 2);
                }
                finally
                {
                    ResourceContainer.BeforeAsyncVersionCheckForTesting = null;
                    ResourceContainer.AssetUnloadedForTesting = null;
                    gate.TrySetResult(true);
                    if (replacementContainer != null && !replacementReleased)
                    {
                        replacementContainer.UnloadAllAssets(false);
                        ReferencePool.Release(replacementContainer);
                    }
                    if (!staleReleased)
                    {
                        staleContainer.UnloadAllAssets(false);
                        ReferencePool.Release(staleContainer);
                    }
                }
                ReleaseABatchParkedResources(parkedResources);
                if (createdSeed)
                {
                    ReferencePool.Remove<ResourceContainer>(1);
                }

                // FairyEntity: untouched containers stay uncreated; a used Events container is returned once.
                ReferencePoolInfo entityEventsBefore = FindABatchPool(typeof(EventContainer));
                ReferencePoolInfo entityResourcesBefore = FindABatchPool(typeof(ResourceContainer));
                PoolProbeABatchFairyEntity unused = new PoolProbeABatchFairyEntity();
                unused.OnInit(null);
                unused.OnRecycle();
                AssertABatchPoolDelta(
                    entityEventsBefore,
                    FindABatchPool(typeof(EventContainer)),
                    "FairyEntity unused Events",
                    expectedAcquires: 0);
                AssertABatchPoolDelta(
                    entityResourcesBefore,
                    FindABatchPool(typeof(ResourceContainer)),
                    "FairyEntity unused Resources",
                    expectedAcquires: 0);

                EventHandler<GameEventArgs> entityHandler = (_, _) => { };
                PoolProbeABatchFairyEntity used = new PoolProbeABatchFairyEntity();
                used.OnInit(null);
                used.Subscribe(ABatchEntityEventId, entityHandler);
                if (!GameEntry.Event.Check(ABatchEntityEventId, entityHandler))
                {
                    throw new InvalidOperationException("FairyEntity event subscription was not registered.");
                }
                used.OnRecycle();
                if (GameEntry.Event.Check(ABatchEntityEventId, entityHandler))
                {
                    throw new InvalidOperationException("FairyEntity recycle left its event subscription behind.");
                }
                AssertABatchPoolDelta(
                    entityEventsBefore,
                    FindABatchPool(typeof(EventContainer)),
                    "FairyEntity Events after Init/Recycle",
                    expectedAcquires: 1);
                AssertABatchPoolDelta(
                    entityResourcesBefore,
                    FindABatchPool(typeof(ResourceContainer)),
                    "FairyEntity Resources after Init/Recycle",
                    expectedAcquires: 0);

                // FairyEntity.UnloadAsset must not be a no-op: it lazily creates Resources, forwards once, and returns it.
                TextAsset entityAsset = await GameEntry.Resource.LoadAssetAsync<TextAsset>(DemoAsset);
                if (entityAsset == null)
                {
                    throw new InvalidOperationException("Could not load the asset used to verify FairyEntity.UnloadAsset.");
                }
                bool entityAssetReleased = false;
                ReferencePoolInfo entityUnloadBefore = FindABatchPool(typeof(ResourceContainer));
                List<UnityEngine.Object> entityUnloads = new List<UnityEngine.Object>();
                PoolProbeABatchFairyEntity resourceUser = new PoolProbeABatchFairyEntity();
                try
                {
                    resourceUser.OnInit(null);
                    ResourceContainer.AssetUnloadedForTesting = asset => entityUnloads.Add(asset);
                    resourceUser.UnloadAsset(entityAsset);
                    entityAssetReleased = true;
                    if (entityUnloads.Count != 1 || !ReferenceEquals(entityUnloads[0], entityAsset))
                    {
                        throw new InvalidOperationException(
                            $"FairyEntity.UnloadAsset did not forward to the resource backend exactly once (observed {entityUnloads.Count}).");
                    }
                }
                finally
                {
                    ResourceContainer.AssetUnloadedForTesting = null;
                    resourceUser.OnRecycle();
                    if (!entityAssetReleased)
                    {
                        GameEntry.Resource.UnloadAsset(entityAsset);
                    }
                }
                AssertABatchPoolDelta(
                    entityUnloadBefore,
                    FindABatchPool(typeof(ResourceContainer)),
                    "FairyEntity Resources after UnloadAsset/Recycle",
                    expectedAcquires: 1);
            }
            finally
            {
                ReleaseABatchParkedResources(parkedResources);
                await RemoveABatchOwnerAsync(owner);
                await RemoveABatchOwnerAsync(replacementOwner);
                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        [AgentCallable("A批03：外部资产校验失败时恰卸载一次、包可重试，共享包取消隔离。", 240)]
        public static async UniTask RunFairyABatchPackageRecoverySmokeTest()
        {
            FairyUIManager uiManager = FairyUIManager.Instance;
            ABatchTestFixture fixture = await BeginABatchTestAsync("package recovery test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            FieldInfo catalogField = typeof(FairyPackageManager).GetField(
                "s_Catalog",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (catalogField == null)
            {
                throw new InvalidOperationException("Could not find FairyPackageManager.s_Catalog for the test fixture.");
            }

            List<UnityEngine.Object> unloads = new List<UnityEngine.Object>();
            List<(string Path, UnityEngine.Object Asset)> loaded =
                new List<(string Path, UnityEngine.Object Asset)>();
            FairyPackageCatalog originalCatalog = null;
            TextAsset manifestAsset = null;
            FairyPackageLease failedLease = null;
            FairyPackageLease retryLease = null;
            FairyPackageLease sharedLeaseB = null;
            try
            {
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                IReadOnlyList<FairyPackageDiagnostic> baselinePackages =
                    FairyPackageManager.GetDiagnostics();
                if (baselinePackages.Count != 0)
                {
                    throw new InvalidOperationException(
                        "Package recovery fixture requires no active package after closing the main demo; actual=[" +
                        string.Join(
                            "; ",
                            baselinePackages.Select(
                                diagnostic =>
                                    $"{diagnostic.Name} status={diagnostic.Status} refs={diagnostic.ReferenceCount} pinned={diagnostic.IsPinned} gen={diagnostic.Generation}")) +
                        "].");
                }

                // Take a live state first, then poison only the manifest used by the loader's hash check.
                failedLease = await FairyPackageManager.AcquireAsync("Package1");
                FairyPackageManager.PackageState state =
                    failedLease.States[failedLease.States.Length - 1];
                originalCatalog = catalogField.GetValue(null) as FairyPackageCatalog;
                if (originalCatalog == null)
                {
                    throw new InvalidOperationException(
                        "The package catalog is not loaded after acquiring Package1 for the recovery fixture.");
                }
                if (UIPackage.GetByName("Package1") == null)
                {
                    throw new InvalidOperationException(
                        "The package recovery fixture could not acquire a live Package1 state.");
                }

                manifestAsset = await GameEntry.Resource.LoadAssetAsync<TextAsset>(ABatchManifestAsset);
                if (manifestAsset == null)
                {
                    throw new InvalidOperationException("Could not load the FairyGUI package manifest for the fixture.");
                }
                JObject manifest = JObject.Parse(manifestAsset.text);
                JToken package = manifest["packages"]?.FirstOrDefault(
                    candidate => (string)candidate["name"] == "Package1");
                JToken runtimeAsset = package?["runtimeAssets"]?.FirstOrDefault(
                    candidate => ((string)candidate["path"] ?? string.Empty).Contains("strings"));
                if (runtimeAsset == null)
                {
                    throw new InvalidOperationException(
                        "The manifest fixture could not find Package1's runtime strings asset.");
                }
                runtimeAsset["sha256"] = new string('0', 64);
                FairyPackageCatalog poisonedCatalog = FairyPackageCatalog.Parse(manifest.ToString());
                catalogField.SetValue(null, poisonedCatalog);
                FairyPackageManager.AssetUnloadedForTesting = asset => unloads.Add(asset);
                FairyPackageManager.AssetLoadedForTesting = (path, asset) => loaded.Add((path, asset));

                MethodInfo loadMethod = typeof(FairyPackageManager).GetMethod(
                    "LoadPackageResourceAsync",
                    BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo waitMethod = typeof(FairyPackageManager).GetMethod(
                    "WaitForPendingAssetsAsync",
                    BindingFlags.Static | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(FairyPackageManager.PackageState), typeof(CancellationToken) },
                    null);
                if (loadMethod == null || waitMethod == null)
                {
                    throw new InvalidOperationException(
                        "Could not find the FairyGUI package loader fixture methods.");
                }

                loadMethod.Invoke(
                    null,
                    new object[]
                    {
                        state,
                        "Package1_strings_ChineseSimplified",
                        ".xml",
                        typeof(TextAsset),
                        null,
                    });
                Exception loadFailure = null;
                try
                {
                    UniTask pending = (UniTask)waitMethod.Invoke(
                        null,
                        new object[] { state, CancellationToken.None });
                    await pending;
                }
                catch (Exception exception)
                {
                    loadFailure = exception;
                }

                string unloadedNames = string.Join(", ", unloads.Select(asset => asset?.name ?? "<null>"));
                if (loadFailure is not FairyUIException loadException ||
                    loadException.Error != FairyUIError.ResourceLoadFailed ||
                    !ReferenceEquals(loadException.InnerException, state.PendingAssetError) ||
                    state.PendingAssetError is not FairyUIException hashException ||
                    hashException.Error != FairyUIError.PackageManifestInvalid)
                {
                    throw new InvalidOperationException(
                        $"Poisoned external-asset hash did not fail as ResourceLoadFailed -> PackageManifestInvalid; " +
                        $"loadFailure={loadFailure?.GetType().Name ?? "<null>"}:{loadFailure?.Message ?? "<null>"}, " +
                        $"pendingError={state.PendingAssetError?.GetType().Name ?? "<null>"}:{state.PendingAssetError?.Message ?? "<null>"}.",
                        loadFailure ?? state.PendingAssetError);
                }
                if (!hashException.Message.Contains("Package1") ||
                    !hashException.Message.Contains("Package1_strings_ChineseSimplified") ||
                    !hashException.Message.Contains("hash mismatch"))
                {
                    throw new InvalidOperationException(
                        $"Package manifest failure did not identify the mismatched strings asset: {hashException.Message}");
                }
                if (state.LoadedAssets.Count != 0)
                {
                    throw new InvalidOperationException(
                        $"A failed external-asset transfer was retained in PackageState.LoadedAssets; count={state.LoadedAssets.Count}.");
                }
                string stringsAssetPath =
                    FairyLocalization.GetStringsAssetName("Package1", FairyLocalization.CurrentLanguage);
                List<(string Path, UnityEngine.Object Asset)> failedLoads = loaded
                    .Where(entry => entry.Path == stringsAssetPath)
                    .ToList();
                if (failedLoads.Count != 1 ||
                    failedLoads[0].Asset is not TextAsset failedAsset)
                {
                    throw new InvalidOperationException(
                        $"Expected one rejected strings load notification for {stringsAssetPath}; " +
                        $"loaded=[{string.Join(", ", loaded.Select(entry => $"{entry.Path}:{entry.Asset?.GetType().Name ?? "<null>"}"))}].");
                }
                if (failedAsset == null ||
                    unloads.Any(asset => asset == null) ||
                    unloads.Count(asset => ReferenceEquals(asset, failedAsset)) != 1)
                {
                    throw new InvalidOperationException(
                        $"Expected the rejected external strings asset to reach unload once by object identity; " +
                        $"loaded={stringsAssetPath}, unloads=[{unloadedNames}], pendingError={state.PendingAssetError?.Message ?? "<null>"}.");
                }

                // Keep the unload observation open through lease disposal and package baseline cleanup.
                if (originalCatalog != null)
                {
                    catalogField.SetValue(null, originalCatalog);
                }
                if (manifestAsset != null)
                {
                    GameEntry.Resource.UnloadAsset(manifestAsset);
                    manifestAsset = null;
                }

                failedLease.Dispose();
                failedLease = null;
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                if (unloads.Any(asset => asset == null) ||
                    unloads.Count(asset => ReferenceEquals(asset, failedAsset)) != 1)
                {
                    throw new InvalidOperationException(
                        $"Disposing the failed package unloaded or nulled the rejected external asset again; " +
                        $"unloads=[{string.Join(", ", unloads.Select(asset => asset?.name ?? "<null>"))}].");
                }
                loaded.Clear();
                unloads.Clear();

                retryLease = await FairyPackageManager.AcquireAsync("Package1");
                FairyPackageManager.PackageState retryState =
                    retryLease.States[retryLease.States.Length - 1];
                UIPackage registeredPackage = UIPackage.GetByName("Package1");
                PackageItem mainItem = retryState.Package?.GetItemByName("MainView") ??
                    retryState.Package?.GetItemByName("MainView.xml");
                if (registeredPackage == null ||
                    !ReferenceEquals(retryState.Package, UIPackage.GetByName("Package1")) ||
                    retryState.Generation <= state.Generation ||
                    retryState.Status != FairyPackageStatus.Ready ||
                    retryState.PendingAssetError != null ||
                    retryState.PendingAssetLoads != 0 ||
                    mainItem == null)
                {
                    throw new InvalidOperationException(
                        $"Package retry after a failed hash did not register Package1: " +
                        $"registered={registeredPackage?.name ?? "<null>"}, statePackage={retryState.Package?.name ?? "<null>"}, " +
                        $"generation={retryState.Generation}/{state.Generation}, status={retryState.Status}, " +
                        $"pendingLoads={retryState.PendingAssetLoads}, pendingError={retryState.PendingAssetError?.Message ?? "<null>"}, " +
                        $"loaded=[{string.Join(", ", retryState.LoadedAssets.Select(asset => $"{asset?.GetType().Name}:{asset?.name}"))}].");
                }
                // Package1's strings files are loaded through the real localization bridge, not UIPackage's callback.
                FairyLocalization.Reset();
                await FairyLocalization.ApplyAsync("Package1");
                List<(string Path, UnityEngine.Object Asset)> retriedLoads = loaded
                    .Where(entry => entry.Path == stringsAssetPath)
                    .ToList();
                bool reloadedStrings =
                    retriedLoads.Count == 1 &&
                    retriedLoads[0].Asset is TextAsset reloadedAsset &&
                    reloadedAsset != null;
                bool translationsApplied =
                    TranslationHelper.strings != null &&
                    TranslationHelper.strings.TryGetValue("7xe70", out Dictionary<string, string> translated) &&
                    translated.TryGetValue("title", out string title) &&
                    title == "GDK 多语言标题";
                if (!reloadedStrings || !translationsApplied)
                {
                    throw new InvalidOperationException(
                        $"Retrying Package1 did not reload and apply its external strings asset; " +
                        $"reloaded={reloadedStrings}, translationsApplied={translationsApplied}, " +
                        $"loaded=[{string.Join(", ", loaded.Select(entry => $"{entry.Path}:{entry.Asset?.name ?? "<null>"}"))}], " +
                        $"unloads=[{string.Join(", ", unloads.Select(asset => asset?.name ?? "<null>"))}].");
                }
                retryLease.Dispose();
                retryLease = null;
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);

                // Deterministically hold the shared package load in flight: cancel waiter A, then release waiter B.
                UniTaskCompletionSource<bool> descriptorGate = new UniTaskCompletionSource<bool>();
                Func<UnityGameFramework.Runtime.ResourceComponent, string, CancellationToken, UniTask<TextAsset>>
                    originalDescriptorLoader = FairyPackageManager.DescriptorLoaderOverride;
                using (CancellationTokenSource cancelledWaiter = new CancellationTokenSource())
                {
                    try
                    {
                        FairyPackageManager.DescriptorLoaderOverride = async (resourceComponent, path, token) =>
                        {
                            await descriptorGate.Task;
                            return await resourceComponent.LoadAssetAsync<TextAsset>(
                                path,
                                cancellationToken: token);
                        };
                        UniTask<FairyPackageLease> waiterA =
                            FairyPackageManager.AcquireAsync("Package1", cancelledWaiter.Token);
                        bool loadingObserved = false;
                        for (int i = 0; i < 100; i++)
                        {
                            foreach (FairyPackageDiagnostic diagnostic in FairyPackageManager.GetDiagnostics())
                            {
                                if (diagnostic.Name == "Package1" &&
                                    diagnostic.Status == FairyPackageStatus.Loading)
                                {
                                    loadingObserved = true;
                                    break;
                                }
                            }
                            if (loadingObserved)
                            {
                                break;
                            }
                            await UniTask.Yield();
                        }
                        if (!loadingObserved)
                        {
                            throw new InvalidOperationException(
                                "Shared-package cancellation fixture did not observe the in-flight Loading state.");
                        }

                        UniTask<FairyPackageLease> waiterB = FairyPackageManager.AcquireAsync("Package1");
                        bool bothWaiters = false;
                        for (int i = 0; i < 100; i++)
                        {
                            foreach (FairyPackageDiagnostic diagnostic in FairyPackageManager.GetDiagnostics())
                            {
                                if (diagnostic.Name == "Package1" && diagnostic.ReferenceCount >= 2)
                                {
                                    bothWaiters = true;
                                    break;
                                }
                            }
                            if (bothWaiters)
                            {
                                break;
                            }
                            await UniTask.Yield();
                        }
                        if (!bothWaiters)
                        {
                            throw new InvalidOperationException(
                                "Shared-package cancellation fixture did not observe both waiters sharing Package1.");
                        }

                        cancelledWaiter.Cancel();
                        bool waiterACancelled = false;
                        try
                        {
                            FairyPackageLease leaseA = await waiterA;
                            leaseA?.Dispose();
                        }
                        catch (OperationCanceledException)
                        {
                            waiterACancelled = true;
                        }
                        if (!waiterACancelled)
                        {
                            throw new InvalidOperationException(
                                "Cancelling waiter A did not cancel its pending package lease.");
                        }
                        IReadOnlyList<FairyPackageDiagnostic> cancelledWaiterDiagnostics =
                            FairyPackageManager.GetDiagnostics();
                        if (cancelledWaiterDiagnostics.Count(diagnostic =>
                                diagnostic.Name == "Package1" &&
                                diagnostic.Status == FairyPackageStatus.Loading &&
                                diagnostic.ReferenceCount == 1) != 1)
                        {
                            throw new InvalidOperationException(
                                "Cancelling waiter A did not release exactly its own package reference.");
                        }

                        descriptorGate.TrySetResult(true);
                        sharedLeaseB = await waiterB;
                        FairyPackageManager.PackageState sharedState =
                            sharedLeaseB?.States[sharedLeaseB.States.Length - 1];
                        PackageItem sharedMainItem = sharedState?.Package?.GetItemByName("MainView") ??
                            sharedState?.Package?.GetItemByName("MainView.xml");
                        if (sharedLeaseB == null ||
                            UIPackage.GetByName("Package1") == null ||
                            sharedState == null ||
                            !ReferenceEquals(sharedState.Package, UIPackage.GetByName("Package1")) ||
                            sharedState.Status != FairyPackageStatus.Ready ||
                            sharedState.ReferenceCount != 1 ||
                            sharedState.PendingAssetError != null ||
                            sharedState.PendingAssetLoads != 0 ||
                            sharedMainItem == null)
                        {
                            throw new InvalidOperationException(
                                "Cancelling one shared-package waiter broke the other waiter or unloaded the live package.");
                        }
                    }
                    finally
                    {
                        FairyPackageManager.DescriptorLoaderOverride = originalDescriptorLoader;
                        descriptorGate.TrySetResult(true);
                    }
                }
                sharedLeaseB.Dispose();
                sharedLeaseB = null;
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
            }
            finally
            {
                FairyPackageManager.AssetUnloadedForTesting = null;
                FairyPackageManager.AssetLoadedForTesting = null;
                if (originalCatalog != null)
                {
                    catalogField.SetValue(null, originalCatalog);
                }
                if (manifestAsset != null)
                {
                    GameEntry.Resource.UnloadAsset(manifestAsset);
                }
                failedLease?.Dispose();
                retryLease?.Dispose();
                sharedLeaseB?.Dispose();
                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        private static UIComponent GetMainFairyOwner(FairyUIManager uiManager)
        {
            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            if (mainDemo?.Presenter is FairyUIFormComponent presenter && !presenter.IsDisposed)
            {
                return presenter.Parent as UIComponent;
            }
            return null;
        }

        private static async UniTask WaitForMainFairyUIAsync(FairyUIManager uiManager)
        {
            for (int frame = 0; frame < 1200; frame++)
            {
                if (GetMainFairyOwner(uiManager) != null && GetMainFairySerial(uiManager) > 0)
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new TimeoutException(
                "The main FairyGUI demo did not finish booting before the A-batch test started.");
        }

        private static async UniTask<ABatchTestFixture> BeginABatchTestAsync(string phase)
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException($"FairyGUI A-batch {phase} requires PlayMode.");
            }

            await ET.Client.FairyGUIBootstrap.InitializeAsync();
            FairyUIManager uiManager = FairyUIManager.Instance;
            await WaitForMainFairyUIAsync(uiManager);
            UIComponent mainOwner = GetMainFairyOwner(uiManager);
            int mainSerial = GetMainFairySerial(uiManager);
            bool restoreMain = mainOwner != null && mainSerial > 0;
            if (restoreMain && !mainOwner.CloseFairyUIForm(mainSerial))
            {
                throw new InvalidOperationException($"Failed to close the main FairyGUI demo before {phase}.");
            }
            if (restoreMain)
            {
                await WaitForUIFormClosedAsync(uiManager, mainSerial);
            }

            return new ABatchTestFixture(
                mainOwner,
                restoreMain,
                CaptureFairyRuntimeBaseline(uiManager));
        }

        private static int GetMainFairySerial(FairyUIManager uiManager)
        {
            FairyUIForm mainDemo = uiManager.GetUIForm(DemoAsset);
            return mainDemo?.SerialId ?? 0;
        }

        private static async UniTask<TestOwner> CreateABatchOwnerAsync(string name)
        {
            int fiberId = await FiberManager.Instance.Create(
                SchedulerType.Main,
                0,
                SceneType.NetClient,
                name);
            Scene root = GetFiber(FiberManager.Instance, fiberId).Root;
            return new TestOwner(fiberId, root.AddComponent<UIComponent>());
        }

        private static async UniTask RemoveABatchOwnerAsync(TestOwner owner)
        {
            if (owner == null)
            {
                return;
            }
            await FiberManager.Instance.Remove(owner.FiberId);
        }

        private static async UniTask RestoreABatchMainDemoAsync(
            FairyUIManager uiManager,
            UIComponent mainOwner,
            bool restoreMain)
        {
            if (restoreMain && mainOwner != null && !mainOwner.IsDisposed &&
                !mainOwner.OwnsFairyUIForm(GetMainFairySerial(uiManager)))
            {
                await mainOwner.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, mainOwner);
            }
        }

        private static void AssertABatchReleased(
            FairyUIManager uiManager,
            UIComponent owner,
            int serial,
            FairyUIFormComponent component,
            string phase)
        {
            if (uiManager.HasUIForm(serial) ||
                uiManager.LoadingUIFormCount != 0 ||
                owner.OwnsFairyUIForm(serial) ||
                owner.GetOwnedFairyUIFormCount() != 0 ||
                owner.GetPendingFairyUIOpenCount() != 0 ||
                component == null ||
                !component.IsDisposed)
            {
                throw new InvalidOperationException(
                    $"{phase} left loaded/loading/owned/pending ownership state or a live presenter behind.");
            }
        }

        private static void AssertABatchFailureState(
            FairyUIManager uiManager,
            UIComponent owner,
            int overlaySerial,
            FairyUIFormComponent overlayComponent,
            int overlayChildrenBefore,
            string phase,
            DisplayObject expectedFocus,
            IReadOnlyList<FairyPackageDiagnostic> packageBaseline,
            FairyUIFormComponent failedComponent = null,
            GComponent failedView = null)
        {
            if (uiManager.GetAllLoadedUIForms().Length != 1 ||
                uiManager.LoadingUIFormCount != 0 ||
                !uiManager.HasUIForm(overlaySerial) ||
                !owner.OwnsFairyUIForm(overlaySerial) ||
                owner.GetOwnedFairyUIFormCount() != 1 ||
                owner.GetPendingFairyUIOpenCount() != 0 ||
                owner.ChildrenCount() != overlayChildrenBefore ||
                overlayComponent.IsDisposed ||
                overlayComponent.Context == null ||
                !overlayComponent.Context.IsAlive ||
                overlayComponent.Context.View == null ||
                !overlayComponent.Context.View.visible ||
                !overlayComponent.Context.View.touchable ||
                !ReferenceEquals(Stage.inst.focus, expectedFocus) ||
                FairyUIManager.AfterViewReadyForTesting != null ||
                UIPackage.GetByName("Package1") == null ||
                !FairyPackageDiagnosticsMatch(packageBaseline, FairyPackageManager.GetDiagnostics()))
            {
                throw new InvalidOperationException(
                    $"{phase} leaked failed-open state, changed focus/package references, or disturbed the existing anchor overlay.");
            }
            if (failedComponent != null &&
                (!failedComponent.IsDisposed ||
                 failedComponent.Context != null ||
                 failedComponent.View != null))
            {
                throw new InvalidOperationException(
                    $"{phase} did not dispose and detach the failed presenter component.");
            }
            if (failedView != null && !failedView.isDisposed)
            {
                throw new InvalidOperationException(
                    $"{phase} did not dispose the failed view.");
            }
        }

        private static ReferencePoolInfo FindABatchPool(Type type)
        {
            foreach (ReferencePoolInfo info in ReferencePool.GetAllReferencePoolInfos())
            {
                if (info.Type == type)
                {
                    return info;
                }
            }
            return default;
        }

        private static void ReleaseABatchParkedResources(List<ResourceContainer> containers)
        {
            if (containers == null)
            {
                return;
            }
            foreach (ResourceContainer container in containers)
            {
                ReferencePool.Release(container);
            }
            containers.Clear();
        }

        private static void AssertABatchPoolDelta(
            ReferencePoolInfo before,
            ReferencePoolInfo after,
            string phase,
            int expectedAcquires = 30)
        {
            int acquireDelta = after.AcquireReferenceCount - before.AcquireReferenceCount;
            int releaseDelta = after.ReleaseReferenceCount - before.ReleaseReferenceCount;
            if (acquireDelta != expectedAcquires ||
                releaseDelta != expectedAcquires ||
                after.UsingReferenceCount != before.UsingReferenceCount)
            {
                throw new InvalidOperationException(
                    $"{phase}: expected acquire/release delta {expectedAcquires}/{expectedAcquires} and " +
                    $"using {before.UsingReferenceCount}->{before.UsingReferenceCount}; " +
                    $"actual acquire/release delta {acquireDelta}/{releaseDelta}, " +
                    $"using {before.UsingReferenceCount}->{after.UsingReferenceCount}.");
            }
        }

        private sealed class TestOwner
        {
            internal TestOwner(int fiberId, UIComponent owner)
            {
                FiberId = fiberId;
                Owner = owner;
            }

            internal int FiberId { get; }
            internal UIComponent Owner { get; }
        }

        private readonly struct ABatchTestFixture
        {
            internal ABatchTestFixture(
                UIComponent mainOwner,
                bool restoreMain,
                FairyRuntimeBaseline baseline)
            {
                MainOwner = mainOwner;
                RestoreMain = restoreMain;
                Baseline = baseline;
            }

            internal UIComponent MainOwner { get; }
            internal bool RestoreMain { get; }
            internal FairyRuntimeBaseline Baseline { get; }
        }

        private sealed class PoolProbeABatchFairyEntity : Game.FairyEntity
        {
        }

        private sealed class ABatchEventArgs : GameEventArgs
        {
            public override int Id => ABatchEntityEventId;

            public override void Clear()
            {
            }
        }

        private sealed class ThrowOnViewReadyABatchSystem : FairyUIFormOnViewReadySystem<FairyDemoFormComponent>
        {
            private readonly InvalidOperationException m_Expected;

            internal ThrowOnViewReadyABatchSystem(InvalidOperationException expected)
            {
                m_Expected = expected;
            }

            protected override void FairyUIFormOnViewReady(FairyDemoFormComponent self)
            {
                CapturedComponent = self;
                CapturedView = self.View as GComponent;
                throw m_Expected;
            }

            internal FairyUIFormComponent CapturedComponent { get; private set; }
            internal GComponent CapturedView { get; private set; }
        }
    }
}
