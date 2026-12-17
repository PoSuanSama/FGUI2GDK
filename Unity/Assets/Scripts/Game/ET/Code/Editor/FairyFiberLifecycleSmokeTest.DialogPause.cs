using System;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using UnityEditor;
using UnityEngine;

namespace ET
{
    /// <summary>B06：对话框 PauseGame 所有权回归（不修改 GF，不引入计数或第二套暂停表）。</summary>
    public static partial class FairyFiberLifecycleSmokeTest
    {
        [AgentCallable(
            "ET Dialog PauseGame 所有权回归：单窗/双窗、LIFO/FIFO、跨 owner、混用非暂停窗、外部预暂停/外部恢复、owner 销毁级联、带窗 Shutdown 与重初始化。",
            180)]
        public static async UniTask RunFairyDialogPauseSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("FairyGUI dialog pause test requires PlayMode.");
            }

            ABatchTestFixture fixture = await BeginABatchTestAsync("dialog pause tests");
            FairyUIManager uiManager = FairyUIManager.Instance;
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            TestOwner ownerA = null;
            TestOwner ownerB = null;
            TestOwner ownerC = null;
            float originalSpeed = Game.GameEntry.Base.GameSpeed;

            try
            {
                Game.GameEntry.Base.GameSpeed = 1f;
                ownerA = await CreateABatchOwnerAsync("DialogPauseOwnerA");
                ownerB = await CreateABatchOwnerAsync("DialogPauseOwnerB");

                // 1) 单窗：1x / 1.5x / 0.5x，三档原速都应恢复且 IsNormalGameSpeed 回原值。
                foreach (float baseSpeed in new[] { 1f, 1.5f, 0.5f })
                {
                    Game.GameEntry.Base.GameSpeed = baseSpeed;
                    var single = await OpenPauseDialogAsync(ownerA.Owner, true, "single");
                    AssertDialogSpeed(0f, true, false, $"single pause opened at {baseSpeed}x");
                    AssertDialogOpen(uiManager, ownerA.Owner, single.Form, single.Component, "single pause");
                    await CloseDialogAsync(uiManager, ownerA.Owner, single.Form, single.Component, "single pause");
                    AssertDialogSpeed(baseSpeed, false, baseSpeed == 1f, $"single pause closed at {baseSpeed}x");
                }

                // 2) 同 owner 双暂停：LIFO 与 FIFO 都只在最后一个暂停请求关闭时恢复；先关闭者不污染其余窗。
                Game.GameEntry.Base.GameSpeed = 1.5f;
                var lifo1 = await OpenPauseDialogAsync(ownerA.Owner, true, "lifo-1");
                var lifo2 = await OpenPauseDialogAsync(ownerA.Owner, true, "lifo-2");
                AssertDialogSpeed(0f, true, false, "LIFO doubles opened");
                await CloseDialogAsync(uiManager, ownerA.Owner, lifo2.Form, lifo2.Component, "LIFO newest");
                AssertDialogSpeed(0f, true, false, "LIFO newest closed");
                AssertDialogOpen(uiManager, ownerA.Owner, lifo1.Form, lifo1.Component, "LIFO oldest remains");
                await CloseDialogAsync(uiManager, ownerA.Owner, lifo1.Form, lifo1.Component, "LIFO oldest");
                AssertDialogSpeed(1.5f, false, false, "LIFO all closed");

                Game.GameEntry.Base.GameSpeed = 0.5f;
                var fifo1 = await OpenPauseDialogAsync(ownerA.Owner, true, "fifo-1");
                var fifo2 = await OpenPauseDialogAsync(ownerA.Owner, true, "fifo-2");
                AssertDialogSpeed(0f, true, false, "FIFO doubles opened");
                await CloseDialogAsync(uiManager, ownerA.Owner, fifo1.Form, fifo1.Component, "FIFO oldest");
                AssertDialogSpeed(0f, true, false, "FIFO oldest closed");
                AssertDialogOpen(uiManager, ownerA.Owner, fifo2.Form, fifo2.Component, "FIFO newest remains");
                await CloseDialogAsync(uiManager, ownerA.Owner, fifo2.Form, fifo2.Component, "FIFO newest");
                AssertDialogSpeed(0.5f, false, false, "FIFO all closed");

                // 3) 跨 owner：两个 owner 各开一个暂停窗，关掉任一 owner 的窗都不能夺走/恢复另一窗的暂停。
                Game.GameEntry.Base.GameSpeed = 1f;
                var crossA = await OpenPauseDialogAsync(ownerA.Owner, true, "cross-a");
                var crossB = await OpenPauseDialogAsync(ownerB.Owner, true, "cross-b");
                AssertDialogSpeed(0f, true, false, "cross-owner opens");
                await CloseDialogAsync(uiManager, ownerA.Owner, crossA.Form, crossA.Component, "cross-owner A");
                AssertDialogSpeed(0f, true, false, "cross-owner A closed");
                AssertDialogOpen(uiManager, ownerB.Owner, crossB.Form, crossB.Component, "cross-owner B remains");
                await CloseDialogAsync(uiManager, ownerB.Owner, crossB.Form, crossB.Component, "cross-owner B");
                AssertDialogSpeed(1f, false, true, "cross-owner all closed");

                // 4) 与非暂停对话框混用：不以窗体数量推断暂停；只有发起暂停的最后一个窗关闭才恢复。
                var mixedPause = await OpenPauseDialogAsync(ownerA.Owner, true, "mixed-pause");
                var mixedPlain = await OpenPauseDialogAsync(ownerB.Owner, false, "mixed-plain");
                AssertDialogSpeed(0f, true, false, "mixed opens");
                await CloseDialogAsync(uiManager, ownerB.Owner, mixedPlain.Form, mixedPlain.Component, "mixed plain");
                AssertDialogSpeed(0f, true, false, "mixed plain closed");
                await CloseDialogAsync(uiManager, ownerA.Owner, mixedPause.Form, mixedPause.Component, "mixed pause");
                AssertDialogSpeed(1f, false, true, "mixed pause closed");

                var pauseFirst = await OpenPauseDialogAsync(ownerA.Owner, true, "pause-first");
                var plainRemains = await OpenPauseDialogAsync(ownerB.Owner, false, "plain-remains");
                AssertDialogSpeed(0f, true, false, "mixed reverse opens");
                await CloseDialogAsync(uiManager, ownerA.Owner, pauseFirst.Form, pauseFirst.Component, "pause-first");
                AssertDialogSpeed(1f, false, true, "mixed pause closed before plain");
                AssertDialogOpen(uiManager, ownerB.Owner, plainRemains.Form, plainRemains.Component, "plain remains after resume");
                await CloseDialogAsync(uiManager, ownerB.Owner, plainRemains.Form, plainRemains.Component, "plain-remains");
                AssertDialogSpeed(1f, false, true, "plain-only closed");

                var nonPauseOnly = await OpenPauseDialogAsync(ownerA.Owner, false, "plain-only");
                AssertDialogSpeed(1f, false, true, "plain-only opened");
                await CloseDialogAsync(uiManager, ownerA.Owner, nonPauseOnly.Form, nonPauseOnly.Component, "plain-only");
                AssertDialogSpeed(1f, false, true, "plain-only final");

                // 5) 外部预暂停：弹窗不能认领外部暂停；关闭弹窗以及运行时 Shutdown 都不得提前恢复。
                Game.GameEntry.Base.GameSpeed = 1f;
                Game.GameEntry.Base.PauseGame();
                AssertDialogSpeed(0f, true, false, "external pause before dialog");
                var externalPause = await OpenPauseDialogAsync(ownerA.Owner, true, "external-pause");
                AssertDialogSpeed(0f, true, false, "dialog opened over external pause");
                await CloseDialogAsync(uiManager, ownerA.Owner, externalPause.Form, externalPause.Component, "dialog over external pause");
                AssertDialogSpeed(0f, true, false, "dialog closed over external pause");
                Game.GameEntry.Base.ResumeGame();
                AssertDialogSpeed(1f, false, true, "external owner resumed its own pause");

                // 6) 弹窗暂停期间外部恢复：外部已恢复则关闭弹窗不得再改速度；随后新弹窗必须重新取得暂停所有权。
                var externallyResumed = await OpenPauseDialogAsync(ownerA.Owner, true, "externally-resumed");
                AssertDialogSpeed(0f, true, false, "dialog pause before external resume");
                Game.GameEntry.Base.ResumeGame();
                AssertDialogSpeed(1f, false, true, "external resume during dialog");
                await CloseDialogAsync(uiManager, ownerA.Owner, externallyResumed.Form, externallyResumed.Component, "dialog closed after external resume");
                AssertDialogSpeed(1f, false, true, "closed dialog did not pause after external resume");

                var reacquired = await OpenPauseDialogAsync(ownerA.Owner, true, "reacquired");
                AssertDialogSpeed(0f, true, false, "dialog reacquired pause");
                await CloseDialogAsync(uiManager, ownerA.Owner, reacquired.Form, reacquired.Component, "reacquired");
                AssertDialogSpeed(1f, false, true, "reacquired pause restored");

                // 7) owner 销毁级联：组件 Destroy 路径关闭弹窗并恰好恢复一次。
                ownerC = await CreateABatchOwnerAsync("DialogPauseCascadeOwner");
                var cascade = await OpenPauseDialogAsync(ownerC.Owner, true, "cascade");
                AssertDialogSpeed(0f, true, false, "cascade dialog opened");
                int cascadeSerial = cascade.Form.SerialId;
                await RemoveABatchOwnerAsync(ownerC);
                ownerC = null;
                await UniTask.Yield(PlayerLoopTiming.Update);
                AssertDialogSpeed(1f, false, true, "owner destroyed with dialog open");
                if (cascade.Component.OnCloseCount != 1 || !cascade.Component.IsDisposed ||
                    uiManager.HasUIForm(cascadeSerial))
                {
                    throw new InvalidOperationException(
                        "Owner destruction did not close and release the pause dialog exactly once.");
                }

                // 8) 带窗 Shutdown：两个暂停窗都收到 OnClose 一次，暂停恢复；Shutdown 完成通知后重新 Initialize 可再次打开。
                var shutdown1 = await OpenPauseDialogAsync(ownerA.Owner, true, "shutdown-1");
                var shutdown2 = await OpenPauseDialogAsync(ownerB.Owner, true, "shutdown-2");
                AssertDialogSpeed(0f, true, false, "shutdown dialogs opened");
                uiManager.Shutdown();
                FairyUIManager.NotifyETRuntimeShutdownCompleted();
                AssertDialogSpeed(1f, false, true, "owned pause restored by shutdown");
                AssertClosedAfterShutdown(uiManager, shutdown1.Component, shutdown2.Component);
                await FairyGUIBootstrap.InitializeAsync();
                if (uiManager.GetAllLoadedUIForms().Length != 0 || uiManager.LoadingUIFormCount != 0)
                {
                    throw new InvalidOperationException("Reinitialized manager was not idle after shutdown.");
                }

                ownerC = await CreateABatchOwnerAsync("DialogPauseReinitOwner");
                var reinitDialog = await OpenPauseDialogAsync(ownerC.Owner, true, "reinit-dialog");
                AssertDialogSpeed(0f, true, false, "dialog opened after reinitialization");
                await CloseDialogAsync(uiManager, ownerC.Owner, reinitDialog.Form, reinitDialog.Component, "reinit-dialog");
                AssertDialogSpeed(1f, false, true, "dialog closed after reinitialization");
                await RemoveABatchOwnerAsync(ownerC);
                ownerC = null;

                // 9) 外部预暂停跨 Shutdown 保留：UI 不恢复不属于自己的暂停；复位重启后再打开仍正常。
                Game.GameEntry.Base.GameSpeed = 1f;
                Game.GameEntry.Base.PauseGame();
                var shutdownOverExternal = await OpenPauseDialogAsync(ownerA.Owner, true, "shutdown-over-external");
                AssertDialogSpeed(0f, true, false, "shutdown external pause opened");
                uiManager.Shutdown();
                FairyUIManager.NotifyETRuntimeShutdownCompleted();
                if (shutdownOverExternal.Component.OnCloseCount != 1 || !shutdownOverExternal.Component.IsDisposed)
                {
                    throw new InvalidOperationException("Shutdown did not close the dialog over an external pause once.");
                }
                AssertDialogSpeed(0f, true, false, "shutdown preserved external pause");
                Game.GameEntry.Base.ResumeGame();
                AssertDialogSpeed(1f, false, true, "external resume after shutdown");
                await FairyGUIBootstrap.InitializeAsync();

                ownerC = await CreateABatchOwnerAsync("DialogPauseReinitAgainOwner");
                var secondReinit = await OpenPauseDialogAsync(ownerC.Owner, true, "second-reinit-dialog");
                AssertDialogSpeed(0f, true, false, "dialog after second reinitialization");
                await CloseDialogAsync(uiManager, ownerC.Owner, secondReinit.Form, secondReinit.Component, "second-reinit-dialog");
                AssertDialogSpeed(1f, false, true, "second reinit dialog closed");
                await RemoveABatchOwnerAsync(ownerC);
                ownerC = null;

                await RemoveABatchOwnerAsync(ownerA);
                ownerA = null;
                await RemoveABatchOwnerAsync(ownerB);
                ownerB = null;
                Game.GameEntry.Base.GameSpeed = originalSpeed;
                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
            finally
            {
                try
                {
                    if (uiManager.GetAllLoadedUIForms().Length != 0)
                    {
                        uiManager.Shutdown();
                    }
                    FairyUIManager.NotifyETRuntimeShutdownCompleted();
                    await FairyGUIBootstrap.InitializeAsync();
                    Game.GameEntry.Base.GameSpeed = originalSpeed;
                    await RemoveABatchOwnerAsync(ownerC);
                    await RemoveABatchOwnerAsync(ownerA);
                    await RemoveABatchOwnerAsync(ownerB);
                    await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
                }
                catch (Exception cleanup)
                {
                    throw new InvalidOperationException("Dialog pause test cleanup failed.", cleanup);
                }
            }
        }

        private static async UniTask<(FairyUIForm Form, FairyDialogFormComponent Component)> OpenPauseDialogAsync(
            UIComponent owner,
            bool pauseGame,
            string title)
        {
            FairyUIForm form = await FairyDialogFlow.OpenAsync(
                owner,
                new DialogParams
                {
                    Mode = 1,
                    Title = title,
                    Message = title,
                    PauseGame = pauseGame,
                });
            if (form?.Presenter is not FairyDialogFormComponent component || component.IsDisposed)
            {
                throw new InvalidOperationException($"Dialog '{title}' did not create a live component presenter.");
            }
            return (form, component);
        }

        private static void AssertDialogOpen(
            FairyUIManager uiManager,
            UIComponent owner,
            FairyUIForm form,
            FairyDialogFormComponent component,
            string phase)
        {
            if (!uiManager.HasUIForm(form.SerialId) || !owner.OwnsFairyUIForm(form.SerialId) ||
                component.OnCloseCount != 0 || component.IsDisposed)
            {
                throw new InvalidOperationException($"{phase}: expected a live, owned dialog with zero OnClose calls.");
            }
        }

        private static async UniTask CloseDialogAsync(
            FairyUIManager uiManager,
            UIComponent owner,
            FairyUIForm form,
            FairyDialogFormComponent component,
            string phase)
        {
            int serial = form.SerialId;
            FairyDialogFlow.Close(owner, serial);
            await UniTask.Yield(PlayerLoopTiming.Update);
            if (uiManager.HasUIForm(serial) || owner.OwnsFairyUIForm(serial) ||
                component.OnCloseCount != 1 || !component.IsDisposed)
            {
                throw new InvalidOperationException(
                    $"{phase}: close did not remove the dialog and invoke business OnClose exactly once (count={component.OnCloseCount}).");
            }
        }

        private static void AssertDialogSpeed(float expectedSeconds, bool expectedPaused, bool expectedNormal, string phase)
        {
            var baseComponent = Game.GameEntry.Base;
            if (Math.Abs(baseComponent.GameSpeed - expectedSeconds) > 0.0001f ||
                baseComponent.IsGamePaused != expectedPaused ||
                baseComponent.IsNormalGameSpeed != expectedNormal ||
                Math.Abs(Time.timeScale - expectedSeconds) > 0.0001f)
            {
                throw new InvalidOperationException(
                    $"{phase}: expected GameSpeed/IsPaused/IsNormal/Time.timeScale={expectedSeconds}/{expectedPaused}/{expectedNormal}/{expectedSeconds}, " +
                    $"actual {baseComponent.GameSpeed}/{baseComponent.IsGamePaused}/{baseComponent.IsNormalGameSpeed}/{Time.timeScale}.");
            }
        }

        private static void AssertClosedAfterShutdown(
            FairyUIManager uiManager,
            FairyDialogFormComponent first,
            FairyDialogFormComponent second)
        {
            if (uiManager.GetAllLoadedUIForms().Length != 0 || uiManager.LoadingUIFormCount != 0 ||
                first.OnCloseCount != 1 || second.OnCloseCount != 1 ||
                !first.IsDisposed || !second.IsDisposed)
            {
                throw new InvalidOperationException(
                    "Shutdown did not release every pause dialog and invoke business OnClose exactly once.");
            }
        }
    }
}
