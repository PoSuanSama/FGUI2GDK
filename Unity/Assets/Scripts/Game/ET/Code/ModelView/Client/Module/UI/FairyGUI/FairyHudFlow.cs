using Cysharp.Threading.Tasks;

namespace ET.Client
{
    /// <summary>战斗 HUD 的打开/关闭流，单实例，不暂停下层界面。</summary>
    public static class FairyHudFlow
    {
        private const string Descriptor = "Assets/Res/UI/FairyGUI/FairyHudForm.json";

        public static UniTask OpenAsync(UIComponent owner)
        {
            return FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                Descriptor,
                UGFUIFormId.FairyHudForm,
                new FairyHudOpenData(owner));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
