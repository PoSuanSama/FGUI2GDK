using System;
using UnityEngine;

namespace ET.Client
{
    public enum FairyAchievementFilter
    {
        All = 0,
        Active = 1,
        Done = 2,
    }

    public enum FairyAchievementState
    {
        Locked,
        Active,
        Done,
    }

    /// <summary>成就的派生规则，数据来自 ET 的 DTAchievement 表。</summary>
    public static class FairyAchievementRules
    {
        public static float GetRatio(DRAchievement entry)
        {
            if (entry == null || entry.Target <= 0)
            {
                return 0f;
            }

            return Math.Min(1f, entry.Progress / (float)entry.Target);
        }

        public static FairyAchievementState GetState(DRAchievement entry)
        {
            if (entry == null)
            {
                return FairyAchievementState.Locked;
            }

            if (entry.Progress >= entry.Target)
            {
                return FairyAchievementState.Done;
            }

            return entry.Progress <= 0 ? FairyAchievementState.Locked : FairyAchievementState.Active;
        }

        public static bool Matches(FairyAchievementFilter filter, FairyAchievementState state)
        {
            return filter switch
            {
                FairyAchievementFilter.Active => state == FairyAchievementState.Active,
                FairyAchievementFilter.Done => state == FairyAchievementState.Done,
                _ => true,
            };
        }

        public static string GetFilterText(FairyAchievementFilter filter)
        {
            return filter switch
            {
                FairyAchievementFilter.Active => "进行中",
                FairyAchievementFilter.Done => "已完成",
                _ => "全部",
            };
        }
    }

    public static class FairyAchievementPalette
    {
        [StaticField]
        public static readonly Color Done = new Color32(0x34, 0xD3, 0x99, 0xFF);
        [StaticField]
        public static readonly Color Active = new Color32(0xFB, 0xBF, 0x24, 0xFF);
        [StaticField]
        public static readonly Color Locked = new Color32(0x64, 0x74, 0x8B, 0xFF);
        [StaticField]
        public static readonly Color BadgeDone = new Color32(0x6E, 0xE7, 0xB7, 0xFF);
        [StaticField]
        public static readonly Color BadgeActive = new Color32(0x67, 0xE8, 0xF9, 0xFF);
        [StaticField]
        public static readonly Color BadgeLocked = new Color32(0x47, 0x55, 0x69, 0xFF);
    }

    [EnableClass]
    public sealed class FairyAchievementOpenData : FairyFormInstanceData
    {
        public FairyAchievementOpenData(UIComponent owner) : base(owner)
        {
        }
    }
}
