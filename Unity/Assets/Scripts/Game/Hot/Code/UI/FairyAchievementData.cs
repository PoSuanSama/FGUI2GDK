using System;

namespace Game.Hot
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

    /// <summary>
    /// 成就的派生规则。数据本身来自 Luban 的 <see cref="DTAchievement"/> 表（100 条）。
    /// </summary>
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

    public sealed class FairyAchievementOpenData : FairyFormInstanceData
    {
    }
}
