using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Game.Hot
{
    /// <summary>
    /// 成就界面的打开/关闭流。界面单实例：已打开时只做 Refocus。
    /// </summary>
    public static class FairyAchievementFlow
    {
        private const string AchievementDescriptor = "Assets/Res/UI/FairyGUI/FairyAchievementForm.json";

        public static async UniTask OpenAsync(CancellationToken cancellationToken = default)
        {
            FairyUIForm existing = FairyUIManager.Instance.GetUIForm(AchievementDescriptor);
            if (existing != null)
            {
                FairyUIManager.Instance.Manager.RefocusUIForm(existing);
                return;
            }

            FairyAchievementOpenData openData = new FairyAchievementOpenData();
            FairyUIForm uiForm = await FairyUIFormService.OpenFairyUIFormAsync(
                UIFormId.FairyAchievementForm,
                openData,
                cancellationToken);
            openData.Attach(uiForm);
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyUIForm uiForm = openData?.UIForm;
            if (uiForm != null &&
                (FairyUIManager.Instance.Manager.HasUIForm(uiForm.SerialId) ||
                 FairyUIManager.Instance.Manager.IsLoadingUIForm(uiForm.SerialId)))
            {
                FairyUIManager.Instance.Manager.CloseUIForm(uiForm.SerialId);
            }
        }
    }
}
