using Cysharp.Threading.Tasks;

namespace ET.Client
{
    /// <summary>战斗 HUD 的打开/关闭流，单实例，不暂停下层界面。</summary>
    public static class FairyHudFlow
    {
        public static async UniTask OpenAsync(UIComponent owner)
        {
            FairyFormFlow.ValidateOwner(owner);
            await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairyHudForm,
                new FairyHudOpenData(owner));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
