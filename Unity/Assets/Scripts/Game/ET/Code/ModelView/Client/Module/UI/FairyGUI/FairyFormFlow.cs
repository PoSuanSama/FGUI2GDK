using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Game;

namespace ET.Client
{
    /// <summary>
    /// ET 侧单实例界面的统一打开/关闭/置顶流：身份只由 UI ID 决定，
    /// descriptor 路径与是否允许多实例均来自生成的 <see cref="FairyUIFormConfig"/> 注册表。
    /// 已打开时只重新聚焦并返回原 serial；同一 owner 在加载期间重复打开会合并到同一次打开。
    /// 其他 owner 不能接管或重复打开，跨 owner 调用抛出 <see cref="InvalidOperationException"/>。
    /// </summary>
    public static class FairyFormFlow
    {
        [global::ET.StaticField]
        private static readonly Dictionary<int, PendingSingleInstanceOpen> s_PendingOpens = new Dictionary<int, PendingSingleInstanceOpen>();

        [EnableClass]
        private sealed class PendingSingleInstanceOpen
        {
            public UIComponent Owner;
            public UniTaskCompletionSource<int> Completion;
            public int WaiterCount;
        }

        /// <summary>
        /// 打开或聚焦单实例界面，返回其 serial。
        /// 同一 owner 重复调用时只置顶现有窗体并返回原 serial；不同 owner 调用会被拒绝。
        /// </summary>
        public static async UniTask<int> OpenSingleInstanceAsync(
            UIComponent owner,
            int uiId,
            FairyFormInstanceData openData)
        {
            ValidateOwner(owner);
            if (openData == null)
            {
                throw new ArgumentNullException(nameof(openData));
            }
            if (!ReferenceEquals(openData.Owner, owner))
            {
                throw new ArgumentException(
                    "FairyGUI open data belongs to a different ET UIComponent than the single-instance owner.",
                    nameof(openData));
            }

            FairyUIFormConfig config = FairyUIFormConfigRegistry.GetOrDefault(uiId);
            if (config == null)
            {
                throw new InvalidOperationException(
                    $"FairyGUI UI id '{uiId}' is not configured in ui_config.json.");
            }
            if (config.AllowMultiInstance)
            {
                throw new InvalidOperationException(
                    $"FairyGUI UI id '{uiId}' ('{config.CSName}') allows multiple instances and cannot be opened through the single-instance flow.");
            }

            string descriptorAssetName = config.DescriptorAssetName;
            if (string.IsNullOrWhiteSpace(descriptorAssetName))
            {
                throw new InvalidOperationException(
                    $"FairyGUI UI id '{uiId}' ('{config.CSName}') has no descriptor asset name in the generated FairyUIFormConfig.");
            }

            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm existing = uiManager.GetUIForm(descriptorAssetName);
            if (existing != null)
            {
                if (!UIComponentFairyUIBridge.RefocusBySerialId(owner, existing.SerialId))
                {
                    throw new InvalidOperationException(
                        $"FairyGUI form '{descriptorAssetName}' is open but is not owned by this ET UIComponent.");
                }

                return existing.SerialId;
            }

            if (s_PendingOpens.TryGetValue(uiId, out PendingSingleInstanceOpen pendingOpen))
            {
                if (!ReferenceEquals(pendingOpen.Owner, owner))
                {
                    throw new InvalidOperationException(
                        $"FairyGUI form '{descriptorAssetName}' is loading and is not owned by this ET UIComponent.");
                }

                pendingOpen.WaiterCount++;
                return await pendingOpen.Completion.Task;
            }

            if (uiManager.IsLoadingUIForm(descriptorAssetName))
            {
                throw new InvalidOperationException(
                    $"FairyGUI form '{descriptorAssetName}' is already loading outside the single-instance flow.");
            }

            UniTaskCompletionSource<int> completion = new UniTaskCompletionSource<int>();
            pendingOpen = new PendingSingleInstanceOpen
            {
                Owner = owner,
                Completion = completion,
            };
            s_PendingOpens.Add(uiId, pendingOpen);
            try
            {
                FairyUIForm uiForm = await UIComponentFairyUIBridge.OpenAsync(owner, uiId, openData);
                openData.Attach(uiForm);
                ReleasePendingOpen(uiId, pendingOpen);
                completion.TrySetResult(uiForm.SerialId);
                return uiForm.SerialId;
            }
            catch (OperationCanceledException)
            {
                ReleasePendingOpen(uiId, pendingOpen);
                completion.TrySetCanceled();
                throw;
            }
            catch (Exception exception)
            {
                // 没有同 owner 的等待者时不写入未观测异常；发起方仍通过 rethrow 得到原始异常。
                ReleasePendingOpen(uiId, pendingOpen);
                if (pendingOpen.WaiterCount > 0)
                {
                    completion.TrySetException(exception);
                }
                else
                {
                    completion.TrySetCanceled();
                }

                throw;
            }
            finally
            {
                ReleasePendingOpen(uiId, pendingOpen);
            }
        }

        private static void ReleasePendingOpen(int uiId, PendingSingleInstanceOpen pendingOpen)
        {
            if (s_PendingOpens.TryGetValue(uiId, out PendingSingleInstanceOpen current) &&
                ReferenceEquals(current, pendingOpen))
            {
                s_PendingOpens.Remove(uiId);
            }
        }

        public static void Close(FairyFormInstanceData openData)
        {
            FairyUIForm uiForm = openData?.UIForm;
            UIComponent owner = openData?.Owner;
            if (uiForm != null && owner != null)
            {
                UIComponentFairyUIBridge.CloseBySerialId(owner, uiForm.SerialId);
            }
        }

        public static void ValidateOwner(UIComponent owner)
        {
            if (owner == null || owner.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(UIComponent));
            }
        }
    }
}
