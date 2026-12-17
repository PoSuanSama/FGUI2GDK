using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FairyGUI;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Game
{
    internal static partial class FairyPackageManager
    {
        private static bool IsCurrent(PackageState state)
        {
            return state.IsActive &&
                   s_States.TryGetValue(state.Name, out PackageState currentState) &&
                   ReferenceEquals(currentState, state);
        }

        private static void InvalidateLoadingState(PackageState state)
        {
            RemoveCurrentState(state);
            state.IsActive = false;
            state.Status = FairyPackageStatus.Releasing;
            CancellationToken loadCancellationToken = state.LoadCancellation.Token;
            CancelLoading(state);
            state.Loading?.TrySetCanceled(loadCancellationToken);
        }

        private static void ReleaseReadyState(PackageState state)
        {
            RemoveCurrentState(state);
            state.IsActive = false;
            state.Status = FairyPackageStatus.Releasing;
            CancelLoading(state);
            if (state.Package != null && UIPackage.GetByName(state.Name) == state.Package)
            {
                UIPackage.RemovePackage(state.Name);
            }

            state.Package = null;
            ReleaseAssets(state);
            state.Status = FairyPackageStatus.Unloaded;
            DisposeLoadingCancellation(state);
        }

        private static void CleanupFailedState(PackageState state)
        {
            RemoveCurrentState(state);
            state.IsActive = false;
            CancelLoading(state);
            if (state.Package != null && UIPackage.GetByName(state.Name) == state.Package)
            {
                UIPackage.RemovePackage(state.Name);
            }

            state.Package = null;
            ReleaseAssets(state);
            state.Status = FairyPackageStatus.Unloaded;
            DisposeLoadingCancellation(state);
        }

        private static void CancelLoading(PackageState state)
        {
            if (!state.LoadCancellationDisposed && !state.LoadCancellation.IsCancellationRequested)
            {
                state.LoadCancellation.Cancel();
            }
        }

        private static void DisposeLoadingCancellation(PackageState state)
        {
            if (state.LoadCancellationDisposed)
            {
                return;
            }

            state.LoadCancellation.Dispose();
            state.LoadCancellationDisposed = true;
        }

        private static void RemoveCurrentState(PackageState state)
        {
            if (s_States.TryGetValue(state.Name, out PackageState currentState) &&
                ReferenceEquals(currentState, state))
            {
                s_States.Remove(state.Name);
            }
        }

        private static void ReleaseAssets(PackageState state)
        {
            ResourceComponent resourceComponent = state.ResourceComponent;
            if (state.Descriptor != null)
            {
                UnloadAsset(resourceComponent, state.Descriptor);
                state.Descriptor = null;
            }

            foreach (UnityEngine.Object asset in state.LoadedAssets)
            {
                if (asset != null)
                {
                    UnloadAsset(resourceComponent, asset);
                }
            }

            state.LoadedAssets.Clear();
            state.ResourceComponent = null;
        }

        private static void UnloadAsset(ResourceComponent resourceComponent, UnityEngine.Object asset)
        {
            if (resourceComponent == null || asset == null)
            {
                return;
            }

            resourceComponent.UnloadAsset(asset);
#if UNITY_EDITOR
            AssetUnloadedForTesting?.Invoke(asset);
#endif
        }

        internal sealed class PackageState
        {
            internal readonly string Name;
            internal readonly long Generation;
            internal readonly List<UnityEngine.Object> LoadedAssets = new List<UnityEngine.Object>();
            internal readonly CancellationTokenSource LoadCancellation = new CancellationTokenSource();
            internal TextAsset Descriptor;
            internal UIPackage Package;
            internal UniTaskCompletionSource<UIPackage> Loading = new UniTaskCompletionSource<UIPackage>();
            internal UniTaskCompletionSource<bool> PendingAssetsDrained = new UniTaskCompletionSource<bool>();
            internal Exception LastError;
            internal Exception PendingAssetError;
            internal int PendingAssetLoads;
            internal int ReferenceCount;

            /// <summary>
            /// 常驻计数。大于 0 时引用归零也不卸载包，由 warm/白名单持有。
            /// </summary>
            internal int PinCount;

            internal bool LoadCancellationDisposed;
            internal bool IsActive = true;
            internal FairyPackageStatus Status = FairyPackageStatus.Loading;
            internal ResourceComponent ResourceComponent;

            internal PackageState(string name, long generation)
            {
                Name = name;
                Generation = generation;
            }
        }
    }
}
