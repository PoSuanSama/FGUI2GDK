using System;
using System.Threading;
using FairyGUI;
using GameFramework;

namespace Game
{
    /// <summary>
    /// 单个 FairyGUI 窗体的上下文所有者(design.md §8)。
    ///
    /// 与原 AUIForm 的随界面清理语义对齐:
    /// - Widget 容器由宿主(FairyUIForm)持有并自动级联 Pause/Cover/Refocus/Update 生命周期;
    /// - EventContainer/ResourceContainer 在窗体关闭时统一退订/卸载,业务不需要手动对称清理;
    /// - Presenter 经 <see cref="IFairyUIPresenter.OnViewReady"/> 拿到本上下文,不再自行持有容器。
    ///
    /// 生命周期：打开流程在 OnViewReady 前创建（此时 serialId 尚未分配，为 0）；
    /// 窗体加入窗口栈时回填 serialId 等元数据；FairyUIForm.Release 调用 <see cref="Clear"/> 统一释放。
    /// </summary>
    public sealed class FairyUIFormContext
    {
        private FairyUIWidgetContainer m_Widgets;
        private EventContainer m_Events;
        private ResourceContainer m_Resources;
        private CancellationTokenSource m_LifetimeCancellationSource;
        private bool m_Cleared;

        public GComponent View { get; internal set; }

        public FairyUIForm Form { get; internal set; }

        /// <summary>
        /// 当前窗体的 UI ID;尚未采纳 pending state 时为 0。
        /// </summary>
        public int UIId { get; internal set; }

        /// <summary>
        /// 当前窗体的 manager serial ID；打开完成前为 0。
        /// </summary>
        public int SerialId { get; internal set; }

        /// <summary>
        /// 本次打开事务的稳定诊断 ID;窗体采纳前后保持不变。
        /// </summary>
        public long OperationId { get; internal set; }

        public string UIGroupName { get; internal set; }

        public bool PauseCoveredUIForm { get; internal set; }

        public bool IsAlive => !m_Cleared;

        public CancellationToken LifetimeToken
        {
            get
            {
                EnsureAlive();
                m_LifetimeCancellationSource ??= new CancellationTokenSource();
                return m_LifetimeCancellationSource.Token;
            }
        }

        /// <summary>
        /// 窗体的 Widget 容器(懒创建,owner 为当前视图)。宿主在生命周期回调里自动级联。
        /// </summary>
        public FairyUIWidgetContainer Widgets
        {
            get
            {
                EnsureAlive();
                if (m_Widgets == null)
                {
                    if (View == null)
                    {
                        throw new InvalidOperationException(
                            "FairyGUI form context has no view, cannot create widget container.");
                    }

                    m_Widgets = FairyUIWidgetContainer.Create(View);
                }

                return m_Widgets;
            }
        }

        /// <summary>
        /// 随窗体清理的事件订阅容器(懒创建,owner 为本上下文)。
        /// </summary>
        public EventContainer Events
        {
            get
            {
                EnsureAlive();
                m_Events ??= EventContainer.Create(this);
                return m_Events;
            }
        }

        /// <summary>
        /// 随窗体清理的资源容器(懒创建,owner 为本上下文)。
        /// </summary>
        public ResourceContainer Resources
        {
            get
            {
                EnsureAlive();
                m_Resources ??= ResourceContainer.Create(this);
                return m_Resources;
            }
        }

        public bool HasWidgets => !m_Cleared && m_Widgets != null;

        /// <summary>
        /// 取消窗体拥有的异步工作，但不释放上下文资源。
        /// ET owner 销毁桥和 FairyUIForm.Release 都在业务 OnClose 前调用此方法。
        /// </summary>
        public void CancelLifetime()
        {
            if (m_Cleared)
            {
                return;
            }

            m_LifetimeCancellationSource?.Cancel();
        }

        /// <summary>
        /// 宿主 Release 时调用:回收 Widget、退订事件、释放资源,并清空元数据。
        /// 不负责释放 <see cref="View"/>——视图由宿主自身的清理路径处理。
        /// </summary>
        internal void Clear()
        {
            if (m_Cleared)
            {
                return;
            }

            Exception firstException = null;
            m_Cleared = true;
            TryCleanup(() => m_LifetimeCancellationSource?.Cancel(), ref firstException);
            // 释放顺序与 FairyEntity.OnRecycle 一致:先业务清理,再清引用。
            if (m_Widgets != null)
            {
                TryCleanup(m_Widgets.RecycleAllWidgets, ref firstException);
                TryCleanup(m_Widgets.Dispose, ref firstException);
                m_Widgets = null;
            }

            if (m_Events != null)
            {
                EventContainer events = m_Events;
                m_Events = null;
                TryCleanup(() => events.UnsubscribeAll(false), ref firstException);
                TryCleanup(() => ReferencePool.Release(events), ref firstException);
            }

            if (m_Resources != null)
            {
                ResourceContainer resources = m_Resources;
                m_Resources = null;
                TryCleanup(() => resources.UnloadAllAssets(false), ref firstException);
                TryCleanup(() => ReferencePool.Release(resources), ref firstException);
            }

            TryCleanup(() => m_LifetimeCancellationSource?.Dispose(), ref firstException);
            m_LifetimeCancellationSource = null;

            View = null;
            Form = null;
            UIId = 0;
            SerialId = 0;
            OperationId = 0;
            UIGroupName = null;
            PauseCoveredUIForm = true;

            if (firstException != null)
            {
                throw firstException;
            }
        }

        private void EnsureAlive()
        {
            if (m_Cleared)
            {
                throw new ObjectDisposedException(nameof(FairyUIFormContext));
            }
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
    }
}
