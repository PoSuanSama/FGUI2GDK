using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using UnityEditor;
using UnityEngine;

namespace ET
{
    /// PlayMode 代码级布局体检：打开全部 ET 窗体，遍历每个 Controller 页，
    /// 检查文本溢出、同父可交互控件重叠与超出窗体/安全区边界，报告输出到 outputs/fairygui-audit/layout-report.json。
    /// </summary>
    public static partial class FairyLayoutAudit
    {
        private const float BoundsTolerance = 1f;
        private const float TextTolerance = 0.75f;
        private const float OverlapTolerance = 0.5f;
        private const float AlphaVisibleEpsilon = 0.001f;
        private static bool s_AuditRunning;

        private const string DemoAsset = "Assets/Res/UI/FairyGUI/FairyDemoForm.json";
        private const string AchievementAsset = "Assets/Res/UI/FairyGUI/FairyAchievementForm.json";
        private const string DialogAsset = "Assets/Res/UI/FairyGUI/Dialog.json";
        private const string HudAsset = "Assets/Res/UI/FairyGUI/FairyHudForm.json";
        private const string SettingsAsset = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";
        private const string InventoryAsset = "Assets/Res/UI/FairyGUI/FairyInventoryForm.json";
        private const string ItemDetailAsset = "Assets/Res/UI/FairyGUI/FairyItemDetailForm.json";
        private const string OverlayAsset = "Assets/Res/UI/FairyGUI/FairyInventoryOverlayForm.json";
        private const string RuntimeInspectorAsset = "Assets/Res/UI/FairyGUI/FairyRuntimeInspectorForm.json";

        [AgentCallable("FairyGUI 全窗体 PlayMode 布局体检：遍历 Controller 页检查文本溢出、可交互控件重叠与越界。", 180)]
        public static UniTask RunFairyLayoutAudit()
        {
            return RunFairyLayoutAuditExclusiveAsync(false);
        }

        [AgentCallable("FairyGUI 全窗体 PlayMode 布局体检（20:9 刘海安全区模拟）：左右各缩进 5% 安全区并校验全部窗体。", 180)]
        public static UniTask RunFairyLayoutAuditWithNotchMock()
        {
            return RunFairyLayoutAuditExclusiveAsync(true);
        }

        private static async UniTask RunFairyLayoutAuditExclusiveAsync(bool notchMock)
        {
            if (s_AuditRunning)
            {
                throw new InvalidOperationException(
                    "ET FairyGUI layout audit is already running; wait for the active audit to finish before starting another.");
            }

            s_AuditRunning = true;
            try
            {
                await RunFairyLayoutAuditCore(notchMock);
            }
            finally
            {
                s_AuditRunning = false;
            }
        }

        private static async UniTask RunFairyLayoutAuditCore(bool notchMock)
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("ET FairyGUI layout audit requires PlayMode.");
            }

            await FairyGUIBootstrap.InitializeAsync();

            FairyUIManager uiManager = FairyUIManager.Instance;
            FairyUIForm demoForm = uiManager.GetUIForm(DemoAsset);
            if (demoForm == null)
            {
                throw new InvalidOperationException("ET FairyGUI demo form is not open; the entry flow should have opened it.");
            }

            if (demoForm.Presenter is not FairyUIFormComponent demoComponent || demoComponent.IsDisposed)
            {
                throw new InvalidOperationException("ET FairyGUI demo presenter is not a live FairyUIFormComponent.");
            }

            if (demoComponent.Parent is not UIComponent owner || owner.IsDisposed)
            {
                throw new InvalidOperationException("ET FairyGUI demo component has no live UIComponent owner.");
            }

            AuditSession session = new AuditSession(notchMock ? "notch-mock" : "standard", notchMock);
            try
            {
                if (notchMock)
                {
                    session.ApplyNotchMock(demoForm);
                    await UniTask.Yield(PlayerLoopTiming.Update);
                    await UniTask.Yield(PlayerLoopTiming.Update);
                }

                VerifyDetectorRules(demoForm.View);
                session.AuditForm("FairyDemoForm", DemoAsset, demoForm);

                await AuditFlowFormAsync(session, owner, uiManager, "FairyAchievementForm", AchievementAsset,
                    () => FairyAchievementFlow.OpenAsync(owner));

                await AuditFlowFormAsync(session, owner, uiManager, "DialogForm", DialogAsset,
                    async () =>
                    {
                        DialogParams dialogParams = new DialogParams
                        {
                            Mode = 3,
                            Title = "布局体检",
                            Message = "检查全部操作按钮、长文本与分页布局。",
                            PauseGame = false,
                            ConfirmText = "确认操作",
                            CancelText = "取消操作",
                            OtherText = "其他选项",
                        };
                        await FairyDialogFlow.OpenAsync(owner, dialogParams);
                    });

                await AuditFlowFormAsync(session, owner, uiManager, "FairyHudForm", HudAsset,
                    () => FairyHudFlow.OpenAsync(owner));

                await AuditFlowFormAsync(session, owner, uiManager, "FairySettingsForm", SettingsAsset,
                    () => FairySettingsFlow.OpenAsync(owner));

                await AuditFlowFormAsync(session, owner, uiManager, "FairyInventoryForm", InventoryAsset,
                    () => FairyInventoryFlow.OpenInventoryAsync(owner));

                await AuditFlowFormAsync(session, owner, uiManager, "FairyItemDetailForm", ItemDetailAsset,
                    async () =>
                    {
                        DRInventory inventoryRow = Tables.Instance.DTInventory.DataList[0];
                        FairyInventoryItemData item = new FairyInventoryItemData(
                            inventoryRow.Id,
                            inventoryRow.Name,
                            (FairyInventoryCategory) inventoryRow.Category,
                            99,
                            inventoryRow.Description);
                        await FairyInventoryFlow.OpenDetailAsync(owner, item);
                    });

                await AuditFlowFormAsync(session, owner, uiManager, "FairyInventoryOverlayForm", OverlayAsset,
                    () => FairyInventoryFlow.OpenOverlayAsync(owner));

                await AuditFlowFormAsync(session, owner, uiManager, "FairyRuntimeInspectorForm", RuntimeInspectorAsset,
                    async () =>
                    {
                        await owner.OpenFairyUIFormAsync(UGFUIFormId.FairyRuntimeInspectorForm, owner);
                    });

                session.FinishAndWriteReport();
            }
            finally
            {
                session.RestoreSafeAreas();
                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        /// <summary>
        /// 探针自检：人为制造文本宽度溢出、可交互兄弟重叠与越界，确认检测规则确实能报出后再还原视图。
        /// </summary>
        private static void VerifyDetectorRules(GComponent view)
        {
            GTextField textField = FindVisibleTextField(view);
            if (textField == null)
            {
                throw new InvalidOperationException("Layout audit self-check could not find a visible GTextField in the demo form.");
            }

            float originalWidth = textField.width;
            try
            {
                textField.width = Mathf.Max(1f, originalWidth * 0.25f);
                textField.text = textField.text;
                AuditSession probe = new AuditSession();
                probe.AuditForm("DetectorSelfCheck", "probe://text", view);
                RequireProbeFinding(probe, "TEXT_OVERFLOW_X");
            }
            finally
            {
                textField.width = originalWidth;
                textField.text = textField.text;
            }

            GButton first;
            GButton second;
            FindSiblingButtons(view, out first, out second);
            if (first == null || second == null)
            {
                throw new InvalidOperationException("Layout audit self-check could not find two visible sibling GButtons in the demo form.");
            }

            float secondX = second.x;
            float secondY = second.y;
            try
            {
                second.x = first.x + 2f;
                second.y = first.y + 2f;
                AuditSession probe = new AuditSession();
                probe.AuditForm("DetectorSelfCheck", "probe://overlap", view);
                RequireProbeFinding(probe, "INTERACTIVE_OVERLAP");
            }
            finally
            {
                second.x = secondX;
                second.y = secondY;
            }

            GButton outOfBounds = FindOutsideScrollButton(view);
            if (outOfBounds == null)
            {
                throw new InvalidOperationException("Layout audit self-check could not find a visible GButton outside scroll regions.");
            }

            float originalX = outOfBounds.x;
            float originalY = outOfBounds.y;
            try
            {
                outOfBounds.x = view.width + 100f;
                outOfBounds.y = view.height + 100f;
                AuditSession probe = new AuditSession();
                probe.AuditForm("DetectorSelfCheck", "probe://bounds", view);
                RequireProbeFinding(probe, "OUT_OF_BOUNDS");
            }
            finally
            {
                outOfBounds.x = originalX;
                outOfBounds.y = originalY;
            }

            Debug.Log("FairyGUI layout audit detector self-check passed: TEXT_OVERFLOW_X, INTERACTIVE_OVERLAP, OUT_OF_BOUNDS.");
        }

        private static void RequireProbeFinding(AuditSession probe, string code)
        {
            for (int i = 0; i < probe.Report.findings.Count; i++)
            {
                if (probe.Report.findings[i].code == code)
                {
                    return;
                }
            }

            throw new InvalidOperationException($"Layout audit self-check did not report expected finding '{code}'.");
        }

        private static GTextField FindVisibleTextField(GObject root)
        {
            if (root is GTextField textField && !string.IsNullOrEmpty(textField.text) && textField.autoSize == AutoSizeType.None)
            {
                return textField;
            }

            if (root is not GComponent component)
            {
                return null;
            }

            for (int i = 0; i < component.numChildren; i++)
            {
                GObject child = component.GetChildAt(i);
                if (!AuditSession.IsVisibleForProbe(child))
                {
                    continue;
                }

                GTextField found = FindVisibleTextField(child);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void FindSiblingButtons(GObject root, out GButton first, out GButton second)
        {
            first = null;
            second = null;
            if (root is not GComponent component)
            {
                return;
            }

            for (int i = 0; i < component.numChildren && second == null; i++)
            {
                GObject a = component.GetChildAt(i);
                if (a is not GButton buttonA || !AuditSession.IsVisibleForProbe(buttonA))
                {
                    continue;
                }

                for (int j = i + 1; j < component.numChildren; j++)
                {
                    GObject b = component.GetChildAt(j);
                    if (b is not GButton buttonB || !AuditSession.IsVisibleForProbe(buttonB))
                    {
                        continue;
                    }

                    first = buttonA;
                    second = buttonB;
                    return;
                }
            }

            for (int i = 0; i < component.numChildren && second == null; i++)
            {
                GObject child = component.GetChildAt(i);
                if (child is GComponent childComponent && AuditSession.IsVisibleForProbe(child))
                {
                    FindSiblingButtons(childComponent, out first, out second);
                }
            }
        }

        private static GButton FindOutsideScrollButton(GObject root)
        {
            if (root is GButton button)
            {
                return button;
            }

            if (root is not GComponent component)
            {
                return null;
            }

            for (int i = 0; i < component.numChildren; i++)
            {
                GObject child = component.GetChildAt(i);
                if (!AuditSession.IsVisibleForProbe(child))
                {
                    continue;
                }

                if (child is GComponent childComponent && childComponent.scrollPane != null)
                {
                    continue;
                }

                GButton found = FindOutsideScrollButton(child);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static async UniTask AuditFlowFormAsync(
            AuditSession session,
            UIComponent owner,
            FairyUIManager uiManager,
            string formName,
            string assetPath,
            Func<UniTask> openAsync)
        {
            await openAsync();

            FairyUIForm form = uiManager.GetUIForm(assetPath);
            if (form == null)
            {
                throw new InvalidOperationException($"ET FairyGUI form '{formName}' was not open after its flow completed.");
            }

            if (session.NotchMock)
            {
                session.ApplyNotchMock(form);
            }

            await UniTask.Yield(PlayerLoopTiming.Update);
            await UniTask.Yield(PlayerLoopTiming.Update);

            try
            {
                session.AuditForm(formName, assetPath, form);
            }
            finally
            {
                if (!owner.IsDisposed && form.SerialId > 0 && uiManager.HasUIForm(form.SerialId))
                {
                    owner.CloseFairyUIForm(form.SerialId);
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }
    }
}
