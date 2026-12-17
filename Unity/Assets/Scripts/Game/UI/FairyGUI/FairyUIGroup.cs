using System;
using System.Collections.Generic;
using FairyGUI;

namespace Game
{
    /// <summary>
    /// 纯 C# 界面组：持有该组的窗体栈与安全区布局容器。
    /// 链表从头到尾即从顶层到底层；全屏层始终位于安全区层之上，与 Helper 的显示树一致。
    /// </summary>
    public sealed class FairyUIGroup
    {
        private readonly LinkedList<Entry> m_Entries = new LinkedList<Entry>();
        private readonly Dictionary<FairyUIForm, Entry> m_EntriesByForm =
            new Dictionary<FairyUIForm, Entry>();

        internal FairyUIGroup(string name, int depth)
        {
            Name = name;
            Depth = depth;
            Helper = new FairyUIGroupHelper(name);
            Helper.SetDepth(depth);
        }

        public string Name { get; }

        public int Depth { get; }

        public FairyUIGroupHelper Helper { get; }

        public int UIFormCount => m_Entries.Count;

        internal void Add(FairyUIForm form)
        {
            if (form == null)
            {
                throw new ArgumentNullException(nameof(form));
            }

            if (m_EntriesByForm.ContainsKey(form))
            {
                throw new FairyUIException(
                    FairyUIError.FormOpenFailed,
                    $"FairyGUI form '{form.UIFormAssetName}' is already attached to UI group '{Name}'.");
            }

            Entry entry = new Entry(form);
            entry.Node = InsertAtTopOfLayer(entry, form.IsFullScreen);
            m_EntriesByForm.Add(form, entry);
        }

        internal bool Remove(FairyUIForm form)
        {
            if (form == null || !m_EntriesByForm.TryGetValue(form, out Entry entry))
            {
                return false;
            }

            m_EntriesByForm.Remove(form);
            m_Entries.Remove(entry.Node);
            entry.Active = false;

            if (!entry.Covered)
            {
                entry.Covered = true;
                form.OnCover();
            }

            if (!entry.Paused)
            {
                entry.Paused = true;
                form.OnPause();
            }

            return true;
        }

        internal bool Refocus(FairyUIForm form)
        {
            if (form == null ||
                !m_EntriesByForm.TryGetValue(form, out Entry entry) ||
                !entry.Active)
            {
                return false;
            }

            m_Entries.Remove(entry.Node);
            entry.Node = InsertAtTopOfLayer(entry, form.IsFullScreen);
            return true;
        }

        internal FairyUIForm TopActiveForm
        {
            get
            {
                LinkedListNode<Entry> node = m_Entries.First;
                while (node != null)
                {
                    if (node.Value.Active)
                    {
                        return node.Value.Form;
                    }

                    node = node.Next;
                }

                return null;
            }
        }

        internal bool IsInteractive(FairyUIForm form)
        {
            return form != null &&
                m_EntriesByForm.TryGetValue(form, out Entry entry) &&
                entry.Active &&
                !entry.Paused &&
                !entry.Covered;
        }

        private LinkedListNode<Entry> InsertAtTopOfLayer(Entry entry, bool fullScreen)
        {
            if (fullScreen)
            {
                return m_Entries.AddFirst(entry);
            }

            LinkedListNode<Entry> node = m_Entries.First;
            while (node != null && node.Value.Form.IsFullScreen)
            {
                node = node.Next;
            }

            return node == null ? m_Entries.AddLast(entry) : m_Entries.AddBefore(node, entry);
        }

        /// <summary>
        /// 按全局显示顺序从顶层到底层重算本组的深度、暂停与覆盖状态。
        /// pause 会一直传递到全局最底层，cover 对首个活跃窗体以下的全部窗体生效。
        /// </summary>
        internal void Refresh(ref bool pause, ref bool cover)
        {
            Helper.SetDepth(Depth);
            int depth = m_Entries.Count;
            LinkedListNode<Entry> node = m_Entries.First;
            while (node != null)
            {
                Entry entry = node.Value;
                node = node.Next;
                if (!entry.Active)
                {
                    continue;
                }

                FairyUIForm form = entry.Form;
                form.OnDepthChanged(Depth, depth);
                depth--;

                if (pause)
                {
                    if (!entry.Covered)
                    {
                        entry.Covered = true;
                        form.OnCover();
                    }

                    if (!entry.Paused)
                    {
                        entry.Paused = true;
                        form.OnPause();
                    }

                    continue;
                }

                if (entry.Paused)
                {
                    entry.Paused = false;
                    form.OnResume();
                }

                if (form.PauseCoveredUIForm)
                {
                    pause = true;
                }

                if (cover)
                {
                    if (!entry.Covered)
                    {
                        entry.Covered = true;
                        form.OnCover();
                    }
                }
                else if (entry.Covered)
                {
                    entry.Covered = false;
                    form.OnReveal();
                }

                cover = true;
            }
        }

        public void Update(float elapseSeconds, float realElapseSeconds)
        {
            LinkedListNode<Entry> node = m_Entries.First;
            while (node != null)
            {
                Entry entry = node.Value;
                node = node.Next;
                if (!entry.Active)
                {
                    continue;
                }

                if (entry.Paused)
                {
                    break;
                }

                entry.Form.OnUpdate(elapseSeconds, realElapseSeconds);
            }
        }

        private sealed class Entry
        {
            internal Entry(FairyUIForm form)
            {
                Form = form;
            }

            internal FairyUIForm Form { get; }

            internal LinkedListNode<Entry> Node { get; set; }

            internal bool Paused { get; set; }

            internal bool Covered { get; set; }

            internal bool Active { get; set; } = true;
        }
    }
}
