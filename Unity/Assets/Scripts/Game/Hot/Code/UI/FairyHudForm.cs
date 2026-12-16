using System;
using FairyGUI;
using Game.FairyGUI.Package1;
using UnityGameFramework.Runtime;
using UnityEngine;

namespace Game.Hot
{
    /// <summary>
    /// 战斗 HUD Presenter：完全由 OnUpdate 每帧驱动的血条、技能冷却与战斗日志。
    /// 演示 GDK 窗体生命周期中的 Update 通道，不依赖任何真实战斗系统。
    /// </summary>
    [FairyUIPresenter(UIFormId.FairyHudForm)]
    public sealed class FairyHudForm : IFairyUIPresenter
    {
        private const int MaxHp = 1000;
        private const int MaxMp = 400;
        private const int MaxExp = 1000;
        private const int WaveCount = 5;
        private const float WaveDuration = 12f;
        private const float DamageInterval = 0.7f;
        private const float SkillCooldownSeconds = 3.5f;
        private const int SkillManaCost = 40;

        private static readonly Color s_LogNewColor = new Color32(0xF8, 0xFA, 0xFC, 0xFF);
        private static readonly Color s_LogOldColor = new Color32(0x94, 0xA3, 0xB8, 0xFF);
        private static readonly Color s_LowHpColor = new Color32(0xFB, 0x71, 0x85, 0xFF);
        private static readonly Color s_NormalHpColor = new Color32(0x34, 0xD3, 0x99, 0xFF);
        private static readonly Color s_MpColor = new Color32(0x22, 0xD3, 0xEE, 0xFF);
        private static readonly Color s_ExpColor = new Color32(0xFB, 0xBF, 0x24, 0xFF);
        private static readonly Color s_WaveColor = new Color32(0x22, 0xD3, 0xEE, 0xFF);

        private readonly float[] m_Cooldowns = new float[4];
        private readonly string[] m_Logs = new string[5];

        private UIHudView m_View;
        private FairyHudOpenData m_OpenData;
        private int m_Hp = MaxHp;
        private int m_Mp = MaxMp;
        private int m_Exp = 320;
        private int m_Wave = 1;
        private float m_WaveTimer;
        private float m_DamageTimer;
        private int m_DamageTicks;

        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int CoverCount { get; private set; }
        public int RevealCount { get; private set; }

        public void OnViewReady(FairyUIFormContext context)
        {
            m_View = context.View as UIHudView;
            if (m_View == null)
            {
                throw new InvalidOperationException(
                    $"FairyGUI HUD requires '{typeof(UIHudView).FullName}', found '{context?.View?.GetType().FullName}'.");
            }

            m_View.SkillSlot0.onClick.Add(OnSkill0Click);
            m_View.SkillSlot1.onClick.Add(OnSkill1Click);
            m_View.SkillSlot2.onClick.Add(OnSkill2Click);
            m_View.SkillSlot3.onClick.Add(OnSkill3Click);
            m_View.StopButton.onClick.Add(OnStopClick);

            ApplySkillLabel(m_View.SkillSlot0, "斩", "Q");
            ApplySkillLabel(m_View.SkillSlot1, "突", "W");
            ApplySkillLabel(m_View.SkillSlot2, "旋", "E");
            ApplySkillLabel(m_View.SkillSlot3, "终", "R");

            m_Hp = MaxHp;
            m_Mp = MaxMp;
            m_Exp = 320;
            m_Wave = 1;
            m_WaveTimer = 0f;
            m_DamageTimer = 0f;
            m_DamageTicks = 0;
            Array.Clear(m_Cooldowns, 0, m_Cooldowns.Length);
            Array.Clear(m_Logs, 0, m_Logs.Length);

            PushLog("战斗开始，第 1 波来袭");
            RefreshBars();
            for (int i = 0; i < m_Cooldowns.Length; i++)
            {
                RefreshSkillSlot(i);
            }
        }

        public void OnOpen(object userData)
        {
            m_OpenData = userData as FairyHudOpenData;
            Log.Info("FairyGUI combat HUD opened on the Pop layer.");
        }

        public void OnClose(bool isShutdown, object userData)
        {
            if (m_View != null)
            {
                m_View.SkillSlot0.onClick.Remove(OnSkill0Click);
                m_View.SkillSlot1.onClick.Remove(OnSkill1Click);
                m_View.SkillSlot2.onClick.Remove(OnSkill2Click);
                m_View.SkillSlot3.onClick.Remove(OnSkill3Click);
                m_View.StopButton.onClick.Remove(OnStopClick);
                m_View = null;
            }

            m_OpenData = null;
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
            if (m_View == null)
            {
                return;
            }

            m_DamageTimer += elapseSeconds;
            while (m_DamageTimer >= DamageInterval)
            {
                m_DamageTimer -= DamageInterval;
                TickDamage();
            }

            m_WaveTimer += elapseSeconds;
            if (m_WaveTimer >= WaveDuration)
            {
                m_WaveTimer -= WaveDuration;
                AdvanceWave();
            }

            bool cooldownChanged = false;
            for (int i = 0; i < m_Cooldowns.Length; i++)
            {
                if (m_Cooldowns[i] <= 0f)
                {
                    continue;
                }

                m_Cooldowns[i] = Mathf.Max(0f, m_Cooldowns[i] - elapseSeconds);
                RefreshSkillSlot(i);
                cooldownChanged = true;
            }

            RefreshBars();

            if (cooldownChanged)
            {
                RefreshSkillSlotTexts();
            }
        }

        private void OnSkill0Click()
        {
            TriggerSkill(0, "斩击");
        }

        private void OnSkill1Click()
        {
            TriggerSkill(1, "突刺");
        }

        private void OnSkill2Click()
        {
            TriggerSkill(2, "旋风");
        }

        private void OnSkill3Click()
        {
            TriggerSkill(3, "终结");
        }

        private void OnStopClick()
        {
            FairyHudFlow.Close(m_OpenData);
        }

        private void TickDamage()
        {
            ++m_DamageTicks;

            int damage = UnityEngine.Random.Range(8, 31);
            m_Hp = Mathf.Max(0, m_Hp - damage);
            m_Mp = Mathf.Min(MaxMp, m_Mp + 12);
            m_Exp = Mathf.Min(MaxExp, m_Exp + 9);

            if (m_Hp <= 0)
            {
                m_Hp = MaxHp / 2;
                PushLog("你被击倒，已重整旗鼓");
            }
            else if (m_DamageTicks % 5 == 0)
            {
                PushLog($"受到 {damage} 点伤害");
            }

            if (m_Exp >= MaxExp)
            {
                m_Exp = 0;
                PushLog("经验已满，等级提升");
            }
        }

        private void AdvanceWave()
        {
            ++m_Wave;
            if (m_Wave > WaveCount)
            {
                m_Wave = 1;
                PushLog("全部波次结束，重新开始挑战");
            }
            else
            {
                PushLog($"第 {m_Wave} 波敌人出现");
            }
        }

        private void TriggerSkill(int index, string name)
        {
            if (m_Cooldowns[index] > 0f)
            {
                return;
            }

            if (m_Mp < SkillManaCost)
            {
                PushLog($"法力不足，无法释放 {name}");
                return;
            }

            m_Mp -= SkillManaCost;
            m_Cooldowns[index] = SkillCooldownSeconds;
            RefreshSkillSlot(index);
            RefreshSkillSlotTexts();
            RefreshBars();
            PushLog($"释放 {name}，造成 {UnityEngine.Random.Range(120, 260)} 点伤害");
        }

        private void RefreshBars()
        {
            float hpRatio = Mathf.Clamp01(m_Hp / (float)MaxHp);
            float mpRatio = Mathf.Clamp01(m_Mp / (float)MaxMp);
            float expRatio = Mathf.Clamp01(m_Exp / (float)MaxExp);

            SetBar(m_View.HpBar, hpRatio, hpRatio <= 0.3f ? s_LowHpColor : s_NormalHpColor);
            m_View.HpText.text = $"{m_Hp} / {MaxHp}";

            SetBar(m_View.MpBar, mpRatio, s_MpColor);
            SetBar(m_View.ExpBar, expRatio, s_ExpColor);
            SetBar(m_View.WaveBar, m_WaveTimer / WaveDuration, s_WaveColor);

            m_View.WaveTitle.text = $"第 {m_Wave} 波 / 共 {WaveCount} 波";
        }

        private static void SetBar(UIProgressTrack bar, float ratio, Color color)
        {
            if (bar == null)
            {
                return;
            }

            bar.value = Mathf.Clamp01(ratio) * 100f;
            if (bar.GetChild("bar") is GGraph fill)
            {
                fill.color = color;
            }
        }

        private void RefreshSkillSlot(int index)
        {
            UISkillSlot slot = GetSkillSlot(index);
            if (slot == null)
            {
                return;
            }

            float ratio = Mathf.Clamp01(m_Cooldowns[index] / SkillCooldownSeconds);
            int maskHeight = Mathf.RoundToInt(56f * ratio);
            slot.CooldownMask.height = maskHeight;
            slot.CooldownMask.y = 8 + (56 - maskHeight);
            slot.CooldownText.text = ratio > 0f ? m_Cooldowns[index].ToString("0.0") : string.Empty;
        }

        private void RefreshSkillSlotTexts()
        {
            for (int i = 0; i < m_Cooldowns.Length; i++)
            {
                UISkillSlot slot = GetSkillSlot(i);
                if (slot != null)
                {
                    slot.CooldownText.text = m_Cooldowns[i] > 0f ? m_Cooldowns[i].ToString("0.0") : string.Empty;
                }
            }
        }

        private static void ApplySkillLabel(UISkillSlot slot, string glyph, string hotkey)
        {
            if (slot == null)
            {
                return;
            }

            slot.SkillGlyph.text = glyph;
            slot.HotkeyText.text = hotkey;
        }

        private UISkillSlot GetSkillSlot(int index)
        {
            return index switch
            {
                0 => m_View.SkillSlot0,
                1 => m_View.SkillSlot1,
                2 => m_View.SkillSlot2,
                3 => m_View.SkillSlot3,
                _ => null,
            };
        }

        private void PushLog(string message)
        {
            for (int i = m_Logs.Length - 1; i > 0; i--)
            {
                m_Logs[i] = m_Logs[i - 1];
            }

            m_Logs[0] = message;
            RefreshLog();
        }

        private void RefreshLog()
        {
            m_View.LogLine1.text = m_Logs[0] ?? string.Empty;
            m_View.LogLine1.color = s_LogNewColor;
            m_View.LogLine2.text = m_Logs[1] ?? string.Empty;
            m_View.LogLine3.text = m_Logs[2] ?? string.Empty;
            m_View.LogLine4.text = m_Logs[3] ?? string.Empty;
            m_View.LogLine5.text = m_Logs[4] ?? string.Empty;
            m_View.LogLine2.color = s_LogOldColor;
            m_View.LogLine3.color = s_LogOldColor;
            m_View.LogLine4.color = s_LogOldColor;
            m_View.LogLine5.color = s_LogOldColor;
        }
    }
}
