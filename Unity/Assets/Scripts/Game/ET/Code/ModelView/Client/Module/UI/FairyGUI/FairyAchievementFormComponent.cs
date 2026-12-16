using System.Collections.Generic;
using FairyGUI;

namespace ET.Client
{
    [ChildOf(typeof(UIComponent))]
    public class FairyAchievementFormComponent : FairyUIFormComponent,
        IAwake,
        IFairyUIFormOnViewReady,
        IFairyUIFormOnOpen,
        IFairyUIFormOnClose
    {
        public FairyAchievementOpenData OpenData;
        public List<DRAchievement> Visible = new List<DRAchievement>();
        public FairyAchievementFilter Filter = FairyAchievementFilter.All;
        public EventCallback1 ButtonClick;
        public EventCallback1 ItemClick;
        public ListItemRenderer ItemRenderer;
    }
}
