using System;
using System.Collections.Generic;
using FairyGUI;
using Game.FairyGUI.Package1;
using UnityGameFramework.Runtime;
using UnityEngine;

namespace Game.Hot
{
    /// <summary>
    /// 成就界面 Presenter：Luban 的 DTAchievement 表（100 条）+ FairyGUI 虚拟列表。
    /// 虚拟列表只创建可视范围内的条目，滚动时复用对象。
    /// </summary>
    [FairyUIPresenter(UIFormId.FairyAchievementForm)]
    public sealed class FairyAchievementForm : IFairyUIPresenter
    {
        private static readonly Color s_DoneColor = new Color32(0x34, 0xD3, 0x99, 0xFF);
        private static readonly Color s_ActiveColor = new Color32(0xFB, 0xBF, 0x24, 0xFF);
        private static readonly Color s_LockedColor = new Color32(0x64, 0x74, 0x8B, 0xFF);
        private static readonly Color s_BadgeDoneColor = new Color32(0x6E, 0xE7, 0xB7, 0xFF);
        private static readonly Color s_BadgeActiveColor = new Color32(0x67, 0xE8, 0xF9, 0xFF);
        private static readonly Color s_BadgeLockedColor = new Color32(0x47, 0x55, 0x69, 0xFF);

        private readonly List<DRAchievement> m_Visible = new List<DRAchievement>();

        private UIAchievementView m_View;
        private FairyAchievementOpenData m_OpenData;
        private FairyAchievementFilter m_Filter = FairyAchievementFilter.All;

        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int CoverCount { get; private set; }
        public int RevealCount { get; private set; }

        public void OnViewReady(FairyUIFormContext context)
        {
            m_View = context.View as UIAchievementView;
            if (m_View == null)
            {
                throw new InvalidOperationException(
                    $"FairyGUI achievement requires '{typeof(UIAchievementView).FullName}', found '{context?.View?.GetType().FullName}'.");
            }

            m_View.FilterAllButton.onClick.Add(OnFilterAllClick);
            m_View.FilterActiveButton.onClick.Add(OnFilterActiveClick);
            m_View.FilterDoneButton.onClick.Add(OnFilterDoneClick);
            m_View.AchievementList.onClickItem.Add(OnItemClick);
            m_View.CloseButton.onClick.Add(OnCloseClick);

            m_View.AchievementList.SetVirtual();
            m_View.AchievementList.itemRenderer = RenderItem;

            ApplyFilter(FairyAchievementFilter.All);
        }

        public void OnOpen(object userData)
        {
            m_OpenData = userData as FairyAchievementOpenData;
            Log.Info(
                "FairyGUI achievement form opened with {0} Luban rows.",
                HotEntry.Tables.DTAchievement.DataList.Count);
        }

        public void OnClose(bool isShutdown, object userData)
        {
            if (m_View != null)
            {
                m_View.FilterAllButton.onClick.Remove(OnFilterAllClick);
                m_View.FilterActiveButton.onClick.Remove(OnFilterActiveClick);
                m_View.FilterDoneButton.onClick.Remove(OnFilterDoneClick);
                m_View.AchievementList.onClickItem.Remove(OnItemClick);
                m_View.AchievementList.itemRenderer = null;
                m_View.CloseButton.onClick.Remove(OnCloseClick);
                m_View = null;
            }

            m_OpenData = null;
            m_Visible.Clear();
        }

        public void OnPause()
        {
            ++PauseCount;
        }

        public void OnResume()
        {
            ++ResumeCount;
        }

        public void OnCover()
        {
            ++CoverCount;
        }

        public void OnReveal()
        {
            ++RevealCount;
        }

        public void OnRefocus(object userData)
        {
        }

        public void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
        }

        private void OnFilterAllClick()
        {
            ApplyFilter(FairyAchievementFilter.All);
        }

        private void OnFilterActiveClick()
        {
            ApplyFilter(FairyAchievementFilter.Active);
        }

        private void OnFilterDoneClick()
        {
            ApplyFilter(FairyAchievementFilter.Done);
        }

        private void OnCloseClick()
        {
            FairyAchievementFlow.Close(m_OpenData);
        }

        private void OnItemClick(EventContext context)
        {
            UIAchievementItem item = context.data as UIAchievementItem;
            if (item?.data is not DRAchievement entry)
            {
                return;
            }

            m_View.StatusText.text =
                $"{entry.Name} · {entry.Description}（{entry.Progress}/{entry.Target}）";
        }

        private void ApplyFilter(FairyAchievementFilter filter)
        {
            m_Filter = filter;
            m_View.Filter.selectedIndex = (int)filter;
            m_View.FilterAllButton.selected = filter == FairyAchievementFilter.All;
            m_View.FilterActiveButton.selected = filter == FairyAchievementFilter.Active;
            m_View.FilterDoneButton.selected = filter == FairyAchievementFilter.Done;

            RebuildVisible();
            RefreshOverview();
        }

        private void RebuildVisible()
        {
            m_Visible.Clear();
            foreach (DRAchievement entry in HotEntry.Tables.DTAchievement.DataList)
            {
                if (FairyAchievementRules.Matches(m_Filter, FairyAchievementRules.GetState(entry)))
                {
                    m_Visible.Add(entry);
                }
            }

            // 虚拟列表按数量渲染，只创建可视范围内的条目，不会为 100 条全部建对象。
            m_View.AchievementList.numItems = m_Visible.Count;
            if (m_View.AchievementList.scrollPane != null)
            {
                m_View.AchievementList.scrollPane.SetPosY(0f, false);
            }

            m_View.StatusText.text = $"{m_Visible.Count} 项 · {FairyAchievementRules.GetFilterText(m_Filter)}";
            m_View.StatusText.color = s_ActiveColor;
        }

        private void RenderItem(int index, GObject obj)
        {
            UIAchievementItem item = obj as UIAchievementItem;
            if (item == null)
            {
                throw new InvalidOperationException("Achievement list default item is not UIAchievementItem.");
            }

            if (index < 0 || index >= m_Visible.Count)
            {
                return;
            }

            DRAchievement entry = m_Visible[index];
            float ratio = FairyAchievementRules.GetRatio(entry);
            FairyAchievementState state = FairyAchievementRules.GetState(entry);

            item.data = entry;
            item.AchName.text = entry.Name;
            item.AchDesc.text = entry.Description;
            item.BadgeGlyph.text = entry.Glyph;
            item.RewardText.text = $"奖励 {entry.Reward}";
            item.PercentText.text = $"{Mathf.RoundToInt(ratio * 100f)}%";

            Color stateColor;
            switch (state)
            {
                case FairyAchievementState.Done:
                    item.StatusText.text = "已完成";
                    item.BadgeGlyph.color = s_BadgeDoneColor;
                    stateColor = s_DoneColor;
                    break;
                case FairyAchievementState.Active:
                    item.StatusText.text = "进行中";
                    item.BadgeGlyph.color = s_BadgeActiveColor;
                    stateColor = s_ActiveColor;
                    break;
                default:
                    item.StatusText.text = "未解锁";
                    item.BadgeGlyph.color = s_BadgeLockedColor;
                    stateColor = s_LockedColor;
                    break;
            }

            item.StatusText.color = stateColor;
            SetProgress(item.Progress, ratio, stateColor);
        }

        private void RefreshOverview()
        {
            int done = 0;
            int active = 0;
            int locked = 0;
            long totalProgress = 0;
            long totalTarget = 0;
            int points = 0;

            foreach (DRAchievement entry in HotEntry.Tables.DTAchievement.DataList)
            {
                totalProgress += entry.Progress;
                totalTarget += entry.Target;

                switch (FairyAchievementRules.GetState(entry))
                {
                    case FairyAchievementState.Done:
                        ++done;
                        points += entry.Reward;
                        break;
                    case FairyAchievementState.Active:
                        ++active;
                        break;
                    default:
                        ++locked;
                        break;
                }
            }

            float ratio = totalTarget <= 0 ? 0f : Mathf.Clamp01(totalProgress / (float)totalTarget);

            m_View.OverallPercentText.text = $"{Mathf.RoundToInt(ratio * 100f)}%";
            m_View.OverallCountText.text = $"已完成 {done} / 共 {HotEntry.Tables.DTAchievement.DataList.Count}";
            m_View.DoneCountText.text = done.ToString();
            m_View.ActiveCountText.text = active.ToString();
            m_View.LockedCountText.text = locked.ToString();
            m_View.RewardValueText.text = points.ToString();
            SetProgress(m_View.OverallBar, ratio, s_DoneColor);
        }

        private static void SetProgress(UIProgressTrack bar, float ratio, Color color)
        {
            if (bar == null)
            {
                return;
            }

            bar.value = Mathf.Clamp01(ratio) * 100f;
            if (bar.GetChild("bar") is GGraph fill)
            {
                fill.color = color;
            }
        }
    }
}
