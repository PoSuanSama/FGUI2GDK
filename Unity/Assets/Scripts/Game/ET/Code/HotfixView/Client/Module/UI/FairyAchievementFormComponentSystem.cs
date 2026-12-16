using System;
using System.Collections.Generic;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEngine;

namespace ET.Client
{
    /// <summary>成就界面的 HotfixView 行为：Luban 数据 + FairyGUI 虚拟列表，状态在 FairyAchievementFormComponent。</summary>
    [EntitySystemOf(typeof(FairyAchievementFormComponent))]
    [FriendOf(typeof(FairyAchievementFormComponent))]
    [FriendOf(typeof(FairyUIFormComponent))]
    public static partial class FairyAchievementFormComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this FairyAchievementFormComponent self)
        {
            UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
        }

        [EntitySystem]
        private static void FairyUIFormOnViewReady(this FairyAchievementFormComponent self)
        {
            UIAchievementView view = self.View as UIAchievementView;
            if (view == null)
            {
                Log.Error("FairyAchievementForm OnViewReady: view is not ready.");
                return;
            }

            EntityRef<FairyAchievementFormComponent> selfRef = self;
            self.ButtonClick = context => OnButtonClick(selfRef, context);
            self.ItemClick = context => OnItemClick(selfRef, context);
            self.ItemRenderer = (index, obj) => RenderItem(selfRef, index, obj);

            self.Listen(view.FilterAllButton.onClick, self.ButtonClick);
            self.Listen(view.FilterActiveButton.onClick, self.ButtonClick);
            self.Listen(view.FilterDoneButton.onClick, self.ButtonClick);
            self.Listen(view.CloseButton.onClick, self.ButtonClick);
            self.Listen(view.AchievementList.onClickItem, self.ItemClick);
            view.AchievementList.SetVirtual();
            view.AchievementList.itemRenderer = self.ItemRenderer;

            ApplyFilter(self, FairyAchievementFilter.All);
        }

        [EntitySystem]
        private static void FairyUIFormOnOpen(this FairyAchievementFormComponent self)
        {
            self.OpenData = self.UserData as FairyAchievementOpenData;
            if (self.OpenData == null)
            {
                throw new InvalidOperationException("FairyGUI achievement requires FairyAchievementOpenData.");
            }
        }

        [EntitySystem]
        private static void FairyUIFormOnClose(this FairyAchievementFormComponent self)
        {
            UIAchievementView view = self.View as UIAchievementView;
            if (view != null)
            {
                view.AchievementList.itemRenderer = null;
            }

            self.ButtonClick = null;
            self.ItemClick = null;
            self.ItemRenderer = null;
            self.OpenData = null;
            self.Visible.Clear();
        }

        private static void OnButtonClick(EntityRef<FairyAchievementFormComponent> selfRef, EventContext context)
        {
            FairyAchievementFormComponent self = selfRef;
            if (self == null || self.View is not UIAchievementView view)
            {
                return;
            }

            if (context.sender == view.CloseButton)
            {
                FairyAchievementFlow.Close(self.OpenData);
            }
            else if (context.sender == view.FilterAllButton)
            {
                ApplyFilter(self, FairyAchievementFilter.All);
            }
            else if (context.sender == view.FilterActiveButton)
            {
                ApplyFilter(self, FairyAchievementFilter.Active);
            }
            else if (context.sender == view.FilterDoneButton)
            {
                ApplyFilter(self, FairyAchievementFilter.Done);
            }
        }

        private static void OnItemClick(EntityRef<FairyAchievementFormComponent> selfRef, EventContext context)
        {
            FairyAchievementFormComponent self = selfRef;
            if (self == null || self.View is not UIAchievementView view)
            {
                return;
            }

            if (context.data is not UIAchievementItem { data: DRAchievement entry })
            {
                return;
            }

            view.StatusText.text = $"{entry.Name} · {entry.Description}（{entry.Progress}/{entry.Target}）";
        }

        private static void ApplyFilter(FairyAchievementFormComponent self, FairyAchievementFilter filter)
        {
            UIAchievementView view = (UIAchievementView)self.View;
            self.Filter = filter;
            view.Filter.selectedIndex = (int)filter;
            view.FilterAllButton.selected = filter == FairyAchievementFilter.All;
            view.FilterActiveButton.selected = filter == FairyAchievementFilter.Active;
            view.FilterDoneButton.selected = filter == FairyAchievementFilter.Done;

            RebuildVisible(self, view);
            RefreshOverview(self, view);
        }

        private static void RebuildVisible(FairyAchievementFormComponent self, UIAchievementView view)
        {
            IReadOnlyList<DRAchievement> rows = Tables.Instance.DTAchievement.DataList;
            self.Visible.Clear();
            foreach (DRAchievement entry in rows)
            {
                if (FairyAchievementRules.Matches(self.Filter, FairyAchievementRules.GetState(entry)))
                {
                    self.Visible.Add(entry);
                }
            }

            view.AchievementList.numItems = self.Visible.Count;
            if (view.AchievementList.scrollPane != null)
            {
                view.AchievementList.scrollPane.SetPosY(0f, false);
            }

            view.StatusText.text = $"{self.Visible.Count} 项 · {FairyAchievementRules.GetFilterText(self.Filter)}";
            view.StatusText.color = FairyAchievementPalette.Active;
        }

        private static void RenderItem(EntityRef<FairyAchievementFormComponent> selfRef, int index, GObject obj)
        {
            FairyAchievementFormComponent self = selfRef;
            if (self == null)
            {
                return;
            }

            if (obj is not UIAchievementItem item)
            {
                throw new InvalidOperationException("Achievement list default item is not UIAchievementItem.");
            }

            if (index < 0 || index >= self.Visible.Count)
            {
                return;
            }

            DRAchievement entry = self.Visible[index];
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
                    item.BadgeGlyph.color = FairyAchievementPalette.BadgeDone;
                    stateColor = FairyAchievementPalette.Done;
                    break;
                case FairyAchievementState.Active:
                    item.StatusText.text = "进行中";
                    item.BadgeGlyph.color = FairyAchievementPalette.BadgeActive;
                    stateColor = FairyAchievementPalette.Active;
                    break;
                default:
                    item.StatusText.text = "未解锁";
                    item.BadgeGlyph.color = FairyAchievementPalette.BadgeLocked;
                    stateColor = FairyAchievementPalette.Locked;
                    break;
            }

            item.StatusText.color = stateColor;
            SetProgress(item.Progress, ratio, stateColor);
        }

        private static void RefreshOverview(FairyAchievementFormComponent self, UIAchievementView view)
        {
            IReadOnlyList<DRAchievement> rows = Tables.Instance.DTAchievement.DataList;
            int done = 0;
            int active = 0;
            int locked = 0;
            long totalProgress = 0;
            long totalTarget = 0;
            int points = 0;

            foreach (DRAchievement entry in rows)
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

            view.OverallPercentText.text = $"{Mathf.RoundToInt(ratio * 100f)}%";
            view.OverallCountText.text = $"已完成 {done} / 共 {rows.Count}";
            view.DoneCountText.text = done.ToString();
            view.ActiveCountText.text = active.ToString();
            view.LockedCountText.text = locked.ToString();
            view.RewardValueText.text = points.ToString();
            SetProgress(view.OverallBar, ratio, FairyAchievementPalette.Done);
        }

        private static void SetProgress(UIProgressTrack bar, float ratio, Color color)
        {
            bar.value = Mathf.Clamp01(ratio) * 100f;
            if (bar.GetChild("bar") is GGraph fill)
            {
                fill.color = color;
            }
        }
    }
}
