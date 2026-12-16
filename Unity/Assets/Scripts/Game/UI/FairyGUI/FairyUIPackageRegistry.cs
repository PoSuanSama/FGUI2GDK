using System;

namespace Game
{
    /// <summary>
    /// FairyGUI 包绑定入口：打开窗体前由热更侧登记包内扩展类型。
    /// 生命周期由 ET 的 <c>FairyGUIBootstrap</c> 统一设置与清理。
    /// </summary>
    public static class FairyUIPackageRegistry
    {
        public static Action<FairyUIFormDescriptor> PreparePackage;
    }
}
