using System;
using System.Collections.Generic;
using FairyGUI;

namespace Game
{
    /// <summary>
    /// 纯 C# 界面组：持有该组的窗体栈与安全区布局容器。
    /// 链表从头到尾即从顶层到底层；层次、暂停与覆盖状态只在这里统一重算。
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
            entry.Node = m_Entries.AddFirst(entry);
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
            entry.Node = m_Entries.AddFirst(entry);
            return true;
        }

        /// <summary>
        /// 从顶层到底层重算深度、暂停与覆盖状态。被 PauseCoveredUIForm 的窗体
        /// 永久暂停其下所有窗体；其余每个窗体只暂停紧邻其下的那一层。
        /// </summary>
        public void Refresh()
        {
            Helper.SetDepth(Depth);
            bool pause = false;
            bool cover = false;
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
