using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FairyGUI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game
{
    /// <summary>
    /// FairyGUI 输入/焦点/手柄桥(阶段 D,design.md §10.4 MVP):
    /// 把 Input System 的方向键/左摇杆、Submit/Cancel 操作映射到 FairyGUI 焦点系统:
    /// - 方向:在 tabStopChildren 焦点根内按屏幕位置移动焦点;
    /// - Submit/确认:仅触发顶层可用焦点按钮的 onClick;
    /// - Cancel/返回:关闭当前最上层活跃 FairyGUI 窗体;
    /// 输入服务按窗口栈变化显式记忆与恢复每张窗体的最近有效焦点。
    ///
    /// 指针/触摸/键盘文本输入已由 FairyGUI SDK 自身支持,本服务只补手柄与键盘导航。
    /// 工程 activeInputHandler=1(仅新 Input System),统一走设备轮询。
    /// 导航/确认/取消逻辑拆成可直测方法,冒烟测试不经输入模拟即可验证。
    /// </summary>
    public sealed class FairyInputService
    {
        // UniTask removes an item only after MoveNext returns false. A per-initialize token
        // lets a stopped item retire even when the service is initialized again first.
        private sealed class PlayerLoopRegistration : IPlayerLoopItem
        {
            private readonly FairyInputService m_Owner;
            private bool m_Active;

            internal PlayerLoopRegistration(FairyInputService owner, long generation)
            {
                m_Owner = owner;
                Generation = generation;
                m_Active = true;
            }

            internal long Generation { get; }

            internal void Deactivate()
            {
                m_Active = false;
            }

            public bool MoveNext()
            {
                if (!m_Active)
                {
                    return false;
                }

                m_Active = m_Owner.MoveNext(this);
                return m_Active;
            }
        }

        public static FairyInputService Instance { get; } = new FairyInputService();

        private bool m_Initialized;
        private long m_NextRegistrationGeneration;
        private PlayerLoopRegistration m_PlayerLoopRegistration;
        private readonly Dictionary<int, DisplayObject> m_LastFocusBySerial =
            new Dictionary<int, DisplayObject>();
        private int m_TrackedTopSerial;

#if UNITY_EDITOR
        private int m_DiagnosticPollCount;

        internal bool IsInitializedForDiagnostics => m_Initialized;
        internal long ActiveRegistrationGenerationForDiagnostics =>
            m_PlayerLoopRegistration?.Generation ?? 0;
        internal int PollCountForDiagnostics => m_DiagnosticPollCount;
#endif

        /// <summary>
        /// 安装每帧轮询(bootstrap 在 FairyUIManager.Initialize 后调用一次)。
        /// </summary>
        public void Initialize()
        {
            if (m_Initialized)
            {
                return;
            }

            PlayerLoopRegistration registration = new PlayerLoopRegistration(
                this,
                ++m_NextRegistrationGeneration);
            m_PlayerLoopRegistration = registration;
            m_Initialized = true;
            try
            {
                PlayerLoopHelper.AddAction(PlayerLoopTiming.Update, registration);
                OnWindowStackChanged();
            }
            catch
            {
                registration.Deactivate();
                if (ReferenceEquals(m_PlayerLoopRegistration, registration))
                {
                    m_PlayerLoopRegistration = null;
                    m_Initialized = false;
                }

                throw;
            }
        }

        public void Shutdown()
        {
            m_Initialized = false;
            PlayerLoopRegistration registration = m_PlayerLoopRegistration;
            m_PlayerLoopRegistration = null;
            registration?.Deactivate();
            m_LastFocusBySerial.Clear();
            m_TrackedTopSerial = 0;
            Stage stage = Stage.inst;
            if (stage != null && !stage.isDisposed)
            {
                stage.SetFocus(null);
            }
        }

        private bool MoveNext(PlayerLoopRegistration registration)
        {
            if (!m_Initialized || !ReferenceEquals(m_PlayerLoopRegistration, registration))
            {
                return false;
            }

#if UNITY_EDITOR
            ++m_DiagnosticPollCount;
#endif
            PollDevices();
            return m_Initialized && ReferenceEquals(m_PlayerLoopRegistration, registration);
        }

#if UNITY_EDITOR
        internal void ResetDiagnostics()
        {
            m_DiagnosticPollCount = 0;
        }
#endif

        private void PollDevices()
        {
            Keyboard keyboard = Keyboard.current;
            Gamepad gamepad = Gamepad.current;

            int horizontal = 0;
            int vertical = 0;
            if (keyboard != null)
            {
                if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame)
                {
                    horizontal = -1;
                }
                else if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame)
                {
                    horizontal = 1;
                }

                if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.wKey.wasPressedThisFrame)
                {
                    vertical = -1;
                }
                else if (keyboard.downArrowKey.wasPressedThisFrame || keyboard.sKey.wasPressedThisFrame)
                {
                    vertical = 1;
                }
            }

            if (gamepad != null)
            {
                // 摇杆方向用边沿触发(wasPressedThisFrame):持续按住不逐帧移动焦点,
                // 回中后再次推动才再次触发,避免手柄导航每帧跳焦点。
                if (gamepad.leftStick.left.wasPressedThisFrame)
                {
                    horizontal = -1;
                }
                else if (gamepad.leftStick.right.wasPressedThisFrame)
                {
                    horizontal = 1;
                }

                if (gamepad.leftStick.up.wasPressedThisFrame)
                {
                    vertical = -1;
                }
                else if (gamepad.leftStick.down.wasPressedThisFrame)
                {
                    vertical = 1;
                }
            }

            if (horizontal != 0 || vertical != 0)
            {
                TryMoveFocus(horizontal, vertical);
            }

            bool submit = keyboard != null && (keyboard.enterKey.wasPressedThisFrame ||
                                              keyboard.numpadEnterKey.wasPressedThisFrame ||
                                              keyboard.spaceKey.wasPressedThisFrame);
            bool cancel = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            if (gamepad != null)
            {
                submit = submit || gamepad.buttonSouth.wasPressedThisFrame;
                cancel = cancel || gamepad.buttonEast.wasPressedThisFrame;
            }

            if (submit)
            {
                ConfirmFocus();
            }

            if (cancel)
            {
                CancelTopForm();
            }
        }

        /// <summary>
        /// 只在当前顶层窗体的可用按钮之间按屏幕位置移动焦点。
        /// 当前焦点缺失、失效或属于旧窗体时，回退到顶层窗体的第一个可用按钮。
        /// </summary>
        public bool TryMoveFocus(int horizontal, int vertical)
        {
            Stage stage = Stage.inst;
            if (stage == null || stage.isDisposed)
            {
                return false;
            }

            FairyUIForm top = FindTopForm();
            List<DisplayObject> candidates = CollectFocusable(top);
            if (candidates.Count == 0)
            {
                if (stage.focus != null)
                {
                    stage.SetFocus(null);
                }

                return false;
            }

            DisplayObject focused = stage.focus;
            if (focused == null || candidates.IndexOf(focused) < 0)
            {
                stage.SetFocus(candidates[0], true);
                if (stage.focus != candidates[0])
                {
                    return false;
                }

                RememberFocus(top, candidates[0]);
                return true;
            }

            DisplayObject target;
            target = MoveAmong(candidates, focused, horizontal, vertical);
            if (target == focused)
            {
                return false;
            }

            stage.SetFocus(target, true);
            if (stage.focus != target)
            {
                return false;
            }

            RememberFocus(top, target);
            return true;
        }

        /// <summary>
        /// 仅当焦点是当前顶层窗体内可见、可用、在舞台上的按钮时触发点击。
        /// </summary>
        public bool ConfirmFocus()
        {
            Stage stage = Stage.inst;
            if (stage == null || stage.isDisposed)
            {
                return false;
            }

            FairyUIForm top = FindTopForm();
            if (!TryGetButton(top, stage.focus, out GButton button))
            {
                return false;
            }

            button.onClick.Call();
            return true;
        }

        /// <summary>
        /// 关闭当前最上层已加载的 FairyGUI 窗体(弹窗焦点圈/返回键语义)。
        /// </summary>
        public bool CancelTopForm()
        {
            FairyUIForm top = FindTopForm();
            if (top == null)
            {
                return false;
            }

            FairyUIManager.Instance.CloseUIForm(top.SerialId);
            return true;
        }

        /// <summary>
        /// 找当前全局窗口栈中最顶层的活跃窗体。
        /// </summary>
        private static FairyUIForm FindTopForm()
        {
            return FairyUIManager.Instance.FindTopActiveForm();
        }

        internal void OnWindowStackChanged()
        {
            if (!m_Initialized)
            {
                return;
            }

            Stage stage = Stage.inst;
            if (stage == null || stage.isDisposed)
            {
                return;
            }

            FairyUIManager manager = FairyUIManager.Instance;
            List<int> releasedSerials = null;
            foreach (int serial in m_LastFocusBySerial.Keys)
            {
                if (manager.GetUIForm(serial) == null)
                {
                    releasedSerials ??= new List<int>();
                    releasedSerials.Add(serial);
                }
            }

            if (releasedSerials != null)
            {
                for (int i = 0; i < releasedSerials.Count; i++)
                {
                    m_LastFocusBySerial.Remove(releasedSerials[i]);
                }
            }

            FairyUIForm top = FindTopForm();
            int topSerial = top?.SerialId ?? 0;
            if (topSerial == m_TrackedTopSerial)
            {
                return;
            }

            if (m_TrackedTopSerial != 0)
            {
                FairyUIForm previous = manager.GetUIForm(m_TrackedTopSerial);
                DisplayObject focused = stage.focus;
                if (previous != null && TryGetButton(previous, focused, out _))
                {
                    m_LastFocusBySerial[previous.SerialId] = focused;
                }
            }

            m_TrackedTopSerial = topSerial;
            if (top == null)
            {
                stage.SetFocus(null);
                return;
            }

            if (m_LastFocusBySerial.TryGetValue(topSerial, out DisplayObject remembered) &&
                TryGetButton(top, remembered, out _))
            {
                stage.SetFocus(remembered);
                if (stage.focus == remembered)
                {
                    return;
                }
            }

            List<DisplayObject> candidates = CollectFocusable(top);
            stage.SetFocus(candidates.Count > 0 ? candidates[0] : null);
        }

        private void RememberFocus(FairyUIForm form, DisplayObject target)
        {
            if (form == null || target == null)
            {
                return;
            }

            m_LastFocusBySerial[form.SerialId] = target;
            m_TrackedTopSerial = form.SerialId;
        }

        private static List<DisplayObject> CollectFocusable(FairyUIForm form)
        {
            List<DisplayObject> candidates = new List<DisplayObject>();
            if (form?.View?.displayObject is Container root && !root.isDisposed)
            {
                CollectFocusableRecursive(root, form, candidates);
            }

            candidates.Sort((left, right) =>
            {
                Vector2 leftPos = left.LocalToGlobal(Vector2.zero);
                Vector2 rightPos = right.LocalToGlobal(Vector2.zero);
                int yComparison = leftPos.y.CompareTo(rightPos.y);
                return yComparison != 0 ? yComparison : leftPos.x.CompareTo(rightPos.x);
            });
            return candidates;
        }

        private static void CollectFocusableRecursive(
            Container container,
            FairyUIForm form,
            List<DisplayObject> results)
        {
            int count = container.numChildren;
            for (int i = 0; i < count; i++)
            {
                DisplayObject child = container.GetChildAt(i);
                if (child == null)
                {
                    continue;
                }

                if (child.gOwner is GButton && TryGetButton(form, child, out _))
                {
                    results.Add(child);
                }

                if (child is Container childContainer)
                {
                    CollectFocusableRecursive(childContainer, form, results);
                }
            }
        }

        private static bool TryGetButton(FairyUIForm form, DisplayObject focused, out GButton button)
        {
            button = focused?.gOwner as GButton;
            if (button == null ||
                form?.View == null ||
                focused.isDisposed ||
                button.displayObject == null ||
                button.displayObject.isDisposed ||
                !button.onStage ||
                !button.focusable)
            {
                return false;
            }

            GObject current = button;
            while (current != null)
            {
                if (current.isDisposed ||
                    current.displayObject == null ||
                    current.displayObject.isDisposed ||
                    !current.visible ||
                    !current.touchable ||
                    !current.enabled)
                {
                    return false;
                }

                if (ReferenceEquals(current, form.View))
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private static DisplayObject MoveAmong(
            List<DisplayObject> candidates,
            DisplayObject focused,
            int horizontal,
            int vertical)
        {
            int index = candidates.IndexOf(focused);
            if (index < 0)
            {
                return candidates[0];
            }

            Vector2 origin = focused.LocalToGlobal(Vector2.zero);
            bool horizontalAxis = horizontal != 0;
            int direction = horizontalAxis ? horizontal : vertical;
            float bestDistance = float.MaxValue;
            int bestIndex = index;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i == index)
                {
                    continue;
                }

                Vector2 delta = candidates[i].LocalToGlobal(Vector2.zero) - origin;
                // 主方向优先:先按输入方向过滤,再按距离取最近(主轴权重 4)。
                float primary = horizontalAxis ? delta.x : delta.y;
                float secondary = horizontalAxis ? delta.y : delta.x;
                if (primary * direction <= 0f)
                {
                    continue;
                }

                float distance = primary * primary * 4f + secondary * secondary;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            return candidates[bestIndex];
        }
    }
}
