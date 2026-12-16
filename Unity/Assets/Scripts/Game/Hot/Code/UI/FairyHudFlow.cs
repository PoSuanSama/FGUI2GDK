using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Game.Hot
{
    /// <summary>
    /// 战斗 HUD 的打开/关闭流。HUD 是 fullScreen 覆盖窗体，不暂停下层界面。
    /// </summary>
    public static class FairyHudFlow
    {
        private const string HudDescriptor = "Assets/Res/UI/FairyGUI/FairyHudForm.json";

        public static async UniTask OpenAsync(CancellationToken cancellationToken = default)
        {
            FairyUIForm existing = FairyUIManager.Instance.GetUIForm(HudDescriptor);
            if (existing != null)
            {
                FairyUIManager.Instance.Manager.RefocusUIForm(existing);
                return;
            }

            FairyHudOpenData openData = new FairyHudOpenData();
            FairyUIForm uiForm = await FairyUIFormService.OpenFairyUIFormAsync(
                UIFormId.FairyHudForm,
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

    public sealed class FairyHudOpenData : FairyFormInstanceData
    {
    }
}
