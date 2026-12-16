using System;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using UnityEngine;

namespace ET.Client
{
    /// <summary>战斗 HUD：每帧由 Update 驱动的血条、技能冷却和战斗日志，状态在 FairyHudFormComponent。</summary>
    [EntitySystemOf(typeof(FairyHudFormComponent))]
    [FriendOf(typeof(FairyHudFormComponent))]
    [FriendOf(typeof(FairyUIFormComponent))]
    public static partial class FairyHudFormComponentSystem
    {
        [EntitySystem]
        private static void Destroy(this FairyHudFormComponent self)
        {
            UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
        }

        [EntitySystem]
        private static void FairyUIFormOnViewReady(this FairyHudFormComponent self)
        {
            UIHudView view = self.View as UIHudView;
            if (view == null)
            {
                Log.Error("FairyHudForm OnViewReady: view is not ready.");
                return;
            }

            EntityRef<FairyHudFormComponent> selfRef = self;
            self.ButtonClick = context => OnButtonClick(selfRef, context);
            self.Listen(view.SkillSlot0.onClick, self.ButtonClick);
            self.Listen(view.SkillSlot1.onClick, self.ButtonClick);
            self.Listen(view.SkillSlot2.onClick, self.ButtonClick);
            self.Listen(view.SkillSlot3.onClick, self.ButtonClick);
            self.Listen(view.StopButton.onClick, self.ButtonClick);

            ApplySkillLabel(view.SkillSlot0, "斩", "Q");
            ApplySkillLabel(view.SkillSlot1, "突", "W");
            ApplySkillLabel(view.SkillSlot2, "旋", "E");
            ApplySkillLabel(view.SkillSlot3, "终", "R");

            self.Hp = FairyHudRules.MaxHp;
            self.Mp = FairyHudRules.MaxMp;
            self.Exp = 320;
            self.Wave = 1;
            self.WaveTimer = 0f;
            self.DamageTimer = 0f;
            self.DamageTicks = 0;
            Array.Clear(self.Cooldowns, 0, self.Cooldowns.Length);
            Array.Clear(self.Logs, 0, self.Logs.Length);

            PushLog(self, view, "战斗开始，第 1 波来袭");
            RefreshBars(self, view);
            for (int i = 0; i < self.Cooldowns.Length; i++)
            {
                RefreshSkillSlot(self, view, i);
            }
        }

        [EntitySystem]
        private static void FairyUIFormOnOpen(this FairyHudFormComponent self)
        {
            self.OpenData = self.UserData as FairyHudOpenData;
            if (self.OpenData == null)
            {
                throw new InvalidOperationException("FairyGUI HUD requires FairyHudOpenData.");
            }
        }

        [EntitySystem]
        private static void FairyUIFormOnClose(this FairyHudFormComponent self)
        {
            self.ButtonClick = null;
            self.OpenData = null;
        }

        [EntitySystem]
        private static void FairyUIFormOnUpdate(this FairyHudFormComponent self, float elapseSeconds, float realElapseSeconds)
        {
            UIHudView view = self.View as UIHudView;
            if (view == null)
            {
                return;
            }

            self.DamageTimer += elapseSeconds;
            while (self.DamageTimer >= FairyHudRules.DamageInterval)
            {
                self.DamageTimer -= FairyHudRules.DamageInterval;
                TickDamage(self, view);
            }

            self.WaveTimer += elapseSeconds;
            if (self.WaveTimer >= FairyHudRules.WaveDuration)
            {
                self.WaveTimer -= FairyHudRules.WaveDuration;
                AdvanceWave(self, view);
            }

            bool cooldownChanged = false;
            for (int i = 0; i < self.Cooldowns.Length; i++)
            {
                if (self.Cooldowns[i] <= 0f)
                {
                    continue;
                }

                self.Cooldowns[i] = Mathf.Max(0f, self.Cooldowns[i] - elapseSeconds);
                RefreshSkillSlot(self, view, i);
                cooldownChanged = true;
            }

            RefreshBars(self, view);

            if (cooldownChanged)
            {
                RefreshSkillSlotTexts(self, view);
            }
        }

        private static void OnButtonClick(EntityRef<FairyHudFormComponent> selfRef, EventContext context)
        {
            FairyHudFormComponent self = selfRef;
            if (self == null || self.View is not UIHudView view)
            {
                return;
            }

            if (context.sender == view.StopButton)
            {
                FairyHudFlow.Close(self.OpenData);
            }
            else if (context.sender == view.SkillSlot0)
            {
                TriggerSkill(self, view, 0, "斩击");
            }
            else if (context.sender == view.SkillSlot1)
            {
                TriggerSkill(self, view, 1, "突刺");
            }
            else if (context.sender == view.SkillSlot2)
            {
                TriggerSkill(self, view, 2, "旋风");
            }
            else if (context.sender == view.SkillSlot3)
            {
                TriggerSkill(self, view, 3, "终结");
            }
        }

        private static void TickDamage(FairyHudFormComponent self, UIHudView view)
        {
            ++self.DamageTicks;

            int damage = UnityEngine.Random.Range(8, 31);
            self.Hp = Mathf.Max(0, self.Hp - damage);
            self.Mp = Mathf.Min(FairyHudRules.MaxMp, self.Mp + 12);
            self.Exp = Mathf.Min(FairyHudRules.MaxExp, self.Exp + 9);

            if (self.Hp <= 0)
            {
                self.Hp = FairyHudRules.MaxHp / 2;
                PushLog(self, view, "你被击倒，已重整旗鼓");
            }
            else if (self.DamageTicks % 5 == 0)
            {
                PushLog(self, view, $"受到 {damage} 点伤害");
            }

            if (self.Exp >= FairyHudRules.MaxExp)
            {
                self.Exp = 0;
                PushLog(self, view, "经验已满，等级提升");
            }
        }

        private static void AdvanceWave(FairyHudFormComponent self, UIHudView view)
        {
            ++self.Wave;
            if (self.Wave > FairyHudRules.WaveCount)
            {
                self.Wave = 1;
                PushLog(self, view, "全部波次结束，重新开始挑战");
            }
            else
            {
                PushLog(self, view, $"第 {self.Wave} 波敌人出现");
            }
        }

        private static void TriggerSkill(FairyHudFormComponent self, UIHudView view, int index, string name)
        {
            if (self.Cooldowns[index] > 0f)
            {
                return;
            }

            if (self.Mp < FairyHudRules.SkillManaCost)
            {
                PushLog(self, view, $"法力不足，无法释放 {name}");
                return;
            }

            self.Mp -= FairyHudRules.SkillManaCost;
            self.Cooldowns[index] = FairyHudRules.SkillCooldownSeconds;
            RefreshSkillSlot(self, view, index);
            RefreshSkillSlotTexts(self, view);
            RefreshBars(self, view);
            PushLog(self, view, $"释放 {name}，造成 {UnityEngine.Random.Range(120, 260)} 点伤害");
        }

        private static void RefreshBars(FairyHudFormComponent self, UIHudView view)
        {
            float hpRatio = Mathf.Clamp01(self.Hp / (float)FairyHudRules.MaxHp);
            float mpRatio = Mathf.Clamp01(self.Mp / (float)FairyHudRules.MaxMp);
            float expRatio = Mathf.Clamp01(self.Exp / (float)FairyHudRules.MaxExp);

            SetBar(view.HpBar, hpRatio, hpRatio <= 0.3f ? FairyHudPalette.LowHp : FairyHudPalette.NormalHp);
            view.HpText.text = $"{self.Hp} / {FairyHudRules.MaxHp}";

            SetBar(view.MpBar, mpRatio, FairyHudPalette.Mp);
            SetBar(view.ExpBar, expRatio, FairyHudPalette.Exp);
            SetBar(view.WaveBar, self.WaveTimer / FairyHudRules.WaveDuration, FairyHudPalette.Wave);

            view.WaveTitle.text = $"第 {self.Wave} 波 / 共 {FairyHudRules.WaveCount} 波";
        }

        private static void SetBar(UIProgressTrack bar, float ratio, Color color)
        {
            bar.value = Mathf.Clamp01(ratio) * 100f;
            if (bar.GetChild("bar") is GGraph fill)
            {
                fill.color = color;
            }
        }

        private static void RefreshSkillSlot(FairyHudFormComponent self, UIHudView view, int index)
        {
            UISkillSlot slot = GetSkillSlot(view, index);
            if (slot == null)
            {
                return;
            }

            float ratio = Mathf.Clamp01(self.Cooldowns[index] / FairyHudRules.SkillCooldownSeconds);
            int maskHeight = Mathf.RoundToInt(56f * ratio);
            slot.CooldownMask.height = maskHeight;
            slot.CooldownMask.y = 8 + (56 - maskHeight);
            slot.CooldownText.text = ratio > 0f ? self.Cooldowns[index].ToString("0.0") : string.Empty;
        }

        private static void RefreshSkillSlotTexts(FairyHudFormComponent self, UIHudView view)
        {
            for (int i = 0; i < self.Cooldowns.Length; i++)
            {
                UISkillSlot slot = GetSkillSlot(view, i);
                if (slot != null)
                {
                    slot.CooldownText.text = self.Cooldowns[i] > 0f ? self.Cooldowns[i].ToString("0.0") : string.Empty;
                }
            }
        }

        private static void ApplySkillLabel(UISkillSlot slot, string glyph, string hotkey)
        {
            slot.SkillGlyph.text = glyph;
            slot.HotkeyText.text = hotkey;
        }

        private static UISkillSlot GetSkillSlot(UIHudView view, int index)
        {
            return index switch
            {
                0 => view.SkillSlot0,
                1 => view.SkillSlot1,
                2 => view.SkillSlot2,
                3 => view.SkillSlot3,
                _ => null,
            };
        }

        private static void PushLog(FairyHudFormComponent self, UIHudView view, string message)
        {
            for (int i = self.Logs.Length - 1; i > 0; i--)
            {
                self.Logs[i] = self.Logs[i - 1];
            }

            self.Logs[0] = message;
            RefreshLog(self, view);
        }

        private static void RefreshLog(FairyHudFormComponent self, UIHudView view)
        {
            view.LogLine1.text = self.Logs[0] ?? string.Empty;
            view.LogLine1.color = FairyHudPalette.LogNew;
            view.LogLine2.text = self.Logs[1] ?? string.Empty;
            view.LogLine3.text = self.Logs[2] ?? string.Empty;
            view.LogLine4.text = self.Logs[3] ?? string.Empty;
            view.LogLine5.text = self.Logs[4] ?? string.Empty;
            view.LogLine2.color = FairyHudPalette.LogOld;
            view.LogLine3.color = FairyHudPalette.LogOld;
            view.LogLine4.color = FairyHudPalette.LogOld;
            view.LogLine5.color = FairyHudPalette.LogOld;
        }
    }
}
