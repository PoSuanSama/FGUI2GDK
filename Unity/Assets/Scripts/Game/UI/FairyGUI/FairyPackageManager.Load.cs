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
    internal static partial class FairyPackageManager
    {
        private static async UniTask<FairyPackageCatalog> GetCatalogAsync(CancellationToken cancellationToken)
        {
            if (s_Catalog != null)
            {
                return s_Catalog;
            }

            UniTaskCompletionSource<FairyPackageCatalog> loading = s_CatalogLoading;
            if (loading == null)
            {
                loading =
                    new UniTaskCompletionSource<FairyPackageCatalog>();
                s_CatalogLoading = loading;
                LoadCatalogAsync(loading, s_CatalogGeneration).Forget();
            }

            cancellationToken.ThrowIfCancellationRequested();
            UniTask<FairyPackageCatalog> task = loading.Task;
            return cancellationToken.CanBeCanceled
                ? await task.AttachCancellation(cancellationToken)
                : await task;
        }

        private static async UniTaskVoid LoadCatalogAsync(
            UniTaskCompletionSource<FairyPackageCatalog> loading,
            long generation)
        {
            TextAsset manifest = null;
            ResourceComponent resourceComponent = GameEntry.Resource;
            try
            {
                if (resourceComponent == null)
                {
                    throw new FairyUIException(
                        FairyUIError.ResourceLoadFailed,
                        "FairyGUI resource component is unavailable.");
                }

                manifest = await resourceComponent.LoadAssetAsync<TextAsset>(ManifestAssetPath);
                if (manifest == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PackageManifestInvalid,
                        $"FairyGUI runtime manifest asset is missing: {ManifestAssetPath}.");
                }

                FairyPackageCatalog catalog = FairyPackageCatalog.Parse(manifest.text);
                if (generation != s_CatalogGeneration)
                {
                    loading.TrySetCanceled();
                }
                else
                {
                    s_Catalog = catalog;
                    loading.TrySetResult(catalog);
                }
            }
            catch (Exception exception)
            {
                loading.TrySetException(exception);
            }
            finally
            {
                if (manifest != null)
                {
                    UnloadAsset(resourceComponent, manifest);
                }

                if (ReferenceEquals(s_CatalogLoading, loading))
                {
                    s_CatalogLoading = null;
                }
            }
        }

        private static async UniTask<PackageState> AcquireSingleAsync(
            string packageName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UniTask<UIPackage> loadingTask = default;
            bool waitForLoad = false;
            if (!s_States.TryGetValue(packageName, out PackageState state))
            {
                state = new PackageState(packageName, ++s_NextGeneration);
                s_States.Add(packageName, state);
                state.ReferenceCount++;
                // Capture the completion task before starting the producer. A descriptor
                // failure can complete synchronously and clear state.Loading before the
                // caller reaches the await below; retaining this task preserves the root
                // exception instead of degrading it to a generic "not Ready" error.
                loadingTask = state.Loading.Task;
                waitForLoad = true;
                LoadPackageAsync(state).Forget();
            }
            else
            {
                state.ReferenceCount++;
                if (state.Status == FairyPackageStatus.Loading)
                {
                    loadingTask = state.Loading.Task;
                    waitForLoad = true;
                }
            }
            try
            {
                if (waitForLoad)
                {
                    if (cancellationToken.CanBeCanceled)
                    {
                        await loadingTask.AttachCancellation(cancellationToken);
                    }
                    else
                    {
                        await loadingTask;
                    }
                }

                if (!state.IsActive || state.Status != FairyPackageStatus.Ready || state.Package == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PackageNotReady,
                        $"FairyGUI package '{packageName}' did not reach the Ready state.");
                }

                return state;
            }
            catch
            {
                Release(state);
                throw;
            }
        }

        private static async UniTaskVoid LoadPackageAsync(PackageState state)
        {
            UniTaskCompletionSource<UIPackage> loading = state.Loading;
            try
            {
                IReadOnlyList<FairyPackageCatalog.PackageDefinition> definitions =
                    (await GetCatalogAsync(state.LoadCancellation.Token)).GetLoadOrder(state.Name);
                FairyPackageCatalog.PackageDefinition definition = definitions[definitions.Count - 1];
                string descriptorPath = definition.DescriptorAsset;
                state.ResourceComponent = GameEntry.Resource;
                if (state.ResourceComponent == null)
                {
                    throw new FairyUIException(
                        FairyUIError.ResourceLoadFailed,
                        "FairyGUI resource component is unavailable.");
                }

                TextAsset descriptor;
#if UNITY_EDITOR
                Func<ResourceComponent, string, CancellationToken, UniTask<TextAsset>> descriptorLoader =
                    DescriptorLoaderOverride;
                descriptor = descriptorLoader != null
                    ? await descriptorLoader(
                        state.ResourceComponent,
                        descriptorPath,
                        state.LoadCancellation.Token)
                    : await state.ResourceComponent.LoadAssetAsync<TextAsset>(
                        descriptorPath,
                        cancellationToken: state.LoadCancellation.Token);
#else
                descriptor = await state.ResourceComponent.LoadAssetAsync<TextAsset>(
                    descriptorPath,
                    cancellationToken: state.LoadCancellation.Token);
#endif
                state.Descriptor = descriptor;
                if (descriptor == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PackageLoadFailed,
                        $"FairyGUI package descriptor asset is missing: {descriptorPath}.");
                }

                if (!IsCurrent(state))
                {
                    throw new OperationCanceledException(state.LoadCancellation.Token);
                }

                VerifyAssetHash(state.Name, descriptorPath, descriptor.bytes);

                string assetNamePrefix = $"{PackageAssetRoot}/{state.Name}";
                UIPackage package = UIPackage.AddPackage(
                    descriptor.bytes,
                    assetNamePrefix,
                    (name, extension, type, item) => LoadPackageResourceAsync(state, name, extension, type, item));
                if (package == null)
                {
                    throw new FairyUIException(
                        FairyUIError.PackageLoadFailed,
                        $"Unable to register FairyGUI package '{state.Name}'.");
                }

                if (!IsCurrent(state))
                {
                    if (UIPackage.GetByName(state.Name) == package)
                    {
                        UIPackage.RemovePackage(state.Name);
                    }

                    throw new OperationCanceledException(state.LoadCancellation.Token);
                }

                state.Package = package;
                await WaitForPendingAssetsAsync(state, state.LoadCancellation.Token);
                if (state.PendingAssetError != null)
                {
                    throw new FairyUIException(
                        FairyUIError.ResourceLoadFailed,
                        $"Failed to load an external asset for FairyGUI package '{state.Name}'.",
                        state.PendingAssetError);
                }

                state.Status = FairyPackageStatus.Ready;
                state.LastError = null;
                loading.TrySetResult(package);
                if (state.ReferenceCount == 0 && state.IsActive)
                {
                    ReleaseReadyState(state);
                }
            }
            catch (Exception exception)
            {
                state.LastError = exception;

                if (exception is OperationCanceledException canceledException)
                {
                    loading.TrySetCanceled(canceledException.CancellationToken);
                }
                else
                {
                    loading.TrySetException(exception);
                }

                CleanupFailedState(state);
            }
            finally
            {
                if (ReferenceEquals(state.Loading, loading))
                {
                    state.Loading = null;
                }
            }
        }

        private static void LoadPackageResourceAsync(
            PackageState state,
            string name,
            string extension,
            Type type,
            PackageItem item)
        {
            if (!IsCurrent(state))
            {
                return;
            }

            if (state.PendingAssetLoads == 0)
            {
                state.PendingAssetsDrained = new UniTaskCompletionSource<bool>();
                state.PendingAssetError = null;
            }

            state.PendingAssetLoads++;
            LoadPackageResourceAsyncCore(state, name, extension, type, item).Forget();
        }

        private static async UniTask LoadPackageResourceAsyncCore(
            PackageState state,
            string name,
            string extension,
            Type type,
            PackageItem item)
        {
            ResourceComponent resourceComponent = state.ResourceComponent;
            string assetPath = null;
            UnityEngine.Object asset = null;
            bool transferred = false;
            try
            {
                assetPath = s_Catalog.ResolveRuntimeAsset(state.Name, name, extension);
                asset = await LoadAssetAsync(
                    resourceComponent,
                    assetPath,
                    type,
                    state.LoadCancellation.Token);
                VerifyAssetHash(state.Name, assetPath, asset);
                if (!IsCurrent(state) || state.Package == null)
                {
                    return;
                }

                state.LoadedAssets.Add(asset);
                transferred = true;
                item.owner.SetItemAsset(item, asset, DestroyMethod.None);
            }
            catch (OperationCanceledException) when (state.LoadCancellation.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                if (state.IsActive)
                {
                    state.LastError = exception;
                    state.PendingAssetError ??= exception;
                    Log.Error(
                        "Failed to load FairyGUI package asset '{0}' ({1}): {2}",
                        assetPath ?? Utility.Text.Format("{0}{1}", name, extension),
                        type.Name,
                        exception);
                }
            }
            finally
            {
                if (!transferred && asset != null)
                {
                    UnloadAsset(resourceComponent, asset);
                }

                state.PendingAssetLoads--;
                if (state.PendingAssetLoads == 0)
                {
                    state.PendingAssetsDrained?.TrySetResult(true);
                }
            }
        }

        private static async UniTask WaitForPendingAssetsAsync(
            PackageState state,
            CancellationToken cancellationToken)
        {
            while (state.PendingAssetLoads > 0)
            {
                UniTask<bool> task = state.PendingAssetsDrained.Task;
                if (cancellationToken.CanBeCanceled)
                {
                    await task.AttachCancellation(cancellationToken);
                }
                else
                {
                    await task;
                }
            }

            if (state.PendingAssetError != null)
            {
                throw new FairyUIException(
                    FairyUIError.ResourceLoadFailed,
                    $"Failed to load an external asset for FairyGUI package '{state.Name}'.",
                    state.PendingAssetError);
            }
        }

        private static async UniTask<UnityEngine.Object> LoadAssetAsync(
            ResourceComponent resourceComponent,
            string assetPath,
            Type type,
            CancellationToken cancellationToken)
        {
            if (resourceComponent == null)
            {
                throw new FairyUIException(
                    FairyUIError.ResourceLoadFailed,
                    "FairyGUI resource component is unavailable.");
            }

            UnityEngine.Object asset;
            if (type == typeof(Texture))
            {
                asset = await resourceComponent.LoadAssetAsync<Texture>(
                    assetPath,
                    cancellationToken: cancellationToken);
            }
            else if (type == typeof(AudioClip))
            {
                asset = await resourceComponent.LoadAssetAsync<AudioClip>(
                    assetPath,
                    cancellationToken: cancellationToken);
            }
            else if (type == typeof(TextAsset))
            {
                asset = await resourceComponent.LoadAssetAsync<TextAsset>(
                    assetPath,
                    cancellationToken: cancellationToken);
            }
            else if (type == typeof(Font))
            {
                asset = await resourceComponent.LoadAssetAsync<Font>(
                    assetPath,
                    cancellationToken: cancellationToken);
            }
            else
            {
                asset = await resourceComponent.LoadAssetAsync<UnityEngine.Object>(
                    assetPath,
                    cancellationToken: cancellationToken);
            }
#if UNITY_EDITOR
            NotifyAssetLoadedForTesting(assetPath, asset);
#endif
            return asset;
        }
    }
}
