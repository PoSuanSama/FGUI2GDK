using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using FairyGUI;
using GameFramework;
using UnityEngine;
using UnityGameFramework.Extension;
using UnityGameFramework.Runtime;

namespace Game
{
    public sealed partial class FairyUIManager
    {
        public async UniTask<FairyUIForm> OpenFairyUIFormAsync(
            int uiId,
            object userData,
            CancellationToken ownerToken,
            Func<FairyUIFormDescriptor, IFairyUIPresenter> presenterFactory,
            IProgress<FairyUIOpenProgress> progress = null)
        {
            EnsureInitialized();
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
            IFairyUIPresenter pendingPresenter = null;
            FairyUIFormContext pendingContext = null;
            FairyUIForm form = null;
            string descriptorKey = null;
            bool committed = false;
            long operationId = Interlocked.Increment(ref m_NextOperationId);

            // 进度只增不减：各异步阶段共用同一条单调序列。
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

                ThrowIfOpenInvalidated(lifecycleGeneration, openToken);
                FairyUIFormConfig uiForm = ResolveUIForm(uiId);

                Report(FairyUIOpenStage.Descriptor, 0.05f);

                string descriptorAssetName = FairyUIFormAssets.GetDescriptorAssetName(uiForm.AssetName);
                descriptorKey = Path.GetFileNameWithoutExtension(descriptorAssetName);
                if (!uiForm.AllowMultiInstance &&
                    (IsLoadingUIForm(descriptorAssetName) || HasUIForm(descriptorAssetName)))
                {
                    throw new FairyUIException(
                        FairyUIError.FormAlreadyOpen,
                        $"FairyGUI UI form '{descriptorAssetName}' is loading or already open.");
                }

                m_PendingOpenAssets.Add(operationId, descriptorAssetName);

#if UNITY_EDITOR
                Func<string, CancellationToken, UniTask> beforeDescriptorLoad =
                    BeforeDescriptorLoadForTesting;
                if (beforeDescriptorLoad != null)
                {
                    await beforeDescriptorLoad(descriptorAssetName, openToken);
                    ThrowIfOpenInvalidated(lifecycleGeneration, openToken);
                }
#endif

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
                pendingPresenter = presenterFactory(descriptor);
                if (pendingPresenter == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PresenterMissing,
                        $"FairyGUI presenter factory returned null for UI '{descriptor.CsName}'.");
                }

                pendingContext = new FairyUIFormContext
                {
                    View = pendingView,
                    UIId = uiId,
                    OperationId = operationId,
                };

#if UNITY_EDITOR
                Action<IFairyUIPresenter> afterViewReady = AfterViewReadyForTesting;
                AfterViewReadyForTesting = null;
#endif
                pendingPresenter.OnViewReady(pendingContext);
#if UNITY_EDITOR
                afterViewReady?.Invoke(pendingPresenter);
#endif
                Report(FairyUIOpenStage.View, 0.7f, descriptor.PackageName);
                await FairyPackageManager.WaitForPendingAssetsAsync(packageLease, openToken);

                if (!HasUIGroup(uiForm.UIGroupName))
                {
                    throw new FairyUIException(
                        FairyUIError.UIGroupMissing,
                        $"FairyGUI UI group '{uiForm.UIGroupName}' is not registered.");
                }

                ThrowIfOpenInvalidated(lifecycleGeneration, openToken);

                int serialId = ++m_NextSerialId;
                FairyUIGroup group = m_Groups[uiForm.UIGroupName];
                form = new FairyUIForm(
                    serialId,
                    descriptorAssetName,
                    group,
                    descriptor,
                    pendingView,
                    pendingPresenter,
                    pendingContext,
                    packageLease,
                    uiForm.PauseCoveredUIForm);
                pendingView = null;
                pendingPresenter = null;
                pendingContext = null;
                packageLease = null;

                m_LoadedForms.Add(serialId, form);
                form.AttachToGroup(userData);
                form.OnOpen(userData);
                RefreshWindows();
                form.AttachOwnerCancellation(
                    ownerToken,
                    ownedSerialId => RequestCloseOwnedUIForm(lifecycleGeneration, ownedSerialId));

                if (form.IsDisposed)
                {
                    throw new OperationCanceledException(
                        "The FairyGUI form was closed while its owner cancellation was being attached.",
                        openToken);
                }

                committed = true;
                Report(FairyUIOpenStage.Completed, 1f, descriptor.PackageName);
                return form;
            }
            finally
            {
                try
                {
                    if (!committed)
                    {
                        if (form != null)
                        {
                            RollbackForm(form, userData);
                        }
                        else
                        {
                            ReleasePendingResources(
                                pendingPresenter,
                                pendingContext,
                                pendingView,
                                packageLease,
                                descriptorKey,
                                userData);
                        }
                    }
                }
                finally
                {
                    m_PendingOpenAssets.Remove(operationId);
                    Interlocked.Exchange(ref ownerCancellationActive, 0);
                    ownerCancellationRegistration.Dispose();
                    linkedCancellation.Dispose();
                }
            }
        }

        private void ThrowIfOpenInvalidated(long lifecycleGeneration, CancellationToken openToken)
        {
            openToken.ThrowIfCancellationRequested();
            if (!m_Initialized ||
                lifecycleGeneration != Interlocked.Read(ref m_LifecycleGeneration))
            {
                throw new OperationCanceledException(
                    "FairyGUI manager lifecycle changed while opening a form.",
                    openToken);
            }
        }

        private void RollbackForm(FairyUIForm form, object userData)
        {
            if (form == null)
            {
                return;
            }

            int serialId = form.SerialId;
            m_LoadedForms.Remove(serialId);
            FairyUIGroup group = form.UIGroup;
            try
            {
                group?.Remove(form);
            }
            catch (Exception exception)
            {
                Log.Error("Failed to remove FairyGUI form '{0}' from its group during rollback: {1}", serialId, exception);
            }

            if (!form.IsDisposed)
            {
                try
                {
                    form.OnClose(isShutdown: false, userData: userData);
                }
                catch (Exception exception)
                {
                    Log.Error("Failed to close FairyGUI form '{0}' during rollback: {1}", serialId, exception);
                }
            }

            try
            {
                RefreshWindows();
            }
            catch (Exception exception)
            {
                Log.Error("Failed to refresh FairyGUI group after rollback: {0}", exception);
            }
        }

        private void ReleasePendingResources(
            IFairyUIPresenter presenter,
            FairyUIFormContext context,
            GComponent view,
            FairyPackageLease lease,
            string descriptorKey,
            object userData)
        {
            TryRelease(() => context?.CancelLifetime(), descriptorKey, "context lifetime");
            if (presenter != null)
            {
                TryRelease(() => presenter.OnClose(isShutdown: false, userData: userData), descriptorKey, "presenter");
            }

            TryRelease(() => context?.Clear(), descriptorKey, "context");
            if (view != null)
            {
                TryRelease(view.Dispose, descriptorKey, "view");
            }

            if (lease != null)
            {
                TryRelease(lease.Dispose, descriptorKey, "package lease");
            }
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
                    descriptorKey ?? "unknown",
                    exception);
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

        private void RequestCloseOwnedUIForm(long ownerGeneration, int serialId)
        {
            if (PlayerLoopHelper.IsMainThread)
            {
                CloseOwnedUIForm(ownerGeneration, serialId);
                return;
            }

            PlayerLoopHelper.AddContinuation(
                PlayerLoopTiming.Update,
                () => CloseOwnedUIForm(ownerGeneration, serialId));
        }

        private void CloseOwnedUIForm(long ownerGeneration, int serialId)
        {
            if (!m_Initialized ||
                ownerGeneration != Interlocked.Read(ref m_LifecycleGeneration) ||
                !m_LoadedForms.ContainsKey(serialId))
            {
                return;
            }

            try
            {
                CloseUIForm(serialId);
            }
            catch (Exception exception)
            {
                Log.Error("Failed to close FairyGUI form '{0}' after its owner was released: {1}", serialId, exception);
            }
        }
    }
}
