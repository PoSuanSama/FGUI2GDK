using System;

namespace ET.Client
{
    public enum FairySettingsPage
    {
        General = 0,
        Audio = 1,
        Video = 2,
    }

    public enum FairySettingsLanguage
    {
        SimplifiedChinese = 0,
        TraditionalChinese = 1,
        English = 2,
    }

    public enum FairySettingsQuality
    {
        Low = 0,
        Medium = 1,
        High = 2,
    }

    /// <summary>设置界面的进程内状态，只保存在内存中。</summary>
    [EnableClass]
    public sealed class FairySettingsModel
    {
        public static FairySettingsModel Shared { get; } = new FairySettingsModel();

        public FairySettingsLanguage Language { get; set; } = FairySettingsLanguage.SimplifiedChinese;
        public int MasterVolume { get; set; } = 80;
        public int SfxVolume { get; set; } = 65;
        public bool Muted { get; set; }
        public FairySettingsQuality Quality { get; set; } = FairySettingsQuality.Medium;
        public bool VSync { get; set; } = true;
        public int Brightness { get; set; } = 90;
        public bool AutoSave { get; set; } = true;
        public bool MotionHints { get; set; } = true;
        public bool FirstRunGuide { get; set; }
    }

    [EnableClass]
    public sealed class FairySettingsOpenData : FairyFormInstanceData
    {
        public FairySettingsOpenData(UIComponent owner, FairySettingsModel model) : base(owner)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
        }

        public FairySettingsModel Model { get; }
    }
}
