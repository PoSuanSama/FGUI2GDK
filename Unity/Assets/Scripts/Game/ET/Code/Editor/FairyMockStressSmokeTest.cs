using System;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEditor;

namespace ET
{
    /// <summary>
    /// PlayMode 运行时 Mock 压测：超长多语言文本、极限数值、零值规则与 HUD 持续更新。
    /// 所有数据只存在内存中，关闭窗体和恢复设置后不留下副作用。
    /// </summary>
    public static class FairyMockStressSmokeTest
    {
        private const string DemoAsset = "Assets/Res/UI/FairyGUI/FairyDemoForm.json";
        private const string DialogAsset = "Assets/Res/UI/FairyGUI/Dialog.json";
        private const string HudAsset = "Assets/Res/UI/FairyGUI/FairyHudForm.json";
        private const string SettingsAsset = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";
        private const string ItemDetailAsset = "Assets/Res/UI/FairyGUI/FairyItemDetailForm.json";

        [AgentCallable("ET FairyGUI 运行时 Mock 压测：超长多语言文本、极限数值、空/零规则、HUD 冷却与波次推进。", 120)]
        public static async UniTask RunFairyMockStressTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI mock stress test requires PlayMode.");
            }

            await FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm demoForm = uiManager.GetUIForm(DemoAsset);
            if (demoForm?.Presenter is not FairyUIFormComponent demoComponent || demoComponent.IsDisposed ||
                demoComponent.Parent is not UIComponent owner || owner.IsDisposed)
            {
                throw new InvalidOperationException("ET FairyGUI demo is not owned by a live UIComponent.");
            }

            Check(FairyAchievementRules.GetRatio(null) == 0f, "空成就行比例应为 0。");
            Check(FairyAchievementRules.GetState(null) == FairyAchievementState.Locked, "空成就行状态应为未解锁。");

            await TestDialogWithLongMultilingualTextAsync(uiManager, owner);
            await TestSettingsWithExtremeValuesAsync(uiManager, owner);
            await TestItemDetailWithExtremeValuesAsync(uiManager, owner);
            await TestHudLongRunningAsync(uiManager, owner);
        }

        private static async UniTask TestDialogWithLongMultilingualTextAsync(FairyUIManager uiManager, UIComponent owner)
        {
            string longTitle = Repeat("超长标题 Extreme Title • 日本語 • العربية • ", 6);
            string longMessage = Repeat(
                "这是一段超长多语言正文，用于验证自动换行与按钮区域不会互相覆盖。\n" +
                "Long multilingual message for layout resilience: 0123456789 — αβγδε — こんにちは。\n", 8);
            string longButton = "确认并继续操作 Confirm & Continue 続行する";

            int confirmCount = 0;
            int cancelCount = 0;
            int otherCount = 0;
            DialogParams parameters = new DialogParams
            {
                Mode = 3,
                Title = longTitle,
                Message = longMessage,
                ConfirmText = longButton,
                CancelText = longButton,
                OtherText = longButton,
                UserData = "stress-payload",
                OnClickConfirm = _ => confirmCount++,
                OnClickCancel = _ => cancelCount++,
                OnClickOther = _ => otherCount++,
            };

            FairyUIForm form = await FairyDialogFlow.OpenAsync(owner, parameters);
            await UniTask.Yield(PlayerLoopTiming.Update);
            await UniTask.Yield(PlayerLoopTiming.Update);

            FairyDialogFormComponent component = RequirePresenter<FairyDialogFormComponent>(form);
            UIDialog view = RequireView<UIDialog>(component);
            Check(view.TitleText.text == longTitle, "超长多语言标题未完整写入。");
            Check(view.MessageText.text == longMessage, "超长多语言正文未完整写入。");
            Check(view.ConfirmButton.visible && view.CancelButton.visible && view.OtherButton.visible,
                "Mode=3 的三个操作按钮应全部可见。");
            Check(view.ConfirmButton.title == longButton && view.OtherButton.title == longButton,
                "超长按钮文案未完整写入。");

            int serialId = form.SerialId;
            view.OtherButton.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(otherCount == 1 && confirmCount == 0 && cancelCount == 0, "对话框其他按钮回调不正确。");
            Check(!uiManager.HasUIForm(serialId), "点击其他按钮后对话框未关闭。");
        }

        private static async UniTask TestSettingsWithExtremeValuesAsync(FairyUIManager uiManager, UIComponent owner)
        {
            FairySettingsModel model = FairySettingsModel.Shared;
            FairySettingsLanguage language = model.Language;
            int masterVolume = model.MasterVolume;
            int sfxVolume = model.SfxVolume;
            bool muted = model.Muted;
            FairySettingsQuality quality = model.Quality;
            bool vSync = model.VSync;
            int brightness = model.Brightness;
            bool autoSave = model.AutoSave;
            bool motionHints = model.MotionHints;
            bool firstRunGuide = model.FirstRunGuide;
            try
            {
                model.Language = FairySettingsLanguage.English;
                model.MasterVolume = -50;
                model.SfxVolume = 9999;
                model.Muted = true;
                model.Quality = FairySettingsQuality.High;
                model.VSync = false;
                model.Brightness = 500;
                model.AutoSave = false;
                model.MotionHints = false;
                model.FirstRunGuide = true;

                await FairySettingsFlow.OpenAsync(owner);
                await UniTask.Yield(PlayerLoopTiming.Update);
                await UniTask.Yield(PlayerLoopTiming.Update);

                FairyUIForm form = RequireForm(uiManager, SettingsAsset);
                FairySettingsFormComponent component = RequirePresenter<FairySettingsFormComponent>(form);
                UISettingsView view = RequireView<UISettingsView>(component);
                Check(view.MasterVolumeBar.value <= 0.01 && view.MasterVolumeBar.value >= -0.01,
                    "主音量滑块未将负值钳制到 0。");
                Check(view.SfxVolumeBar.value >= 99.99, "音效滑块未将超大值钳制到 100。");
                Check(view.BrightnessBar.value >= 99.99, "亮度滑块未将超大值钳制到 100。");
                Check(view.SummaryLanguage.text == "English", "英文设置摘要未正确渲染。");
                Check(view.SummaryQuality.text == "高", "高画质摘要未正确渲染。");
                Check(view.MuteToggle.selected && !view.VsyncToggle.selected && view.GuideToggle.selected,
                    "设置开关未按极限模型状态同步。");

                int before = component.ActionCount;
                view.LanguageEnButton.onClick.Call();
                await UniTask.Yield(PlayerLoopTiming.Update);
                Check(component.ActionCount == before + 1 && model.Language == FairySettingsLanguage.English,
                    "设置按钮交互后操作计数或语言未更新。");

                int serialId = form.SerialId;
                FairySettingsFlow.Close(component.OpenData);
                await UniTask.Yield(PlayerLoopTiming.Update);
                Check(!uiManager.HasUIForm(serialId), "设置窗体关闭后仍存在。");
            }
            finally
            {
                model.Language = language;
                model.MasterVolume = masterVolume;
                model.SfxVolume = sfxVolume;
                model.Muted = muted;
                model.Quality = quality;
                model.VSync = vSync;
                model.Brightness = brightness;
                model.AutoSave = autoSave;
                model.MotionHints = motionHints;
                model.FirstRunGuide = firstRunGuide;
            }
        }

        private static async UniTask TestItemDetailWithExtremeValuesAsync(FairyUIManager uiManager, UIComponent owner)
        {
            string longName = Repeat("极限物品 Extreme Item • テスト • ", 4);
            string longDescription = Repeat(
                "攻击力 +999999999，防御力 +999999999。A very long description with emoji 🎮 and punctuation: !@#$%^&*()。\n", 6);
            FairyInventoryItemData item = new FairyInventoryItemData(
                int.MaxValue,
                longName,
                FairyInventoryCategory.Consumable,
                int.MaxValue,
                longDescription);

            await FairyInventoryFlow.OpenDetailAsync(owner, item);
            await UniTask.Yield(PlayerLoopTiming.Update);
            await UniTask.Yield(PlayerLoopTiming.Update);

            FairyUIForm form = RequireForm(uiManager, ItemDetailAsset);
            FairyItemDetailFormComponent component = RequirePresenter<FairyItemDetailFormComponent>(form);
            Check(component.OpenData.Item.Id == int.MaxValue && component.OpenData.Item.Count == int.MaxValue,
                "详情窗未收到极限数值。");
            Check(component.OpenData.Item.Name == longName && component.OpenData.Item.Description == longDescription,
                "详情窗超长名称或描述未完整写入。");
            Check(component.View != null, "详情窗视图为空。");

            FairyInventoryFlow.CloseAllDetails(owner);
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(FairyInventoryFlow.OpenDetailCount == 0, "详情窗关闭后仍有残留实例。");
            Check(!uiManager.HasUIForm(form.SerialId), "详情窗关闭后仍存在。");
        }

        private static async UniTask TestHudLongRunningAsync(FairyUIManager uiManager, UIComponent owner)
        {
            await FairyHudFlow.OpenAsync(owner);
            await UniTask.Yield(PlayerLoopTiming.Update);
            FairyUIForm form = RequireForm(uiManager, HudAsset);
            FairyHudFormComponent component = RequirePresenter<FairyHudFormComponent>(form);
            UIHudView view = RequireView<UIHudView>(component);

            view.SkillSlot0.onClick.Call();
            view.SkillSlot1.onClick.Call();
            view.SkillSlot2.onClick.Call();
            view.SkillSlot3.onClick.Call();
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(component.Mp == 240, "连续释放四个技能后的法力值不正确。");
            Check(component.Cooldowns[0] > 0f && component.Cooldowns[3] > 0f, "技能冷却未开始计时。");

            await UniTask.Delay(1500, DelayType.Realtime);
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(!component.IsDisposed, "HUD 持续更新期间被意外销毁。");
            Check(component.DamageTicks >= 2, "HUD 在 1.5 秒内应至少结算两次伤害。");
            Check(component.Hp > 0 && component.Hp <= FairyHudRules.MaxHp, "HUD 生命值超出合法范围。");
            Check(component.Mp <= FairyHudRules.MaxMp, "HUD 法力值超出上限。");
            Check(component.Cooldowns[0] < FairyHudRules.SkillCooldownSeconds, "HUD 技能冷却未随帧时间推进。");

            int serialId = form.SerialId;
            owner.CloseFairyUIForm(serialId);
            await UniTask.Yield(PlayerLoopTiming.Update);
            Check(!uiManager.HasUIForm(serialId), "HUD 窗体关闭后仍存在。");
        }

        private static string Repeat(string value, int count)
        {
            char[] buffer = new char[value.Length * count];
            for (int i = 0; i < count; i++)
            {
                value.CopyTo(0, buffer, i * value.Length, value.Length);
            }

            return new string(buffer);
        }

        private static FairyUIForm RequireForm(FairyUIManager uiManager, string assetPath)
        {
            FairyUIForm form = uiManager.GetUIForm(assetPath);
            if (form == null)
            {
                throw new InvalidOperationException($"FairyGUI form '{assetPath}' was not open.");
            }

            return form;
        }

        private static TComponent RequirePresenter<TComponent>(FairyUIForm form) where TComponent : FairyUIFormComponent
        {
            if (form.Presenter is TComponent component && !component.IsDisposed)
            {
                return component;
            }

            throw new InvalidOperationException($"FairyGUI form '{form.Descriptor?.CsName}' is not a live {typeof(TComponent).Name}.");
        }

        private static TView RequireView<TView>(FairyUIFormComponent component) where TView : GComponent
        {
            if (component.View is TView view && view.displayObject != null)
            {
                return view;
            }

            throw new InvalidOperationException($"FairyGUI component view is not a live {typeof(TView).Name}.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("FairyGUI mock stress test failed: " + message);
            }
        }
    }
}
