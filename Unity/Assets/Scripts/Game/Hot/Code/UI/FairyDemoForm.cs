using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FairyGUI;
using Game.FairyGUI.Package1;
using UnityGameFramework.Runtime;

namespace Game.Hot
{
        [FairyUIPresenter(UIFormId.FairyDemoForm)]
    public sealed class FairyDemoForm : IFairyUIPresenter
    {
        private int m_CheckCount;
        private UIMainView m_View;
        private CancellationToken m_LifetimeToken;

        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int CoverCount { get; private set; }
        public int RevealCount { get; private set; }
        public int RefocusCount { get; private set; }
        public object LastOpenUserData { get; private set; }
        public object LastRefocusUserData { get; private set; }

        public void OnViewReady(FairyUIFormContext context)
        {
            m_View = context.View as UIMainView;
            if (m_View == null)
            {
                throw new InvalidOperationException(
                    $"FairyGUI demo requires '{typeof(UIMainView).FullName}', found '{context?.View?.GetType().FullName}'.");
            }

            m_LifetimeToken = context.LifetimeToken;

            m_CheckCount = 0;
            m_View.OpenInventoryButton.onClick.Add(OnOpenInventoryButtonClick);
            m_View.OpenSettingsButton.onClick.Add(OnOpenSettingsButtonClick);
            m_View.OpenAchievementButton.onClick.Add(OnOpenAchievementButtonClick);
            m_View.OpenHudButton.onClick.Add(OnOpenHudButtonClick);
            m_View.RefreshButton.onClick.Add(OnRefreshButtonClick);
            UpdateStatus("FairyGUI 资源包已就绪");
        }

        public void OnOpen(object userData)
        {
            LastOpenUserData = userData;
            Log.Info("FairyGUI demo presenter opened through the unified GF UIForm host.");
        }

        public void OnClose(bool isShutdown, object userData)
        {
            if (m_View != null)
            {
                m_View.OpenInventoryButton.onClick.Remove(OnOpenInventoryButtonClick);
                m_View.OpenSettingsButton.onClick.Remove(OnOpenSettingsButtonClick);
                m_View.OpenAchievementButton.onClick.Remove(OnOpenAchievementButtonClick);
                m_View.OpenHudButton.onClick.Remove(OnOpenHudButtonClick);
                m_View.RefreshButton.onClick.Remove(OnRefreshButtonClick);
                m_View = null;
                m_LifetimeToken = default;
            }
        }

        public void OnPause()
        {
            ++PauseCount;
        }

        public void OnResume()
        {
            ++ResumeCount;
        }

        public void OnCover()
        {
            ++CoverCount;
        }

        public void OnReveal()
        {
            ++RevealCount;
        }

        public void OnRefocus(object userData)
        {
            ++RefocusCount;
            LastRefocusUserData = userData;
        }

        public void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
        }

        private void OnRefreshButtonClick()
        {
            ++m_CheckCount;
            UpdateStatus($"UGF 生命周期检查通过 {DateTime.Now:HH:mm:ss}");
            Log.Info("FairyGUI refresh interaction handled. Count: {0}.", m_CheckCount);
        }

        private void OnOpenInventoryButtonClick()
        {
            OpenInventoryAsync(m_LifetimeToken).Forget();
        }

        private static async UniTaskVoid OpenInventoryAsync(CancellationToken cancellationToken)
        {
            try
            {
                await FairyInventoryFlow.OpenInventoryAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Failed to open FairyGUI inventory: {0}", exception);
            }
        }

        private void OnOpenSettingsButtonClick()
        {
            OpenSettingsAsync(m_LifetimeToken).Forget();
        }

        private void OnOpenAchievementButtonClick()
        {
            OpenAchievementAsync(m_LifetimeToken).Forget();
        }

        private void OnOpenHudButtonClick()
        {
            OpenHudAsync(m_LifetimeToken).Forget();
        }

        private static async UniTaskVoid OpenSettingsAsync(CancellationToken cancellationToken)
        {
            try
            {
                await FairySettingsFlow.OpenAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Failed to open FairyGUI settings: {0}", exception);
            }
        }

        private static async UniTaskVoid OpenAchievementAsync(CancellationToken cancellationToken)
        {
            try
            {
                await FairyAchievementFlow.OpenAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Failed to open FairyGUI achievement: {0}", exception);
            }
        }

        private static async UniTaskVoid OpenHudAsync(CancellationToken cancellationToken)
        {
            try
            {
                await FairyHudFlow.OpenAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Failed to open FairyGUI combat HUD: {0}", exception);
            }
        }

        private void UpdateStatus(string status)
        {
            m_View.StatusText.text = status;
            m_View.CheckCountText.text = m_CheckCount.ToString();
        }
    }
}
