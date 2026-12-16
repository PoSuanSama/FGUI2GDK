using System;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEngine;

namespace ET.Client
{
    /// <summary>设置界面：Controller 分页、开关、可点击音量条，状态写入 FairySettingsModel 并回写汇总面板。</summary>
    [EntitySystemOf(typeof(FairySettingsFormComponent))]
    [FriendOf(typeof(FairySettingsFormComponent))]
    [FriendOf(typeof(FairyUIFormComponent))]
    public static partial class FairySettingsFormComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this FairySettingsFormComponent self)
        {
            UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
        }

        [EntitySystem]
        private static void FairyUIFormOnViewReady(this FairySettingsFormComponent self)
        {
            UISettingsView view = self.View as UISettingsView;
            if (view == null)
            {
                Log.Error("FairySettingsForm OnViewReady: view is not ready.");
                return;
            }

            EntityRef<FairySettingsFormComponent> selfRef = self;
            self.ButtonClick = context => OnButtonClick(selfRef, context);
            self.SliderChanged = context => OnSliderChanged(selfRef, context);

            self.Listen(view.GeneralTab.onClick, self.ButtonClick);
            self.Listen(view.AudioTab.onClick, self.ButtonClick);
            self.Listen(view.VideoTab.onClick, self.ButtonClick);
            self.Listen(view.LanguageZhButton.onClick, self.ButtonClick);
            self.Listen(view.LanguageZhTwButton.onClick, self.ButtonClick);
            self.Listen(view.LanguageEnButton.onClick, self.ButtonClick);
            self.Listen(view.QualityLowButton.onClick, self.ButtonClick);
            self.Listen(view.QualityMidButton.onClick, self.ButtonClick);
            self.Listen(view.QualityHighButton.onClick, self.ButtonClick);
            self.Listen(view.AutoSaveToggle.onClick, self.ButtonClick);
            self.Listen(view.MotionToggle.onClick, self.ButtonClick);
            self.Listen(view.GuideToggle.onClick, self.ButtonClick);
            self.Listen(view.MuteToggle.onClick, self.ButtonClick);
            self.Listen(view.VsyncToggle.onClick, self.ButtonClick);
            self.Listen(view.CloseButton.onClick, self.ButtonClick);

            view.MasterVolumeBar.max = 100;
            view.SfxVolumeBar.max = 100;
            view.BrightnessBar.max = 100;
            self.Listen(view.MasterVolumeBar.onChanged, self.SliderChanged);
            self.Listen(view.SfxVolumeBar.onChanged, self.SliderChanged);
            self.Listen(view.BrightnessBar.onChanged, self.SliderChanged);

            self.ActionCount = 0;
            SetPage(view, FairySettingsPage.General);
        }

        [EntitySystem]
        private static void FairyUIFormOnOpen(this FairySettingsFormComponent self)
        {
            self.OpenData = self.UserData as FairySettingsOpenData;
            self.Model = self.OpenData?.Model ?? FairySettingsModel.Shared;
            if (self.View is UISettingsView view)
            {
                ApplyModelToView(self, view);
            }
        }

        [EntitySystem]
        private static void FairyUIFormOnClose(this FairySettingsFormComponent self)
        {
            self.ButtonClick = null;
            self.SliderChanged = null;
            self.OpenData = null;
            self.Model = null;
            self.Syncing = false;
        }

        private static void OnButtonClick(EntityRef<FairySettingsFormComponent> selfRef, EventContext context)
        {
            FairySettingsFormComponent self = selfRef;
            if (self == null || self.View is not UISettingsView view)
            {
                return;
            }

            object sender = context.sender;
            if (sender == view.CloseButton)
            {
                FairySettingsFlow.Close(self.OpenData);
            }
            else if (sender == view.GeneralTab)
            {
                SetPage(view, FairySettingsPage.General);
                CountAction(self, view);
            }
            else if (sender == view.AudioTab)
            {
                SetPage(view, FairySettingsPage.Audio);
                CountAction(self, view);
            }
            else if (sender == view.VideoTab)
            {
                SetPage(view, FairySettingsPage.Video);
                CountAction(self, view);
            }
            else if (sender == view.LanguageZhButton)
            {
                self.Model.Language = FairySettingsLanguage.SimplifiedChinese;
                CountAction(self, view);
            }
            else if (sender == view.LanguageZhTwButton)
            {
                self.Model.Language = FairySettingsLanguage.TraditionalChinese;
                CountAction(self, view);
            }
            else if (sender == view.LanguageEnButton)
            {
                self.Model.Language = FairySettingsLanguage.English;
                CountAction(self, view);
            }
            else if (sender == view.QualityLowButton)
            {
                self.Model.Quality = FairySettingsQuality.Low;
                CountAction(self, view);
            }
            else if (sender == view.QualityMidButton)
            {
                self.Model.Quality = FairySettingsQuality.Medium;
                CountAction(self, view);
            }
            else if (sender == view.QualityHighButton)
            {
                self.Model.Quality = FairySettingsQuality.High;
                CountAction(self, view);
            }
            else if (sender == view.AutoSaveToggle)
            {
                self.Model.AutoSave = !self.Model.AutoSave;
                CountAction(self, view);
            }
            else if (sender == view.MotionToggle)
            {
                self.Model.MotionHints = view.MotionToggle.selected;
                CountAction(self, view);
            }
            else if (sender == view.GuideToggle)
            {
                self.Model.FirstRunGuide = view.GuideToggle.selected;
                CountAction(self, view);
            }
            else if (sender == view.MuteToggle)
            {
                self.Model.Muted = view.MuteToggle.selected;
                CountAction(self, view);
            }
            else if (sender == view.VsyncToggle)
            {
                self.Model.VSync = view.VsyncToggle.selected;
                CountAction(self, view);
            }
        }

        private static void OnSliderChanged(EntityRef<FairySettingsFormComponent> selfRef, EventContext context)
        {
            FairySettingsFormComponent self = selfRef;
            if (self == null || self.Syncing || self.Model == null || self.View is not UISettingsView view)
            {
                return;
            }

            if (context.sender == view.MasterVolumeBar)
            {
                self.Model.MasterVolume = ToVolume(view.MasterVolumeBar.value);
                SyncGrip(view.MasterVolumeBar);
                view.MasterVolumeValue.text = self.Model.MasterVolume.ToString();
                view.SummaryMaster.text = self.Model.MasterVolume.ToString();
            }
            else if (context.sender == view.SfxVolumeBar)
            {
                self.Model.SfxVolume = ToVolume(view.SfxVolumeBar.value);
                SyncGrip(view.SfxVolumeBar);
                view.SfxVolumeValue.text = self.Model.SfxVolume.ToString();
                view.SummarySfx.text = self.Model.SfxVolume.ToString();
            }
            else if (context.sender == view.BrightnessBar)
            {
                self.Model.Brightness = ToVolume(view.BrightnessBar.value);
                SyncGrip(view.BrightnessBar);
                view.BrightnessValue.text = self.Model.Brightness.ToString();
                view.SummaryBrightness.text = self.Model.Brightness.ToString();
            }
        }

        private static void CountAction(FairySettingsFormComponent self, UISettingsView view)
        {
            ++self.ActionCount;
            ApplyModelToView(self, view);
        }

        private static void SetPage(UISettingsView view, FairySettingsPage page)
        {
            view.Page.selectedIndex = (int)page;
            view.GeneralTab.selected = page == FairySettingsPage.General;
            view.AudioTab.selected = page == FairySettingsPage.Audio;
            view.VideoTab.selected = page == FairySettingsPage.Video;

            string pageName = view.Page.selectedPage;
            view.ControllerPageText.text = pageName;
            view.SummaryPage.text = pageName;
        }

        private static void ApplyModelToView(FairySettingsFormComponent self, UISettingsView view)
        {
            FairySettingsModel model = self.Model;
            if (model == null)
            {
                return;
            }

            view.LanguageZhButton.selected = model.Language == FairySettingsLanguage.SimplifiedChinese;
            view.LanguageZhTwButton.selected = model.Language == FairySettingsLanguage.TraditionalChinese;
            view.LanguageEnButton.selected = model.Language == FairySettingsLanguage.English;

            view.QualityLowButton.selected = model.Quality == FairySettingsQuality.Low;
            view.QualityMidButton.selected = model.Quality == FairySettingsQuality.Medium;
            view.QualityHighButton.selected = model.Quality == FairySettingsQuality.High;

            view.AutoSaveToggle.selected = model.AutoSave;
            view.MotionToggle.selected = model.MotionHints;
            view.GuideToggle.selected = model.FirstRunGuide;
            view.MuteToggle.selected = model.Muted;
            view.VsyncToggle.selected = model.VSync;

            view.MasterVolumeValue.text = model.MasterVolume.ToString();
            view.SfxVolumeValue.text = model.SfxVolume.ToString();
            view.BrightnessValue.text = model.Brightness.ToString();

            ApplyVolume(self, view.MasterVolumeBar, model.MasterVolume);
            ApplyVolume(self, view.SfxVolumeBar, model.SfxVolume);
            ApplyVolume(self, view.BrightnessBar, model.Brightness);

            view.SummaryLanguage.text = GetLanguageText(model.Language);
            view.SummaryMaster.text = model.MasterVolume.ToString();
            view.SummarySfx.text = model.SfxVolume.ToString();
            view.SummaryMute.text = model.Muted ? "开" : "关";
            view.SummaryQuality.text = GetQualityText(model.Quality);
            view.SummaryVsync.text = model.VSync ? "开" : "关";
            view.SummaryBrightness.text = model.Brightness.ToString();
            view.ActionCountText.text = $"{self.ActionCount} 次操作";
        }

        private static void ApplyVolume(FairySettingsFormComponent self, UIVolumeBar bar, int value)
        {
            self.Syncing = true;
            bar.value = Mathf.Clamp(value, 0, 100);
            SyncGrip(bar);
            self.Syncing = false;
        }

        /// <summary>GSlider 只更新进度条宽度，这里根据当前值把 grip 圆点移动到对应位置。</summary>
        private static void SyncGrip(UIVolumeBar slider)
        {
            GObject grip = slider.GetChild("grip");
            if (grip == null)
            {
                return;
            }

            double range = slider.max - slider.min;
            float percent = range <= 0 ? 0f : Mathf.Clamp01((float)((slider.value - slider.min) / range));
            int x = Mathf.RoundToInt(percent * slider.width - grip.width * 0.5f);
            grip.x = Mathf.Clamp(x, 0, slider.width - grip.width);
        }

        private static int ToVolume(double value)
        {
            return Mathf.Clamp(Mathf.RoundToInt((float)value), 0, 100);
        }

        private static string GetLanguageText(FairySettingsLanguage language)
        {
            return language switch
            {
                FairySettingsLanguage.TraditionalChinese => "繁体",
                FairySettingsLanguage.English => "English",
                _ => "简体",
            };
        }

        private static string GetQualityText(FairySettingsQuality quality)
        {
            return quality switch
            {
                FairySettingsQuality.Low => "低",
                FairySettingsQuality.High => "高",
                _ => "中",
            };
        }
    }
}
