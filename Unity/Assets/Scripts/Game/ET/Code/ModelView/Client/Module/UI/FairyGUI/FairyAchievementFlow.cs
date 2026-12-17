using Cysharp.Threading.Tasks;

namespace ET.Client
{
    public static class FairyAchievementFlow
    {
        public static async UniTask OpenAsync(UIComponent owner)
        {
            FairyFormFlow.ValidateOwner(owner);
            await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairyAchievementForm,
                new FairyAchievementOpenData(owner));
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }
    }
}
