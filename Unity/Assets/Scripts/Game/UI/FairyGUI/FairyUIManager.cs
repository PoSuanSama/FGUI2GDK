using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using FairyGUI;
using GameFramework;
using UnityEngine;
using UnityGameFramework.Extension;
using UnityGameFramework.Runtime;

namespace Game
{
    /// <summary>
    /// FairyGUI 原生窗口管理器：直接管理 GRoot 下的界面组、窗体栈、serial 与每帧更新。
    /// 资源加载借用 GameEntry.Resource，窗口生命周期不依赖 GameFramework.UI。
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
        /// 分配 serial 之前触发一次，触发后自动清除。
        /// 只影响下一次打开；Player 构建不编译。
        /// </summary>
        public static Action<IFairyUIPresenter> AfterViewReadyForTesting;

        /// <summary>
        /// Editor 回归测试专用的每次打开钩子：在 pending 登记之后、读取 descriptor 之前等待。
        /// 不消耗、不改变真实打开流程；Player 构建不编译。
        /// </summary>
        internal static Func<string, CancellationToken, UniTask> BeforeDescriptorLoadForTesting;
#endif

        public const int DesignResolutionX = 1280;
        public const int DesignResolutionY = 720;

        private readonly Dictionary<string, FairyUIGroup> m_Groups =
            new Dictionary<string, FairyUIGroup>(StringComparer.Ordinal);
        private readonly Dictionary<int, FairyUIForm> m_LoadedForms =
            new Dictionary<int, FairyUIForm>();
        private readonly Dictionary<long, string> m_PendingOpenAssets =
            new Dictionary<long, string>();
        private bool m_Initialized;
        private int m_NextSerialId;
        private long m_NextOperationId;
        private long m_LifecycleGeneration;
        private CancellationTokenSource m_LifecycleCancellation;
        private UpdateLoopItem m_UpdateLoopItem;

        public void Initialize()
        {
            AssertMainThread(nameof(Initialize));
            if (m_Initialized)
            {
                return;
            }

            GRoot root = GRoot.inst;
            root.SetContentScaleFactor(
                DesignResolutionX,
                DesignResolutionY,
                UIContentScaler.ScreenMatchMode.MatchWidthOrHeight);

            AttachStageToBuiltinUI();

            foreach (FairyUIGroup group in m_Groups.Values)
            {
                group.Helper.AttachToRoot(root);
            }

            ReorderGroups();
            m_LifecycleCancellation?.Dispose();
            m_LifecycleCancellation = new CancellationTokenSource();
            long generation = Interlocked.Increment(ref m_LifecycleGeneration);
            m_UpdateLoopItem = new UpdateLoopItem(this, generation);
            PlayerLoopHelper.AddAction(PlayerLoopTiming.Update, m_UpdateLoopItem);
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
            EnsureInitialized();
            if (m_Groups.ContainsKey(name))
            {
                return false;
            }

            FairyUIGroup group = new FairyUIGroup(name, depth);
            m_Groups.Add(name, group);
            group.Helper.AttachToRoot(GRoot.inst);
            ReorderGroups();
            return true;
        }

        public bool HasUIGroup(string name) => name != null && m_Groups.ContainsKey(name);

        public bool HasUIForm(int serialId) => m_LoadedForms.ContainsKey(serialId);

        public bool HasUIForm(string assetName)
        {
            foreach (FairyUIForm form in m_LoadedForms.Values)
            {
                if (string.Equals(form.UIFormAssetName, assetName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 真实挂起中的窗体打开数量。窗体成功挂入分组前不会分配 serialId。
        /// </summary>
        public int LoadingUIFormCount => m_PendingOpenAssets.Count;

        /// <summary>
        /// 保留 GF 风格签名。serialId 只在窗体加载完成并挂入分组时分配，
        /// 因此加载阶段不存在可按 serialId 查询的窗体，此方法始终返回 false。
        /// </summary>
        public bool IsLoadingUIForm(int serialId) => false;

        public bool IsLoadingUIForm(string assetName)
        {
            foreach (string pendingAssetName in m_PendingOpenAssets.Values)
            {
                if (string.Equals(pendingAssetName, assetName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public FairyUIForm GetUIForm(int serialId)
        {
            m_LoadedForms.TryGetValue(serialId, out FairyUIForm form);
            return form;
        }

        public FairyUIForm GetUIForm(string assetName)
        {
            foreach (FairyUIForm form in m_LoadedForms.Values)
            {
                if (string.Equals(form.UIFormAssetName, assetName, StringComparison.Ordinal))
                {
                    return form;
                }
            }

            return null;
        }

        public FairyUIForm[] GetAllLoadedUIForms()
        {
            return new List<FairyUIForm>(m_LoadedForms.Values).ToArray();
        }

        /// <summary>
        /// 保留 GF 风格签名；加载阶段没有 serialId，需要加载中数量时请使用 <see cref="LoadingUIFormCount"/>。
        /// </summary>
        public int[] GetAllLoadingUIFormSerialIds() => Array.Empty<int>();

        public void CloseUIForm(int serialId)
        {
            EnsureInitialized();
            if (!m_LoadedForms.TryGetValue(serialId, out FairyUIForm form))
            {
                throw new GameFrameworkException($"Can not find UI form '{serialId}'.");
            }

            CloseFormCore(form, isShutdown: false, userData: null);
        }

        public void CloseUIForm(FairyUIForm form)
        {
            if (form == null)
            {
                throw new GameFrameworkException("UI form is invalid.");
            }

            CloseUIForm(form.SerialId);
        }

        public void RefocusUIForm(FairyUIForm form) => RefocusUIForm(form, null);

        public void RefocusUIForm(FairyUIForm form, object userData)
        {
            EnsureInitialized();
            if (form == null)
            {
                throw new GameFrameworkException("UI form is invalid.");
            }

            FairyUIGroup group = form.UIGroup;
            if (group == null || !group.Refocus(form))
            {
                throw new GameFrameworkException($"Can not find UI form '{form.SerialId}'.");
            }

            RefreshWindows();
            if (group.IsInteractive(form))
            {
                form.OnRefocus(userData);
            }
        }

        public int UIGroupCount => m_Groups.Count;

        public void Shutdown()
        {
            AssertMainThread(nameof(Shutdown));
            m_Initialized = false;
            Interlocked.Increment(ref m_LifecycleGeneration);
            m_UpdateLoopItem = null;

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

            m_PendingOpenAssets.Clear();
            try
            {
                if (m_LoadedForms.Count > 0)
                {
                    List<FairyUIForm> forms = new List<FairyUIForm>(m_LoadedForms.Values);
                    foreach (FairyUIForm form in forms)
                    {
                        try
                        {
                            CloseFormCore(form, isShutdown: true, userData: null);
                        }
                        catch (Exception exception)
                        {
                            Log.Error(
                                "Failed to close FairyGUI form '{0}' during shutdown: {1}",
                                form.SerialId,
                                exception);
                        }
                    }

                    m_LoadedForms.Clear();
                }

                // 界面组及其 GRoot 容器跨 Initialize/Shutdown 存活，重新初始化时直接复用。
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
            EnsureInitialized();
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

        private void CloseFormCore(FairyUIForm form, bool isShutdown, object userData)
        {
            m_LoadedForms.Remove(form.SerialId);
            FairyUIGroup group = form.UIGroup;
            try
            {
                group?.Remove(form);
            }
            finally
            {
                try
                {
                    form.OnClose(isShutdown, userData);
                }
                finally
                {
                    RefreshWindows();
                }
            }
        }

        /// <summary>
        /// 按全局视觉顺序（组深度、同等深度组名、组内分层栈）从顶层到底层重算所有窗体状态。
        /// 顶层变化后同步让输入服务恢复有效焦点。
        /// </summary>
        private void RefreshWindows()
        {
            bool pause = false;
            bool cover = false;
            List<FairyUIGroup> groups = GetGroupsBottomToTop();
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                groups[i].Refresh(ref pause, ref cover);
            }

            if (m_Initialized)
            {
                FairyInputService.Instance.OnWindowStackChanged();
            }
        }

        internal FairyUIForm FindTopActiveForm()
        {
            List<FairyUIGroup> groups = GetGroupsBottomToTop();
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                FairyUIForm top = groups[i].TopActiveForm;
                if (top != null)
                {
                    return top;
                }
            }

            return null;
        }

        private void UpdateForms(float elapseSeconds, float realElapseSeconds)
        {
            foreach (FairyUIGroup group in m_Groups.Values)
            {
                group.Update(elapseSeconds, realElapseSeconds);
            }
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
            List<FairyUIGroup> groups = GetGroupsBottomToTop();

            int firstIndex = rootContainer.numChildren;
            foreach (FairyUIGroup group in groups)
            {
                int currentIndex = rootContainer.GetChildIndex(group.Helper.Container);
                if (currentIndex >= 0 && currentIndex < firstIndex)
                {
                    firstIndex = currentIndex;
                }
            }

            for (int i = 0; i < groups.Count; i++)
            {
                rootContainer.SetChildIndex(groups[i].Helper.Container, firstIndex + i);
            }
        }

        private List<FairyUIGroup> GetGroupsBottomToTop()
        {
            List<FairyUIGroup> groups = new List<FairyUIGroup>(m_Groups.Values);
            groups.Sort((left, right) =>
            {
                int depthComparison = left.Depth.CompareTo(right.Depth);
                return depthComparison != 0
                    ? depthComparison
                    : string.CompareOrdinal(left.Name, right.Name);
            });
            return groups;
        }

        private void EnsureInitialized([CallerMemberName] string member = null)
        {
            AssertMainThread(member);
            if (!m_Initialized)
            {
                throw new FairyUIException(
                    FairyUIError.ManagerNotInitialized,
                    "FairyUIManager is not initialized. Call Initialize before using it.");
            }
        }

        /// <summary>
        /// 编辑器下校验调用线程；非编辑器构建被编译器移除，零开销。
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

        private sealed class UpdateLoopItem : IPlayerLoopItem
        {
            private readonly FairyUIManager m_Owner;
            private readonly long m_Generation;

            internal UpdateLoopItem(FairyUIManager owner, long generation)
            {
                m_Owner = owner;
                m_Generation = generation;
            }

            public bool MoveNext()
            {
                if (!m_Owner.m_Initialized ||
                    m_Generation != Interlocked.Read(ref m_Owner.m_LifecycleGeneration))
                {
                    return false;
                }

                m_Owner.UpdateForms(Time.deltaTime, Time.unscaledDeltaTime);
                return true;
            }
        }
    }
}
