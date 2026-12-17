using Cysharp.Threading.Tasks;

namespace ET.Client
{
    public static class FairySettingsFlow
    {
        public static async UniTask OpenAsync(UIComponent owner)
        {
            FairyFormFlow.ValidateOwner(owner);
            await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairySettingsForm,
                new FairySettingsOpenData(owner, FairySettingsModel.Shared));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
