using System;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;

namespace ET.Client
{
    /// <summary>三模式对话框（仅确认 / 确认+取消 / 三个按钮）的 ET 行为。</summary>
    [EntitySystemOf(typeof(FairyDialogFormComponent))]
    [FriendOf(typeof(FairyDialogFormComponent))]
    [FriendOf(typeof(FairyUIFormComponent))]
    public static partial class FairyDialogFormComponentSystem
    {
        private const int ConfirmMode = 1;
        private const int CancelMode = 2;

        [EntitySystem]
        private static void Destroy(this FairyDialogFormComponent self)
        {
            UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
        }

        [EntitySystem]
        private static void FairyUIFormOnViewReady(this FairyDialogFormComponent self)
        {
            UIDialog view = self.View as UIDialog;
            if (view == null)
            {
                Log.Error("FairyDialogForm OnViewReady: view is not ready.");
                return;
            }

            EntityRef<FairyDialogFormComponent> selfRef = self;
            self.ButtonClick = context => OnButtonClick(selfRef, context);
            self.Listen(view.ConfirmButton.onClick, self.ButtonClick);
            self.Listen(view.CancelButton.onClick, self.ButtonClick);
            self.Listen(view.OtherButton.onClick, self.ButtonClick);
        }

        [EntitySystem]
        private static void FairyUIFormOnOpen(this FairyDialogFormComponent self)
        {
            DialogParams dialogParams = self.UserData as DialogParams;
            if (dialogParams == null)
            {
                throw new InvalidOperationException("FairyGUI dialog requires DialogParams.");
            }

            UIDialog view = (UIDialog)self.View;
            self.Params = dialogParams;
            self.PauseGame = dialogParams.PauseGame;
            self.PauseGameIfRequested();

            self.CallbackUserData = dialogParams.UserData;
            self.OnClickConfirm = dialogParams.OnClickConfirm;
            self.OnClickCancel = dialogParams.OnClickCancel;
            self.OnClickOther = dialogParams.OnClickOther;

            view.TitleText.text = dialogParams.Title ?? string.Empty;
            view.MessageText.text = dialogParams.Message ?? string.Empty;
            RefreshMode(view, dialogParams.Mode);
            RefreshButtonText(view.ConfirmButton, dialogParams.ConfirmText);
            RefreshButtonText(view.CancelButton, dialogParams.CancelText);
            RefreshButtonText(view.OtherButton, dialogParams.OtherText);
        }

        [EntitySystem]
        private static void FairyUIFormOnClose(this FairyDialogFormComponent self)
        {
            ++self.OnCloseCount;
            self.ResumeGameIfRequested();

            self.ButtonClick = null;
            self.Params = null;
            self.PauseGame = false;
            self.CallbackUserData = null;
            self.OnClickConfirm = null;
            self.OnClickCancel = null;
            self.OnClickOther = null;
        }

        private static void RefreshMode(UIDialog view, int mode)
        {
            view.ConfirmButton.visible = true;
            view.CancelButton.visible = mode != ConfirmMode;
            view.OtherButton.visible = mode != ConfirmMode && mode != CancelMode;
        }

        private static void RefreshButtonText(GButton button, string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                button.title = text;
            }
        }

        private static void OnButtonClick(EntityRef<FairyDialogFormComponent> selfRef, EventContext context)
        {
            FairyDialogFormComponent self = selfRef;
            if (self == null || self.View is not UIDialog view)
            {
                return;
            }

            GameFramework.GameFrameworkAction<object> callback;
            if (context.sender == view.ConfirmButton)
            {
                callback = self.OnClickConfirm;
            }
            else if (context.sender == view.CancelButton)
            {
                callback = self.OnClickCancel;
            }
            else if (context.sender == view.OtherButton)
            {
                callback = self.OnClickOther;
            }
            else
            {
                return;
            }

            UIComponent owner = self.GetParent<UIComponent>();
            int serialId = self.SerialId;
            callback?.Invoke(self.CallbackUserData);
            FairyDialogFlow.Close(owner, serialId);
        }
    }
}
