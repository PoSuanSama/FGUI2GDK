using System;
using System.Collections.Generic;
using System.Threading;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using Game;
using UnityEditor;
using UnityEngine;

namespace ET
{
    public static partial class FairyFiberLifecycleSmokeTest
    {
        private const string BLoadingDialogAsset = "Assets/Res/UI/FairyGUI/Dialog.json";

        [AgentCallable("B04：加载中计数来自真实 pending 表，成功/失败/取消/并发/重初始化后回基线。", 300)]
        public static async UniTask RunFairyBLoadingStateSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("FairyGUI B-batch loading state test requires PlayMode.");
            }

            FairyUIManager uiManager = FairyUIManager.Instance;
            ABatchTestFixture fixture = await BeginABatchTestAsync("loading-state test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            FairyRuntimeBaseline activeBaseline = baseline;
            Func<string, CancellationToken, UniTask> originalHook =
                FairyUIManager.BeforeDescriptorLoadForTesting;
            Queue<FairyBOpenGate> pendingGates = new Queue<FairyBOpenGate>();
            List<FairyBOpenGate> allGates = new List<FairyBOpenGate>();
            TestOwner owner = null;
            TestOwner cancelOwner = null;
            TestOwner reinitializedOwner = null;
            FairyRuntimeInspectorFormComponent inspector = null;
            bool shutdown = false;
            try
            {
                if (baseline.LoadingForms != 0 || uiManager.LoadingUIFormCount != 0)
                {
                    throw new InvalidOperationException(
                        "Loading-state test requires an idle pending baseline.");
                }

                owner = await CreateABatchOwnerAsync("BLoadingStateOwner");
                AssertBLoadingState(uiManager, owner.Owner, baseline, 0, false, "initial baseline");

                // 真实打开 Inspector，读取它每帧显示的真实 pending 数。
                FairyUIForm inspectorForm = await owner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.FairyRuntimeInspectorForm,
                    owner.Owner);
                inspector = inspectorForm.Presenter as FairyRuntimeInspectorFormComponent;
                if (inspector == null || inspector.InfoText == null)
                {
                    throw new InvalidOperationException(
                        "RuntimeInspector did not expose its runtime info text.");
                }

                activeBaseline = CaptureFairyRuntimeBaseline(uiManager);
                await AssertBInspectorLoadingTextAsync(inspector, 0, "inspector baseline");

                // 单实例保护拒绝的重复打开不得进入 pending。
                FairyUIException alreadyOpen = null;
                try
                {
                    await owner.Owner.OpenFairyUIFormAsync(
                        UGFUIFormId.FairyRuntimeInspectorForm,
                        owner.Owner);
                }
                catch (FairyUIException exception)
                {
                    alreadyOpen = exception;
                }

                if (alreadyOpen == null || alreadyOpen.Error != FairyUIError.FormAlreadyOpen)
                {
                    throw new InvalidOperationException(
                        "Reopening a loaded single-instance Inspector was not rejected with FormAlreadyOpen.");
                }

                AssertBLoadingState(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    0,
                    false,
                    "single-instance reentry");
                await AssertBInspectorLoadingTextAsync(inspector, 0, "single-instance reentry");

                // 每次打开都经过真实 pending 登记之后的测试门闩，分别放行两路。
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) =>
                {
                    if (pendingGates.Count == 0)
                    {
                        throw new InvalidOperationException(
                            $"Unexpected descriptor load for '{assetName}' without a queued test gate.");
                    }

                    return pendingGates.Dequeue().WaitAsync(assetName, token);
                };

                // 1) 并发两个多实例 Dialog：两路都成功，分别观察 0 -> 2 -> 1 -> 0。
                FairyBOpenGate firstGate = QueueBOpenGate(pendingGates, allGates);
                FairyBOpenGate secondGate = QueueBOpenGate(pendingGates, allGates);
                UniTask<FairyUIForm> firstOpen = owner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    new DialogParams { Mode = 1, Title = "First", Message = "First" });
                await WaitBGateEnteredAsync(firstGate, "first concurrent open");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    1,
                    "first concurrent pending open");
                await AssertBInspectorLoadingTextAsync(inspector, 1, "first concurrent pending open");

                UniTask<FairyUIForm> secondOpen = owner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    new DialogParams { Mode = 1, Title = "Second", Message = "Second" });
                await WaitBGateEnteredAsync(secondGate, "second concurrent open");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    2,
                    "two concurrent pending opens");
                await AssertBInspectorLoadingTextAsync(inspector, 2, "two concurrent pending opens");

                firstGate.Release();
                FairyUIForm firstForm = await firstOpen;
                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    1,
                    "one of two concurrent opens completed");
                await AssertBInspectorLoadingTextAsync(
                    inspector,
                    1,
                    "one of two concurrent opens completed");

                secondGate.Release();
                FairyUIForm secondForm = await secondOpen;
                if (firstForm == null || secondForm == null ||
                    firstForm.SerialId == secondForm.SerialId)
                {
                    throw new InvalidOperationException(
                        "Both concurrent multi-instance Dialogs did not produce distinct live forms.");
                }

                AssertBLoadingState(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    0,
                    false,
                    "both concurrent opens succeeded");
                await AssertBInspectorLoadingTextAsync(
                    inspector,
                    0,
                    "both concurrent opens succeeded");

                await CloseBDialogAsync(uiManager, owner.Owner, secondForm, "second concurrent dialog");
                await CloseBDialogAsync(uiManager, owner.Owner, firstForm, "first concurrent dialog");
                await WaitForFairyPackageDiagnosticsAsync(
                    activeBaseline.PackageDiagnostics,
                    activeBaseline.Package != null);
                AssertBLoadingState(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    0,
                    false,
                    "concurrent completion baseline");

                // 2) 单个失败打开：挂起期间计数为 1，原始异常传播后回到 0。
                FairyBOpenGate failureGate = QueueBOpenGate(pendingGates, allGates);
                UniTask<FairyUIForm> failedOpen = owner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    null);
                await WaitBGateEnteredAsync(failureGate, "pending failing open");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    1,
                    "pending failing open");
                await AssertBInspectorLoadingTextAsync(inspector, 1, "pending failing open");
                failureGate.Release();
                InvalidOperationException expectedFailure = null;
                try
                {
                    await failedOpen;
                }
                catch (InvalidOperationException exception)
                {
                    expectedFailure = exception;
                }

                if (expectedFailure == null ||
                    expectedFailure.Message != "FairyGUI dialog requires DialogParams.")
                {
                    throw new InvalidOperationException(
                        "The pending dialog failure did not preserve the original OnOpen exception.");
                }

                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    0,
                    "failed open settled");
                await AssertBInspectorLoadingTextAsync(inspector, 0, "failed open settled");
                await WaitForFairyPackageDiagnosticsAsync(
                    activeBaseline.PackageDiagnostics,
                    activeBaseline.Package != null);

                // 3) 取消：真实 owner 销毁取消挂起的打开，计数与 Inspector 同步回 0。
                cancelOwner = await CreateABatchOwnerAsync("BLoadingStateCancelOwner");
                FairyBOpenGate cancelGate = QueueBOpenGate(pendingGates, allGates);
                UniTask<FairyUIForm> canceledOpen = cancelOwner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    new DialogParams { Mode = 1, Title = "Cancel", Message = "Cancel" });
                await WaitBGateEnteredAsync(cancelGate, "pending canceled open");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    cancelOwner.Owner,
                    activeBaseline,
                    1,
                    "pending canceled open");
                await AssertBInspectorLoadingTextAsync(inspector, 1, "pending canceled open");
                await RemoveABatchOwnerAsync(cancelOwner);
                cancelOwner = null;
                bool canceled = false;
                try
                {
                    await canceledOpen;
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }

                if (!canceled)
                {
                    throw new InvalidOperationException(
                        "Destroying the pending owner did not cancel its open.");
                }

                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    0,
                    "canceled open settled");
                await AssertBInspectorLoadingTextAsync(inspector, 0, "canceled open settled");
                await WaitForFairyPackageDiagnosticsAsync(
                    activeBaseline.PackageDiagnostics,
                    activeBaseline.Package != null);

                // 4) 带真实 pending 打开执行 Shutdown，再初始化后仍以零计数工作。
                FairyBOpenGate shutdownGate = QueueBOpenGate(pendingGates, allGates);
                UniTask<FairyUIForm> shutdownOpen = owner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    new DialogParams { Mode = 1, Title = "Shutdown", Message = "Shutdown" });
                await WaitBGateEnteredAsync(shutdownGate, "pending open before shutdown");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    owner.Owner,
                    activeBaseline,
                    1,
                    "pending open before shutdown");
                await AssertBInspectorLoadingTextAsync(inspector, 1, "pending open before shutdown");
                shutdown = true;
                try
                {
                    uiManager.Shutdown();
                }
                finally
                {
                    FairyUIManager.NotifyETRuntimeShutdownCompleted();
                }

                if (uiManager.LoadingUIFormCount != 0)
                {
                    throw new InvalidOperationException(
                        "Shutdown did not clear the real pending UI form count.");
                }

                bool shutdownCanceled = false;
                try
                {
                    await shutdownOpen;
                }
                catch (OperationCanceledException)
                {
                    shutdownCanceled = true;
                }

                if (!shutdownCanceled ||
                    uiManager.LoadingUIFormCount != 0 ||
                    owner.Owner.GetPendingFairyUIOpenCount() != 0)
                {
                    throw new InvalidOperationException(
                        "Shutdown left a pending UI form observable after cancellation settled.");
                }

                await WaitForFairyPackageDiagnosticsAsync(
                    Array.Empty<FairyPackageDiagnostic>(),
                    expectedPackageRegistered: false);
                await FairyGUIBootstrap.InitializeAsync();
                if (uiManager.LoadingUIFormCount != 0)
                {
                    throw new InvalidOperationException(
                        "Reinitialization did not start with an idle loading count.");
                }

                reinitializedOwner = await CreateABatchOwnerAsync("BLoadingStateReinitializedOwner");
                FairyBOpenGate reinitGate = QueueBOpenGate(pendingGates, allGates);
                UniTask<FairyUIForm> reinitOpen = reinitializedOwner.Owner.OpenFairyUIFormAsync(
                    UGFUIFormId.DialogForm,
                    new DialogParams { Mode = 1, Title = "Reinit", Message = "Reinit" });
                await WaitBGateEnteredAsync(reinitGate, "pending open after reinitialization");
                await WaitForBLoadingStateAsync(
                    uiManager,
                    reinitializedOwner.Owner,
                    baseline,
                    1,
                    "pending open after reinitialization");
                reinitGate.Release();
                FairyUIForm reinitForm = await reinitOpen;
                AssertBLoadingState(
                    uiManager,
                    reinitializedOwner.Owner,
                    baseline,
                    0,
                    false,
                    "reinitialized open");
                await CloseBDialogAsync(
                    uiManager,
                    reinitializedOwner.Owner,
                    reinitForm,
                    "reinitialized dialog");
                await WaitForFairyPackageDiagnosticsAsync(
                    baseline.PackageDiagnostics,
                    baseline.Package != null);
                AssertBLoadingState(
                    uiManager,
                    reinitializedOwner.Owner,
                    baseline,
                    0,
                    false,
                    "final reinitialized baseline");
            }
            finally
            {
                FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                for (int index = 0; index < allGates.Count; index++)
                {
                    allGates[index].Release();
                }

                pendingGates.Clear();
                if (cancelOwner != null)
                {
                    await RemoveABatchOwnerAsync(cancelOwner);
                }

                if (owner != null)
                {
                    await RemoveABatchOwnerAsync(owner);
                }

                if (reinitializedOwner != null)
                {
                    await RemoveABatchOwnerAsync(reinitializedOwner);
                }

                if (shutdown)
                {
                    await FairyGUIBootstrap.InitializeAsync();
                }

                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        private static FairyBOpenGate QueueBOpenGate(
            Queue<FairyBOpenGate> pendingGates,
            List<FairyBOpenGate> allGates)
        {
            FairyBOpenGate gate = new FairyBOpenGate();
            pendingGates.Enqueue(gate);
            allGates.Add(gate);
            return gate;
        }

        private static async UniTask WaitBGateEnteredAsync(FairyBOpenGate gate, string phase)
        {
            for (int frame = 0; frame < 300; frame++)
            {
                if (gate.Entered.Task.Status == UniTaskStatus.Succeeded)
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new TimeoutException($"{phase} did not reach the descriptor-load test gate.");
        }

        private static async UniTask AssertBInspectorLoadingTextAsync(
            FairyRuntimeInspectorFormComponent inspector,
            int expectedLoading,
            string phase)
        {
            string expectedLine = $"Loading UIForms: {expectedLoading}";
            for (int frame = 0; frame < 60; frame++)
            {
                if (inspector == null ||
                    inspector.IsDisposed ||
                    inspector.InfoText == null)
                {
                    throw new InvalidOperationException(
                        $"{phase} lost the live Inspector while reading loading text.");
                }

                string text = inspector.InfoText.text;
                if (text != null && text.Contains(expectedLine))
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new TimeoutException(
                $"{phase} did not display '{expectedLine}' in the Inspector: " +
                $"'{inspector.InfoText?.text ?? "<null>"}'.");
        }

        private static async UniTask CloseBDialogAsync(
            FairyUIManager uiManager,
            UIComponent owner,
            FairyUIForm form,
            string phase)
        {
            if (form == null || !owner.CloseFairyUIForm(form.SerialId))
            {
                throw new InvalidOperationException($"Failed to close {phase}.");
            }

            await WaitForUIFormClosedAsync(uiManager, form.SerialId);
        }

        private static async UniTask WaitForBLoadingStateAsync(
            FairyUIManager uiManager,
            UIComponent owner,
            FairyRuntimeBaseline baseline,
            int expectedDelta,
            string phase)
        {
            for (int frame = 0; frame < 300; frame++)
            {
                if (uiManager.LoadingUIFormCount == baseline.LoadingForms + expectedDelta &&
                    owner.GetPendingFairyUIOpenCount() == expectedDelta &&
                    uiManager.IsLoadingUIForm(BLoadingDialogAsset) == (expectedDelta > 0))
                {
                    AssertBLoadingState(
                        uiManager,
                        owner,
                        baseline,
                        expectedDelta,
                        expectedDelta > 0,
                        phase);
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new TimeoutException(
                $"{phase} did not reach pending count {expectedDelta}: " +
                $"global={uiManager.LoadingUIFormCount}, owner={owner.GetPendingFairyUIOpenCount()}, " +
                $"byAsset={uiManager.IsLoadingUIForm(BLoadingDialogAsset)}.");
        }

        private static void AssertBLoadingState(
            FairyUIManager uiManager,
            UIComponent owner,
            FairyRuntimeBaseline baseline,
            int expectedDelta,
            bool expectedDialogLoading,
            string phase)
        {
            if (uiManager.LoadingUIFormCount != baseline.LoadingForms + expectedDelta ||
                owner.GetPendingFairyUIOpenCount() != expectedDelta ||
                uiManager.IsLoadingUIForm(BLoadingDialogAsset) != expectedDialogLoading ||
                uiManager.IsLoadingUIForm(1) ||
                uiManager.GetAllLoadingUIFormSerialIds().Length != 0)
            {
                throw new InvalidOperationException(
                    $"{phase} has inconsistent real pending state: " +
                    $"global={uiManager.LoadingUIFormCount}, owner={owner.GetPendingFairyUIOpenCount()}, " +
                    $"byAsset={uiManager.IsLoadingUIForm(BLoadingDialogAsset)}.");
            }
        }

        private sealed class FairyBOpenGate
        {
            public readonly UniTaskCompletionSource<bool> Entered =
                new UniTaskCompletionSource<bool>();
            private readonly UniTaskCompletionSource<bool> m_Release =
                new UniTaskCompletionSource<bool>();

            public async UniTask WaitAsync(string assetName, CancellationToken token)
            {
                if (!string.Equals(assetName, BLoadingDialogAsset, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"B04 expected descriptor '{BLoadingDialogAsset}' but observed '{assetName}'.");
                }

                CancellationTokenRegistration registration =
                    token.Register(() => m_Release.TrySetCanceled(token));
                Entered.TrySetResult(true);
                try
                {
                    await m_Release.Task;
                }
                finally
                {
                    registration.Dispose();
                }
            }

            public void Release()
            {
                m_Release.TrySetResult(true);
            }
        }
    }
}
