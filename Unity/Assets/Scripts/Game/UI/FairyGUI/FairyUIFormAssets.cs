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
    /// FairyGUI 描述符与资源加载辅助：校验 Luban 注册一致性，并负责 descriptor 的无类型加载与释放。
    /// </summary>
    internal static class FairyUIFormAssets
    {
        private const string DescriptorAssetRoot = "Assets/Res/UI/FairyGUI";

        public static void ReleaseAsset(ResourceComponent resourceComponent, object asset)
        {
            if (asset is UnityEngine.Object unityAsset)
            {
                UnloadAsset(resourceComponent, unityAsset);
            }
        }

        public static void UnloadAsset(ResourceComponent resourceComponent, UnityEngine.Object asset)
        {
            if (resourceComponent == null || asset == null)
            {
                return;
            }

            resourceComponent.UnloadAsset(asset);
        }

        /// <summary>
        /// 用 GF 无类型 LoadAsset 等待加载 descriptor TextAsset。
        ///
        /// 必须无类型:GF UIManager 打开窗体时对同一 assetName 发起的是无类型加载,
        /// 对象池键为 (assetName, null)。有类型加载会产生 (assetName, typeof(TextAsset))
        /// 的第二个池键,AssetBundle 模式下同一个 Unity 对象会被 Register 两次并抛
        /// 同 key ArgumentException。取消语义与 Awaitable 扩展对齐:加载完成后取消会
        /// 释放资产再抛 OperationCanceledException,取消后迟到的结果会被释放。
        /// </summary>
        public static UniTask<TextAsset> LoadDescriptorTextAsync(
            string assetName,
            ResourceComponent resourceComponent,
            CancellationToken cancellationToken)
        {
            if (resourceComponent == null)
            {
                return UniTask.FromException<TextAsset>(
                    new FairyUIException(
                        FairyUIError.ResourceLoadFailed,
                        "FairyGUI resource component is unavailable."));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return UniTask.FromCanceled<TextAsset>(cancellationToken);
            }

            UniTaskCompletionSource<TextAsset> completion = new UniTaskCompletionSource<TextAsset>();
            TextAsset loadedAsset = null;
            bool finished = false;
            CancellationTokenRegistration cancellationRegistration = default;

            void Finish()
            {
                if (finished)
                {
                    return;
                }

                finished = true;
                cancellationRegistration.Dispose();
            }

            resourceComponent.LoadAsset(
                assetName,
                new LoadAssetCallbacks(
                    (loadedName, asset, duration, userData) =>
                    {
                        if (finished)
                        {
                            // await 已被取消或已失败,释放迟到结果。
                            UnloadAsset(resourceComponent, asset as UnityEngine.Object);
                            return;
                        }

                        if (asset is TextAsset textAsset)
                        {
                            loadedAsset = textAsset;
                            Finish();
                            completion.TrySetResult(textAsset);
                        }
                        else
                        {
                            Finish();
                            UnloadAsset(resourceComponent, asset as UnityEngine.Object);
                            completion.TrySetException(new FairyUIException(
                                FairyUIError.DescriptorLoadFailed,
                                Utility.Text.Format(
                                    "FairyGUI descriptor asset '{0}' has unexpected type '{1}'.",
                                    loadedName,
                                    asset?.GetType().FullName ?? "null")));
                        }
                    },
                    (failedName, status, errorMessage, userData) =>
                    {
                        Finish();
                        completion.TrySetException(new FairyUIException(
                            FairyUIError.DescriptorLoadFailed,
                            Utility.Text.Format(
                                "Can not load FairyGUI descriptor '{0}': {1}.",
                                failedName,
                                errorMessage)));
                    },
                    null,
                    null));

            void CancelLoad()
            {
                if (finished)
                {
                    return;
                }

                Finish();
                if (loadedAsset != null)
                {
                    UnloadAsset(resourceComponent, loadedAsset);
                    loadedAsset = null;
                }

                completion.TrySetCanceled(cancellationToken);
            }

            cancellationRegistration = cancellationToken.Register(() =>
            {
                if (PlayerLoopHelper.IsMainThread)
                {
                    CancelLoad();
                    return;
                }

                PlayerLoopHelper.AddContinuation(PlayerLoopTiming.Update, CancelLoad);
            });

            return completion.Task;
        }

        public static void ValidateDescriptor(FairyUIFormDescriptor descriptor, int uiId, FairyUIFormConfig uiForm)
        {
            if (descriptor.UiId != uiId ||
                !string.Equals(descriptor.UiAssetName, uiForm.AssetName, StringComparison.Ordinal) ||
                !string.Equals(descriptor.UiGroupName, uiForm.UIGroupName, StringComparison.Ordinal) ||
                descriptor.AllowMultiInstance != uiForm.AllowMultiInstance ||
                descriptor.PauseCoveredUIForm != uiForm.PauseCoveredUIForm)
            {
                throw new FairyUIException(
                    FairyUIError.DescriptorInvalid,
                    Utility.Text.Format("FairyGUI descriptor identity or GF policy drifted from ui_config.json entry '{0}'.", uiId));
            }
        }

        public static string GetDescriptorAssetName(string uiAssetName)
        {
            string fileName = Path.GetFileName(uiAssetName.Replace('\\', '/'));
            return $"{DescriptorAssetRoot}/{fileName}.json";
        }
    }
}
