using System;
using Cysharp.Threading.Tasks;

namespace Game
{
    /// <summary>
    /// 一次打开请求的载体。经 GF 的 userData 通道从 OpenUIForm 入口原样传到
    /// OnInit、OnOpen 和打开结果事件，取代按 serialId 关联的全局状态表。
    /// </summary>
    internal sealed class FairyOpenRequest
    {
        internal FairyOpenRequest(FairyUIFormPendingState state)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
        }

        internal FairyUIFormPendingState State { get; }

        internal object UserData => State.UserData;

        internal UniTaskCompletionSource<FairyUIForm> Completion { get; } =
            new UniTaskCompletionSource<FairyUIForm>();

        /// <summary>
        /// 可选的进度回调。仅在调用方显式传入时非空。
        /// </summary>
        internal IProgress<FairyUIOpenProgress> Progress { get; set; }

        /// <summary>
        /// 上报阶段进度。Value 单调递增，避免 GF 的资源回调导致进度回退。
        /// </summary>
        internal void ReportProgress(FairyUIOpenStage stage, float value, string packageName = null)
        {
            if (Progress == null)
            {
                return;
            }

            if (value <= m_ReportedProgress)
            {
                return;
            }

            m_ReportedProgress = value;
            Progress.Report(new FairyUIOpenProgress(stage, value, packageName));
        }

        private float m_ReportedProgress;
    }
}
