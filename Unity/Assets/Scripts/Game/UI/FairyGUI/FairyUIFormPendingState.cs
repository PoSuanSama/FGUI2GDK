using FairyGUI;

namespace Game
{
    /// <summary>
    /// 打开 FairyGUI 界面前已就绪的资源与视图，等待 UIManager 回调时被 FairyUIForm 采纳。
    /// </summary>
    internal sealed class FairyUIFormPendingState
    {
        public FairyUIFormPendingState(
            long operationId,
            string descriptorKey,
            FairyUIFormDescriptor descriptor,
            FairyPackageLease packageLease,
            GComponent view,
            IFairyUIPresenter presenter,
            FairyUIFormContext context,
            object userData)
        {
            OperationId = operationId;
            DescriptorKey = descriptorKey;
            Descriptor = descriptor;
            PackageLease = packageLease;
            View = view;
            Presenter = presenter;
            Context = context;
            UserData = userData;
        }

        public string DescriptorKey { get; }
        public long OperationId { get; }
        public FairyUIFormDescriptor Descriptor { get; }
        public FairyPackageLease PackageLease { get; }
        public GComponent View { get; }
        public IFairyUIPresenter Presenter { get; }
        public FairyUIFormContext Context { get; }
        public object UserData { get; }
        public bool IsAdopted { get; private set; }
        private bool m_ReleaseStarted;

        public void MarkAdopted()
        {
            if (IsAdopted)
            {
                throw new FairyUIException(
                    FairyUIError.FormOpenFailed,
                    $"FairyGUI pending state '{DescriptorKey}' (operation {OperationId}) was adopted more than once.");
            }

            IsAdopted = true;
        }

        internal bool TryBeginRelease()
        {
            if (m_ReleaseStarted)
            {
                return false;
            }

            m_ReleaseStarted = true;
            return true;
        }
    }
}
