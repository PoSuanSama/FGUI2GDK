using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Game;

namespace ET.Client
{
    public static class FairyInventoryFlow
    {
        [global::ET.StaticField]
        private static readonly Dictionary<int, FairyUIForm> s_DetailForms = new Dictionary<int, FairyUIForm>();
        [global::ET.StaticField]
        private static int s_NextDetailToken;

        [global::ET.StaticField]
        public static Action<int> DetailCountChanged;

        public static int OpenDetailCount => s_DetailForms.Count;

        public static IReadOnlyCollection<FairyUIForm> OpenDetailForms => s_DetailForms.Values;

        public static async UniTask OpenInventoryAsync(UIComponent owner)
        {
            FairyFormFlow.ValidateOwner(owner);
            await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairyInventoryForm,
                new FairyInventoryOpenData(owner));
        }

        public static async UniTask OpenDetailAsync(UIComponent owner, FairyInventoryItemData item)
        {
            FairyFormFlow.ValidateOwner(owner);
            int token = ++s_NextDetailToken;
            FairyItemDetailOpenData openData = new FairyItemDetailOpenData(owner, item, token);
            FairyUIForm uiForm = await UIComponentFairyUIBridge.OpenAsync(
                owner,
                UGFUIFormId.FairyItemDetailForm,
                openData);
            openData.Attach(uiForm);

            if (!FairyUIManager.Instance.HasUIForm(uiForm.SerialId))
            {
                return;
            }

            s_DetailForms.Add(token, uiForm);
            DetailCountChanged?.Invoke(s_DetailForms.Count);
        }

        public static async UniTask OpenOverlayAsync(UIComponent owner)
        {
            FairyFormFlow.ValidateOwner(owner);
            await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairyInventoryOverlayForm,
                new FairyInventoryOverlayOpenData(owner));
        }

        /// <summary>沿用统一关闭入口：只关闭该打开数据对应的窗体实例。</summary>
        public static void Close(FairyFormInstanceData openData)
        {
            FairyFormFlow.Close(openData);
        }

        public static void Refocus(FairyItemDetailOpenData openData)
        {
            FairyUIForm uiForm = openData?.UIForm;
            UIComponent owner = openData?.Owner;
            if (uiForm != null && owner != null)
            {
                UIComponentFairyUIBridge.RefocusBySerialId(owner, uiForm.SerialId, openData);
            }
        }

        public static void NotifyDetailClosed(FairyItemDetailOpenData openData)
        {
            if (openData == null || !openData.TryMarkClosed())
            {
                return;
            }

            s_DetailForms.Remove(openData.Token);
            DetailCountChanged?.Invoke(s_DetailForms.Count);
        }

        public static void CloseAllDetails(UIComponent owner)
        {
            if (owner == null || s_DetailForms.Count == 0)
            {
                return;
            }

            List<FairyUIForm> forms = new List<FairyUIForm>(s_DetailForms.Values);
            foreach (FairyUIForm uiForm in forms)
            {
                if (uiForm != null)
                {
                    UIComponentFairyUIBridge.CloseBySerialId(owner, uiForm.SerialId);
                }
            }
        }
    }
}
