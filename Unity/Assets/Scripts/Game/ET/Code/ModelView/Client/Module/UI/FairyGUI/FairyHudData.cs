using UnityEngine;

namespace ET.Client
{
    public static class FairyHudPalette
    {
        [StaticField]
        public static readonly Color LogNew = new Color32(0xF8, 0xFA, 0xFC, 0xFF);
        [StaticField]
        public static readonly Color LogOld = new Color32(0x94, 0xA3, 0xB8, 0xFF);
        [StaticField]
        public static readonly Color LowHp = new Color32(0xFB, 0x71, 0x85, 0xFF);
        [StaticField]
        public static readonly Color NormalHp = new Color32(0x34, 0xD3, 0x99, 0xFF);
        [StaticField]
        public static readonly Color Mp = new Color32(0x22, 0xD3, 0xEE, 0xFF);
        [StaticField]
        public static readonly Color Exp = new Color32(0xFB, 0xBF, 0x24, 0xFF);
        [StaticField]
        public static readonly Color Wave = new Color32(0x22, 0xD3, 0xEE, 0xFF);
    }

    [EnableClass]
    public sealed class FairyHudOpenData : FairyFormInstanceData
    {
        public FairyHudOpenData(UIComponent owner) : base(owner)
        {
        }
    }
}
