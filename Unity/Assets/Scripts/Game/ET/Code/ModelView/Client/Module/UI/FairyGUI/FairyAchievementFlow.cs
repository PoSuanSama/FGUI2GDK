using Cysharp.Threading.Tasks;

namespace ET.Client
{
    public static class FairyAchievementFlow
    {
        private const string Descriptor = "Assets/Res/UI/FairyGUI/FairyAchievementForm.json";

        public static UniTask OpenAsync(UIComponent owner)
        {
            return FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                Descriptor,
                UGFUIFormId.FairyAchievementForm,
                new FairyAchievementOpenData(owner));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
