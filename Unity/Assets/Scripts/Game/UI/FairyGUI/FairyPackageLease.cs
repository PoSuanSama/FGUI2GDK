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
    /// A reference-counted lease for a FairyGUI package and its dependencies.
    /// </summary>
    internal sealed class FairyPackageLease : IDisposable
    {
        private FairyPackageManager.PackageState[] m_States;
        private bool m_Pinned;

        internal FairyPackageLease(FairyPackageManager.PackageState[] states)
        {
            m_States = states;
        }

        public UIPackage Package => m_States == null || m_States.Length == 0
            ? null
            : m_States[m_States.Length - 1].Package;

        internal FairyPackageManager.PackageState[] States => m_States;

        /// <summary>
        /// 把租约覆盖的包（含依赖闭包）标记为常驻。常驻后引用归零也不卸载，
        /// 直到 <see cref="UnpinAndDispose"/> 显式解除。
        /// </summary>
        internal void MarkPinned()
        {
            FairyPackageManager.PackageState[] states = m_States;
            if (states == null || m_Pinned)
            {
                return;
            }

            m_Pinned = true;
            for (int i = 0; i < states.Length; i++)
            {
                states[i].PinCount++;
            }
        }

        /// <summary>
        /// 解除常驻并释放租约。解除后若引用计数与常驻计数均为零，包会被卸载。
        /// </summary>
        internal void UnpinAndDispose()
        {
            FairyPackageManager.PackageState[] states = m_States;
            if (states != null && m_Pinned)
            {
                m_Pinned = false;
                for (int i = 0; i < states.Length; i++)
                {
                    if (states[i].PinCount > 0)
                    {
                        states[i].PinCount--;
                    }
                }
            }

            Dispose();
        }

        public void Dispose()
        {
            FairyPackageManager.PackageState[] states = m_States;
            if (states == null)
            {
                return;
            }

            m_States = null;
            for (int i = states.Length - 1; i >= 0; i--)
            {
                FairyPackageManager.Release(states[i]);
            }
        }
    }

    internal enum FairyPackageStatus
    {
        Unloaded,
        Loading,
        Ready,
        Releasing,
    }

    internal readonly struct FairyPackageDiagnostic
    {
        internal string Name { get; }
        internal FairyPackageStatus Status { get; }
        internal long Generation { get; }
        internal int ReferenceCount { get; }
        internal int LoadedAssetCount { get; }
        internal string LastError { get; }
        internal bool IsPinned { get; }

        internal FairyPackageDiagnostic(
            string name,
            FairyPackageStatus status,
            long generation,
            int referenceCount,
            int loadedAssetCount,
            string lastError,
            bool isPinned)
        {
            Name = name;
            Status = status;
            Generation = generation;
            ReferenceCount = referenceCount;
            LoadedAssetCount = loadedAssetCount;
            LastError = lastError;
            IsPinned = isPinned;
        }
    }
}
