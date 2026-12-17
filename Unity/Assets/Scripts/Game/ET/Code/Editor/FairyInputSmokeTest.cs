using System;
using System.Collections.Generic;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEditor;

namespace ET
{
    /// <summary>
    /// FairyGUI 真实窗体的输入/焦点桥冒烟：
    /// 1. 打开真实 Demo 窗体后无需测试改 focusable，顶层自动聚焦首个按钮；
    /// 2. 方向导航只在顶层按钮间移动，边界不越界；
    /// 3. ConfirmFocus 经真实 onClick 产生业务效果（刷新计数 +1）；
    /// 4. 顶层切换、确认关闭、CancelTopForm 与焦点记忆恢复；
    /// 5. 跨组全屏遮罩暂停/覆盖下层并触发 Refocus 保护，关闭后恢复下层。
    /// 准备与清理均由窗体打开/关闭路径驱动，不手工改 focusable/tabStopChildren/Stage.inst.focus。
    /// </summary>
    public static class FairyInputSmokeTest
    {
        private const string DemoAsset = "Assets/Res/UI/FairyGUI/FairyDemoForm.json";
        private const string OverlayAsset = "Assets/Res/UI/FairyGUI/FairyInventoryOverlayForm.json";

        [AgentCallable("FairyGUI 真实窗体输入桥冒烟:焦点导航/确认/取消/跨组重新聚焦。", 90)]
        public static async UniTask RunFairyInputSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI input smoke test requires PlayMode.");
            }

            await FairyGUIBootstrap.InitializeAsync();
            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyInputService input = FairyInputService.Instance;
            FairyUIForm demoForm = null;
            for (int frame = 0; frame < 1200; frame++)
            {
                demoForm = uiManager.GetUIForm(DemoAsset);
                if (demoForm?.Presenter is FairyDemoFormComponent && demoForm.View != null)
                {
                    break;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            UIMainView mainView = demoForm?.View as UIMainView;
            if (demoForm == null || mainView == null || demoForm.Presenter is not FairyDemoFormComponent demoComponent)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI demo form is not open; the entry flow should have opened it.");
            }

            UIComponent owner = demoComponent.Parent as UIComponent;
            if (owner == null)
            {
                throw new InvalidOperationException("ET FairyGUI demo form has no UIComponent owner.");
            }

            try
            {
                DisplayObject initialFocus = Stage.inst.focus;
                Require(
                    ReferenceEquals(initialFocus, mainView.RefreshButton.displayObject),
                    "Opening the real Demo form did not focus RefreshButton; actual=" +
                    (initialFocus == null
                        ? "null"
                        : $"{initialFocus.name}/{initialFocus.gOwner?.GetType().Name}/inDemo={IsFocusInsideView(demoForm)}") +
                    $", refreshFocusable={mainView.RefreshButton.focusable}");

                Require(!input.TryMoveFocus(-1, 0), "Focus moved past the left edge of the Demo view.");
                Require(!input.TryMoveFocus(0, -1), "Focus moved past the top edge of the Demo view.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "Rejected edge navigation changed the current focus.");

                Require(input.TryMoveFocus(1, 0), "Directional focus did not move right in the Demo view.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.OpenInventoryButton.displayObject),
                    "Directional focus did not select the next button on the same row.");
                Require(input.TryMoveFocus(-1, 0), "Directional focus did not move back left in the Demo view.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "Directional focus did not return to RefreshButton.");

                int checksBefore = demoComponent.CheckCount;
                Require(input.ConfirmFocus(), "ConfirmFocus rejected the focused RefreshButton.");
                Require(
                    demoComponent.CheckCount == checksBefore + 1,
                    "ConfirmFocus did not invoke the RefreshButton business click exactly once.");

                await FairyInventoryFlow.OpenOverlayAsync(owner);
                FairyUIForm overlayForm = uiManager.GetUIForm(OverlayAsset);
                UIInventoryOverlayView overlayView = overlayForm?.View as UIInventoryOverlayView;
                if (overlayForm?.Presenter is not FairyInventoryOverlayFormComponent overlayComponent ||
                    overlayView == null)
                {
                    throw new InvalidOperationException("The real inventory overlay failed to open.");
                }

                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Opening the top overlay did not focus the overlay's own button.");
                Require(!input.TryMoveFocus(1, 0), "Focus escaped the top overlay to the lower Demo view.");
                Require(!input.TryMoveFocus(0, 1), "Focus escaped the top overlay to a non-top control.");
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Focus left the top overlay after rejected navigation.");

                int overlayCloses = overlayComponent.OnCloseCount;
                int demoChecksWhileOverlay = demoComponent.CheckCount;
                Require(input.ConfirmFocus(), "ConfirmFocus rejected the focused overlay CloseButton.");
                await WaitForFormClosedAsync(uiManager, overlayForm.SerialId);
                Require(
                    overlayComponent.OnCloseCount == overlayCloses + 1,
                    "ConfirmFocus did not close the overlay through OnClose exactly once.");
                Require(
                    demoComponent.CheckCount == demoChecksWhileOverlay,
                    "ConfirmFocus on the top overlay invoked a lower Demo button.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "Closing the overlay did not restore Demo's remembered focus.");

                await FairyInventoryFlow.OpenOverlayAsync(owner);
                overlayForm = uiManager.GetUIForm(OverlayAsset);
                overlayView = overlayForm?.View as UIInventoryOverlayView;
                overlayComponent = overlayForm?.Presenter as FairyInventoryOverlayFormComponent;
                if (overlayForm == null || overlayView == null || overlayComponent == null)
                {
                    throw new InvalidOperationException("The real inventory overlay failed to reopen.");
                }

                overlayCloses = overlayComponent.OnCloseCount;
                Require(input.CancelTopForm(), "CancelTopForm did not accept the active top overlay.");
                await WaitForFormClosedAsync(uiManager, overlayForm.SerialId);
                Require(
                    overlayComponent.OnCloseCount == overlayCloses + 1,
                    "CancelTopForm did not close the top overlay exactly once.");
                Require(
                    uiManager.HasUIForm(demoForm.SerialId) && demoForm.View.visible,
                    "CancelTopForm closed the lower Demo view instead of only the top overlay.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "CancelTopForm did not restore Demo's remembered focus.");

                int openDetailsBefore = FairyInventoryFlow.OpenDetailCount;
                await FairyInventoryFlow.OpenDetailAsync(
                    owner,
                    new FairyInventoryItemData(9001, "B05 focus item", FairyInventoryCategory.Equipment, 1, "Focus smoke"));
                FairyUIForm detailForm = FindOpenDetailForm("B05 focus item");
                if (detailForm?.Presenter is not FairyItemDetailFormComponent detailComponent)
                {
                    throw new InvalidOperationException("The real ItemDetail form failed to open.");
                }

                Require(
                    IsFocusInsideView(detailForm),
                    "Opening ItemDetail did not focus a button inside its own view.");
                int pauseBefore = detailComponent.PauseCount;
                int resumeBefore = detailComponent.ResumeCount;
                int coverBefore = detailComponent.CoverCount;
                int revealBefore = detailComponent.RevealCount;
                int refocusBefore = detailComponent.RefocusCount;

                await FairyInventoryFlow.OpenOverlayAsync(owner);
                overlayForm = uiManager.GetUIForm(OverlayAsset);
                overlayView = overlayForm?.View as UIInventoryOverlayView;
                if (overlayForm == null || overlayView == null)
                {
                    throw new InvalidOperationException("The overlay above ItemDetail failed to open.");
                }

                Require(
                    detailComponent.PauseCount == pauseBefore + 1 && detailComponent.CoverCount == coverBefore + 1,
                    "A full-screen overlay in another group did not pause/cover the lower ItemDetail.");
                Require(
                    detailComponent.ResumeCount == resumeBefore && detailComponent.RefocusCount == refocusBefore,
                    "Covering ItemDetail unexpectedly resumed or refocused it.");
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Focus was not on the overlay above ItemDetail.");

                uiManager.RefocusUIForm(detailForm);
                Require(
                    detailComponent.RefocusCount == refocusBefore,
                    "RefocusUIForm notified a paused/covered form below the top overlay.");
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Refocusing a covered lower form stole focus from the top overlay.");

                Require(input.CancelTopForm(), "CancelTopForm did not close the overlay above ItemDetail.");
                await WaitForFormClosedAsync(uiManager, overlayForm.SerialId);
                Require(
                    detailComponent.ResumeCount == resumeBefore + 1 &&
                    detailComponent.RevealCount == revealBefore + 1,
                    "Closing the covering overlay did not resume/reveal ItemDetail exactly once.");
                Require(
                    IsFocusInsideView(detailForm),
                    "Closing the overlay did not restore focus to ItemDetail.");

                uiManager.RefocusUIForm(detailForm);
                Require(
                    detailComponent.RefocusCount == refocusBefore + 1,
                    "RefocusUIForm did not notify the interactive top ItemDetail.");

                uiManager.CloseUIForm(detailForm);
                await WaitForFormClosedAsync(uiManager, detailForm.SerialId);
                Require(
                    FairyInventoryFlow.OpenDetailCount == openDetailsBefore,
                    "Closing the B05 ItemDetail left its Flow registration behind.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "Closing ItemDetail did not restore focus to the Demo button underneath.");
            }
            finally
            {
                await CloseInputSmokeAuxFormsAsync(uiManager);
            }
        }

        [AgentCallable("FairyGUI 输入与遮挡顺序冒烟:遮罩先开、跨组 Inspector、返回键逐层关闭。", 120)]
        public static async UniTask RunFairyInputOrderSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI input order smoke test requires PlayMode.");
            }

            await FairyGUIBootstrap.InitializeAsync();
            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyInputService input = FairyInputService.Instance;
            FairyUIForm demoForm = null;
            for (int frame = 0; frame < 1200; frame++)
            {
                demoForm = uiManager.GetUIForm(DemoAsset);
                if (demoForm?.Presenter is FairyDemoFormComponent && demoForm.View != null)
                {
                    break;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            UIMainView mainView = demoForm?.View as UIMainView;
            if (demoForm == null || mainView == null || demoForm.Presenter is not FairyDemoFormComponent demoComponent)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI demo form is not open; the entry flow should have opened it.");
            }

            UIComponent owner = demoComponent.Parent as UIComponent;
            if (owner == null)
            {
                throw new InvalidOperationException("ET FairyGUI demo form has no UIComponent owner.");
            }

            try
            {
                int ownedBaseline = owner.GetOwnedFairyUIFormCount();
                int detailBaseline = FairyInventoryFlow.OpenDetailCount;

                // 同组反向打开：全屏遮罩先开，非全屏详情窗后开；显示树仍必须遮罩在上层。
                await FairyInventoryFlow.OpenOverlayAsync(owner);
                FairyUIForm overlayForm = uiManager.GetUIForm(OverlayAsset);
                UIInventoryOverlayView overlayView = overlayForm?.View as UIInventoryOverlayView;
                if (overlayForm?.Presenter is not FairyInventoryOverlayFormComponent overlayComponent ||
                    overlayView == null)
                {
                    throw new InvalidOperationException("The real inventory overlay failed to open first.");
                }

                await FairyInventoryFlow.OpenDetailAsync(
                    owner,
                    new FairyInventoryItemData(9002, "B05 overlay-first item", FairyInventoryCategory.Equipment, 1, "Order smoke"));
                FairyUIForm detailForm = FindOpenDetailForm("B05 overlay-first item");
                if (detailForm?.Presenter is not FairyItemDetailFormComponent detailComponent)
                {
                    throw new InvalidOperationException("The real ItemDetail form failed to open below the overlay.");
                }

                RequireOwned(owner, overlayForm, true, "overlay after opening first");
                RequireOwned(owner, detailForm, true, "detail after opening below overlay");
                RequireOverlayLayerAboveDetail(overlayForm, detailForm);
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Opening ItemDetail below a full-screen overlay stole focus from the overlay.");
                Require(
                    detailComponent.PauseCount == 1 && detailComponent.CoverCount == 1,
                    "Opening ItemDetail below a full-screen overlay did not pause and cover it.");
                Require(
                    detailComponent.ResumeCount == 0 && detailComponent.RevealCount == 0,
                    "ItemDetail below the overlay unexpectedly resumed or revealed.");

                uiManager.RefocusUIForm(detailForm);
                Require(
                    detailComponent.RefocusCount == 0,
                    "RefocusUIForm notified a covered ItemDetail below the overlay.");
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Refocusing a covered ItemDetail stole focus from the overlay.");

                int overlayCloses = overlayComponent.OnCloseCount;
                Require(input.ConfirmFocus(), "ConfirmFocus rejected the overlay above the lower ItemDetail.");
                await WaitForFormClosedAsync(uiManager, overlayForm.SerialId);
                Require(
                    overlayComponent.OnCloseCount == overlayCloses + 1,
                    "ConfirmFocus on the overlay did not close it through OnClose exactly once.");
                Require(
                    uiManager.HasUIForm(detailForm.SerialId) &&
                    detailComponent.ResumeCount == 1 &&
                    detailComponent.RevealCount == 1,
                    "Closing the overlay did not resume/reveal the ItemDetail opened beneath it.");
                RequireOwned(owner, overlayForm, false, "overlay after ConfirmFocus close");
                RequireOwned(owner, detailForm, true, "detail after overlay close");
                Require(
                    IsFocusInsideView(detailForm),
                    "Closing the overlay did not restore focus to the revealed ItemDetail.");
                Require(
                    FairyInventoryFlow.OpenDetailCount == detailBaseline + 1,
                    "Closing the overlay dropped the ItemDetail Flow registration.");

                uiManager.RefocusUIForm(detailForm);
                Require(
                    detailComponent.RefocusCount == 1,
                    "RefocusUIForm did not notify the interactive ItemDetail.");

                // 再开遮罩，随后跨组打开 RuntimeInspector；验证实际根级显示顺序与逐层返回键关闭。
                await FairyInventoryFlow.OpenOverlayAsync(owner);
                overlayForm = uiManager.GetUIForm(OverlayAsset);
                overlayView = overlayForm?.View as UIInventoryOverlayView;
                overlayComponent = overlayForm?.Presenter as FairyInventoryOverlayFormComponent;
                if (overlayForm == null || overlayView == null || overlayComponent == null)
                {
                    throw new InvalidOperationException("The overlay failed to reopen above ItemDetail.");
                }

                Require(detailComponent.PauseCount == 2 && detailComponent.CoverCount == 2,
                    "Reopening the overlay above ItemDetail did not pause and cover it again.");
                Require(ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Reopening the overlay did not focus its CloseButton.");

                FairyUIForm inspectorForm = await owner.OpenFairyUIFormAsync(
                    UGFUIFormId.FairyRuntimeInspectorForm,
                    owner);
                UIRuntimeInspectorView inspectorView = inspectorForm?.View as UIRuntimeInspectorView;
                if (inspectorForm?.Presenter is not FairyRuntimeInspectorFormComponent || inspectorView == null)
                {
                    throw new InvalidOperationException("The real RuntimeInspector form failed to open.");
                }

                RequireRootGroupOrder(overlayForm, inspectorForm);
                RequireOwned(owner, inspectorForm, true, "inspector after opening cross-group");
                RequireOwned(owner, overlayForm, true, "overlay below inspector");
                RequireOwned(owner, detailForm, true, "detail below inspector");
                Require(
                    IsFocusInsideView(inspectorForm),
                    "Opening RuntimeInspector did not focus a control inside the inspector.");
                Require(
                    !input.TryMoveFocus(1, 0) && !input.TryMoveFocus(0, 1) && IsFocusInsideView(inspectorForm),
                    "Directional focus escaped the top RuntimeInspector into a lower group.");
                Require(
                    detailComponent.PauseCount == 2 && detailComponent.CoverCount == 2,
                    "Opening Inspector re-paused or re-covered an already paused lower ItemDetail.");

                // 返回键第一次只关闭 RuntimeInspector，且恢复遮罩焦点。
                int inspectorSerial = inspectorForm.SerialId;
                Require(input.CancelTopForm(), "CancelTopForm did not accept the top RuntimeInspector.");
                await WaitForFormClosedAsync(uiManager, inspectorSerial);
                RequireOwned(owner, inspectorForm, false, "inspector after CancelTopForm close");
                Require(
                    uiManager.HasUIForm(overlayForm.SerialId) && uiManager.HasUIForm(detailForm.SerialId),
                    "CancelTopForm closed lower Pop forms instead of only the RuntimeInspector.");
                Require(
                    ReferenceEquals(Stage.inst.focus, overlayView.CloseButton.displayObject),
                    "Closing RuntimeInspector did not restore focus to the top Pop overlay.");
                Require(
                    detailComponent.ResumeCount == 1 && detailComponent.RevealCount == 1,
                    "Closing RuntimeInspector resumed ItemDetail while the full-screen overlay was still open.");

                overlayCloses = overlayComponent.OnCloseCount;
                Require(input.CancelTopForm(), "CancelTopForm did not accept the top overlay after Inspector closed.");
                await WaitForFormClosedAsync(uiManager, overlayForm.SerialId);
                Require(
                    overlayComponent.OnCloseCount == overlayCloses + 1 &&
                    detailComponent.ResumeCount == 2 &&
                    detailComponent.RevealCount == 2,
                    "CancelTopForm closing the overlay did not restore the ItemDetail exactly once.");
                Require(
                    IsFocusInsideView(detailForm),
                    "CancelTopForm closing the overlay did not restore focus to ItemDetail.");

                Require(input.CancelTopForm(), "CancelTopForm did not accept the remaining top ItemDetail.");
                await WaitForFormClosedAsync(uiManager, detailForm.SerialId);
                RequireOwned(owner, detailForm, false, "detail after CancelTopForm close");
                Require(
                    FairyInventoryFlow.OpenDetailCount == detailBaseline,
                    "Closing the ItemDetail by CancelTopForm left its Flow registration behind.");
                Require(
                    owner.GetOwnedFairyUIFormCount() == ownedBaseline &&
                    owner.GetPendingFairyUIOpenCount() == 0,
                    "Closing the B05 input stack did not return owner ownership/pending to baseline.");
                Require(
                    ReferenceEquals(Stage.inst.focus, mainView.RefreshButton.displayObject),
                    "Closing RuntimeInspector -> overlay -> detail did not restore Demo's remembered focus.");
            }
            finally
            {
                await CloseInputSmokeAuxFormsAsync(uiManager);
            }
        }

        private static void RequireOwned(UIComponent owner, FairyUIForm form, bool expected, string stage)
        {
            Require(
                owner.OwnsFairyUIForm(form.SerialId) == expected,
                $"Owner ownership for FairyGUI form {form.SerialId} at stage '{stage}' was not {expected}.");
        }

        private static void RequireRootGroupOrder(FairyUIForm lowerForm, FairyUIForm upperForm)
        {
            Container root = GRoot.inst.container;
            Container lowerContainer = FindRootGroupContainer(lowerForm.View.displayObject, root);
            Container upperContainer = FindRootGroupContainer(upperForm.View.displayObject, root);
            int lowerIndex = root.GetChildIndex(lowerContainer);
            int upperIndex = root.GetChildIndex(upperContainer);
            Require(
                lowerIndex >= 0 && upperIndex > lowerIndex,
                $"Root display order expected upper form's group above lower form's group, got indices {lowerIndex} and {upperIndex}.");
        }

        private static void RequireOverlayLayerAboveDetail(FairyUIForm overlayForm, FairyUIForm detailForm)
        {
            Container root = GRoot.inst.container;
            DisplayObject overlayObject = overlayForm.View.displayObject;
            DisplayObject detailObject = detailForm.View.displayObject;
            if (!(overlayObject.parent is Container popContainer) ||
                !ReferenceEquals(popContainer.parent, root))
            {
                throw new InvalidOperationException(
                    "The full-screen overlay is not attached directly to a root-level UI group container.");
            }

            Require(
                popContainer.IsAncestorOf(detailObject),
                "Pop detail/overlay are not both in the real Pop group display tree.");

            DisplayObject detailLayer = detailObject;
            while (detailLayer.parent != null && !ReferenceEquals(detailLayer.parent, popContainer))
            {
                detailLayer = detailLayer.parent;
            }

            int detailLayerIndex = popContainer.GetChildIndex(detailLayer);
            int overlayIndex = popContainer.GetChildIndex(overlayObject);
            Require(
                overlayIndex > detailLayerIndex,
                $"Full-screen overlay was not above the later-opened ItemDetail in the display tree (detail layer={detailLayerIndex}, overlay={overlayIndex}).");
        }

        private static Container FindRootGroupContainer(DisplayObject target, Container root)
        {
            DisplayObject current = target;
            while (current != null && current.parent != null)
            {
                if (ReferenceEquals(current.parent, root))
                {
                    return current as Container;
                }

                current = current.parent;
            }

            throw new InvalidOperationException("The form display object is not attached under GRoot.");
        }

        private static FairyUIForm FindOpenDetailForm(string itemName)
        {
            foreach (FairyUIForm form in FairyInventoryFlow.OpenDetailForms)
            {
                if (form?.Presenter is FairyItemDetailFormComponent component &&
                    component.OpenData?.Item?.Name == itemName)
                {
                    return form;
                }
            }

            return null;
        }

        private static bool IsFocusInsideView(FairyUIForm form)
        {
            return form?.View?.displayObject is Container root &&
                Stage.inst.focus != null &&
                root.IsAncestorOf(Stage.inst.focus);
        }

        private static async UniTask WaitForFormClosedAsync(FairyUIManager uiManager, int serialId)
        {
            const int maxFrames = 240;
            for (int frame = 0; frame < maxFrames; frame++)
            {
                if (!uiManager.HasUIForm(serialId))
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new InvalidOperationException($"FairyGUI form '{serialId}' did not close within {maxFrames} frames.");
        }

        private static async UniTask CloseInputSmokeAuxFormsAsync(FairyUIManager uiManager)
        {
            if (uiManager == null)
            {
                return;
            }

            List<FairyUIForm> details = new List<FairyUIForm>(FairyInventoryFlow.OpenDetailForms);
            for (int i = 0; i < details.Count; i++)
            {
                if (details[i] != null && uiManager.HasUIForm(details[i].SerialId))
                {
                    uiManager.CloseUIForm(details[i].SerialId);
                }
            }

            FairyUIForm overlay = uiManager.GetUIForm(OverlayAsset);
            if (overlay != null)
            {
                uiManager.CloseUIForm(overlay.SerialId);
            }

            for (int frame = 0; frame < 240; frame++)
            {
                if (FairyInventoryFlow.OpenDetailCount == 0 && uiManager.GetUIForm(OverlayAsset) == null)
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
