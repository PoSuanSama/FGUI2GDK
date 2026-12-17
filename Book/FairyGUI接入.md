# FairyGUI 接入

FairyGUI 是 GDK Player UI 的唯一视图后端。GDK 运行时底座 `FairyUIManager` 是纯 C# 窗口栈，自有 `FairyUIForm` / `FairyUIGroup` 拥有 UI ID、分组、serial、多实例、深度、置顶、暂停/覆盖与每帧更新，不依赖 `GameFramework.UI`、`IUIManager`、`IUIForm`、`IUIGroup` 或 GF 对象池；仅继续借用 GF 的 `ResourceComponent` 加载资源。UI 业务统一走 ET Component/System 工作流，GameHot 侧不再初始化 FairyGUI，也不存在 Presenter 注册表或旧流程兼容层。GDK 自有代码、asmdef、资源、配置和工具不再直接使用 UGUI（零 UGUI 静态门禁为 0）。

FairyGUI XML 工程是 AI UI 流程的唯一版本化事实来源。`D:\Unity\Project\GDK_FGUI` 只是本机 FairyGUI Editor 工作副本，不能作为构建输入或长期保留未导入改动。

## 目录归属

| 内容 | 路径 |
| --- | --- |
| FairyGUI XML 事实来源 | `Design/FairyGUI/GDK_FGUI/` |
| 稳定业务契约 | `Design/FairyGUI/GDK_FGUI/settings/GDK.json` |
| 确定性 manifest | `Design/FairyGUI/GDK_FGUI/generated/GDKFairyManifest.json` |
| 本地化映射 | `Design/FairyGUI/GDK_FGUI/settings/FairyLocalization.json` |
| FGUI Agent Bridge 源码 | `External/fgui-agent-bridge/`（vendored Wilson520403 0.8.1，MIT） |
| 免安装 CLI 启动器 | `External/fgui-agent-bridge/fgui-agent.py` |
| Editor 侧插件副本 | `External/fgui-agent-bridge/plugin/`（安装到 FairyGUI 工程 `plugins/agent-bridge`） |
| 编辑器工程同步脚本 | `Tools/FairyGUI/Sync-GDKDemoToEditor.ps1` |
| XML/manifest 检查 | `Tools/FairyGUI/Test-GDKProject.ps1` |
| 工具回归测试 | `Tools/FairyGUI/Test-FairyGUITools.ps1` |
| 描述符生成 | `Tools/FairyGUI/Generate-FairyUIFormDescriptors.ps1` |
| 运行时 manifest 生成 | `Tools/FairyGUI/Generate-FairyRuntimeManifest.ps1` |
| 本地化 XML 生成 | `Tools/FairyGUI/Generate-FairyLocalizationXml.ps1` |
| Package Binder 分发表生成 | `Tools/FairyGUI/Generate-FairyPackageBinderRegistry.ps1` |
| FairyGUI/GDK 生成流水线 | `Tools/FairyGUI/Invoke-FairyGUIPipeline.ps1` |
| 发布脚本 | `Tools/FairyGUI/Publish-GDKDemo.ps1` |
| 发布产物 | `Unity/Assets/Res/UI/FairyGUI/` |
| GDK 运行时管理层 | `Unity/Assets/Scripts/Game/UI/FairyGUI/`（FairyUIManager 等） |
| ET 数据/组件/Flow（ModelView） | `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Module/UI/FairyGUI/` |
| ET 表现逻辑 System（HotfixView） | `Unity/Assets/Scripts/Game/ET/Code/HotfixView/Client/Module/UI/` |
| ET 冒烟测试 | `Unity/Assets/Scripts/Game/ET/Code/Editor/` |
| Luban 成就表 | `Design/Excel/ET/Datas/Achievement.xlsx` + `Design/Excel/ET/luban.conf` |
| 演示场景 | `Unity/Assets/FairyGUIDemo.unity`（ET 入口） |

SDK 固定为 FairyGUI Unity SDK `5.2.0`，上游提交为 `7f8555dd163bd17315f77b64907e07e735cf0ed0`，许可证为 MIT。导入内容位于 `Unity/Assets/Scripts/Library/FairyGUI/`；运行时 asmdef 增加了 `Unity.InputSystem` 引用和 `FAIRYGUI_INPUT_SYSTEM` 版本宏定义，以匹配本工程的新输入系统配置。供应商最小补丁：`UIConfig.soundRedirect` 委托（OWN001），仅新增钩子，未注入时行为不变。

## 运行时架构

### 打开链

```text
ET Flow / HotfixView System
  -> UIComponentSystem.OpenFairyUIFormAsync(owner: UIComponent, uiId, userData)
  -> FairyUIManager.OpenFairyUIFormAsync(uiId, userData, ownerToken, presenterFactory, progress)  // public；仅接受 per-open Component Presenter 工厂
  -> FairyUIFormConfigRegistry(ui_config.json 生成) + FairyUIFormDescriptor 双重校验
  -> FairyPackageManager.AcquireAsync(包租约)
  -> FairyLocalization.ApplyAsync(SetStringsSource)
  -> UIPackage.CreateObject(强类型 GComponent + BindingType 校验)
  -> FairyUIFormComponentRegistry 创建 Component Presenter(owner.AddChild<T>)
  -> UIComponent owner 绑定 CTS / owned serial
  -> FairyUIManager 纯 C# 窗口栈：分配 serial、挂入 FairyUIGroup、覆盖/暂停/置顶 Refresh、OnOpen
  -> FairyUIForm / FairyUIGroup / FairyUIGroupHelper（安全区与窗体层级）
  -> PlayerLoopTiming.Update 每帧驱动当前可见窗体 OnUpdate
```

要点：

- `FairyUIManager` 是唯一页面栈，语义对齐原 GF UIManager（serial、AddFirst 顶层、Refocus、PauseCoveredUIForm 与逐帧 `OnPause/OnResume/OnCover/OnReveal/OnDepthChanged/OnUpdate`），但全部是自有纯 C# 实现；`FairyUIForm` 不继承 GF `IUIForm`，不存在 `FairyUIFormHelper` / `FairyOpenRequest` / `FairyUIFormPendingState`。GameHot 不再初始化 FairyGUI，`HotEntry` 不承担 UI 启动职责。
- `FairyUIManager` 在 `Initialize()` 注册 `PlayerLoopHelper.AddAction(PlayerLoopTiming.Update, ...)`，每帧驱动已加载窗体更新并在 `Shutdown()` 注销；`OpenFairyUIFormAsync` 直接完成或回滚，不再通过 GF 事件/请求对象桥接。打开失败路径继续按 Context → Presenter.OnClose → View.Dispose → PackageLease 逆序释放。
- FairyGUI 视图由单一 GRoot 承载，每个 UIGroup 映射为 GRoot 下的组容器（含安全区子容器）。
- `FairyUIManager` 把 Stage 挂到 GameEntry 下 Builtin(GameFramework 实例根)的静态 `UI` 节点下；节点静态存在于 `GameFramework.prefab`，运行时不动态创建。
- UI 注册元数据来自纯文本 `Design/FairyGUI/ui_config.json`；`Generate-FairyUIFormConfig.ps1` 生成共享层 `FairyUIFormConfigRegistry`、ET 层 `UGFUIFormId`、`FairyUIFormComponentRegistryGenerated.RegisterAll()` 以及从 `AssetName` 推导的 `DescriptorAssetName`，运行时不依赖 Luban / TablesComponent。新增界面需在 JSON 中登记 ID、包/组件身份与（单实例的）`ComponentType`，生成代码以强类型 `owner.AddChild<T>()` 注册并在编译期校验类型是否存在。
- descriptor JSON 由 `ui_config.json` + FairyGUI 工程映射生成（`Generate-FairyUIFormDescriptors.ps1`），打开时校验 descriptor 身份与注册表策略未漂移。
- owner token 在打开成功后仍持续拥有窗体；取消按 serial ID 关闭，Close/Recycle/失败路径幂等释放。
- 包租约支持依赖拓扑、并发合并与逆序释放；最后租约释放后才 `UIPackage.RemovePackage`。
- Package Binder 分发表由 `Generate-FairyPackageBinderRegistry.ps1` 从 `Publish.json` 与源 manifest 生成（`FairyPackageBinderRegistry.Generated.cs`，位于共享 Game 程序集）；打开前由 Binder 统一注册 manifest 中全部扩展绑定，该文件为派生输出，不手改。

### 服务桥（FairyGUI 不直接拥有 GDK 服务）

| 桥 | 实现 | 行为 |
| --- | --- | --- |
| 本地化 | `FairyLocalization` | 打开链 AcquireAsync 后、CreateObject 前按当前语言 `SetStringsSource`，按包幂等。已知边界：vendor SDK 快照的 TranslateComponent 不翻主文本，需升级 SDK 或补丁 |
| 声音 | `FairySound` | `UIConfig.soundRedirect` 钩子把 click=10001/select=10000 重定向到 GDK UISound 组；未映射资源只诊断一次 |
| 安全区 | `FairyUIGroupHelper` | `Screen.safeArea` 像素经 contentScaleFactor 缩放 + Y 翻转换算到 GRoot 设计坐标；变化重算幂等；安全区不小于 1280×720 设计基准时窗体铺满安全区并经关系适配，小于基准时（如 16:9 4K 叠加刘海 inset）保持 1280×720 基准布局后等比缩小并居中；descriptor `fullScreen` 标记决定是否挂安全区容器；组内安全区容器固定为 child index 0，`fullScreen` 窗体按深度排在其后并作为覆盖层 |
| 输入/焦点/手柄 | `FairyInputService` | Input System 轮询方向导航 + 确认/取消映射到顶部窗体导航根；打开/关闭恢复焦点可测试，被动展示 widget 不进入按钮候选（如 `FairyInventoryItemWidget` 显式 `focusable=false`） |
| 色觉 | `FairyColorBlindness` | 语义颜色 lint；URP 下旧 ColorBlindnessEffect(OnPostRender) 不生效，Player 滤镜需新 URP RendererFeature（已记录为后续批次） |

### ET 入口

`FairyGUIBootstrap.InitializeAsync()` 是唯一初始化入口：调用生成的 `FairyUIFormComponentRegistryGenerated.RegisterAll()` 注册 `ui_config.json` 中的 UI ID -> Component 工厂，准备包 Binder，并初始化 `FairyUIManager`、声音/输入桥和 UIGroup（Default/Pop/Message/Guide/RuntimeInspector）。ET Runtime 销毁时自动清理 Component 注册表与运行时桥委托，下次启动可重新初始化。

- `UIComponent` 是 owner（per-open CTS、pending operation、owned serial/CTS），`Destroy` 固定执行 cancel pending -> close owned -> dispose CTS。
- 打开走 `UIComponent.OpenFairyUIFormAsync(uiId, userData)`，失败或取消会在 `UIComponentSystem` 内回滚并释放 CTS；`CloseFairyUIForm` 按 owned serial 关闭。
- `ModelView` 内的纯 C# Component（`FairyUIFormComponent` 子类）承载 View 字段、事件委托、状态与打开数据（`[EnableClass]`）；`HotfixView` 内的静态 System 承担业务表现与派发，不持有实例/静态字段（ET0004）。
- 视图由官方生成器输出至 `Unity/Assets/Scripts/Game/Generate/FairyGUI/Package1/`（namespace `Game.FairyGUI.Package1`），业务通过强类型成员访问；事件在 ViewReady / Open 中用 Component 的 `Listen(view.X.onClick, callback)` 绑定，框架在 OnClose 和 Dispose 时自动逆序解绑，业务不要直接调用 `EventListener.Add/Remove`。异步回调捕获 `EntityRef` 并在 owner 失效时退出。
- 已迁移界面：Demo、Inventory、ItemDetail、InventoryOverlay、RuntimeInspector、Dialog、Settings、Achievement、Hud。新增界面时在 `ui_config.json` 填写 `ComponentType` 并运行 `Generate-FairyUIFormConfig.ps1`（不要手工修改 `FairyGUIBootstrap`）；生成器同时从 `AssetName` 推导强类型 `DescriptorAssetName`，Flow 不再硬编码 descriptor 路径。单实例界面统一走 `FairyFormFlow.OpenSingleInstanceAsync(owner, uiId, new FairyFormInstanceData(owner))` / `FairyFormFlow.Close(openData)`：同 owner 已加载则置顶并返回原 serial，加载中重复打开合并，跨 owner 接管会被拒绝；单实例界面已打开或加载中时绕过 Flow 的直接打开也会被拒绝（首次打开仍可使用公开底层入口），多实例入口不得调用该 Flow。多实例详情窗由 `FairyInventoryFlow` 独立管理。
- Dialog 的暂停/恢复由 `FairyDialogFormComponent` 在 ModelView 侧调用 `Game.GameEntry.Base`；HotfixView 不直接引用 UnityGameFramework.Runtime 的 GameEntry。

### 编译期护栏（Share/Analyzer）

`Share/Analyzer` 提供 FairyGUI 编译期硬规则（全部为 Error，标记 `NotConfigurable`，不可通过 `.editorconfig` 或 `#pragma` 关闭）：

- `ET0700`：`Game` 与业务/视图程序集源码不得出现 `UnityEngine.UI`、`UnityEngine.EventSystems`、`TMPro` 的 `using` 或类型引用。Unity 会把带 `autoReferenced` 的 UGUI/TMPro 程序集自动注入编译引用，所以该规则检查源码符号使用，而不是检查元数据引用列表；
- `ET0701`：`Game`、`Game.Hot.Code`、`Game.ET.Code.Model*`、`Game.ET.Code.Hotfix*`、`Game.Hot.Loader` 不得直接调用 `FairyGUI.UIPackage` 的 `AddPackage*` / `RemovePackage*` / `CreateObject*` / `GetItemAsset*`，包生命周期、对象创建与资产提取只能由 `FairyUIManager` 统一管理；
- `ET0702`：上述业务程序集不得调用 `UnityEngine.GameObject.Find/FindWithTag/FindGameObjectsWithTag` 与 `UnityEngine.Resources.Load/LoadAsync/LoadAll`，依赖必须显式注入或经框架组件获取。
- `ET0800`：`Game.ET.Code.Hotfix*` 与 `DotNet_Hotfix` 不得直接调用 `FairyGUI.EventListener.Add/Remove`；界面绑定统一使用 ModelView Component 的 `Listen(...)`，由 `FairyUIFormComponent.OnClose/Dispose` 自动解绑。
- `ET0801`：`Game.ET.Code.Hotfix*` 与 `DotNet_Hotfix` 不得直接访问 `Game.GameEntry` / `UnityGameFramework.Runtime.GameEntry`；需要框架服务时在 ModelView Component 暴露方法（例如 `FairyDialogFormComponent.PauseGameIfRequested()`、`LSCameraComponent.UseCurrentSceneCamera()`），HotfixView 只调用组件方法。

Roslyn 的 `SuppressMessage` 不受 `NotConfigurable` 约束，因此 `ET0703` 作为守卫：检测到用 `[SuppressMessage]` 压制 `ET0700–ET0702`、`ET0800`、`ET0801`（或守卫自身）时，会在编译结束报告未被压制的硬错误。`ET0703` 的守卫范围只覆盖现有硬规则，不阻止其他无关规则的正常抑制。

分析器有独立回归测试 `Share/Analyzer.Tests`（覆盖 ET0700–ET0702、ET0703–ET0799 抑制守卫与 ET0800–ET0801，实际用例数以 `Verify-GDKGuards.ps1` 输出为准）。修改分析器后需重新构建 `Share/Analyzer` 并把 `Share.Analyzer.dll` 同步到 `Unity/Assets/Plugins/`，再由 Unity 编译验证。旧 GameHot Presenter 规则（ET0601–ET0604）与旧 Presenter 注册表已随 GameHot UI 链路移除。

## AI 编辑与 XML 契约

AI 直接修改仓库 `assets/*/*.xml`。布局、颜色、文本和非业务节点可以自由调整；包、入口组件和业务成员由 `settings/GDK.json` 固定：

| 类型 | 名称 |
| --- | --- |
| Package | `Package1` |
| Component | `MainView` |
| Button | `refreshButton` |
| Text | `statusText` |
| Text | `checkCountText` |

发布前执行：

```powershell
./Tools/FairyGUI/Test-GDKProject.ps1
./Tools/FairyGUI/Test-GDKProject.ps1 -Check
```

第一次命令完成结构检查并更新清单；第二次只读检查清单是否过期。检查覆盖重复 ID/成员名、缺失 `src/pkg`、包依赖环、无效控制器/齿轮、关系目标和稳定业务契约。改动稳定契约必须同时更新业务使用方，并在后续运行时子任务中完成 Unity 编译和运行验证。

`settings/Publish.json` 使用 FairyGUI 官方 C# generator，不维护 GDK 私有绑定编译器。当前配置为：

| 设置 | 值 |
| --- | --- |
| 生成代码 | 开启 |
| 按成员名获取 | 开启 |
| 忽略无名称节点 | 开启 |
| 类名前缀 | `UI_` |
| 成员前缀 | `m_` |
| 命名空间前缀 | `Game.FairyGUI` |
| 仓库代码路径 | `../../../Unity/Assets/Scripts/Game/Generate/FairyGUI` |

发布 `Package1` 后，官方生成器会在代码路径下创建 `Package1/`，生成类使用 `Game.FairyGUI.Package1` 命名空间和 `GetChild("成员名")` 绑定。之后运行 `Invoke-FairyGUIPipeline.ps1` 更新源 manifest、描述符及共享 `FairyPackageBinderRegistry.Generated.cs`；该分发表是派生输出，不要手动编辑。

## 仓库与 Editor 同步

先查看状态；`Status` 永远不写文件：

```powershell
./Tools/FairyGUI/Sync-GDKDemoToEditor.ps1 -Mode Status
```

常见状态及处理：

| 状态 | 含义 | 操作 |
| --- | --- | --- |
| `Equal` | 两端内容相同 | 可继续编辑或发布 |
| `RepositoryChanged` | 只有仓库变化 | `-Mode ToEditor` |
| `EditorChanged` | 只有 Editor 变化 | `-Mode FromEditor` |
| `UninitializedDifferent` | 首次建立状态且两端不同 | 明确方向并加 `-Initialize` |
| `Conflict` | 两端都在上次同步后变化 | 手工合并，脚本不会覆盖 |

仓库修改完成后同步到 Editor：

```powershell
./Tools/FairyGUI/Sync-GDKDemoToEditor.ps1 -Mode ToEditor
```

在 FairyGUI Editor 中保存的修改需要导回仓库：

```powershell
./Tools/FairyGUI/Sync-GDKDemoToEditor.ps1 -Mode FromEditor
```

任何写同步都要求 FairyGUI Editor 已关闭，避免覆盖未保存内容。预演可在 Editor 打开时执行且不会修改 XML、设置或状态文件：

```powershell
./Tools/FairyGUI/Sync-GDKDemoToEditor.ps1 -Mode ToEditor -WhatIf
```

同步状态保存在 Editor 工程的 `.gdk-sync-state.json`。哈希计算会统一换行，并把仓库相对发布路径与 Editor 绝对路径映射为逻辑占位符。`plugins/` 与 `.agent/` 不属于同步集合，脚本不会创建、覆盖或删除任何 Editor 插件或 Bridge 运行时数据。

## FGUI Agent Bridge（随仓库内置，开箱即用）

发布由 [FGUI Agent Bridge](https://github.com/Wilson520403/fgui-agent-bridge) 执行。
Bridge 仓库（Wilson520403/fgui-agent-bridge 0.8.1，MIT）已完整内置在
`External/fgui-agent-bridge/`：Python CLI/MCP 源码、FairyGUI Editor 插件、安装同步脚本
与 AI Skill。不需要外部克隆、`uv` 虚拟环境或全局安装。

### 1. 安装 Editor 侧插件

把内置插件目录复制到 FairyGUI 工程（或直接运行 bridge 自带的同步脚本）：

```powershell
# 方式 A:复制(目标工程路径按实际调整)
Copy-Item -Recurse -Force `
  External/fgui-agent-bridge/plugin `
  D:\Unity\Project\GDK_FGUI\plugins\agent-bridge

# 方式 B:用 bridge 自带的同步脚本(自动做文件对比与更新)
python External/fgui-agent-bridge/scripts/sync_to_project.py --project D:\Unity\Project\GDK_FGUI
```

安装后重新打开 FairyGUI Editor（已验证 6.1.4），插件会在工程下创建 `.agent/` 队列目录并轮询指令。

### 2. 使用免安装 CLI

`External/fgui-agent-bridge/fgui-agent.py` 免安装启动 CLI：把 `src/fairygui_agent`
加入 `sys.path` 直接运行 `cli.main`，CLI 路径只依赖 Python 3.10+ 标准库
（MCP 服务 `mcp_server.py` 才需要 `mcp` 包，按 bridge README 用 `uv sync` 安装）。
可用 `FGUI_AGENT_EXE` 环境变量或 `-AgentExecutable` 参数指向：

```powershell
$env:FGUI_AGENT_EXE = "$(Resolve-Path .)\External\fgui-agent-bridge\fgui-agent.py"
./Tools/FairyGUI/Publish-GDKDemo.ps1 `
  -PackageName Package1 `
  -EditorExecutable 'D:\Unity\FairyGUI\main\FairyGUI-Editor.exe'
```

直接调用时把本文件作为脚本传给 python（`--project` 是全局参数，须在子命令之前）：

```text
python External/fgui-agent-bridge/fgui-agent.py --project D:\Unity\Project\GDK_FGUI status
```

### 3. AI 工作流 Skill（可选）

bridge 自带 `.agents/skills/fgui-agent-bridge/SKILL.md`（含命令参考与能力清单）。
需要 AI 直接操作 FairyGUI Editor 的会话可把该 Skill 复制到宿主 `.claude/skills/` 或
`.agents/skills/`，让 AI 按技能说明调用 CLI。

## 命令行发布

无需先手动打开 FairyGUI Editor。传入 `-EditorExecutable`（或设置环境变量
`FAIRYGUI_EDITOR_PATH`）时，脚本会在 Bridge 离线时通过 vendored `fgui-agent` 自动启动
并打开编辑器，等待 Bridge 心跳恢复后继续发布；Editor 已在线时不会重复启动：

```powershell
$env:FGUI_AGENT_EXE = "$(Resolve-Path .)\External\fgui-agent-bridge\fgui-agent.py"
./Tools/FairyGUI/Publish-GDKDemo.ps1 `
  -PackageName Package1 `
  -EditorExecutable 'D:\Unity\FairyGUI\main\FairyGUI-Editor.exe'
```

也可以覆盖包、工程、输出、日志和超时参数：

```powershell
./Tools/FairyGUI/Publish-GDKDemo.ps1 `
  -AgentExecutable 'External/fgui-agent-bridge/fgui-agent.py' `
  -EditorExecutable 'D:\Unity\FairyGUI\main\FairyGUI-Editor.exe' `
  -EditorProjectPath 'D:\Unity\Project\GDK_FGUI' `
  -PackageName Package1 `
  -OutputPath 'D:\Temp\GDK FairyGUI Output' `
  -TimeoutSeconds 120
```

脚本先执行 XML lint、manifest `-Check` 和 `Sync ... -Mode Status`，然后按顺序调用
`status`（离线且配置了编辑器时用 `ping` 自动拉起，再查一次 `status`）、`ping`、`project`、
`packages`，最后只执行：

```text
fgui-agent --project D:\Unity\Project\GDK_FGUI publish --scope packages --package Package1
```

成功必须同时满足：

- Bridge 状态为 online、版本匹配、协议为 1.x 且声明 `publish` capability；
- CLI 返回 JSON 且 `success` 为 `true`；
- 输出目录存在非空的 `Package1_fui.bytes`。

最终 JSON 证据包含产物绝对路径、大小、UTC mtime，以及发布前后 SHA-256。CLI 缺失、状态过期、
包名不匹配、非零退出、JSON 无效或产物无效都会失败，不回退到 active/all 发布。

实测（2026-12-17，本机 `D:\Unity\FairyGUI\main\FairyGUI-Editor.exe` + vendored CLI 0.8.1）：`ToEditor` 同步为 `Equal` 后，`Publish-GDKDemo.ps1 -AgentExecutable External/fgui-agent-bridge/fgui-agent.py` 返回 `success=true`、gates 全部为 true，CLI publish `durationMs=190`、`Packages[0].generatedCode=true`，20 个目标文件被重写但内容不变；`Package1_fui.bytes`（SHA-256 `d6bcc2a73b46473be98df95ef187ad5437a2c2f5934fe4d1c7c76a739bd0995a`，40172 字节）与 `GDKFairyManifest.json` 发布前后哈希一致。另实测编辑器离线（无 `FairyGUI-Editor` 进程、`status` 为 `online=false`）时运行 `Publish-GDKDemo.ps1 -EditorExecutable 'D:\Unity\FairyGUI\main\FairyGUI-Editor.exe'`：脚本自动启动并打开工程后发布成功（`success=true`、`autoLaunchedEditor=true`，publish `durationMs=194`），产物哈希仍为 `d6bcc2...`。注意：该 FairyGUI Editor 在最小化/失焦后会暂停 Bridge 心跳，自动拉起后仍需保持交互桌面上的编辑器窗口可用，**不是无头的 headless 发布**；若 PATH 中有多个 `python` 入口，发布脚本现在取第一个可执行项。

官方 `FairyGUI-Editor.exe -batchmode -p ... -b Package1 -o ... -logFile ...` 在本机实测不可用：
日志报 `UserActionException: This feature is only avaliable in professional FairyGUI-Editor.`
（`CheckProLicense` 拦截 `BatchModeHandler.Run`），非 Pro 版不会产出包且进程会挂在提示处。
因此仓库不集成官方无头批处理；无 Pro 授权时使用上面的 Bridge 自动拉起方案。

默认产物为：

```text
Unity/Assets/Res/UI/FairyGUI/Package1_fui.bytes
```

Editor 离线且未传 `-EditorExecutable`/未设置 `FAIRYGUI_EDITOR_PATH` 时只报告可操作错误；
重新打开 FairyGUI Editor 后再重试，或传入编辑器路径让脚本自动拉起。

## 手工发布

先按上一节确认 `Status=Equal`，然后打开：

```text
D:\Unity\Project\GDK_FGUI\GDK_FGUI.fairy
```

`项目/发布设置` 已预配置为：

| 设置 | 值 |
| --- | --- |
| 发布路径 | `D:\GitHubProject\FGUI2GDK\Unity\Assets\Res\UI\FairyGUI` |
| 扩展名 | `bytes` |
| 包格式 | 使用二进制格式 |
| 描述文件压缩 | 开启 |
| 最大纹理尺寸 | `2048`（编辑器默认值） |
| 超出后自动分页 | 开启 |
| 尺寸选项 | 2 的次方幂 |
| 允许旋转 | 关闭 |
| 裁剪图片边缘空白 | 开启 |
| 发布代码 | 开启 |
| 代码路径 | `D:\GitHubProject\FGUI2GDK\Unity\Assets\Scripts\Game\Generate\FairyGUI` |
| 获取成员方式 | 按名称 |

选择 `Package1` 后点击“发布”。成功标志是同时生成非空的 `Package1_fui.bytes` 和官方 C# 绑定目录。不要把 `.objs`、Editor 缓存、临时文件或 `.gdk-sync-state.json` 加入仓库。

发布后若继续在 FairyGUI Editor 修改界面，关闭 Editor 并执行 `FromEditor`，再重新生成清单；否则 Git 中的仓库工程不是最新事实来源。发布后必须重跑描述符与本地化检查（源哈希已变化）：

```powershell
./Tools/FairyGUI/Generate-FairyUIFormDescriptors.ps1 -Check
./Tools/FairyGUI/Generate-FairyLocalizationXml.ps1 -Check
```

## 事实来源与派生输出

可以直接修改的事实来源：

- `Design/FairyGUI/GDK_FGUI/assets/**/*.xml`
- `Design/FairyGUI/GDK_FGUI/settings/GDK.json`、`Publish.json`、`FairyLocalization.json`
- `Design/FairyGUI/ui_config.json`（UI 注册与界面 ID 的唯一事实来源；修改后运行 `Generate-FairyUIFormConfig.ps1`，不手改生成物）
- `Design/Excel/ET/luban.conf`、`Design/Excel/ET/Datas/Achievement.xlsx` 等 Luban 文本输入（修改后经 Luban 导出，不手改生成物）
- `Tools/FairyGUI/*.ps1` 和生成器模板
- ET ModelView 的 UI Data / Component / Flow 与 HotfixView 的 System 源码

不得手工修补的派生输出：

- `Design/FairyGUI/GDK_FGUI/generated/GDKFairyManifest.json`
- `Unity/Assets/Res/UI/FairyGUI/*_fui.bytes`
- `Unity/Assets/Res/UI/FairyGUI/*.json`（descriptor / manifest / localization manifest / strings XML）
- `Unity/Assets/Scripts/Game/Generate/FairyGUI/**`（FairyGUI 官方 C# 绑定）
- `Unity/Assets/Scripts/Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs`
- `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/UGFUIFormId.cs`
- `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/FairyUIFormComponentRegistry.Generated.cs`
- Luban 生成的 `DR*`、`DT*` 和 JSON/binary 数据

规则：先改来源，再运行官方工具/仓库生成器；来源和派生输出作为同一逻辑批次审查。

## 运行演示

在 Unity 中以 `UNITY_ET` 模式打开 `Assets/FairyGUIDemoET.unity` 并进入 PlayMode。`EntryEvent3_InitClient` 装配 `UIComponent` 后调用 `await FairyGUIBootstrap.InitializeAsync()`，再经 `await uiComponent.OpenFairyUIFormAsync(UGFUIFormId.FairyDemoForm, uiComponent)` 打开 Demo。场景与启动链均为 ET，不再需要 GameHot 初始化或双符号模式。

界面出现后点击“刷新状态”可验证 FairyGUI 输入事件和 FairyGUI 窗体生命周期。Console 会输出 `ET FairyGUI demo form opened through the Component/System chain.`，界面计数同步递增。该启动链下可继续打开背包、详情浮窗、Dialog、Settings、Achievement、Hud 等 ET 界面。

## 验证

统一确定性守卫（与 `.github/workflows/gdk-guards.yml` 使用同一入口）：分析器回归测试 + 生成配置漂移检查 + FairyGUI 生成 descriptor 漂移检查（`Generate-FairyUIFormDescriptors.ps1 -Check`，`-SkipGuard` 不会跳过它）+ 变更路径守卫：

```powershell
pwsh -NoProfile -File ./Tools/Shell/Verify-GDKGuards.ps1
```

工具确定性：

```powershell
pwsh -NoProfile -File ./Tools/FairyGUI/Test-FairyGUITools.ps1
pwsh -NoProfile -File ./Tools/FairyGUI/Generate-FairyUIFormConfig.ps1 -Check
pwsh -NoProfile -File ./Tools/FairyGUI/Test-GDKProject.ps1 -Check
pwsh -NoProfile -File ./Tools/FairyGUI/Generate-FairyUIFormDescriptors.ps1 -Check
pwsh -NoProfile -File ./Tools/FairyGUI/Generate-FairyRuntimeManifest.ps1 -Check
pwsh -NoProfile -File ./Tools/FairyGUI/Generate-FairyLocalizationXml.ps1 -Check
pwsh -NoProfile -File ./Tools/FairyGUI/Generate-FairyPackageBinderRegistry.ps1 -Check
```

Unity 冒烟（经 Unity Agent Bridge 的 AgentCallable）：

- `FairyInventorySmokeTest`、`FairyFiberLifecycleSmokeTest`、`FairyFormsSmokeTest`（成就/对话框/HUD/设置）、`FairyLocalizationSmokeTest`、`FairySoundSmokeTest`、`FairySafeAreaSmokeTest`、`FairyInputSmokeTest`、`FairyColorBlindnessSmokeTest`、`FairyUIFormSkeletonSelfCheck`（EditMode）

Player：`Game.Editor.FairyGUIDemoAgent.BuildWindows64PlayerPkg` 执行 HybridCLR 安装（缺失时）→ Do All → 资源构建 → Launcher 场景 IL2CPP Player 构建，输出 `Temp/Pkg/Windows64`。构建后启动 `GameDevelopmentKit.exe` 验证热更域加载与 FairyGUI 界面打开。

零 UGUI 静态门禁：

```powershell
rg -n "using UnityEngine\.UI|UnityEngine\.UI|CanvasScaler|GraphicRaycaster|RectTransform" `
  Unity/Assets/Scripts/Game Unity/Assets/Res -g "*.cs" -g "*.asmdef" -g "*.prefab" -g "*.unity" -g "*.asset"
```

GDK 自有代码命中必须为 0（`com.unity.ugui` 作为 URP 官方传递依赖保留，见 `Unity/Packages/manifest.json`）。

## 阶段五：布局体检、Mock 压测与视觉基线

### 运行时布局体检（PlayMode）

`Unity/Assets/Scripts/Game/ET/Code/Editor/FairyLayoutAudit.cs` 提供两个只在 PlayMode 生效的 AgentCallable：

- `ET.FairyLayoutAudit::RunFairyLayoutAudit`：依次打开 Demo 与其余 8 个 ET 窗体，遍历每个窗体的全部 `Controller` 页并检查文本溢出、同层可交互控件重叠、控件越出窗体边界。
- `ET.FairyLayoutAudit::RunFairyLayoutAuditWithNotchMock`：额外通过 `FairyUIGroupHelper.SafeAreaOverride` 注入左右各 5% 的安全区（1600×720 下左右各 80px，安全区窗体宽度 1440；3840×2160 下左右各 192px，安全区逻辑宽度 1152，小于设计基准，页面按 1280×720 基准布局缩放 0.9 并居中），验证刘海安全区适配；全屏 HUD 与遮罩保持全屏宽度。

审计采用隐藏感知（GearDisplay/displayObject 父节点）、跳过滚动区域内部越界、自动跳过 `autoSize` 文本；运行结束自动关闭额外窗体并恢复安全区覆盖。审计带进程内单飞保护，并发调用会立即抛错而不是共用状态互相污染。报告写入 `outputs/fairygui-audit/layout-report.json`；`FairySafeAreaSmokeTest` 额外断言窄安全区下页面缩放到 0.9、居中且完整落在安全区内。

实测（Unity 6000.3.22f1，PlayMode）：

| 场景 | 分辨率 | GRoot | 窗体/快照 | 错误 |
| --- | --- | --- | --- | --- |
| 16:9 | 1280×720 | 1280×720 | 9 / 257 | 0 |
| 20:9 | 1600×720 | 1600×720 | 9 / 257 | 0 |
| 4:3 | 1024×768 | 1280×960 | 9 / 257 | 0 |
| 20:9 刘海模拟 | 1600×720 | 1600×720（安全区窗体 1440×720） | 9 / 257 | 0 |
| 16:9 | 3840×2160 | 1280×720 | 9 / 257 | 0 |
| 16:9 刘海模拟 | 3840×2160 | 1280×720（安全区逻辑 1152×720，页面缩放 0.9 居中） | 9 / 257 | 0 |

### 运行时 Mock 压测

`ET.FairyMockStressSmokeTest::RunFairyMockStressTest`：对话框注入超长多语言标题/正文/按钮文案并验证 Mode=3 回调；设置模型注入负音量与超上限音量/亮度验证滑块钳制；物品详情注入 `int.MaxValue` 数量与超长描述；HUD 连续触发四个技能后等待 1.5 秒验证冷却、法力消耗与持续伤害结算；成就规则验证 null 成就行返回 0 比例与未解锁。结束后关闭窗体并恢复设置单例。

### 多分辨率视觉基线

版本化基线位于 `Design/FairyGUI/VisualBaseline/`：3 张 Unity GameView 运行时截图与 7 份布局体检 JSON（含 3840×2160 与刘海安全区模拟）。运行 PlayMode 体检/截图时新产物写入 `outputs/fairygui-audit/`，然后与基线对比：

```powershell
pwsh -NoProfile -File Tools/FairyGUI/Compare-FairyAudit.ps1 `
  -BaselineDir Design/FairyGUI/VisualBaseline `
  -CurrentDir outputs/fairygui-audit
```

截图基线：`visual-1280x720.jpg`（16:9）、`visual-1600x720.jpg`（20:9 物理分辨率；截图使用真实 `Screen.safeArea`）、`visual-1024x768.jpg`（4:3）。`-1600x720-notch` 等安全区模拟以布局 JSON 基线覆盖。

对比规则（退出码 0 通过 / 1 失败，报告写入 `outputs/fairygui-audit/audit-diff-report.json`，差异 PNG 写入 `outputs/fairygui-audit/diff/`）：

- `layout-*.json` 忽略 `generatedAtUtc` 后按完整结构严格比较。
- 截图必须同名同尺寸；默认屏蔽左上角 `20% × 20%` 的 Editor `DEBUGGER / FPS` 易变浮层，其余像素逐点比较，单通道容差 24，变化像素比例上限 0.2%。
- 当前基线自检：3 张截图变化像素均为 0，7 份布局 JSON 全部一致。工具测试 16 条断言在 PowerShell 7.6 与 Windows PowerShell 5.1 均通过：`pwsh -NoProfile -File Tools/FairyGUI/Test-FairyVisualAudit.ps1`。

视觉核查结论：三档分辨率无爆框、无控件重叠、无层级穿透。编辑器顶部的 `DEBUGGER FPS` 浮层属于 Editor PlayMode 覆盖层，会在 GameView 截图中遮住左上角标题，不属于 UI 缺陷。可继续优化项：4:3 下页面按顶部对齐、底部留白较多；Demo 文案仍出现“UGF 界面窗体托管 / UGF 打开界面”旧表述，后续改设计源 XML 后重新走发布管线统一更新。

当前未自动化项：PlayMode 分辨率切换与 `capture_game_view` 仍通过 Unity AgentBridge 命令执行；静默发布已验证，但执行时仍需 FairyGUI Editor 运行并打开同步后的 `GDK_FGUI` 工程。
