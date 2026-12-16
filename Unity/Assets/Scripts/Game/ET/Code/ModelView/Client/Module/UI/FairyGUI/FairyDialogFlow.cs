using System;
using Cysharp.Threading.Tasks;
using Game;

namespace ET.Client
{
    /// <summary>DialogForm 打开/关闭流，多实例，每次打开传入独立的 DialogParams。</summary>
    public static class FairyDialogFlow
    {
        public static async UniTask<FairyUIForm> OpenAsync(UIComponent owner, DialogParams dialogParams)
        {
            FairyFormFlow.ValidateOwner(owner);
            if (dialogParams == null)
            {
                throw new ArgumentNullException(nameof(dialogParams));
            }

            return await UIComponentFairyUIBridge.OpenAsync(owner, UGFUIFormId.DialogForm, dialogParams);
        }

        public static void Close(UIComponent owner, int serialId)
        {
            if (owner != null && serialId > 0)
            {
                UIComponentFairyUIBridge.CloseBySerialId(owner, serialId);
            }
        }
    }
}
