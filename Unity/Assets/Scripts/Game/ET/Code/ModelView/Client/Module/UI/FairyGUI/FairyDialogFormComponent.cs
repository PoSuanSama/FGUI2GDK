using FairyGUI;
using GameFramework;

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

        public void PauseGameIfRequested()
        {
            if (PauseGame)
            {
                Game.GameEntry.Base.PauseGame();
            }
        }

        public void ResumeGameIfRequested()
        {
            if (PauseGame)
            {
                Game.GameEntry.Base.ResumeGame();
            }
        }
    }
}
