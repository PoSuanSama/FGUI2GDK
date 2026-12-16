using FairyGUI;

namespace ET.Client
{
    public static class FairyHudRules
    {
        public const int MaxHp = 1000;
        public const int MaxMp = 400;
        public const int MaxExp = 1000;
        public const int WaveCount = 5;
        public const float WaveDuration = 12f;
        public const float DamageInterval = 0.7f;
        public const float SkillCooldownSeconds = 3.5f;
        public const int SkillManaCost = 40;
    }

    [ChildOf(typeof(UIComponent))]
    public class FairyHudFormComponent : FairyUIFormComponent,
        IAwake,
        IFairyUIFormOnViewReady,
        IFairyUIFormOnOpen,
        IFairyUIFormOnClose,
        IFairyUIFormOnUpdate
    {
        public FairyHudOpenData OpenData;
        public readonly float[] Cooldowns = new float[4];
        public readonly string[] Logs = new string[5];
        public int Hp = FairyHudRules.MaxHp;
        public int Mp = FairyHudRules.MaxMp;
        public int Exp = 320;
        public int Wave = 1;
        public float WaveTimer;
        public float DamageTimer;
        public int DamageTicks;
        public EventCallback1 ButtonClick;
    }
}
