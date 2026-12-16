using GameFramework;

namespace ET.Client
{
    /// <summary>对话框打开数据。Mode：1 仅确认，2 确认+取消，其他值显示全部三个按钮。</summary>
    [EnableClass]
    public sealed class DialogParams
    {
        public int Mode { get; set; }

        public string Title { get; set; }

        public string Message { get; set; }

        public bool PauseGame { get; set; }

        public string ConfirmText { get; set; }

        public GameFrameworkAction<object> OnClickConfirm { get; set; }

        public string CancelText { get; set; }

        public GameFrameworkAction<object> OnClickCancel { get; set; }

        public string OtherText { get; set; }

        public GameFrameworkAction<object> OnClickOther { get; set; }

        public string UserData { get; set; }
    }
}
