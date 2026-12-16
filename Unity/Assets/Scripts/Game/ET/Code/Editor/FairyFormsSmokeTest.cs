using System;
using System.Collections.Generic;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEditor;

namespace ET
{
    /// <summary>ET 侧成就、对话框、HUD、设置四个窗体的 PlayMode 冒烟验收。</summary>
    public static class FairyFormsSmokeTest
    {
        private const string DemoAsset = "Assets/Res/UI/FairyGUI/FairyDemoForm.json";
        private const string AchievementAsset = "Assets/Res/UI/FairyGUI/FairyAchievementForm.json";
        private const string HudAsset = "Assets/Res/UI/FairyGUI/FairyHudForm.json";
        private const string SettingsAsset = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";

        [AgentCallable("ET 四窗体冒烟:成就过滤、对话框回调关闭、HUD 技能冷却、设置分页/语言/滑块回写。", 120)]
        public static async UniTask RunFairyFormsSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI forms smoke test requires PlayMode.");
            }

            await ET.Client.FairyGUIBootstrap.InitializeAsync();
            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm demoForm = uiManager.GetUIForm(DemoAsset);
            if (demoForm?.Presenter is not FairyUIFormComponent demoAdapter || demoAdapter.IsDisposed ||
                demoAdapter.Parent is not UIComponent owner || owner.IsDisposed)
            {
                throw new InvalidOperationException("ET FairyGUI demo is not owned by a live UIComponent.");
            }

            await TestAchievementAsync(uiManager, owner);
            await TestDialogAsync(uiManager, owner);
            await TestHudAsync(uiManager, owner);
            await TestSettingsAsync(uiManager, owner);
        }

        private static async UniTask TestAchievementAsync(FairyUIManager uiManager, UIComponent owner)
        {
            await FairyAchievementFlow.OpenAsync(owner);
            await UniTask.Yield(PlayerLoopTiming.Update);
            FairyUIForm form = RequireForm(uiManager, AchievementAsset);
            FairyAchievementFormComponent component = RequirePresenter<FairyAchievementFormComponent>(form);
            UIAchievementView view = RequireView<UIAchievementView>(component);

            IReadOnlyList<DRAchievement> rows = Tables.Instance.DTAchievement.DataList;
            Check(view.AchievementList.numItems == rows.Count, "成就列表行数与 DTAchievement 表不一致。");
            Check(view.OverallPercentText.text.EndsWith("%"), "成就概览百分比未渲染。");

            view.FilterActiveButton.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            int expectedActive = 0;
            foreach (DRAchievement row in rows)
            {
                if (FairyAchievementRules.Matches(
                        FairyAchievementFilter.Active,
                        FairyAchievementRules.GetState(row)))
                {
                    ++expectedActive;
                }
            }

            Check(component.Filter == FairyAchievementFilter.Active, "成就筛选状态未切换到进行中。");
            Check(view.AchievementList.numItems == expectedActive, "成就筛选后的行数不正确。");
            Check(view.StatusText.text.Contains("进行中"), "成就筛选摘要未更新。");

            int serialId = form.SerialId;
            FairyAchievementFlow.Close(component.OpenData);
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(!uiManager.HasUIForm(serialId), "成就窗体关闭后仍存在。");
        }

        private static async UniTask TestDialogAsync(FairyUIManager uiManager, UIComponent owner)
        {
            object received = null;
            DialogParams parameters = new DialogParams
            {
                Mode = 2,
                Title = "冒烟标题",
                Message = "冒烟消息",
                ConfirmText = "确认",
                CancelText = "取消",
                UserData = "dialog-payload",
                OnClickConfirm = value => received = value,
            };

            FairyUIForm form = await FairyDialogFlow.OpenAsync(owner, parameters);
            await UniTask.Yield(PlayerLoopTiming.Update);
            FairyDialogFormComponent component = RequirePresenter<FairyDialogFormComponent>(form);
            UIDialog view = RequireView<UIDialog>(component);

            Check(view.TitleText.text == "冒烟标题" && view.MessageText.text == "冒烟消息", "对话框标题或正文未写入视图。");
            Check(view.ConfirmButton.visible && view.CancelButton.visible && !view.OtherButton.visible,
                "对话框 Mode=2 的按钮可见性不正确。");
            Check(view.ConfirmButton.title == "确认" && view.CancelButton.title == "取消", "对话框按钮文案未覆盖。");

            int serialId = form.SerialId;
            view.ConfirmButton.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(Equals(received, "dialog-payload"), "对话框确认回调未收到打开数据中的 UserData。");
            Check(!uiManager.HasUIForm(serialId), "对话框点击确认后未关闭。");
        }

        private static async UniTask TestHudAsync(FairyUIManager uiManager, UIComponent owner)
        {
            await FairyHudFlow.OpenAsync(owner);
            await UniTask.Yield(PlayerLoopTiming.Update);
            FairyUIForm form = RequireForm(uiManager, HudAsset);
            FairyHudFormComponent component = RequirePresenter<FairyHudFormComponent>(form);
            UIHudView view = RequireView<UIHudView>(component);

            Check(component.Hp == FairyHudRules.MaxHp && component.Mp == FairyHudRules.MaxMp, "HUD 初始生命/法力不正确。");
            view.SkillSlot0.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(component.Mp == FairyHudRules.MaxMp - FairyHudRules.SkillManaCost, "HUD 技能未扣除法力。");
            Check(component.Cooldowns[0] > 0f, "HUD 技能未进入冷却。");
            Check(!string.IsNullOrEmpty(view.SkillSlot0.CooldownText.text), "HUD 技能冷却文本未刷新。");
            Check(view.LogLine1.text.Contains("斩击"), "HUD 战斗日志未记录技能释放。");

            int serialId = form.SerialId;
            view.StopButton.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(!uiManager.HasUIForm(serialId), "HUD 点击停止后未关闭。");
        }

        private static async UniTask TestSettingsAsync(FairyUIManager uiManager, UIComponent owner)
        {
            FairySettingsModel model = FairySettingsModel.Shared;
            FairySettingsLanguage originalLanguage = model.Language;
            int originalMasterVolume = model.MasterVolume;
            try
            {
                await FairySettingsFlow.OpenAsync(owner);
                await UniTask.Yield(PlayerLoopTiming.Update);
                FairyUIForm form = RequireForm(uiManager, SettingsAsset);
                FairySettingsFormComponent component = RequirePresenter<FairySettingsFormComponent>(form);
                UISettingsView view = RequireView<UISettingsView>(component);

                view.AudioTab.onClick.Call();
                Check(view.Page.selectedIndex == (int)FairySettingsPage.Audio, "设置页签未切换到音频页。");
                Check(view.ControllerPageText.text == view.Page.selectedPage, "设置 Controller 页名未同步。");

                view.LanguageEnButton.onClick.Call();
                Check(model.Language == FairySettingsLanguage.English, "设置语言按钮未写入模型。");
                Check(view.SummaryLanguage.text == "English", "设置语言摘要未回写视图。");
                Check(component.ActionCount >= 2, "设置操作计数未累计。");

                int actionsBeforeSlider = component.ActionCount;
                view.MasterVolumeBar.value = 55;
                view.MasterVolumeBar.onChanged.Call();
                Check(model.MasterVolume == 55, "设置主音量滑块未写入模型。");
                Check(view.SummaryMaster.text == "55" && view.MasterVolumeValue.text == "55", "设置主音量回写视图不正确。");
                Check(component.ActionCount == actionsBeforeSlider, "滑块调整不应增加按钮操作计数。");

                int serialId = form.SerialId;
                view.CloseButton.onClick.Call();
                await UniTask.Yield(PlayerLoopTiming.Update);
                Check(!uiManager.HasUIForm(serialId), "设置窗体点击关闭后仍存在。");
            }
            finally
            {
                model.Language = originalLanguage;
                model.MasterVolume = originalMasterVolume;
            }
        }

        private static FairyUIForm RequireForm(FairyUIManager uiManager, string assetName)
        {
            return uiManager.GetUIForm(assetName) ??
                throw new InvalidOperationException($"FairyGUI 窗体未打开: {assetName}");
        }

        private static T RequirePresenter<T>(FairyUIForm form) where T : FairyUIFormComponent
        {
            return form.Presenter as T ??
                throw new InvalidOperationException($"FairyUI 窗体的 Presenter 不是 {typeof(T).Name}。");
        }

        private static T RequireView<T>(FairyUIFormComponent component) where T : GObject
        {
            return component.View as T ??
                throw new InvalidOperationException($"FairyUI 窗体视图不是 {typeof(T).Name}。");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
