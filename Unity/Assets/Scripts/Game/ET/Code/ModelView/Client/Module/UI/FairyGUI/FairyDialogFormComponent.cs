using FairyGUI;
using GameFramework;
using Game;

namespace ET.Client
{
    [ChildOf(typeof(UIComponent))]
    public class FairyDialogFormComponent : FairyUIFormComponent,
        IAwake,
        IFairyUIFormOnViewReady,
        IFairyUIFormOnOpen,
        IFairyUIFormOnClose
    {
        public DialogParams Params;
        public bool PauseGame;
        public object CallbackUserData;
        public GameFrameworkAction<object> OnClickConfirm;
        public GameFrameworkAction<object> OnClickCancel;
        public GameFrameworkAction<object> OnClickOther;
        public EventCallback1 ButtonClick;
        public int OnCloseCount;

        [global::ET.StaticField]
        private static bool s_PausedByDialog;

        public void PauseGameIfRequested()
        {
            if (!PauseGame || Game.GameEntry.Base.IsGamePaused)
            {
                return;
            }

            Game.GameEntry.Base.PauseGame();
            s_PausedByDialog = true;
        }

        public void ResumeGameIfRequested()
        {
            if (!PauseGame || HasOtherPauseRequestingDialog(this) || !s_PausedByDialog)
            {
                return;
            }

            s_PausedByDialog = false;
            if (Game.GameEntry.Base.IsGamePaused)
            {
                Game.GameEntry.Base.ResumeGame();
            }
        }

        private static bool HasOtherPauseRequestingDialog(FairyDialogFormComponent closing)
        {
            FairyUIManager uiManager = Game.FairyUIManager.Instance;
            if (uiManager == null)
            {
                return false;
            }

            foreach (FairyUIForm form in uiManager.GetAllLoadedUIForms())
            {
                if (form == null ||
                    form.IsDisposed ||
                    form.Presenter is not FairyDialogFormComponent dialog ||
                    ReferenceEquals(dialog, closing) ||
                    dialog.IsDisposed ||
                    !dialog.PauseGame)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        internal static void ResetPauseOwnershipForRuntimeShutdown()
        {
            bool restore = s_PausedByDialog &&
                Game.GameEntry.Base != null &&
                Game.GameEntry.Base.IsGamePaused;
            s_PausedByDialog = false;
            if (restore)
            {
                Game.GameEntry.Base.ResumeGame();
            }
        }
    }
}
