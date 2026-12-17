using System;
using System.Threading;
using FairyGUI;

namespace Game
{
    /// <summary>
    /// FairyGUI 窗口实例：直接持有 GComponent 视图、Presenter、上下文与包租约。
    /// 生命周期由 FairyUIManager 的窗口栈驱动，不依赖 MonoBehaviour 或 GameFramework.UI。
    /// </summary>
    public sealed class FairyUIForm
    {
        private GComponent m_View;
        private IFairyUIPresenter m_Presenter;
        private FairyUIFormContext m_Context;
        private FairyPackageLease m_PackageLease;
        private readonly FairyUIFormDescriptor m_Descriptor;
        private CancellationTokenRegistration m_OwnerCancellationRegistration;
        private bool m_HasOwnerCancellationRegistration;
        private Action m_ClosedCallback;
        private bool m_Opened;
        private bool m_Disposed;

        internal FairyUIForm(
            int serialId,
            string uiFormAssetName,
            FairyUIGroup uiGroup,
            FairyUIFormDescriptor descriptor,
            GComponent view,
            IFairyUIPresenter presenter,
            FairyUIFormContext context,
            FairyPackageLease packageLease,
            bool pauseCoveredUIForm)
        {
            SerialId = serialId;
            UIFormAssetName = uiFormAssetName;
            UIGroup = uiGroup;
            PauseCoveredUIForm = pauseCoveredUIForm;
            m_Descriptor = descriptor;
            m_View = view;
            m_Presenter = presenter;
            m_Context = context;
            m_PackageLease = packageLease;

            context.Form = this;
            context.SerialId = serialId;
            context.UIGroupName = uiGroup.Name;
            context.PauseCoveredUIForm = pauseCoveredUIForm;
        }

        public int SerialId { get; }
        public string UIFormAssetName { get; }
        public FairyUIGroup UIGroup { get; }
        public int DepthInUIGroup { get; private set; }
        public bool PauseCoveredUIForm { get; }
        public bool IsDisposed => m_Disposed;
        internal bool IsFullScreen => m_Descriptor?.FullScreen ?? false;

        public GComponent View => m_View;
        public IFairyUIPresenter Presenter => m_Presenter;
        public FairyUIFormContext Context => m_Context;
        public FairyUIFormDescriptor Descriptor => m_Descriptor;

        internal void AttachToGroup(object userData)
        {
            m_View.tabStopChildren = true;
            UIGroup.Helper.AddForm(m_View, 0, !(m_Descriptor?.FullScreen ?? false));
            SetVisible(false);
            UIGroup.Add(this);
        }

        public void AddClosedCallback(Action callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            m_ClosedCallback += callback;
        }

        internal void AttachOwnerCancellation(
            CancellationToken ownerToken,
            Action<int> closeBySerialId)
        {
            if (!ownerToken.CanBeCanceled)
            {
                return;
            }

            if (closeBySerialId == null)
            {
                throw new ArgumentNullException(nameof(closeBySerialId));
            }

            if (m_Disposed || !m_Opened || SerialId <= 0)
            {
                throw new FairyUIException(
                    FairyUIError.FormOpenFailed,
                    "Owner cancellation can only be attached to an opened FairyGUI form.");
            }

            DisposeOwnerCancellationRegistration();
            int serialId = SerialId;
            OwnerCancellationState cancellationState = new OwnerCancellationState(
                serialId,
                closeBySerialId);
            CancellationTokenRegistration registration = ownerToken.Register(
                static state => ((OwnerCancellationState)state).Close(),
                cancellationState);

            // 已取消的 token 会在注册期间同步回调，此时窗体可能已关闭。
            if (m_Disposed || !m_Opened || SerialId != serialId)
            {
                registration.Dispose();
                return;
            }

            m_OwnerCancellationRegistration = registration;
            m_HasOwnerCancellationRegistration = true;
        }

        internal void OnOpen(object userData)
        {
            SetVisible(true);
            m_Opened = true;
            m_Presenter.OnOpen(userData);
        }

        internal void OnClose(bool isShutdown, object userData)
        {
            Release(isShutdown, userData);
        }

        internal void OnPause()
        {
            SetVisible(false);
            m_Presenter.OnPause();
            CascadeWidgets(container => container.PauseAllWidgets());
        }

        internal void OnResume()
        {
            SetVisible(true);
            m_Presenter.OnResume();
            CascadeWidgets(container => container.ResumeAllWidgets());
        }

        internal void OnCover()
        {
            m_Presenter.OnCover();
            CascadeWidgets(container => container.CoverAllWidgets());
        }

        internal void OnReveal()
        {
            m_Presenter.OnReveal();
            CascadeWidgets(container => container.RevealAllWidgets());
        }

        internal void OnRefocus(object userData)
        {
            m_Presenter.OnRefocus(userData);
            CascadeWidgets(container => container.RefocusAllWidgets(userData));
        }

        internal void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            m_Presenter.OnUpdate(elapseSeconds, realElapseSeconds);
            CascadeWidgets(container => container.UpdateAllWidgets(elapseSeconds, realElapseSeconds));
        }

        internal void OnDepthChanged(int uiGroupDepth, int depthInUIGroup)
        {
            DepthInUIGroup = depthInUIGroup;
            UIGroup?.Helper.SetDepth(uiGroupDepth);
            if (UIGroup != null && m_View != null)
            {
                UIGroup.Helper.SetFormDepth(m_View, depthInUIGroup);
            }

            CascadeWidgets(container => container.OnDepthChanged(uiGroupDepth, depthInUIGroup));
        }

        private void SetVisible(bool visible)
        {
            if (m_View == null ||
                m_View.isDisposed ||
                m_View.displayObject == null ||
                m_View.displayObject.isDisposed)
            {
                return;
            }

            m_View.visible = visible;
            m_View.touchable = visible;
        }

        private void CascadeWidgets(Action<FairyUIWidgetContainer> cascade)
        {
            if (m_Context != null && m_Context.HasWidgets)
            {
                cascade(m_Context.Widgets);
            }
        }

        private void Release(bool isShutdown, object userData)
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            Exception firstException = null;

            FairyUIFormContext context = m_Context;
            m_Context = null;
            TryCleanup(() => context?.CancelLifetime(), ref firstException);

            IFairyUIPresenter presenter = m_Presenter;
            m_Presenter = null;
            if (presenter != null)
            {
                TryCleanup(() => presenter.OnClose(isShutdown, userData), ref firstException);
            }

            // Widget/事件/资源上下文在视图释放前清理:RecycleWidget 需要视图仍挂在父节点下。
            if (context != null)
            {
                TryCleanup(context.Clear, ref firstException);
            }

            GComponent view = m_View;
            m_View = null;
            if (view != null)
            {
                TryCleanup(() => UIGroup?.Helper.RemoveForm(view), ref firstException);
                TryCleanup(view.Dispose, ref firstException);
            }

            FairyPackageLease packageLease = m_PackageLease;
            m_PackageLease = null;
            if (packageLease != null)
            {
                TryCleanup(packageLease.Dispose, ref firstException);
            }

            if (m_HasOwnerCancellationRegistration)
            {
                CancellationTokenRegistration registration = m_OwnerCancellationRegistration;
                m_OwnerCancellationRegistration = default;
                m_HasOwnerCancellationRegistration = false;
                TryCleanup(registration.Dispose, ref firstException);
            }

            Action closedCallback = m_ClosedCallback;
            m_ClosedCallback = null;
            m_Opened = false;
            if (closedCallback != null)
            {
                TryCleanup(closedCallback, ref firstException);
            }

            if (firstException != null)
            {
                throw firstException;
            }
        }

        private void DisposeOwnerCancellationRegistration()
        {
            if (!m_HasOwnerCancellationRegistration)
            {
                return;
            }

            CancellationTokenRegistration registration = m_OwnerCancellationRegistration;
            m_OwnerCancellationRegistration = default;
            m_HasOwnerCancellationRegistration = false;
            registration.Dispose();
        }

        private static void TryCleanup(Action cleanup, ref Exception firstException)
        {
            try
            {
                cleanup();
            }
            catch (Exception exception)
            {
                firstException ??= exception;
            }
        }

        private sealed class OwnerCancellationState
        {
            private readonly int m_SerialId;
            private readonly Action<int> m_CloseBySerialId;

            internal OwnerCancellationState(int serialId, Action<int> closeBySerialId)
            {
                m_SerialId = serialId;
                m_CloseBySerialId = closeBySerialId;
            }

            internal void Close()
            {
                m_CloseBySerialId(m_SerialId);
            }
        }
    }
}
