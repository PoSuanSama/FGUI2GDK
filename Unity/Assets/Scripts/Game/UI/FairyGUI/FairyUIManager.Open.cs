using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using FairyGUI;
using GameFramework;
using GameFramework.ObjectPool;
using GameFramework.Resource;
using GameFramework.UI;
using UnityEngine;
using UnityGameFramework.Extension;
using UnityGameFramework.Runtime;

namespace Game
{
    public sealed partial class FairyUIManager
    {
        internal async UniTask<FairyUIForm> OpenFairyUIFormAsync(
            int uiId,
            object userData,
            CancellationToken ownerToken,
            Func<FairyUIFormDescriptor, IFairyUIPresenter> presenterFactory,
            IProgress<FairyUIOpenProgress> progress = null)
        {
            IUIManager uiManager = GetRequiredUIManager();
            CancellationTokenSource lifecycleCancellation = m_LifecycleCancellation;
            if (lifecycleCancellation == null)
            {
                throw new FairyUIException(
                    FairyUIError.ManagerNotInitialized,
                    "FairyUIManager has no active lifecycle token.");
            }

            long lifecycleGeneration = Interlocked.Read(ref m_LifecycleGeneration);
            CancellationTokenSource linkedCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(lifecycleCancellation.Token);
            CancellationToken openToken = linkedCancellation.Token;
            CancellationTokenRegistration ownerCancellationRegistration = default;
            int ownerCancellationActive = 1;

            void CancelOpen()
            {
                if (Volatile.Read(ref ownerCancellationActive) == 0)
                {
                    return;
                }

                try
                {
                    linkedCancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            void RequestOpenCancellation()
            {
                if (PlayerLoopHelper.IsMainThread)
                {
                    CancelOpen();
                    return;
                }

                PlayerLoopHelper.AddContinuation(PlayerLoopTiming.Update, CancelOpen);
            }

            FairyPackageLease packageLease = null;
            GComponent pendingView = null;
            FairyUIFormPendingState pendingState = null;
            int serialId = 0;
            bool adopted = false;
            long operationId = Interlocked.Increment(ref m_NextOperationId);

            // 进度只增不减：GF 的资源回调与各阶段上报共用同一条单调序列。
            float lastReportedProgress = 0f;
            void Report(FairyUIOpenStage stage, float value, string packageName = null)
            {
                if (progress == null || value <= lastReportedProgress)
                {
                    return;
                }

                lastReportedProgress = value;
                progress.Report(new FairyUIOpenProgress(stage, value, packageName));
            }

            try
            {
                if (ownerToken.CanBeCanceled)
                {
                    ownerCancellationRegistration = ownerToken.Register(RequestOpenCancellation);
                }

                ThrowIfOpenInvalidated(lifecycleGeneration, uiManager, openToken);
                FairyUIFormConfig uiForm = ResolveUIForm(uiId);

                Report(FairyUIOpenStage.Descriptor, 0.05f);

                string descriptorAssetName = FairyUIFormAssets.GetDescriptorAssetName(uiForm.AssetName);
                if (!uiForm.AllowMultiInstance &&
                    (uiManager.IsLoadingUIForm(descriptorAssetName) || uiManager.HasUIForm(descriptorAssetName)))
                {
                    throw new FairyUIException(
                        FairyUIError.FormAlreadyOpen,
                        $"FairyGUI UI form '{descriptorAssetName}' is loading or already open.");
                }

                ResourceComponent descriptorResource = GameEntry.Resource;
                if (descriptorResource == null)
                {
                    throw new FairyUIException(
                        FairyUIError.ResourceLoadFailed,
                        "FairyGUI resource component is unavailable.");
                }

                TextAsset descriptorAsset = await FairyUIFormAssets.LoadDescriptorTextAsync(
                    descriptorAssetName,
                    descriptorResource,
                    openToken);
                Report(FairyUIOpenStage.Descriptor, 0.1f);

                // descriptor 解析后原始 TextAsset 立即释放回池:GF OpenUIForm 稍后会对同一
                // descriptorAssetName 再发起一次加载(作为窗体资产 token)。这里用无类型加载,
                // 与 GF UIManager 的加载共享同一对象池键 (assetName, null)——Editor Resource
                // Mode 不经过 Asset Pool 而不暴露差异;AssetBundle 模式若用有类型加载
                // (assetName, typeof(TextAsset)) 会与 GF 的键分裂,同一个 Unity 对象被 Register
                // 两次并抛同 key ArgumentException。解析后释放让 GF 的后续加载直接 Spawn 复用。
                FairyUIFormDescriptor descriptor;
                try
                {
                    descriptor = FairyUIFormDescriptor.Parse(descriptorAsset.text);
                }
                finally
                {
                    FairyUIFormAssets.UnloadAsset(descriptorResource, descriptorAsset);
                }

                FairyUIFormAssets.ValidateDescriptor(descriptor, uiId, uiForm);

                Action<FairyUIFormDescriptor> preparePackage = FairyUIPackageRegistry.PreparePackage;
                if (preparePackage == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PresenterMissing,
                        "FairyGUI package binding must be registered before opening a form.");
                }

                if (presenterFactory == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PresenterMissing,
                        "FairyGUI requires a presenter factory.");
                }

                packageLease = await FairyPackageManager.AcquireAsync(descriptor.PackageName, openToken);
                Report(FairyUIOpenStage.Package, 0.55f, descriptor.PackageName);
                FairyPackageManager.ValidateDescriptorIdentity(descriptor);
                await FairyLocalization.ApplyAsync(descriptor.PackageName, openToken);
                Report(FairyUIOpenStage.Localization, 0.6f, descriptor.PackageName);
                preparePackage(descriptor);
                pendingView = UIPackage.CreateObject(
                    descriptor.PackageName,
                    descriptor.ComponentName) as GComponent;
                if (pendingView == null)
                {
                    throw new FairyUIException(
                        FairyUIError.FormOpenFailed,
                        $"Unable to create FairyGUI component '{descriptor.PackageName}/{descriptor.ComponentName}'.");
                }

                if (!string.Equals(pendingView.GetType().FullName, descriptor.BindingType, StringComparison.Ordinal))
                {
                    throw new FairyUIException(
                        FairyUIError.BindingTypeMismatch,
                        Utility.Text.Format(
                            "FairyGUI binding type mismatch for UI '{0}': expected '{1}', found '{2}'.",
                            uiId,
                            descriptor.BindingType,
                            pendingView.GetType().FullName));
                }

                // 每次打开创建独立的 ET Component Presenter，关闭或打开失败时随所有者释放。
                IFairyUIPresenter presenter = presenterFactory(descriptor);
                if (presenter == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PresenterMissing,
                        $"FairyGUI presenter factory returned null for UI '{descriptor.CsName}'.");
                }

                FairyUIFormContext context = new FairyUIFormContext
                {
                    View = pendingView,
                    UIId = uiId,
                    OperationId = operationId,
                };
                string descriptorKey = Path.GetFileNameWithoutExtension(descriptorAssetName);
                pendingState = new FairyUIFormPendingState(
                    operationId,
                    descriptorKey,
                    descriptor,
                    packageLease,
                    pendingView,
                    presenter,
                    context,
                    userData);
                packageLease = null;
                pendingView = null;

                presenter.OnViewReady(pendingState.Context);
#if UNITY_EDITOR
                if (AfterViewReadyForTesting != null)
                {
                    Action<IFairyUIPresenter> afterViewReady = AfterViewReadyForTesting;
                    AfterViewReadyForTesting = null;
                    afterViewReady(presenter);
                }
#endif
                Report(FairyUIOpenStage.View, 0.7f, descriptor.PackageName);
                await FairyPackageManager.WaitForPendingAssetsAsync(pendingState.PackageLease, openToken);

                if (!uiManager.HasUIGroup(uiForm.UIGroupName))
                {
                    throw new FairyUIException(
                        FairyUIError.UIGroupMissing,
                        $"FairyGUI UI group '{uiForm.UIGroupName}' is not registered.");
                }

                ThrowIfOpenInvalidated(lifecycleGeneration, uiManager, openToken);

                // userData 承载请求对象,GF 会把它原样传给 OnInit、OnOpen 和结果事件,
                // 因此同步与异步打开共用一条完成路径,不需要 serialId 关联表或轮询。
                FairyOpenRequest request = new FairyOpenRequest(pendingState)
                {
                    Progress = progress,
                };
                serialId = uiManager.OpenUIForm(
                    descriptorAssetName,
                    uiForm.UIGroupName,
                    Constant.AssetPriority.UIFormAsset,
                    uiForm.PauseCoveredUIForm,
                    request);

                FairyUIForm openedForm = await request.Completion.Task.AttachCancellation(openToken);
                ThrowIfOpenInvalidated(lifecycleGeneration, uiManager, openToken);

                try
                {
                    openedForm.AttachOwnerCancellation(
                        ownerToken,
                        ownedSerialId => RequestCloseOwnedUIForm(
                            uiManager,
                            lifecycleGeneration,
                            ownedSerialId));
                }
                catch
                {
                    CloseOwnedUIForm(uiManager, lifecycleGeneration, openedForm.SerialId);
                    throw;
                }

                pendingState = null;
                adopted = true;
                Report(FairyUIOpenStage.Completed, 1f, descriptor.PackageName);
                return openedForm;
            }
            finally
            {
                try
                {
                    if (!adopted)
                    {
                        if (serialId > 0 &&
                            (uiManager.HasUIForm(serialId) || uiManager.IsLoadingUIForm(serialId)))
                        {
                            // GF 已接管 serialId:关闭会走 FairyUIForm.Release,
                            // 未被采纳的 state 由下面的幂等释放兜底。
                            try
                            {
                                uiManager.CloseUIForm(serialId);
                            }
                            catch (Exception exception)
                            {
                                Log.Error(
                                    "Failed to close FairyGUI operation '{0}' (serial {1}) during rollback: {2}",
                                    operationId,
                                    serialId,
                                    exception);
                            }
                        }

                        if (pendingState != null)
                        {
                            ReleasePendingState(pendingState);
                        }
                    }

                    pendingView?.Dispose();
                    packageLease?.Dispose();
                }
                finally
                {
                    Interlocked.Exchange(ref ownerCancellationActive, 0);
                    ownerCancellationRegistration.Dispose();
                    linkedCancellation.Dispose();
                }
            }
        }

        /// <summary>
        /// 在进入 GF 打开与等待结果两个边界校验上下文仍然有效。
        /// 中间 await 的取消由 linked token 负责，不需要逐行检查。
        /// </summary>
        private void ThrowIfOpenInvalidated(
            long lifecycleGeneration,
            IUIManager uiManager,
            CancellationToken openToken)
        {
            openToken.ThrowIfCancellationRequested();
            if (!m_Initialized ||
                lifecycleGeneration != Interlocked.Read(ref m_LifecycleGeneration) ||
                !ReferenceEquals(m_UIManager, uiManager))
            {
                throw new OperationCanceledException(
                    "FairyGUI manager lifecycle changed while opening a form.",
                    openToken);
            }
        }

        private static void ReleasePendingState(FairyUIFormPendingState pendingState)
        {
            if (pendingState == null || !pendingState.TryBeginRelease())
            {
                return;
            }

            TryRelease(
                () => pendingState.Context?.CancelLifetime(),
                pendingState.DescriptorKey,
                "context lifetime");
            TryRelease(
                () => pendingState.Presenter?.OnClose(false, pendingState.UserData),
                pendingState.DescriptorKey,
                "presenter");
            TryRelease(
                () => pendingState.Context?.Clear(),
                pendingState.DescriptorKey,
                "context");
            TryRelease(
                () => pendingState.View?.Dispose(),
                pendingState.DescriptorKey,
                "view");
            TryRelease(
                () => pendingState.PackageLease?.Dispose(),
                pendingState.DescriptorKey,
                "package lease");
        }

        private static void TryRelease(Action release, string descriptorKey, string resourceKind)
        {
            try
            {
                release();
            }
            catch (Exception exception)
            {
                Log.Error(
                    "Failed to release FairyGUI pending {0} for '{1}': {2}",
                    resourceKind,
                    descriptorKey,
                    exception);
            }
        }


        private void OnOpenUIFormSuccess(object sender, OpenUIFormSuccessEventArgs args)
        {
            if (args.UserData is FairyOpenRequest request)
            {
                if (args.UIForm is FairyUIForm form)
                {
                    request.Completion.TrySetResult(form);
                }
                else
                {
                    request.Completion.TrySetException(new FairyUIException(
                        FairyUIError.FormOpenFailed,
                        Utility.Text.Format(
                            "FairyGUI open request for '{0}' completed with unexpected form type '{1}'.",
                            args.UIForm?.UIFormAssetName ?? "unknown",
                            args.UIForm?.GetType().FullName ?? "null")));
                }
            }

        }

        private void OnOpenUIFormFailure(object sender, OpenUIFormFailureEventArgs args)
        {
            if (args.UserData is FairyOpenRequest request)
            {
                request.Completion.TrySetException(new FairyUIException(
                    FairyUIError.FormOpenFailed,
                    Utility.Text.Format(
                        "FairyGUI UI form '{0}' (operation {1}) failed to open: {2}",
                        args.UIFormAssetName,
                        request.State.OperationId,
                        args.ErrorMessage)));
            }

        }

        private static FairyUIFormConfig ResolveUIForm(int uiId)
        {
            FairyUIFormConfig config = FairyUIFormConfigRegistry.GetOrDefault(uiId);
            if (config == null)
            {
                throw new FairyUIException(
                    FairyUIError.UIFormNotConfigured,
                    $"FairyGUI UI ID '{uiId}' is not declared in ui_config.json.");
            }
            return config;
        }

        private void OnOpenUIFormUpdate(object sender, OpenUIFormUpdateEventArgs args)
        {
            if (args.UserData is FairyOpenRequest request)
            {
                request.ReportProgress(
                    FairyUIOpenStage.Asset,
                    0.7f + (0.3f * Mathf.Clamp01(args.Progress)));
            }
        }

        private void RequestCloseOwnedUIForm(
            IUIManager ownerUIManager,
            long ownerGeneration,
            int serialId)
        {
            if (PlayerLoopHelper.IsMainThread)
            {
                CloseOwnedUIForm(ownerUIManager, ownerGeneration, serialId);
                return;
            }

            PlayerLoopHelper.AddContinuation(
                PlayerLoopTiming.Update,
                () => CloseOwnedUIForm(ownerUIManager, ownerGeneration, serialId));
        }

        private void CloseOwnedUIForm(
            IUIManager ownerUIManager,
            long ownerGeneration,
            int serialId)
        {
            if (!m_Initialized ||
                ownerGeneration != Interlocked.Read(ref m_LifecycleGeneration) ||
                !ReferenceEquals(m_UIManager, ownerUIManager) ||
                ownerUIManager == null ||
                (!ownerUIManager.HasUIForm(serialId) && !ownerUIManager.IsLoadingUIForm(serialId)))
            {
                return;
            }

            ownerUIManager.CloseUIForm(serialId);
        }


    }
}
