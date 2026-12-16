using System;
using FairyGUI;
using Game.FairyGUI.Package1;
using UnityGameFramework.Runtime;
using UnityEngine;

namespace Game.Hot
{
    /// <summary>
    /// 设置界面 Presenter：Controller 分页 + Check 开关 + 可点击音量条。
    /// 所有交互只写入 <see cref="FairySettingsModel"/> 并把结果回写到右侧汇总面板。
    /// </summary>
    [FairyUIPresenter(UIFormId.FairySettingsForm)]
    public sealed class FairySettingsForm : IFairyUIPresenter
    {
        private UISettingsView m_View;
        private FairySettingsOpenData m_OpenData;
        private FairySettingsModel m_Model;
        private int m_ActionCount;
        private bool m_Syncing;

        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int CoverCount { get; private set; }
        public int RevealCount { get; private set; }

        public void OnViewReady(FairyUIFormContext context)
        {
            m_View = context.View as UISettingsView;
            if (m_View == null)
            {
                throw new InvalidOperationException(
                    $"FairyGUI settings requires '{typeof(UISettingsView).FullName}', found '{context?.View?.GetType().FullName}'.");
            }

            m_View.GeneralTab.onClick.Add(OnGeneralTabClick);
            m_View.AudioTab.onClick.Add(OnAudioTabClick);
            m_View.VideoTab.onClick.Add(OnVideoTabClick);

            m_View.LanguageZhButton.onClick.Add(OnLanguageZhClick);
            m_View.LanguageZhTwButton.onClick.Add(OnLanguageZhTwClick);
            m_View.LanguageEnButton.onClick.Add(OnLanguageEnClick);
            m_View.QualityLowButton.onClick.Add(OnQualityLowClick);
            m_View.QualityMidButton.onClick.Add(OnQualityMidClick);
            m_View.QualityHighButton.onClick.Add(OnQualityHighClick);

            m_View.AutoSaveToggle.onClick.Add(OnAutoSaveClick);
            m_View.MotionToggle.onClick.Add(OnMotionClick);
            m_View.GuideToggle.onClick.Add(OnGuideClick);
            m_View.MuteToggle.onClick.Add(OnMuteClick);
            m_View.VsyncToggle.onClick.Add(OnVsyncClick);

            m_View.MasterVolumeBar.max = 100;
            m_View.SfxVolumeBar.max = 100;
            m_View.BrightnessBar.max = 100;

            m_View.MasterVolumeBar.onChanged.Add(OnMasterVolumeChanged);
            m_View.SfxVolumeBar.onChanged.Add(OnSfxVolumeChanged);
            m_View.BrightnessBar.onChanged.Add(OnBrightnessChanged);

            m_View.CloseButton.onClick.Add(OnCloseClick);

            m_ActionCount = 0;
            SetPage(FairySettingsPage.General);
        }

        public void OnOpen(object userData)
        {
            m_OpenData = userData as FairySettingsOpenData;
            m_Model = m_OpenData?.Model ?? FairySettingsModel.Shared;
            ApplyModelToView();
            Log.Info("FairyGUI settings form opened with in-memory model.");
        }

        public void OnClose(bool isShutdown, object userData)
        {
            if (m_View != null)
            {
                m_View.GeneralTab.onClick.Remove(OnGeneralTabClick);
                m_View.AudioTab.onClick.Remove(OnAudioTabClick);
                m_View.VideoTab.onClick.Remove(OnVideoTabClick);

                m_View.LanguageZhButton.onClick.Remove(OnLanguageZhClick);
                m_View.LanguageZhTwButton.onClick.Remove(OnLanguageZhTwClick);
                m_View.LanguageEnButton.onClick.Remove(OnLanguageEnClick);
                m_View.QualityLowButton.onClick.Remove(OnQualityLowClick);
                m_View.QualityMidButton.onClick.Remove(OnQualityMidClick);
                m_View.QualityHighButton.onClick.Remove(OnQualityHighClick);

                m_View.AutoSaveToggle.onClick.Remove(OnAutoSaveClick);
                m_View.MotionToggle.onClick.Remove(OnMotionClick);
                m_View.GuideToggle.onClick.Remove(OnGuideClick);
                m_View.MuteToggle.onClick.Remove(OnMuteClick);
                m_View.VsyncToggle.onClick.Remove(OnVsyncClick);

                m_View.MasterVolumeBar.onChanged.Remove(OnMasterVolumeChanged);
                m_View.SfxVolumeBar.onChanged.Remove(OnSfxVolumeChanged);
                m_View.BrightnessBar.onChanged.Remove(OnBrightnessChanged);

                m_View.CloseButton.onClick.Remove(OnCloseClick);
                m_View = null;
            }

            m_OpenData = null;
            m_Model = null;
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

        private void OnGeneralTabClick()
        {
            SetPage(FairySettingsPage.General);
            CountAction();
        }

        private void OnAudioTabClick()
        {
            SetPage(FairySettingsPage.Audio);
            CountAction();
        }

        private void OnVideoTabClick()
        {
            SetPage(FairySettingsPage.Video);
            CountAction();
        }

        private void OnLanguageZhClick()
        {
            m_Model.Language = FairySettingsLanguage.SimplifiedChinese;
            CountAction();
        }

        private void OnLanguageZhTwClick()
        {
            m_Model.Language = FairySettingsLanguage.TraditionalChinese;
            CountAction();
        }

        private void OnLanguageEnClick()
        {
            m_Model.Language = FairySettingsLanguage.English;
            CountAction();
        }

        private void OnQualityLowClick()
        {
            m_Model.Quality = FairySettingsQuality.Low;
            CountAction();
        }

        private void OnQualityMidClick()
        {
            m_Model.Quality = FairySettingsQuality.Medium;
            CountAction();
        }

        private void OnQualityHighClick()
        {
            m_Model.Quality = FairySettingsQuality.High;
            CountAction();
        }

        private void OnAutoSaveClick()
        {
            m_Model.AutoSave = !m_Model.AutoSave;
            CountAction();
        }

        private void OnMotionClick()
        {
            m_Model.MotionHints = m_View.MotionToggle.selected;
            CountAction();
        }

        private void OnGuideClick()
        {
            m_Model.FirstRunGuide = m_View.GuideToggle.selected;
            CountAction();
        }

        private void OnMuteClick()
        {
            m_Model.Muted = m_View.MuteToggle.selected;
            CountAction();
        }

        private void OnVsyncClick()
        {
            m_Model.VSync = m_View.VsyncToggle.selected;
            CountAction();
        }

        private void OnMasterVolumeChanged()
        {
            if (m_Syncing)
            {
                return;
            }

            m_Model.MasterVolume = ToVolume(m_View.MasterVolumeBar.value);
            SyncGrip(m_View.MasterVolumeBar);
            m_View.MasterVolumeValue.text = m_Model.MasterVolume.ToString();
            m_View.SummaryMaster.text = m_Model.MasterVolume.ToString();
        }

        private void OnSfxVolumeChanged()
        {
            if (m_Syncing)
            {
                return;
            }

            m_Model.SfxVolume = ToVolume(m_View.SfxVolumeBar.value);
            SyncGrip(m_View.SfxVolumeBar);
            m_View.SfxVolumeValue.text = m_Model.SfxVolume.ToString();
            m_View.SummarySfx.text = m_Model.SfxVolume.ToString();
        }

        private void OnBrightnessChanged()
        {
            if (m_Syncing)
            {
                return;
            }

            m_Model.Brightness = ToVolume(m_View.BrightnessBar.value);
            SyncGrip(m_View.BrightnessBar);
            m_View.BrightnessValue.text = m_Model.Brightness.ToString();
            m_View.SummaryBrightness.text = m_Model.Brightness.ToString();
        }

        private void OnCloseClick()
        {
            FairySettingsFlow.Close(m_OpenData);
        }

        private void CountAction()
        {
            ++m_ActionCount;
            ApplyModelToView();
        }

        private void SetPage(FairySettingsPage page)
        {
            m_View.Page.selectedIndex = (int)page;
            m_View.GeneralTab.selected = page == FairySettingsPage.General;
            m_View.AudioTab.selected = page == FairySettingsPage.Audio;
            m_View.VideoTab.selected = page == FairySettingsPage.Video;

            string pageName = m_View.Page.selectedPage;
            m_View.ControllerPageText.text = pageName;
            m_View.SummaryPage.text = pageName;
        }

        private void ApplyModelToView()
        {
            if (m_View == null || m_Model == null)
            {
                return;
            }

            m_View.LanguageZhButton.selected = m_Model.Language == FairySettingsLanguage.SimplifiedChinese;
            m_View.LanguageZhTwButton.selected = m_Model.Language == FairySettingsLanguage.TraditionalChinese;
            m_View.LanguageEnButton.selected = m_Model.Language == FairySettingsLanguage.English;

            m_View.QualityLowButton.selected = m_Model.Quality == FairySettingsQuality.Low;
            m_View.QualityMidButton.selected = m_Model.Quality == FairySettingsQuality.Medium;
            m_View.QualityHighButton.selected = m_Model.Quality == FairySettingsQuality.High;

            m_View.AutoSaveToggle.selected = m_Model.AutoSave;
            m_View.MotionToggle.selected = m_Model.MotionHints;
            m_View.GuideToggle.selected = m_Model.FirstRunGuide;
            m_View.MuteToggle.selected = m_Model.Muted;
            m_View.VsyncToggle.selected = m_Model.VSync;

            m_View.MasterVolumeValue.text = m_Model.MasterVolume.ToString();
            m_View.SfxVolumeValue.text = m_Model.SfxVolume.ToString();
            m_View.BrightnessValue.text = m_Model.Brightness.ToString();

            ApplyVolume(m_View.MasterVolumeBar, m_Model.MasterVolume);
            ApplyVolume(m_View.SfxVolumeBar, m_Model.SfxVolume);
            ApplyVolume(m_View.BrightnessBar, m_Model.Brightness);

            m_View.SummaryLanguage.text = GetLanguageText(m_Model.Language);
            m_View.SummaryMaster.text = m_Model.MasterVolume.ToString();
            m_View.SummarySfx.text = m_Model.SfxVolume.ToString();
            m_View.SummaryMute.text = m_Model.Muted ? "开" : "关";
            m_View.SummaryQuality.text = GetQualityText(m_Model.Quality);
            m_View.SummaryVsync.text = m_Model.VSync ? "开" : "关";
            m_View.SummaryBrightness.text = m_Model.Brightness.ToString();
            m_View.ActionCountText.text = $"{m_ActionCount} 次操作";
        }

        private void ApplyVolume(UIVolumeBar bar, int value)
        {
            m_Syncing = true;
            bar.value = Mathf.Clamp(value, 0, 100);
            SyncGrip(bar);
            m_Syncing = false;
        }

        /// <summary>
        /// FairyGUI 的 GSlider 只更新 bar 宽度，不会移动 grip，这里按当前值摆正圆点。
        /// </summary>
        private static void SyncGrip(UIVolumeBar slider)
        {
            if (slider == null)
            {
                return;
            }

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
