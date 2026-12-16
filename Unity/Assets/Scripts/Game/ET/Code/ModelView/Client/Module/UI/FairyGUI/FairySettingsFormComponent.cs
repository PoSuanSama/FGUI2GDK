using FairyGUI;

namespace ET.Client
{
    [ChildOf(typeof(UIComponent))]
    public class FairySettingsFormComponent : FairyUIFormComponent,
        IAwake,
        IFairyUIFormOnViewReady,
        IFairyUIFormOnOpen,
        IFairyUIFormOnClose
    {
        public FairySettingsOpenData OpenData;
        public FairySettingsModel Model;
        public int ActionCount;
        public bool Syncing;
        public EventCallback1 ButtonClick;
        public EventCallback1 SliderChanged;
    }
}
