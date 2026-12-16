using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Game
{
    /// <summary>
    /// ET 打开链到 <see cref="FairyUIManager"/> 的桥接门面。
    /// 每次打开都携带 Component Presenter 工厂，不再支持无主的类 Presenter。
    /// </summary>
    public static class FairyUIFormService
    {
        /// <summary>
        /// 为一次打开创建独立的 Presenter。实例在打开失败时由 <see cref="FairyUIManager"/>
        /// 的 pending state 回滚，成功后由 <see cref="FairyUIForm"/> 接管并释放。
        /// </summary>
        public static UniTask<FairyUIForm> OpenFairyUIFormAsync(
            int uiId,
            object userData,
            Func<FairyUIFormDescriptor, IFairyUIPresenter> presenterFactory,
            CancellationToken ownerToken = default)
        {
            return FairyUIManager.Instance.OpenFairyUIFormAsync(
                uiId,
                userData,
                ownerToken,
                presenterFactory,
                null);
        }
    }
}
