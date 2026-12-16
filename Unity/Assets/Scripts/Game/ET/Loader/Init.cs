using System;
using CommandLine;
using Cysharp.Threading.Tasks;
using Game;
using UnityEngine;

namespace ET
{
    [DisallowMultipleComponent]
    public class Init : MonoBehaviour
    {
        public static Init Instance { get; private set; }

        private class Runner : MonoBehaviour
        {
            private Init m_Owner;

            public void SetOwner(Init owner)
            {
                m_Owner = owner;
            }

            private void Update()
            {
                TimeInfo.Instance?.Update();
                FiberManager.Instance?.Update();
            }

            private void LateUpdate()
            {
                FiberManager.Instance?.LateUpdate();
            }

            private void OnDestroy()
            {
                m_Owner?.ShutdownRuntime();
            }

            private void OnApplicationPause(bool pauseStatus)
            {
                EventSystem.Instance?.Invoke(new OnApplicationPause(pauseStatus));
            }

            private void OnApplicationFocus(bool hasFocus)
            {
                EventSystem.Instance?.Invoke(new OnApplicationFocus(hasFocus));
            }
        }

        private Runner m_RunnerComponent;
        private bool m_WorldStarted;
        private bool m_ShuttingDown;

        private void Awake()
        {
            Instance = this;
#if UNITY_ET_VIEW && UNITY_EDITOR
            Entity.SetRootView(this.transform);
#endif
        }

        private void Start()
        {
            StartAsync().Forget();
        }

        private void OnDestroy()
        {
            ShutdownRuntime();
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }
        }

        private async UniTaskVoid StartAsync()
        {
            // GameEntry 在自身 Start 中初始化组件；ET 与 GameFramework 同场景时先等它就绪。
            for (int frame = 0; frame < 120 && !IsGameEntryReady(); frame++)
            {
                await UniTask.Yield(PlayerLoopTiming.Update);
                if (!ReferenceEquals(Instance, this))
                {
                    return;
                }
            }

            if (!ReferenceEquals(Instance, this))
            {
                return;
            }

            if (!IsGameEntryReady())
            {
                Debug.LogError("ET Init aborted: GameEntry was not ready within 120 frames.");
                return;
            }

            // GF 的 await 扩展依赖事件订阅；ET 先于 ProcedureLaunch 启动时在这里补订阅。
            if (!UnityGameFramework.Extension.Awaitable.IsValid)
            {
                UnityGameFramework.Extension.Awaitable.SubscribeEvent();
            }

            // 命令行参数
            string[] args = "".Split(" ");
            m_WorldStarted = true;
            Parser.Default.ParseArguments<Options>(args)
                    .WithNotParsed(error => throw new Exception($"命令行格式错误! {error}"))
                    .WithParsed((o) => World.Instance.AddSingleton(o));
            Options.Instance.StartConfig = "Localhost";

            World.Instance.AddSingleton<Logger, ILog>(new UnityLogger());
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            World.Instance.AddSingleton<TimeInfo, ITimeNow>(new UnityTimeNow());
            World.Instance.AddSingleton<FiberManager>();
            World.Instance.AddSingleton<ConfigComponent, IConfigReader>(new ConfigReader());
            World.Instance.AddSingleton<CodeLoaderComponent, ICodeLoader>(new CodeLoader());

            await CodeLoaderComponent.Instance.StartAsync();
            if (!ReferenceEquals(Instance, this))
            {
                return;
            }

            Runner runner = this.gameObject.AddComponent<Runner>();
            runner.SetOwner(this);
            this.m_RunnerComponent = runner;
        }

        private static bool IsGameEntryReady()
        {
            return GameEntry.Base != null && GameEntry.CodeRunner != null;
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
        {
            Log.Error(eventArgs.ExceptionObject?.ToString() ?? "Unknown unhandled exception.");
        }

        private void ShutdownRuntime()
        {
            if (m_ShuttingDown)
            {
                return;
            }

            m_ShuttingDown = true;
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;

            if (m_WorldStarted)
            {
                // ET UIComponent 是窗体 owner：先销毁 ET 世界，再关闭 FairyGUI 管理器。
                EventSystem.Instance?.Invoke(new OnShutdown());
                World.Instance.Dispose();
            }

            FairyUIManager.Instance.Shutdown();
            FairyUIManager.NotifyETRuntimeShutdownCompleted();
            m_RunnerComponent = null;
        }
    }
}
