using System;
using Cysharp.Threading.Tasks;
using Game;

namespace ET.Client
{
    /// <summary>
    /// ET 侧单实例界面的通用打开/关闭流：已打开时只把现有窗体重新聚焦。
    /// </summary>
    public static class FairyFormFlow
    {
        public static async UniTask OpenSingleInstanceAsync(
            UIComponent owner,
            string descriptorName,
            int uiId,
            FairyFormInstanceData openData)
        {
            ValidateOwner(owner);
            if (openData == null)
            {
                throw new ArgumentNullException(nameof(openData));
            }

            FairyUIForm existing = FairyUIManager.Instance.GetUIForm(descriptorName);
            if (existing != null)
            {
                if (!UIComponentFairyUIBridge.RefocusBySerialId(owner, existing.SerialId))
                {
                    throw new InvalidOperationException(
                        $"FairyGUI form '{descriptorName}' is open but is not owned by this ET UIComponent.");
                }

                return;
            }

            FairyUIForm uiForm = await UIComponentFairyUIBridge.OpenAsync(owner, uiId, openData);
            openData.Attach(uiForm);
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyUIForm uiForm = openData?.UIForm;
            UIComponent owner = openData?.Owner;
            if (uiForm != null && owner != null)
            {
                UIComponentFairyUIBridge.CloseBySerialId(owner, uiForm.SerialId);
            }
        }

        public static void ValidateOwner(UIComponent owner)
        {
            if (owner == null || owner.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(UIComponent));
            }
        }
    }
}
