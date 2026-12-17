using System;
using System.Collections.Generic;
using FairyGUI;
using Game;
using MemoryPack;
using MongoDB.Bson.Serialization.Attributes;

namespace ET.Client
{
    /// <summary>
    /// ET 侧 FairyGUI 界面的 Entity 状态基类。
    ///
    /// 状态保存在 ModelView；行为由 HotfixView 的静态 System 提供，经
    /// <see cref="FairyUIFormSystemDispatcher"/> 运行时派发。Hotfix 程序集不允许声明字段/属性
    /// (ET0004)。生命周期回调先把数据写入本组件，再派发到 HotfixView。
    /// 实例作为 UIComponent 的子 Entity 持有，每次打开创建，关闭后自行销毁。
    /// </summary>
    [EnableMethod]
    public class FairyUIFormComponent : Entity, IDestroy, IFairyUIPresenter
    {
        [BsonIgnore]
        [MemoryPackIgnore]
        public FairyUIForm FairyForm { get; set; }

        /// <summary>
        /// 本次打开的上下文（Widget 容器、事件、资源租约）。关闭时先清组件引用，再释放上下文。
        /// </summary>
        [BsonIgnore]
        [MemoryPackIgnore]
        public FairyUIFormContext Context { get; set; }

        [BsonIgnore]
        [MemoryPackIgnore]
        public GComponent View { get; set; }

        [BsonIgnore]
        [MemoryPackIgnore]
        public object UserData { get; set; }

        [BsonIgnore]
        [MemoryPackIgnore]
        public bool IsShutdown { get; set; }

        [BsonIgnore]
        [MemoryPackIgnore]
        private List<ListenerBinding> m_Listeners;

        /// <summary>
        /// 当前窗体的 FairyGUI serial ID；尚未打开时为 0。
        /// </summary>
        public int SerialId => FairyForm?.SerialId ?? 0;

        public bool Available => FairyForm != null && !IsDisposed;

        public void OnViewReady(FairyUIFormContext context)
        {
            Context = context;
            View = context?.View;
            FairyUIFormSystemDispatcher.FairyUIFormOnViewReady(this);
        }

        public void OnOpen(object userData)
        {
            FairyForm = Context?.Form;
            UserData = userData;
            FairyUIFormSystemDispatcher.FairyUIFormOnOpen(this);
        }

        public void OnClose(bool isShutdown, object userData)
        {
            UserData = userData;
            IsShutdown = isShutdown;
            try
            {
                FairyUIFormSystemDispatcher.FairyUIFormOnClose(this);
            }
            finally
            {
                ClearListeners();
                // 宿主随后清理上下文(Widget/事件/资源);这里先摘除组件引用。
                FairyForm = null;
                Context = null;
                View = null;
                UserData = null;
                IsShutdown = false;
                // per-open 实例:关闭后销毁,由 UIComponent owner 的 Destroy 级联兜底。
                Dispose();
            }
        }

        public void Listen(EventListener listener, EventCallback0 callback)
        {
            listener.Add(callback);
            AddBinding(new ListenerBinding(listener, callback));
        }

        public void Listen(EventListener listener, EventCallback1 callback)
        {
            listener.Add(callback);
            AddBinding(new ListenerBinding(listener, callback));
        }

        public override void Dispose()
        {
            ClearListeners();
            base.Dispose();
        }

        private void AddBinding(ListenerBinding binding)
        {
            m_Listeners ??= new List<ListenerBinding>();
            m_Listeners.Add(binding);
        }

        private void ClearListeners()
        {
            if (m_Listeners == null)
            {
                return;
            }

            for (int i = m_Listeners.Count - 1; i >= 0; i--)
            {
                m_Listeners[i].Remove();
            }

            m_Listeners.Clear();
        }

        private readonly struct ListenerBinding
        {
            private readonly EventListener m_Listener;
            private readonly Delegate m_Callback;

            public ListenerBinding(EventListener listener, Delegate callback)
            {
                m_Listener = listener;
                m_Callback = callback;
            }

            public void Remove()
            {
                if (m_Callback is EventCallback0 callback0)
                {
                    m_Listener.Remove(callback0);
                }
                else
                {
                    m_Listener.Remove((EventCallback1)m_Callback);
                }
            }
        }

        public void OnPause()
        {
            FairyUIFormSystemDispatcher.FairyUIFormOnPause(this);
        }

        public void OnResume()
        {
            FairyUIFormSystemDispatcher.FairyUIFormOnResume(this);
        }

        public void OnCover()
        {
            FairyUIFormSystemDispatcher.FairyUIFormOnCover(this);
        }

        public void OnReveal()
        {
            FairyUIFormSystemDispatcher.FairyUIFormOnReveal(this);
        }

        public void OnRefocus(object userData)
        {
            UserData = userData;
            FairyUIFormSystemDispatcher.FairyUIFormOnRefocus(this);
        }

        public void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            FairyUIFormSystemDispatcher.FairyUIFormOnUpdate(this, elapseSeconds, realElapseSeconds);
        }
    }
}
