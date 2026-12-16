using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using FairyGUI;
using Game;
using Game.FairyGUI.Package1;
using GameFramework;
using GameFramework.UI;
using UnityEditor;
using UnityEngine;

namespace ET
{
    /// <summary>
    /// ET 真实 Fiber Remove 生命周期门禁:
    /// 在独立 fiber 的 root 上创建 UIComponent owner 并打开 FairyGUI 窗体,
    /// FiberManager.Remove 后断言窗体/Widget/包租约全部回到基线。
    ///
    /// 使用 SceneType.NetClient 是因为 EventSystem.Invoke 对无 FiberInit 处理器的
    /// SceneType 会抛异常,而 NetClient 有现成的 FiberInit_NetClient 处理器。
    /// FiberManager.Get 为 internal,测试用反射获取 fiber 以拿到其 root Scene
    /// (与 Main fiber 的 EntryEvent 流程同构:root.AddComponent&lt;UIComponent&gt; + owner 打开)。
    /// </summary>
    public static partial class FairyFiberLifecycleSmokeTest
    {
        private const string DemoAsset = "Assets/Res/UI/FairyGUI/FairyDemoForm.json";
        private const int OwnerLifecyclePressureRepeatCount = 100;
    }
}
