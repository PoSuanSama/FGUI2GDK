using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Game.Hot
{
    /// <summary>
    /// 设置界面的打开/关闭流。界面单实例：已打开时只做 Refocus。
    /// </summary>
    public static class FairySettingsFlow
    {
        private const string SettingsDescriptor = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";

        public static async UniTask OpenAsync(CancellationToken cancellationToken = default)
        {
            FairyUIForm existing = FairyUIManager.Instance.GetUIForm(SettingsDescriptor);
            if (existing != null)
            {
                FairyUIManager.Instance.Manager.RefocusUIForm(existing);
                return;
            }

            FairySettingsOpenData openData = new FairySettingsOpenData(FairySettingsModel.Shared);
            FairyUIForm uiForm = await FairyUIFormService.OpenFairyUIFormAsync(
                UIFormId.FairySettingsForm,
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
