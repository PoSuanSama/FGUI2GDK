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
    /// <summary>
    /// FairyGUI 原生窗口管理入口：驱动 GameFramework.UI 语义层，封装资源加载、包租约与界面组。
    /// </summary>
    public sealed partial class FairyUIManager
    {
        public static FairyUIManager Instance { get; } = new FairyUIManager();

        /// <summary>
        /// ET Runner invokes this after disposing the ET World and shutting down FairyUIManager.
        /// Subscribers are one-shot so they do not retain a completed runtime generation.
        /// </summary>
        public static event Action ETRuntimeShutdownCompleted;

#if UNITY_EDITOR
        /// <summary>
        /// Editor 回归测试专用的单次打开钩子：在业务 OnViewReady 之后、
        /// 向 GF 请求 serial 之前触发一次，触发后自动清除。
        /// 只影响下一次打开；Player 构建不编译。
        /// </summary>
        public static Action<IFairyUIPresenter> AfterViewReadyForTesting;
#endif

        public const int DesignResolutionX = 1280;
        public const int DesignResolutionY = 720;

        private IUIManager m_UIManager;
        private FairyUIFormHelper m_UIFormHelper;
        private readonly Dictionary<string, FairyUIGroupHelper> m_Groups =
            new Dictionary<string, FairyUIGroupHelper>(StringComparer.Ordinal);
        private bool m_EventsAttached;
        private bool m_Initialized;
        private long m_NextOperationId;
        private long m_LifecycleGeneration;
        private CancellationTokenSource m_LifecycleCancellation;

        public void Initialize()
        {
            AssertMainThread(nameof(Initialize));
            if (m_Initialized)
            {
                return;
            }

            IUIManager uiManager = GameFrameworkEntry.GetModule<IUIManager>();
            if (uiManager == null)
            {
                throw new FairyUIException(FairyUIError.ManagerNotInitialized, "UI manager is invalid.");
            }

            if (m_UIManager != null && !ReferenceEquals(m_UIManager, uiManager))
            {
                DetachUIManagerEvents(m_UIManager);
                DisposeGroupHelpers();
            }

            m_UIManager = uiManager;

            IResourceManager resourceManager = GameEntry.Base != null && GameEntry.Base.EditorResourceMode
                ? GameEntry.Base.EditorResourceHelper
                : GameFrameworkEntry.GetModule<IResourceManager>();
            if (resourceManager != null)
            {
                m_UIManager.SetResourceManager(resourceManager);
            }

            IObjectPoolManager objectPoolManager = GameFrameworkEntry.GetModule<IObjectPoolManager>();
            if (objectPoolManager != null && !objectPoolManager.HasObjectPool(IsUIInstancePool))
            {
                m_UIManager.SetObjectPoolManager(objectPoolManager);
            }

            ResourceComponent resourceComponent = GameEntry.Resource;
            m_UIFormHelper = new FairyUIFormHelper(asset => FairyUIFormAssets.ReleaseAsset(resourceComponent, asset));
            m_UIManager.SetUIFormHelper(m_UIFormHelper);

            if (!m_EventsAttached)
            {
                m_UIManager.OpenUIFormSuccess += OnOpenUIFormSuccess;
                m_UIManager.OpenUIFormFailure += OnOpenUIFormFailure;
                m_UIManager.OpenUIFormUpdate += OnOpenUIFormUpdate;
                m_EventsAttached = true;
            }

            GRoot root = GRoot.inst;
            root.SetContentScaleFactor(
                DesignResolutionX,
                DesignResolutionY,
                UIContentScaler.ScreenMatchMode.MatchWidthOrHeight);

            AttachStageToBuiltinUI();

            foreach (FairyUIGroupHelper group in m_Groups.Values)
            {
                group.AttachToRoot(GRoot.inst);
            }

            ReorderGroups();
            m_LifecycleCancellation?.Dispose();
            m_LifecycleCancellation = new CancellationTokenSource();
            Interlocked.Increment(ref m_LifecycleGeneration);
            m_Initialized = true;

        }

        /// <summary>
        /// 把 FairyGUI Stage 挂到 GameFramework 实例根下的 UI 节点（由 DataNodeComponent 定位实例根）。
        /// 非 GameHot 流程未注册 GameFramework 组件时跳过。
        /// Stage 自建时挂场景根并 DontDestroyOnLoad；这里只换父。
        /// </summary>
        private void AttachStageToBuiltinUI()
        {
            Stage stage = Stage.inst;
            if (stage == null || stage.gameObject == null)
            {
                return;
            }

            // Game 命名空间内的 GameEntry 是 MonoBehaviour 单例,遮蔽了 UGF 静态入口;
            // 这里必须全限定使用 UnityGameFramework.Runtime.GameEntry。
            DataNodeComponent dataNode =
                UnityGameFramework.Runtime.GameEntry.GetComponent<DataNodeComponent>();
            Transform builtinRoot = dataNode != null ? dataNode.transform.parent : null;
            if (builtinRoot == null)
            {
                return;
            }

            // UI 节点静态存在于 GameFramework.prefab(根下,与 UI Form Instances 同层);
            // 运行时只做 Stage 的挂载,不再动态创建节点。
            Transform uiNode = builtinRoot.Find("UI");
            if (uiNode == null)
            {
                // 静态节点缺失属配置错误,记录诊断;不动态生成以免破坏 prefab 权威。
                Log.Warning("FairyGUI Stage parent UI node is missing under the GameFramework Builtin root; the GameFramework.prefab UI node may have been removed.");
                return;
            }

            if (!ReferenceEquals(stage.gameObject.transform.parent, uiNode))
            {
                stage.gameObject.transform.SetParent(uiNode, false);
            }
        }

        public bool AddUIGroup(string name, int depth)
        {
            IUIManager uiManager = GetRequiredUIManager();
            if (m_Groups.ContainsKey(name))
            {
                return false;
            }

            FairyUIGroupHelper helper = new FairyUIGroupHelper(name);
            if (!uiManager.AddUIGroup(name, depth, helper))
            {
                helper.Dispose();
                return false;
            }

            m_Groups.Add(name, helper);
            helper.AttachToRoot(GRoot.inst);
            ReorderGroups();
            return true;
        }

        /// <summary>
        /// GF 的 UI 管理器。查询、关闭、层级操作直接走这里，不再逐方法转发。
        /// 访问会校验初始化状态与主线程。
        /// </summary>
        public IUIManager Manager => GetRequiredUIManager();

        public bool HasUIGroup(string name) => Manager.HasUIGroup(name);

        public bool HasUIForm(int serialId) => Manager.HasUIForm(serialId);

        public bool HasUIForm(string assetName) => Manager.HasUIForm(assetName);

        public bool IsLoadingUIForm(int serialId) => Manager.IsLoadingUIForm(serialId);

        public bool IsLoadingUIForm(string assetName) => Manager.IsLoadingUIForm(assetName);

        public FairyUIForm GetUIForm(int serialId) => Manager.GetUIForm(serialId) as FairyUIForm;

        public FairyUIForm GetUIForm(string assetName) => Manager.GetUIForm(assetName) as FairyUIForm;

        public FairyUIForm[] GetAllLoadedUIForms()
        {
            IUIForm[] loaded = Manager.GetAllLoadedUIForms();
            FairyUIForm[] result = new FairyUIForm[loaded.Length];
            for (int i = 0; i < loaded.Length; i++)
            {
                result[i] = loaded[i] as FairyUIForm;
            }

            return result;
        }

        public int[] GetAllLoadingUIFormSerialIds() => Manager.GetAllLoadingUIFormSerialIds();

        public void CloseUIForm(int serialId) => Manager.CloseUIForm(serialId);

        public void CloseUIForm(FairyUIForm form) => Manager.CloseUIForm(form);

        public void RefocusUIForm(FairyUIForm form) => Manager.RefocusUIForm(form);

        public void RefocusUIForm(FairyUIForm form, object userData) =>
            Manager.RefocusUIForm(form, userData);

        public int UIGroupCount => Manager.UIGroupCount;

        public void Shutdown()
        {
            AssertMainThread(nameof(Shutdown));
            m_Initialized = false;
            Interlocked.Increment(ref m_LifecycleGeneration);

            CancellationTokenSource lifecycleCancellation = m_LifecycleCancellation;
            m_LifecycleCancellation = null;
            if (lifecycleCancellation != null)
            {
                try
                {
                    lifecycleCancellation.Cancel();
                }
                catch (Exception exception)
                {
                    Log.Error("Failed to cancel FairyGUI manager lifetime during shutdown: {0}", exception);
                }
            }

            try
            {
                IUIManager uiManager = m_UIManager;
                if (uiManager != null)
                {
                    IUIForm[] forms = uiManager.GetAllLoadedUIForms();
                    foreach (IUIForm form in forms)
                    {
                        if (form != null && uiManager.HasUIForm(form.SerialId))
                        {
                            try
                            {
                                uiManager.CloseUIForm(form.SerialId);
                            }
                            catch (Exception exception)
                            {
                                Log.Error("Failed to close FairyGUI form '{0}' during shutdown: {1}", form.SerialId, exception);
                            }
                        }
                    }

                    try
                    {
                        uiManager.CloseAllLoadingUIForms();
                    }
                    catch (Exception exception)
                    {
                        Log.Error("Failed to close loading FairyGUI forms during shutdown: {0}", exception);
                    }

                    DetachUIManagerEvents(uiManager);
                }

                // 未完成的打开操作由 lifecycle token 取消,其 finally 负责回滚,
                // 不需要额外的全局 pending 表做同步清理。

                FairyInputService.Instance.Shutdown();
                FairySound.Shutdown();
                FairyLocalization.Reset();
                FairyPackageManager.ClearWarmPackages();
                FairyPackageManager.Shutdown();
            }
            finally
            {
                lifecycleCancellation?.Dispose();
            }
        }

        public static void NotifyETRuntimeShutdownCompleted()
        {
            Action callbacks = ETRuntimeShutdownCompleted;
            ETRuntimeShutdownCompleted = null;
            if (callbacks == null)
            {
                return;
            }

            foreach (Action callback in callbacks.GetInvocationList())
            {
                try
                {
                    callback();
                }
                catch (Exception exception)
                {
                    Log.Error("FairyGUI ET runtime shutdown callback failed: {0}", exception);
                }
            }
        }

        /// <summary>
        /// 预热并常驻一个 FairyGUI 包（含依赖闭包）。已常驻时直接返回。
        /// 常驻后窗体全部关闭也不会卸载包，重新打开可省去 AddPackage 与纹理重建。
        /// </summary>
        public async UniTask WarmPackageAsync(
            string packageName,
            CancellationToken cancellationToken = default)
        {
            AssertMainThread(nameof(WarmPackageAsync));
            GetRequiredUIManager();
            await FairyPackageManager.WarmPackageAsync(packageName, cancellationToken);
        }

        /// <summary>
        /// 解除指定包的常驻。返回是否确实解除。
        /// </summary>
        public bool ReleaseWarmPackage(string packageName)
        {
            AssertMainThread(nameof(ReleaseWarmPackage));
            return FairyPackageManager.ReleaseWarmPackage(packageName);
        }

        public bool IsPackageWarm(string packageName)
        {
            return FairyPackageManager.IsPackageWarm(packageName);
        }


        private void ReorderGroups()
        {
            if (m_Groups.Count == 0)
            {
                return;
            }

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed || root.container == null || root.container.isDisposed)
            {
                return;
            }

            Container rootContainer = root.container;
            List<FairyUIGroupHelper> groups = new List<FairyUIGroupHelper>(m_Groups.Values);
            groups.Sort((left, right) =>
            {
                int depthComparison = left.Depth.CompareTo(right.Depth);
                return depthComparison != 0
                    ? depthComparison
                    : string.CompareOrdinal(left.Name, right.Name);
            });

            int firstIndex = rootContainer.numChildren;
            foreach (FairyUIGroupHelper group in groups)
            {
                int currentIndex = rootContainer.GetChildIndex(group.Container);
                if (currentIndex >= 0 && currentIndex < firstIndex)
                {
                    firstIndex = currentIndex;
                }
            }

            for (int i = 0; i < groups.Count; i++)
            {
                rootContainer.SetChildIndex(groups[i].Container, firstIndex + i);
            }
        }

        private IUIManager GetRequiredUIManager([CallerMemberName] string member = null)
        {
            AssertMainThread(member);
            return m_Initialized && m_UIManager != null
                ? m_UIManager
                : throw new FairyUIException(
                FairyUIError.ManagerNotInitialized,
                "FairyUIManager is not initialized. Call Initialize before using it.");
        }

        /// <summary>
        /// 编辑器下校验调用线程。所有公开入口都经 <see cref="GetRequiredUIManager"/>，
        /// 因此这里一次断言即可覆盖全部转发方法；非编辑器构建被编译器移除，零开销。
        /// </summary>
        [Conditional("UNITY_EDITOR")]
        private static void AssertMainThread(string member)
        {
            if (!PlayerLoopHelper.IsMainThread)
            {
                throw new FairyUIException(
                    FairyUIError.ThreadViolation,
                    $"FairyUIManager.{member} must be called on the Unity main thread.");
            }
        }


        private void DetachUIManagerEvents(IUIManager uiManager)
        {
            if (!m_EventsAttached || uiManager == null)
            {
                return;
            }

            uiManager.OpenUIFormSuccess -= OnOpenUIFormSuccess;
            uiManager.OpenUIFormFailure -= OnOpenUIFormFailure;
            uiManager.OpenUIFormUpdate -= OnOpenUIFormUpdate;
            m_EventsAttached = false;
        }

        private void DisposeGroupHelpers()
        {
            foreach (FairyUIGroupHelper helper in m_Groups.Values)
            {
                helper.Dispose();
            }

            m_Groups.Clear();
        }


        private static bool IsUIInstancePool(ObjectPoolBase pool)
        {
            return pool != null && string.Equals(pool.Name, "UI Instance Pool", StringComparison.Ordinal);
        }


    }
}
