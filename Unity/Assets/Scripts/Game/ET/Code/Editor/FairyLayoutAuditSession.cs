using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FairyGUI;
using Game;
using UnityEngine;

namespace ET
{
    public static partial class FairyLayoutAudit
    {
        private sealed class AuditSession
        {
            private readonly LayoutReport m_Report = new LayoutReport
            {
                generatedAtUtc = DateTime.UtcNow.ToString("o"),
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                rootWidth = GRoot.inst.width,
                rootHeight = GRoot.inst.height,
            };

            private readonly Dictionary<string, LayoutFinding> m_Findings = new Dictionary<string, LayoutFinding>(StringComparer.Ordinal);
            private readonly List<ControllerEntry> m_Controllers = new List<ControllerEntry>();
            private readonly List<FairyUIGroupHelper> m_TouchedHelpers = new List<FairyUIGroupHelper>();
            private readonly bool m_NotchMock;

            private FormSummary m_Summary;
            private GComponent m_View;
            private Rect m_ViewBounds;

            public AuditSession(string scenario = "detector-self-check", bool notchMock = false)
            {
                m_NotchMock = notchMock;
                m_Report.scenario = scenario;
                m_Report.notchMock = notchMock;
            }

            public bool NotchMock => m_NotchMock;

            public LayoutReport Report => m_Report;

            public void ApplyNotchMock(FairyUIForm form)
            {
                if (!m_NotchMock)
                {
                    return;
                }

                if (form.UIGroup == null || form.UIGroup.Helper is not FairyUIGroupHelper helper)
                {
                    throw new InvalidOperationException("ET FairyGUI form has no FairyUIGroupHelper for notch mock.");
                }

                if (!m_TouchedHelpers.Contains(helper))
                {
                    m_TouchedHelpers.Add(helper);
                }

                float insetX = Screen.width * 0.05f;
                m_Report.safeAreaInsetPx = insetX;
                Rect pixelSafeArea = new Rect(insetX, 0f, Mathf.Max(1f, Screen.width - insetX * 2f), Screen.height);
                helper.SafeAreaOverride = pixelSafeArea;
            }

            public void RestoreSafeAreas()
            {
                for (int i = 0; i < m_TouchedHelpers.Count; i++)
                {
                    m_TouchedHelpers[i].SafeAreaOverride = null;
                }

                m_TouchedHelpers.Clear();
            }

            public void AuditForm(string formName, string assetPath, GComponent view)
            {
                AuditFormCore(formName, assetPath, view);
            }

            public void AuditForm(string formName, string assetPath, FairyUIForm form)
            {
                GComponent view = form.View;
                if (view == null || view.isDisposed)
                {
                    throw new InvalidOperationException($"ET FairyGUI form '{formName}' has no live view.");
                }

                AuditFormCore(formName, assetPath, view);
            }

            private void AuditFormCore(string formName, string assetPath, GComponent view)
            {
                m_Summary = new FormSummary
                {
                    form = formName,
                    asset = assetPath,
                    viewWidth = view.width,
                    viewHeight = view.height,
                };
                m_View = view;
                m_ViewBounds = GetGlobalRect(view);

                m_Controllers.Clear();
                CollectControllers(view, formName, m_Controllers);
                m_Summary.controllerCount = m_Controllers.Count;
                for (int i = 0; i < m_Controllers.Count; i++)
                {
                    m_Summary.controllerPages += m_Controllers[i].Controller.pageCount;
                }

                AuditSnapshot(formName, "baseline");

                for (int i = 0; i < m_Controllers.Count; i++)
                {
                    ControllerEntry entry = m_Controllers[i];
                    Controller controller = entry.Controller;
                    int pageCount = controller.pageCount;
                    if (pageCount <= 0)
                    {
                        continue;
                    }

                    int originalPage = controller.selectedIndex;
                    for (int page = 0; page < pageCount; page++)
                    {
                        controller.SetSelectedIndex(page);
                        string state = $"{entry.Path}/{controller.name}={page}:{controller.GetPageName(page)}";
                        AuditSnapshot(formName, state);
                    }

                    if (originalPage >= 0)
                    {
                        controller.SetSelectedIndex(originalPage);
                    }
                }

                m_Report.forms.Add(m_Summary);
                m_Report.formsAudited = m_Report.forms.Count;
                m_View = null;
                m_Summary = null;
            }

            public void FinishAndWriteReport()
            {
                m_Report.findingCount = m_Report.findings.Count;
                m_Report.errorCount = 0;
                for (int i = 0; i < m_Report.findings.Count; i++)
                {
                    if (m_Report.findings[i].severity == "error")
                    {
                        m_Report.errorCount++;
                    }
                }

                string reportDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "outputs", "fairygui-audit"));
                Directory.CreateDirectory(reportDir);
                string reportPath = Path.Combine(reportDir, "layout-report.json");
                File.WriteAllText(reportPath, JsonUtility.ToJson(m_Report, true), Encoding.UTF8);

                StringBuilder summary = new StringBuilder();
                summary.Append("FairyGUI layout audit: forms=").Append(m_Report.formsAudited)
                    .Append(", snapshots=").Append(m_Report.snapshots)
                    .Append(", errors=").Append(m_Report.errorCount)
                    .Append(", report=").Append(reportPath);
                Debug.Log(summary.ToString());

                if (m_Report.errorCount > 0)
                {
                    throw new InvalidOperationException(summary.ToString());
                }
            }

            private void AuditSnapshot(string formName, string state)
            {
                m_Report.snapshots++;
                m_Summary.snapshots++;
                CheckSiblingOverlaps(m_View, formName, state, formName);
                WalkComponentChildren(m_View, formName, state, false, formName);
            }

            private void WalkComponentChildren(GComponent component, string formName, string state, bool insideScroll, string parentPath)
            {
                for (int i = 0; i < component.numChildren; i++)
                {
                    GObject child = component.GetChildAt(i);
                    if (!IsEffectivelyVisible(child))
                    {
                        continue;
                    }

                    string path = ChildPath(component, parentPath, i);
                    ++m_Report.visibleObjects;
                    ++m_Summary.visibleObjects;

                    Rect rect = GetGlobalRect(child);
                    CheckText(child, formName, state, path, rect);
                    if (!insideScroll)
                    {
                        CheckBounds(child, formName, state, path, rect);
                    }

                    GComponent childComponent = child as GComponent;
                    if (childComponent == null)
                    {
                        continue;
                    }

                    CheckSiblingOverlaps(childComponent, formName, state, path);
                    bool childrenInsideScroll = insideScroll || childComponent.scrollPane != null;
                    WalkComponentChildren(childComponent, formName, state, childrenInsideScroll, path);
                }
            }

            private void CheckText(GObject obj, string formName, string state, string path, Rect rect)
            {
                if (obj is not GTextField textField)
                {
                    return;
                }

                string text = textField.text;
                if (string.IsNullOrEmpty(text))
                {
                    return;
                }

                AutoSizeType autoSize = textField.autoSize;
                if (autoSize == AutoSizeType.Both || autoSize == AutoSizeType.Shrink || autoSize == AutoSizeType.Ellipsis)
                {
                    return;
                }

                float width = textField.width;
                float height = textField.height;
                float textWidth = textField.textWidth;
                float textHeight = textField.textHeight;

                if (textWidth > width + TextTolerance)
                {
                    AddFinding(formName, state, "TEXT_OVERFLOW_X", path,
                        $"textWidth={textWidth:0.##} > width={width:0.##} (autoSize={autoSize}, singleLine={textField.singleLine}) text=\"{Preview(text)}\"", rect);
                }

                if (!textField.singleLine && textHeight > height + TextTolerance)
                {
                    AddFinding(formName, state, "TEXT_OVERFLOW_Y", path,
                        $"textHeight={textHeight:0.##} > height={height:0.##} (autoSize={autoSize}) text=\"{Preview(text)}\"", rect);
                }
            }

            private void CheckBounds(GObject obj, string formName, string state, string path, Rect rect)
            {
                if (rect.width <= 0.01f || rect.height <= 0.01f)
                {
                    return;
                }

                float left = m_ViewBounds.xMin - rect.xMin;
                float right = rect.xMax - m_ViewBounds.xMax;
                float top = m_ViewBounds.yMin - rect.yMin;
                float bottom = rect.yMax - m_ViewBounds.yMax;
                if (left <= BoundsTolerance && right <= BoundsTolerance && top <= BoundsTolerance && bottom <= BoundsTolerance)
                {
                    return;
                }

                AddFinding(formName, state, "OUT_OF_BOUNDS", path,
                    $"rect=({rect.x:0.##},{rect.y:0.##},{rect.width:0.##}x{rect.height:0.##}) bounds=({m_ViewBounds.x:0.##},{m_ViewBounds.y:0.##},{m_ViewBounds.width:0.##}x{m_ViewBounds.height:0.##}) over(left={left:0.##},right={right:0.##},top={top:0.##},bottom={bottom:0.##})",
                    rect);
            }

            private void CheckSiblingOverlaps(GComponent parent, string formName, string state, string parentPath)
            {
                List<InteractiveEntry> interactive = new List<InteractiveEntry>();
                for (int i = 0; i < parent.numChildren; i++)
                {
                    GObject child = parent.GetChildAt(i);
                    if (!IsEffectivelyVisible(child) || !IsInteractive(child))
                    {
                        continue;
                    }

                    interactive.Add(new InteractiveEntry(ChildPath(parent, parentPath, i), child, GetGlobalRect(child)));
                }

                for (int i = 0; i < interactive.Count; i++)
                {
                    InteractiveEntry a = interactive[i];
                    for (int j = i + 1; j < interactive.Count; j++)
                    {
                        InteractiveEntry b = interactive[j];
                        float overlapWidth = Mathf.Min(a.Rect.xMax, b.Rect.xMax) - Mathf.Max(a.Rect.xMin, b.Rect.xMin);
                        float overlapHeight = Mathf.Min(a.Rect.yMax, b.Rect.yMax) - Mathf.Max(a.Rect.yMin, b.Rect.yMin);
                        if (overlapWidth <= OverlapTolerance || overlapHeight <= OverlapTolerance)
                        {
                            continue;
                        }

                        float area = overlapWidth * overlapHeight;
                        AddFinding(formName, state, "INTERACTIVE_OVERLAP", $"{a.Path} <> {b.Path}",
                            $"interactive siblings overlap {overlapWidth:0.##}x{overlapHeight:0.##}px (area={area:0.##})", GetIntersection(a.Rect, b.Rect));
                    }
                }
            }

            private void AddFinding(string formName, string state, string code, string path, string message, Rect rect)
            {
                string key = $"{formName}|{code}|{path}|{message}";
                if (m_Findings.TryGetValue(key, out LayoutFinding existing))
                {
                    existing.occurrences++;
                    return;
                }

                LayoutFinding finding = new LayoutFinding
                {
                    severity = "error",
                    code = code,
                    form = formName,
                    state = state,
                    path = path,
                    message = message,
                    rect = rect,
                    occurrences = 1,
                };
                m_Findings.Add(key, finding);
                m_Report.findings.Add(finding);
                m_Summary.findings++;
            }

            private static void CollectControllers(GComponent component, string componentPath, List<ControllerEntry> output)
            {
                for (int i = 0; i < component.Controllers.Count; i++)
                {
                    output.Add(new ControllerEntry(componentPath, component.Controllers[i]));
                }

                for (int i = 0; i < component.numChildren; i++)
                {
                    if (component.GetChildAt(i) is not GComponent child)
                    {
                        continue;
                    }

                    string name = string.IsNullOrEmpty(child.name) ? $"#{i}" : child.name;
                    CollectControllers(child, $"{componentPath}/{name}", output);
                }
            }

            public static bool IsVisibleForProbe(GObject obj)
            {
                return IsEffectivelyVisible(obj);
            }

            private static bool IsEffectivelyVisible(GObject obj)
            {
                if (obj == null || obj.isDisposed || obj.displayObject == null)
                {
                    return false;
                }

                for (GObject current = obj; current != null; current = current.parent)
                {
                    if (!current.visible || current.alpha <= AlphaVisibleEpsilon)
                    {
                        return false;
                    }

                    // GearDisplay / Group 的隐藏不会写回 GObject.visible：隐藏对象的显示节点会从父节点摘除，
                    // 因此同时检查渲染层 visible 与挂接关系。
                    DisplayObject display = current.displayObject;
                    if (display == null || !display.visible)
                    {
                        return false;
                    }

                    if (current.parent != null && display.parent == null)
                    {
                        return false;
                    }

                    GGroup group = current.group;
                    if (group != null && (!group.visible || group.alpha <= AlphaVisibleEpsilon))
                    {
                        return false;
                    }
                }

                return true;
            }

            private static bool IsInteractive(GObject obj)
            {
                return obj is GButton || obj is GSlider || obj is GComboBox || obj is GTextInput || obj is GList;
            }

            private static Rect GetGlobalRect(GObject obj)
            {
                Vector2 topLeft = obj.LocalToGlobal(new Vector2(0f, 0f));
                Vector2 bottomRight = obj.LocalToGlobal(new Vector2(obj.width, obj.height));
                float xMin = Mathf.Min(topLeft.x, bottomRight.x);
                float yMin = Mathf.Min(topLeft.y, bottomRight.y);
                return new Rect(xMin, yMin, Mathf.Abs(bottomRight.x - topLeft.x), Mathf.Abs(bottomRight.y - topLeft.y));
            }

            private static Rect GetIntersection(Rect a, Rect b)
            {
                float xMin = Mathf.Max(a.xMin, b.xMin);
                float yMin = Mathf.Max(a.yMin, b.yMin);
                float xMax = Mathf.Min(a.xMax, b.xMax);
                float yMax = Mathf.Min(a.yMax, b.yMax);
                return new Rect(xMin, yMin, Mathf.Max(0f, xMax - xMin), Mathf.Max(0f, yMax - yMin));
            }

            private static string ChildPath(GComponent parent, string parentPath, int index)
            {
                GObject child = parent.GetChildAt(index);
                string name = string.IsNullOrEmpty(child.name) ? $"#{index}" : child.name;
                return $"{parentPath}/{name}";
            }

            private static string Preview(string text)
            {
                string flat = text.Replace("\r", " ").Replace("\n", " ");
                return flat.Length <= 32 ? flat : flat.Substring(0, 32) + "...";
            }

            private sealed class ControllerEntry
            {
                public readonly string Path;
                public readonly Controller Controller;

                public ControllerEntry(string path, Controller controller)
                {
                    Path = path;
                    Controller = controller;
                }
            }

            private sealed class InteractiveEntry
            {
                public readonly string Path;
                public readonly GObject Object;
                public readonly Rect Rect;

                public InteractiveEntry(string path, GObject obj, Rect rect)
                {
                    Path = path;
                    Object = obj;
                    Rect = rect;
                }
            }
        }
    }
}
