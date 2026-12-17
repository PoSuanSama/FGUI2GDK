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
    /// Loads FairyGUI packages through the GDK ResourceComponent and owns their lifetime.
    /// </summary>
    internal static partial class FairyPackageManager
    {
        private const string PackageAssetRoot = "Assets/Res/UI/FairyGUI";
        private const string ManifestAssetPath = "Assets/Res/UI/FairyGUI/GDKFairyManifest.json";

        private static readonly Dictionary<string, PackageState> s_States =
            new Dictionary<string, PackageState>(StringComparer.Ordinal);

        /// <summary>
        /// 常驻包名 → 持有中的租约。租约不释放，包因此保持 Ready。
        /// </summary>
        private static readonly Dictionary<string, FairyPackageLease> s_WarmLeases =
            new Dictionary<string, FairyPackageLease>(StringComparer.Ordinal);

        private static FairyPackageCatalog s_Catalog;
        private static UniTaskCompletionSource<FairyPackageCatalog> s_CatalogLoading;
        private static long s_NextGeneration;
        private static long s_CatalogGeneration;

#if UNITY_EDITOR
        // Editor-only failure seam used by AgentCallable lifecycle probes. Player builds
        // always use ResourceComponent directly and therefore have no test override state.
        internal static Func<
            ResourceComponent,
            string,
            CancellationToken,
            UniTask<TextAsset>> DescriptorLoaderOverride;
        internal static Action<string, UnityEngine.Object> AssetLoadedForTesting;
        internal static Action<UnityEngine.Object> AssetUnloadedForTesting;

        internal static void NotifyAssetLoadedForTesting(string assetPath, UnityEngine.Object asset)
        {
            AssetLoadedForTesting?.Invoke(assetPath, asset);
        }
#endif

        internal static async UniTask<FairyPackageLease> AcquireAsync(
            string packageName,
            CancellationToken cancellationToken = default)
        {
            AssertMainThread();
            if (string.IsNullOrWhiteSpace(packageName))
            {
                throw new ArgumentException("FairyGUI package name is required.", nameof(packageName));
            }

            cancellationToken.ThrowIfCancellationRequested();
            FairyPackageCatalog catalog = await GetCatalogAsync(cancellationToken);
            IReadOnlyList<FairyPackageCatalog.PackageDefinition> loadOrder = catalog.GetLoadOrder(packageName);
            List<PackageState> acquiredStates = new List<PackageState>(loadOrder.Count);
            try
            {
                foreach (FairyPackageCatalog.PackageDefinition package in loadOrder)
                {
                    acquiredStates.Add(await AcquireSingleAsync(package.Name, cancellationToken));
                }

                return new FairyPackageLease(acquiredStates.ToArray());
            }
            catch
            {
                for (int i = acquiredStates.Count - 1; i >= 0; i--)
                {
                    Release(acquiredStates[i]);
                }

                throw;
            }
        }

        /// <summary>
        /// 预热并常驻一个包（含其依赖闭包）。已常驻时直接返回。
        /// 预热等价于常驻：引用归零即卸载，因此「预热后立刻释放」没有意义。
        /// 不应用本地化——strings source 是全局单槽，多个包预热会互相覆盖。
        /// </summary>
        internal static async UniTask WarmPackageAsync(
            string packageName,
            CancellationToken cancellationToken = default)
        {
            AssertMainThread();
            if (string.IsNullOrWhiteSpace(packageName))
            {
                throw new ArgumentException("FairyGUI package name is required.", nameof(packageName));
            }

            if (s_WarmLeases.ContainsKey(packageName))
            {
                return;
            }

            FairyPackageLease lease = await AcquireAsync(packageName, cancellationToken);

            // await 期间可能被另一个 warm 抢先登记。
            if (s_WarmLeases.ContainsKey(packageName))
            {
                lease.Dispose();
                return;
            }

            lease.MarkPinned();
            s_WarmLeases.Add(packageName, lease);
        }

        /// <summary>
        /// 解除指定包的常驻。返回是否确实解除。
        /// </summary>
        internal static bool ReleaseWarmPackage(string packageName)
        {
            AssertMainThread();
            if (string.IsNullOrEmpty(packageName) ||
                !s_WarmLeases.TryGetValue(packageName, out FairyPackageLease lease))
            {
                return false;
            }

            s_WarmLeases.Remove(packageName);
            lease.UnpinAndDispose();
            return true;
        }

        internal static bool IsPackageWarm(string packageName)
        {
            return !string.IsNullOrEmpty(packageName) && s_WarmLeases.ContainsKey(packageName);
        }

        /// <summary>
        /// 解除全部常驻。必须在 Shutdown 之前调用，避免常驻状态跨运行时代残留。
        /// </summary>
        internal static void ClearWarmPackages()
        {
            AssertMainThread();
            if (s_WarmLeases.Count == 0)
            {
                return;
            }

            List<FairyPackageLease> leases = new List<FairyPackageLease>(s_WarmLeases.Values);
            s_WarmLeases.Clear();
            for (int i = 0; i < leases.Count; i++)
            {
                try
                {
                    leases[i].UnpinAndDispose();
                }
                catch (Exception exception)
                {
                    Log.Error("Failed to release a warm FairyGUI package: {0}", exception);
                }
            }
        }

        internal static async UniTask WaitForPendingAssetsAsync(
            FairyPackageLease packageLease,
            CancellationToken cancellationToken)
        {
            PackageState[] states = packageLease?.States;
            if (states == null)
            {
                throw new FairyUIException(
                    FairyUIError.PackageNotReady,
                    "FairyGUI package lease has no states.");
            }

            foreach (PackageState state in states)
            {
                await WaitForPendingAssetsAsync(state, cancellationToken);
            }
        }

        internal static IReadOnlyList<FairyPackageDiagnostic> GetDiagnostics()
        {
            List<FairyPackageDiagnostic> diagnostics = new List<FairyPackageDiagnostic>(s_States.Count);
            foreach (PackageState state in s_States.Values)
            {
                diagnostics.Add(new FairyPackageDiagnostic(
                    state.Name,
                    state.Status,
                    state.Generation,
                    state.ReferenceCount,
                    state.LoadedAssets.Count,
                    state.LastError?.Message,
                    state.PinCount > 0));
            }

            diagnostics.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return diagnostics;
        }

        /// <summary>
        /// 编辑器下校验调用线程。包状态表是静态且无锁的，只在主线程维护；
        /// 非编辑器构建被编译器移除，零开销。
        /// </summary>
        [Conditional("UNITY_EDITOR")]
        private static void AssertMainThread([CallerMemberName] string member = null)
        {
            if (!PlayerLoopHelper.IsMainThread)
            {
                throw new FairyUIException(
                    FairyUIError.ThreadViolation,
                    $"FairyPackageManager.{member} must be called on the Unity main thread.");
            }
        }

        internal static void Shutdown()
        {
            AssertMainThread();

            // 租约随 state 一同销毁，这里只清表；state 随后被 ReleaseReadyState 释放。
            s_WarmLeases.Clear();

            List<PackageState> states = new List<PackageState>(s_States.Values);
            foreach (PackageState state in states)
            {
                state.PinCount = 0;
                state.ReferenceCount = Math.Max(1, state.ReferenceCount);
                if (state.Status == FairyPackageStatus.Loading)
                {
                    InvalidateLoadingState(state);
                }
                else
                {
                    ReleaseReadyState(state);
                }
            }

            s_States.Clear();
            s_Catalog = null;
            s_CatalogGeneration++;
            s_CatalogLoading?.TrySetCanceled();
            s_CatalogLoading = null;
        }

        internal static IReadOnlyList<string> ValidateCatalogAndGetLoadOrder(string json, string packageName)
        {
            IReadOnlyList<FairyPackageCatalog.PackageDefinition> definitions =
                FairyPackageCatalog.Parse(json).GetLoadOrder(packageName);
            List<string> names = new List<string>(definitions.Count);
            foreach (FairyPackageCatalog.PackageDefinition definition in definitions)
            {
                names.Add(definition.Name);
            }

            return names;
        }

        internal static void ValidateDescriptorIdentity(FairyUIFormDescriptor descriptor)
        {
            if (s_Catalog == null)
            {
                throw new FairyUIException(
                    FairyUIError.PackageManifestInvalid,
                    "FairyGUI package catalog is not loaded.");
            }

            s_Catalog.ValidateDescriptorIdentity(descriptor);
        }

        internal static void VerifyAssetHash(
            string packageName,
            string assetPath,
            byte[] bytes)
        {
            if (s_Catalog == null)
            {
                throw new FairyUIException(
                    FairyUIError.PackageManifestInvalid,
                    "FairyGUI package catalog is not loaded.");
            }

            s_Catalog.VerifyAssetHash(packageName, assetPath, bytes);
        }

        internal static void VerifyAssetHash(
            string packageName,
            string assetPath,
            UnityEngine.Object asset)
        {
            if (asset is TextAsset textAsset)
            {
                VerifyAssetHash(packageName, assetPath, textAsset.bytes);
                return;
            }

            string expectedHash = s_Catalog?.GetExpectedHash(packageName, assetPath);
            if (string.IsNullOrEmpty(expectedHash))
            {
                return;
            }

            throw new FairyUIException(
                FairyUIError.PackageManifestInvalid,
                Utility.Text.Format(
                    "FairyGUI asset '{0}' for package '{1}' declares a hash, but imported type '{2}' cannot expose source bytes.",
                    assetPath,
                    packageName,
                    asset?.GetType().Name ?? "null"));
        }

        internal static void Release(PackageState state)
        {
            if (state == null || state.ReferenceCount <= 0)
            {
                return;
            }

            state.ReferenceCount--;
            if (state.ReferenceCount > 0 || !state.IsActive || state.PinCount > 0)
            {
                return;
            }

            if (state.Status == FairyPackageStatus.Loading)
            {
                InvalidateLoadingState(state);
                return;
            }

            ReleaseReadyState(state);
        }

    }
}
