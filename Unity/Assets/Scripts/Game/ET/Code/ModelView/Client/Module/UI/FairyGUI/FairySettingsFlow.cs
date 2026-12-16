using Cysharp.Threading.Tasks;

namespace ET.Client
{
    public static class FairySettingsFlow
    {
        private const string Descriptor = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";

        public static UniTask OpenAsync(UIComponent owner)
        {
            return FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                Descriptor,
                UGFUIFormId.FairySettingsForm,
                new FairySettingsOpenData(owner, FairySettingsModel.Shared));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
