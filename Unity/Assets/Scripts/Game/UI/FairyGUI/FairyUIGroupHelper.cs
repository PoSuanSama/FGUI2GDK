using System;
using System.Collections.Generic;
using FairyGUI;
using GameFramework.UI;
using UnityEngine;

namespace Game
{
    /// <summary>
    /// FairyGUI 原生的界面组辅助器(design §10.3):
    /// 一个挂在 GRoot 下的全屏显示容器,内含一个安全区容器。
    /// 安全区容器按 Screen.safeArea 换算到 GRoot 设计坐标(Y 轴翻转、
    /// 除以 contentScaleFactor),方向/安全区变化时统一重算;
    /// 界面默认挂安全区容器(页面经 FairyGUI 关系适配),全屏界面(descriptor
    /// fullScreen)挂全屏覆盖容器。
    /// </summary>
    public sealed class FairyUIGroupHelper : IUIGroupHelper
    {
        private readonly List<GComponent> m_Forms = new List<GComponent>();
        private readonly List<GComponent> m_SafeAreaForms = new List<GComponent>();
        private readonly List<GComponent> m_FullScreenForms = new List<GComponent>();
        private readonly Container m_Container;
        private GComponent m_SafeAreaContainer;

        /// <summary>
        /// 上次应用的安全区逻辑矩形(GRoot 设计坐标),变化才重算。
        /// </summary>
        private Rect m_AppliedSafeArea = new Rect(float.NaN, float.NaN, float.NaN, float.NaN);

        /// <summary>
        /// 可选的安全区覆盖(屏幕像素)。为 null 时使用 Screen.safeArea;
        /// 自动化测试用它模拟刘海安全区,每帧同步不会把它冲掉。
        /// </summary>
        public Rect? SafeAreaOverride { get; set; }

        public FairyUIGroupHelper(string name)
        {
            Name = name;
            m_Container = new Container($"FairyUI Group - {name}");
            m_Container.onUpdate += HandleContainerUpdate;
        }

        public string Name { get; }

        public Container Container => m_Container;

        public GComponent SafeAreaContainer => m_SafeAreaContainer;

        public int Depth { get; private set; } = int.MinValue;

        public bool IsEmpty => m_Forms.Count == 0;

        public void SetDepth(int depth)
        {
            Depth = depth;
        }

        public void AttachToRoot(GRoot root)
        {
            if (root == null || root.isDisposed || root.container == null)
            {
                return;
            }

            if (!ReferenceEquals(m_Container.parent, root.container))
            {
                root.container.AddChild(m_Container);
            }

            SynchronizeWithRoot(root);
        }

        public void AddForm(GComponent form, int depthInUIGroup)
        {
            AddForm(form, depthInUIGroup, attachToSafeArea: true);
        }

        /// <summary>
        /// 把窗体挂到组容器。<paramref name="attachToSafeArea"/> 为 true 时挂安全区
        /// 容器(默认,页面经关系适配安全区);false 时挂全屏容器(覆盖层/背景)。
        /// </summary>
        public void AddForm(GComponent form, int depthInUIGroup, bool attachToSafeArea)
        {
            if (form == null)
            {
                throw new ArgumentNullException(nameof(form));
            }

            if (m_Forms.Contains(form))
            {
                throw new InvalidOperationException(
                    $"FairyGUI form '{form.name}' is already attached to UI group '{Name}'.");
            }

            GComponent host = attachToSafeArea ? EnsureSafeAreaContainer() : null;
            if (host != null)
            {
                // GComponent.AddChild(GObject) 内部挂 displayObject。
                host.AddChild(form);
                ApplySafeAreaFormLayout(form);
            }
            else
            {
                m_Container.AddChild(form.displayObject);
                form.SetSize(m_Container.width, m_Container.height);
                // 全屏界面跟随 GRoot(组容器与 GRoot 同尺寸)。
                form.AddRelation(GRoot.inst, RelationType.Size);
            }

            m_Forms.Add(form);
            (attachToSafeArea ? m_SafeAreaForms : m_FullScreenForms).Add(form);
            SetFormDepth(form, depthInUIGroup);
            ReorderHostContainers();
        }

        public void RemoveForm(GComponent form)
        {
            if (form == null || !m_Forms.Remove(form))
            {
                return;
            }

            m_SafeAreaForms.Remove(form);
            m_FullScreenForms.Remove(form);

            if (!form.isDisposed)
            {
                form.RemoveRelation(GRoot.inst, RelationType.Size);
                form.RemoveRelation(m_SafeAreaContainer, RelationType.Size);
            }

            DisplayObject displayObject = form.displayObject;
            if (displayObject != null &&
                !displayObject.isDisposed &&
                (ReferenceEquals(displayObject.parent, m_Container) ||
                 (m_SafeAreaContainer != null && ReferenceEquals(displayObject.parent, m_SafeAreaContainer.displayObject))))
            {
                displayObject.parent.RemoveChild(displayObject);
            }

            ReorderHostContainers();
        }

        public void SetFormDepth(GComponent form, int depthInUIGroup)
        {
            if (form == null || !m_Forms.Contains(form))
            {
                return;
            }

            form.sortingOrder = depthInUIGroup;
            List<GComponent> siblings = ReferenceEquals(form.parent, m_SafeAreaContainer)
                ? m_SafeAreaForms
                : m_FullScreenForms;
            siblings.Sort((left, right) => left.sortingOrder.CompareTo(right.sortingOrder));
            for (int i = 0; i < siblings.Count; i++)
            {
                DisplayObject displayObject = siblings[i].displayObject;
                if (displayObject != null && displayObject.parent != null)
                {
                    int childIndex = i;
                    if (ReferenceEquals(displayObject.parent, m_Container) && m_SafeAreaContainer != null)
                    {
                        childIndex++;
                    }

                    displayObject.parent.SetChildIndex(displayObject, childIndex);
                }
            }

            ReorderHostContainers();
        }

        public void Dispose()
        {
            m_Container.onUpdate -= HandleContainerUpdate;
            if (m_SafeAreaContainer != null && !m_SafeAreaContainer.isDisposed)
            {
                m_SafeAreaContainer.Dispose();
                m_SafeAreaContainer = null;
            }

            if (!m_Container.isDisposed)
            {
                m_Container.RemoveFromParent();
                m_Container.Dispose();
            }

            m_Forms.Clear();
            m_SafeAreaForms.Clear();
            m_FullScreenForms.Clear();
        }

        private GComponent EnsureSafeAreaContainer()
        {
            if (m_SafeAreaContainer != null)
            {
                return m_SafeAreaContainer;
            }

            GComponent safeAreaContainer = new GComponent();
            safeAreaContainer.name = $"FairyUI SafeArea - {Name}";
            safeAreaContainer.SetSize(m_Container.width, m_Container.height);
            m_Container.AddChild(safeAreaContainer.displayObject);
            m_SafeAreaContainer = safeAreaContainer;
            ApplyScreenSafeArea();
            return m_SafeAreaContainer;
        }

        private void HandleContainerUpdate()
        {
            GRoot root = GRoot.inst;
            if (root != null && !root.isDisposed)
            {
                SynchronizeWithRoot(root);
            }

            if (m_SafeAreaContainer != null)
            {
                ApplyScreenSafeArea();
            }
        }

        private void SynchronizeWithRoot(GRoot root)
        {
            if (root == null || m_Container.isDisposed || root.container == null || root.container.isDisposed)
            {
                return;
            }

            m_Container.SetSize(root.width, root.height);
        }

        /// <summary>
        /// 把当前 Screen.safeArea(像素)换算到 GRoot 设计坐标并应用到安全区容器。
        /// Y 轴翻转:Unity 屏幕原点在左下,GRoot 原点在左上。
        /// 测试可经 <see cref="ApplySafeAreaRect"/> 注入任意像素矩形验证换算。
        /// </summary>
        private void ApplyScreenSafeArea()
        {
            ApplySafeAreaRect(SafeAreaOverride ?? Screen.safeArea);
        }

        /// <summary>
        /// 像素矩形 -> GRoot 设计坐标 -> 安全区容器位置/尺寸(变化才应用)。
        /// 测试经此入口注入任意像素矩形验证换算。
        /// </summary>
        public void ApplySafeAreaRect(Rect pixelSafeArea)
        {
            if (m_SafeAreaContainer == null || m_SafeAreaContainer.isDisposed)
            {
                return;
            }

            float scaleFactor = GRoot.contentScaleFactor;
            float screenWidth = Screen.width;
            float screenHeight = Screen.height;
            float containerWidth = m_Container.width;
            float containerHeight = m_Container.height;
            bool invalidSafeArea =
                !IsFinite(pixelSafeArea.xMin) || !IsFinite(pixelSafeArea.yMin) ||
                !IsFinite(pixelSafeArea.xMax) || !IsFinite(pixelSafeArea.yMax);
            if (invalidSafeArea || !IsFinite(scaleFactor) || scaleFactor <= 0f ||
                screenWidth <= 0f || screenHeight <= 0f ||
                !IsFinite(containerWidth) || containerWidth <= 0f ||
                !IsFinite(containerHeight) || containerHeight <= 0f)
            {
                return;
            }

            float pixelXMin = Mathf.Clamp(pixelSafeArea.xMin, 0f, screenWidth);
            float pixelYMin = Mathf.Clamp(pixelSafeArea.yMin, 0f, screenHeight);
            float pixelXMax = Mathf.Clamp(pixelSafeArea.xMax, pixelXMin, screenWidth);
            float pixelYMax = Mathf.Clamp(pixelSafeArea.yMax, pixelYMin, screenHeight);
            float logicalX = pixelXMin / scaleFactor;
            float logicalY = (screenHeight - pixelYMax) / scaleFactor;
            float logicalWidth = (pixelXMax - pixelXMin) / scaleFactor;
            float logicalHeight = (pixelYMax - pixelYMin) / scaleFactor;
            logicalX = Mathf.Clamp(logicalX, 0f, containerWidth);
            logicalY = Mathf.Clamp(logicalY, 0f, containerHeight);
            logicalWidth = Mathf.Min(logicalWidth, containerWidth - logicalX);
            logicalHeight = Mathf.Min(logicalHeight, containerHeight - logicalY);

            Rect logical = new Rect(logicalX, logicalY, logicalWidth, logicalHeight);
            if (logical == m_AppliedSafeArea)
            {
                return;
            }

            m_SafeAreaContainer.SetXY(logical.x, logical.y);
            m_SafeAreaContainer.SetSize(logical.width, logical.height);
            m_AppliedSafeArea = logical;
            ApplySafeAreaFormsLayout();
        }

        private void ApplySafeAreaFormsLayout()
        {
            for (int i = 0; i < m_SafeAreaForms.Count; i++)
            {
                ApplySafeAreaFormLayout(m_SafeAreaForms[i]);
            }
        }

        /// <summary>
        /// 安全区不小于 1280x720 设计基准时，窗体铺满安全区并由页面关系适配；
        /// 小于设计基准时（例如 16:9 屏幕叠加刘海 inset），固定为 1280x720 基准布局后等比缩小并居中，
        /// 避免固定像素布局在安全区宽度不足时被裁切。
        /// </summary>
        private void ApplySafeAreaFormLayout(GComponent form)
        {
            if (form == null || form.isDisposed || m_SafeAreaContainer == null || m_SafeAreaContainer.isDisposed)
            {
                return;
            }

            float hostWidth = m_SafeAreaContainer.width;
            float hostHeight = m_SafeAreaContainer.height;
            float designWidth = FairyUIManager.DesignResolutionX;
            float designHeight = FairyUIManager.DesignResolutionY;
            float fitScale = Mathf.Min(1f, hostWidth / designWidth, hostHeight / designHeight);
            if (fitScale >= 1f)
            {
                form.SetScale(1f, 1f);
                form.SetXY(0f, 0f);
                form.SetSize(hostWidth, hostHeight);
                return;
            }

            form.SetSize(designWidth, designHeight);
            form.SetScale(fitScale, fitScale);
            form.SetXY(
                (hostWidth - designWidth * fitScale) * 0.5f,
                (hostHeight - designHeight * fitScale) * 0.5f);
        }

        private void ReorderHostContainers()
        {
            if (m_SafeAreaContainer == null ||
                m_SafeAreaContainer.isDisposed ||
                m_Container.isDisposed ||
                !ReferenceEquals(m_SafeAreaContainer.displayObject.parent, m_Container))
            {
                return;
            }

            // fullScreen 作为组内覆盖层固定位于 safeArea 容器之后,不随创建顺序漂移。
            m_Container.SetChildIndex(m_SafeAreaContainer.displayObject, 0);
            for (int i = 0; i < m_FullScreenForms.Count; i++)
            {
                DisplayObject displayObject = m_FullScreenForms[i]?.displayObject;
                if (displayObject != null &&
                    !displayObject.isDisposed &&
                    ReferenceEquals(displayObject.parent, m_Container))
                {
                    m_Container.SetChildIndex(displayObject, i + 1);
                }
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
