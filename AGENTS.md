# AGENTS.md

This file provides guidance to Codex (Codex.ai/code) when working with code in this repository.

<!-- TRELLIS:START -->
# Trellis Instructions

This project is managed by Trellis. The working knowledge for AI-assisted development lives under `.trellis/`:

- `.trellis/workflow.md` - development phases, task creation, and skill routing
- `.trellis/spec/` - package- and layer-scoped coding guidelines
- `.trellis/workspace/` - per-developer journals and session traces
- `.trellis/tasks/` - active and archived PRDs, research, and context

Prefer an available Trellis command or skill over manually reproducing its workflow. Codex helpers live in `.agents/skills/` and `.codex/agents/`.

Managed by Trellis. Edits outside this block are preserved; edits inside may be overwritten by `trellis update`.
<!-- TRELLIS:END -->

## Project Overview

GameDevelopmentKit is a dual-end (client/server) game development framework for Unity. It combines:
- **Server**: ET 8.1 Framework
- **Client**: UnityGameFramework (GF) with ET modules integrated
- **Hot Reload**: HybridCLR
- **Async**: UniTask (replaces ETTask)
- **Configuration**: Luban

## 强制执行 GDK 开发工作流

在本仓库进行实现、调试、审查、验证、Unity 资源/配置操作或 Git 交付时，必须加载并遵循 `.agents/skills/gdk-development-workflow/SKILL.md` 中的 `$gdk-development-workflow`。不作工程判断的简单只读说明可以跳过。

交接前，必须运行该 Skill 的变更守卫，以及针对受影响变更面选择的验证。绝不将生成文件作为事实来源直接编辑，绝不拆分 Unity 资源及其 `.meta`，绝不声称 .NET 构建可以证明 Unity 编译或运行时行为正确。

## Build Commands

### Prerequisites
- .NET 8 SDK
- Unity 6000.3.18f1
- MongoDB (optional, for server features)
- Paid plugin: Odin Inspector

### Running in Editor
1. Open Unity project, wait for compilation
2. Open `Kit.sln` in IDE and compile (needed for tools: config export, file server, code analysis)
3. Click "Launcher" button next to Unity Play button to run ET Demo

### Building
1. Run HybridCLR hot-reload preparation (see Book/HybridCLR热更.md)
2. Use one-click build tool (see Book/一键打包.md)

## Solution Files
- `Kit.sln` - Main solution for tools and utilities
- `DotNet/DotNet.sln` - Server-side .NET projects
- `Unity/Unity.sln` - Unity C# projects

## Architecture

### Directory Structure
```
DotNet/           # Server-side .NET code
├── App/          # Application entry points
├── Core/         # Core server logic
├── Hotfix/       # Hot-reloadable server code
├── Loader/       # Loading logic
├── Model/        # Data models
└── ThirdParty/   # Third-party libraries

Share/            # Shared tools
├── Analyzer/     # Code analyzers
├── FileServer/   # Resource file server
├── Libs/         # Shared libraries
└── Tool/         # Development tools

Tools/            # Build and development tools
├── Config/       # Configuration files
├── Luban/        # Luban config tool with extensions
└── Shell/        # Build scripts

Unity/Assets/Scripts/
├── Game/         # Game-specific code
│   ├── Base/     # Base classes
│   ├── Container/# Containers (e.g., EntityContainer, ResourceContainer)
│   ├── ET/       # ET framework integration (ETUI, ETEntity)
│   │   ├── Code/                    # ET框架业务代码
│   │   │   ├── Editor/              # 编辑器代码
│   │   │   ├── Hotfix/              # 热更逻辑代码
│   │   │   │   ├── Client/          # 客户端逻辑 (Demo, LockStep, Module, Plugins)
│   │   │   │   ├── Server/          # 服务器逻辑 (Benchmark, Demo, LockStep, Module)
│   │   │   │   └── Share/           # 客户端服务器共享代码
│   │   │   ├── HotfixView/          # 热更视图逻辑
│   │   │   ├── Model/               # 数据模型
│   │   │   └── ModelView/           # 视图模型
│   │   ├── Editor/                  # ET编辑器工具
│   │   └── Loader/                  # ET初始化和加载
│   │       ├── Helper/              # 工具类 (PathHelper, UGFHelper等)
│   │       ├── Mono/                # MonoBehaviour脚本
│   │       ├── Plugins/             # 扩展插件
│   │       └── UGF/                 # UnityGameFramework集成
│   │           ├── Entity/          # ETEntity - GF Entity与ET集成
│   │           ├── UIForm/          # ETUI - GF UI与ET集成
│   │           └── UIWidget/        # ET UIWidget组件
│   ├── Entity/   # GF Entity wrappers
│   ├── Generate/ # Generated code (Luban configs, proto)
│   ├── Hot/      # Hot-reloadable game code
│   │   ├── Code/                    # 热更游戏代码 (会被HybridCLR热更)
│   │   │   ├── Base/                # 入口点 (HotEntry.cs)
│   │   │   ├── Definition/          # 定义 (Constant, DataStruct, Enum)
│   │   │   ├── Editor/              # 编辑器代码
│   │   │   ├── Entity/              # 实体 (EntityData, EntityLogic)
│   │   │   ├── Game/                # 游戏模式 (GameBase, SurvivalGame)
│   │   │   ├── Generate/            # 自动生成代码 (勿手动修改)
│   │   │   │   ├── Luban/           # Luban配置表代码
│   │   │   │   ├── Message/         # Proto消息代码
│   │   │   │   └── UGF/             # UGF ID定义 (EntityId, UIFormId等)
│   │   │   ├── HPBar/               # 血条组件
│   │   │   ├── Procedure/           # 游戏流程 (Launch, Menu, Main, ChangeScene等)
│   │   │   ├── Scene/               # 场景相关
│   │   │   ├── Tables/              # Luban表加载
│   │   │   ├── UI/                  # UI界面 (MenuForm, SettingForm, DialogForm等)
│   │   │   └── Utility/             # 工具类
│   │   └── Loader/                  # 非热更初始化代码
│   │       ├── Base/                # HotComponent入口
│   │       ├── Editor/              # 编辑器工具 (Build, ToolBar)
│   │       ├── Entity/              # 基础Entity类
│   │       ├── Network/             # 网络模块 (Packet, PacketHandler)
│   │       └── UI/                  # 基础UI类
│   ├── HybridCLR/# HybridCLR integration
│   ├── Procedure/# Game procedures/states
│   └── UI/       # UI code
├── Library/      # Third-party and extension libraries
│   ├── ET/                      # ET框架核心代码
│   │   ├── Core/                # ET核心模块
│   │   └── ThirdParty/          # ET第三方依赖
│   ├── Extension/               # 扩展库
│   │   ├── StateController/     # 状态控制器
│   │   └── UniTask/             # UniTask异步库扩展
│   ├── FolderTag/               # 文件夹标签工具
│   ├── LubanLib/                # Luban运行时库
│   │   ├── Editor/              # Luban编辑器工具
│   │   └── Runtime/             # Luban运行时代码
│   ├── ReplaceComponent/        # 组件替换工具
│   ├── SocoTool/                # Soco工具集
│   ├── UGF/                     # UnityGameFramework
│   │   ├── GameFramework/       # GF核心框架
│   │   ├── GameFramework.prefab # GF预制体
│   │   ├── UnityGameFramework/  # UGF运行时
│   │   └── UnityGameFramework.Extension/  # UGF扩展
│   │       └── Runtime/
│   │           ├── Awaitable/       # 异步等待扩展
│   │           ├── AssetCollection/ # 资源集合
│   │           ├── CodeRunner/      # 代码运行器
│   │           ├── NetworkService/  # 网络服务
│   │           ├── SpriteCollection/# 精灵集合
│   │           ├── TextureSet/      # 纹理集
│   │           ├── Timer/           # 定时器
│   │           ├── TimingWheel/     # 时间轮
│   │           └── WebSocket/       # WebSocket支持
│   └── UXTool/                  # UX工具集
└── Other/        # Miscellaneous code
```

**ET关键文件**: `ET/Loader/Init.cs`, `ET/Loader/CodeLoader.cs`, `ET/Loader/UGF/UGFEntitySystemSingleton.cs`

**Hot关键文件**: `Hot/Code/Base/HotEntry.cs`, `Hot/Code/Procedure/ProcedureComponent.cs`, `Hot/Loader/Init.cs`

**Hot模块注意**: `Code/` 目录会被HybridCLR热更新，`Loader/` 目录不会热更

### Key Patterns

**Module Switching**: The framework supports flexible switching between ET logic and GF logic, and between hot-reload and non-hot-reload modes. This affects link.xml optimization for build size.

**FairyGUI UI**: FairyGUI is the sole view backend for GDK Player UI. GDK's pure C# `FairyUIManager` owns UI ID/group/serial/multi-instance/depth/focus/pause-cover/update lifecycle without `GameFramework.UI`; all UI business uses ET Component/System (`FairyUIFormComponent` + ModelView data + HotfixView static System). GameHot has no FairyGUI initialization or Presenter registry. See `Book/FairyGUI接入.md`.

**FairyEntity**: FairyGUI-based Entity host for world-space/HUD (see `Game/UI/FairyGUI/FairyEntity.cs`).

## UI创建流程（ET + FairyGUI）

FairyGUI 是唯一 UI 后端；UI 只走 ET：ModelView 纯 C# Component/Flow + HotfixView 静态 System。GameHot 不再初始化 FairyGUI，也没有 `[FairyUIPresenter]`、`FairyPresenterBase` 或 Presenter 注册表。

### 第一步：设计 FairyGUI 组件

在 `Design/FairyGUI/GDK_FGUI/assets/Package1/` 创建/修改组件 XML，经 `Tools/FairyGUI/Invoke-FairyGUIPipeline.ps1` 或 `Publish-GDKDemo.ps1` 发布强类型绑定到 `Unity/Assets/Scripts/Game/Generate/FairyGUI/Package1/`（namespace `Game.FairyGUI.Package1`，不要手改生成代码）。

### 第二步：准备配置

- UI 注册表：`Design/FairyGUI/ui_config.json`（纯文本事实来源）。修改后运行 `pwsh -NoProfile -File Tools/FairyGUI/Generate-FairyUIFormConfig.ps1`，生成 `Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs`、`UGFUIFormId.cs`、`FairyUIFormComponentRegistry.Generated.cs` 以及带 `DescriptorAssetName` 的配置；配套 descriptor 由 `Tools/FairyGUI/Generate-FairyUIFormDescriptors.ps1` 生成并由统一守卫 `-Check` 校验。不再使用 Excel/Luban UI 表。
- 纯文本数据表（例如成就表 `Design/Excel/ET/Datas/Achievement.xlsx`）按 ET Luban 配置导出，运行时通过 `Tables.Instance` 读取。
- 修改后运行现有 Luban 导出流程，不手改 `DT*/DR*` 生成文件。

### 第三步：添加 ET 代码

ModelView（`Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Module/UI/FairyGUI/`）放纯 C# 状态、View 字段、事件委托及 `[EnableClass]` 打开数据：

```csharp
[ChildOf(typeof(UIComponent))]
public class FairyTestFormComponent : FairyUIFormComponent, IAwake, IFairyUIFormOnViewReady, IFairyUIFormOnOpen, IFairyUIFormOnClose
{
    public EventCallback1 ConfirmClick;
    public EntityRef<FairyTestFormComponent> SelfRef;
    public object OpenData;
}
```

HotfixView（`Unity/Assets/Scripts/Game/ET/Code/HotfixView/Client/Module/UI/`）写静态 System，禁止实例字段/静态字段（常量或状态归属 ModelView）：

```csharp
[EntitySystemOf(typeof(FairyTestFormComponent))]
[FriendOf(typeof(FairyTestFormComponent))]
public static partial class FairyTestFormComponentSystem
{
    [EntitySystem]
    private static void Destroy(this FairyTestFormComponent self)
    {
        UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
    }

    [EntitySystem]
    private static void FairyUIFormOnViewReady(this FairyTestFormComponent self)
    {
        self.SelfRef = self;
        self.ConfirmClick = _ => OnClick(self.SelfRef);
        // view = self.View as UITestView; 然后：
        // self.Listen(view.ConfirmButton.onClick, self.ConfirmClick);
    }
}
```

界面 Flow 放在同目录（如 `FairySettingsFlow.cs`）。单实例界面统一用 `FairyFormFlow.OpenSingleInstanceAsync(owner, uiId, new FairyFormInstanceData(owner))` / `FairyFormFlow.Close(openData)`：同 owner 已加载则置顶，加载中重复打开合并，跨 owner 拒绝；多实例入口不得走该 Flow。详情多实例由 `FairyInventoryFlow` 管理；底层入口为 `UIComponent.OpenFairyUIFormAsync(uiId, userData)`。新增界面时在 `Design/FairyGUI/ui_config.json` 配置，运行 `Generate-FairyUIFormConfig.ps1` 生成 `UGFUIFormId`、组件工厂注册与 descriptor 路径；`FairyUIManager` 仅接受 per-open Component Presenter 工厂，不存在类 Presenter 回退。

### UI 生命周期与护栏

- 生命周期回调：`IFairyUIFormOnViewReady / OnOpen / OnClose / OnPause / OnResume / OnCover / OnReveal / OnRefocus / OnUpdate`，由 `FairyUIFormComponentSystem` 通过 ET `TypeSystems` 派发。
- 运行时底座：`FairyUIManager` 持有自建纯 C# `FairyUIGroup` / `FairyUIForm` 窗口栈（serial、多实例、层级、置顶、暂停/覆盖、安全区分组），通过 `PlayerLoopTiming.Update` 驱动窗体 `OnUpdate`；不借用 GF `IUIManager` / `IUIForm` / `IUIGroup` 或对象池。
- 事件监听在 `OnViewReady` / `OnOpen` 中通过 `self.Listen(view.X.onClick, callback)` 绑定，由 `FairyUIFormComponent` 在 `OnClose` 与 `Dispose` 时自动逆序解绑；Hotfix / HotfixView 禁止直接调用 `EventListener.Add/Remove`（`ET0800`）。异步逻辑捕获 `EntityRef`，owner 销毁后退出。`UIPackage.AddPackage/RemovePackage` 只能经 `FairyUIPackageManager`；禁止 `GameObject.Find*`、`Resources.Load*` 和 UGUI/TMPro 引用（`ET0700–ET0702`，`ET0703` 守卫禁止用 `[SuppressMessage]` 绕过 `ET0700–ET0702`、`ET0800–ET0801`）。
- HotfixView 不引用 `UnityGameFramework.Runtime.GameEntry`；需要框架服务时放到 ModelView Component 方法（如 `FairyDialogFormComponent.PauseGameIfRequested()`）。

### UI关键文件位置

| 功能 | 路径 |
|------|------|
| UI 注册配置（事实来源） | `Design/FairyGUI/ui_config.json` |
| UI 运行时注册表（生成） | `Unity/Assets/Scripts/Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs` |
| UIForm ID 常量（生成） | `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/UGFUIFormId.cs` |
| FairyGUI XML 事实来源 | `Design/FairyGUI/GDK_FGUI/assets/**/*.xml` |
| descriptor | `Unity/Assets/Res/UI/FairyGUI/*.json` |
| 强类型视图绑定 | `Unity/Assets/Scripts/Game/Generate/FairyGUI/Package1/` |
| ET UI 数据/组件/Flow | `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Module/UI/FairyGUI/` |
| ET UI System | `Unity/Assets/Scripts/Game/ET/Code/HotfixView/Client/Module/UI/` |
| GDK 运行时底座 | `Unity/Assets/Scripts/Game/UI/FairyGUI/` |
| 接入文档与验证命令 | `Book/FairyGUI接入.md` |

## Entity创建流程

### 创建新Entity的步骤

#### 第一步：创建预制体

在`Unity/Assets/Res/Entity/`目录下创建预制体（如NewEntity.prefab）

#### 第二步：添加Entity配置到Luban

1. 编辑Excel文件：`Design/Excel/GameHot/Datas/Game/Entity.xlsx`
2. 在Entity表中添加新行：
   - `Id`: 唯一ID (如 10000)
   - `CSName`: C#常量名 (如 NewEntity)
   - `Desc`: 描述
   - `AssetName`: 预制体名称
   - `EntityGroupName`: Entity分组
   - `Priority`: 优先级
3. 运行Luban导出工具，自动生成`EntityId.cs`

#### 第三步：创建Entity代码（二选一）

**GameHot模式**

创建EntityLogic（`Game/Hot/Code/Entity/EntityLogic/`）：
```csharp
public class NewEntity : Entity
{
    protected override void OnShow(object userData)
    {
        base.OnShow(userData);
    }

    protected override void OnHide(bool isShutdown, object userData)
    {
        base.OnHide(isShutdown, userData);
    }
}
```

显示Entity：
```csharp
GameEntry.Entity.ShowEntity<NewEntity>(EntityId.NewEntity);
```

**ET框架模式（ETEntity）**

创建Model层（`ET/Code/ModelView/Client/`）：
```csharp
[ComponentOf(typeof(UGFEntityComponent))]
public class UGFEntityTestComponent : UGFEntity<MonoUGFEntityTest>,
    IAwake, IUGFEntityOnInit, IUGFEntityOnShow, IUGFEntityOnHide
{
}
```

创建Hotfix层（`ET/Code/HotfixView/Client/`）：
```csharp
[EntitySystemOf(typeof(UGFEntityTestComponent))]
public static partial class UGFEntityTestComponentSystem
{
    [UGFEntitySystem]
    private static void UGFEntityOnShow(this UGFEntityTestComponent self)
    {
        // 显示逻辑
    }
}
```

### Entity生命周期方法

- `OnInit`: 首次创建时初始化
- `OnShow`: 显示时调用，接收EntityData
- `OnUpdate`: 每帧更新
- `OnHide`: 隐藏时调用
- `OnRecycle`: 回收到对象池

### Entity关键文件位置

| 功能 | 路径 |
|------|------|
| EntityId定义 | `Game/Hot/Code/Generate/UGF/EntityId.cs` |
| Luban配置 | `Res/Editor/Luban/dtentity.json` |
| Entity预制体 | `Res/Entity/*.prefab` |
| EntityData | `Game/Hot/Code/Entity/EntityData/*.cs` |
| EntityLogic | `Game/Hot/Code/Entity/EntityLogic/*.cs` |
| ET Entity框架 | `Game/ET/Loader/UGF/Entity/` |

## Tools

- **Luban Config Export**: Multi-threaded config export tool (Book/Luban配置.md)
- **Proto Generator**: Generates ET and GF format proto code (Book/Proto生成工具.md)
- **ET Code Generator**: Generates ETUI and GFEntity boilerplate (Book/ET代码生成工具.md)
- **Custom Toolbar**: Unity Editor toolbar extensions (Book/自定义Toolbar.md)
- **Localization**: Auto-generated multi-language configs from Luban export (Book/多语言.md)

## Documentation

Detailed documentation is in the `Book/` directory (in Chinese):
- HybridCLR热更.md - Hot reload workflow
- Luban配置.md - Configuration export
- Proto生成工具.md - Protocol buffer generation
- ET代码生成工具.md - Code generation
- 一键打包.md - One-click build
- 多语言.md - Localization
- 自定义Toolbar.md - Custom toolbar

## QQ Group
949482664

<!-- BEGIN UNITY_AGENT_BRIDGE -->
## Unity Agent Bridge（驱动 Unity Editor）

本工程通过 Unity Agent Bridge 驱动编辑器。执行任何 Unity 查询或修改前，必须先阅读已安装包的 `AGENT.md`，并遵守其中的 fixed-slot single-flight exchange、原子请求写入、先等 `processing.json` 消失再删除响应的 ack、唯一 id、session 首次 `list_commands` 和 `commandsVersion` 刷新规则。

先寻找 `Assets/` 与已存在 `.agentbridge/` 同级的 Unity 工程；Bridge root 直接使用固定的 `request.json`、`processing.json`、`response.json` 槽位，空闲时这些文件可以不存在。目录存在只表示桥接配置过，不保证宿主当前已启用。找不到 Bridge root 时停止并报告 Unity 没有安装或运行 AgentBridge，不得自行创建目录。实际 command、params schema 和 batch policy 只从运行时 `list_commands` 获取，不得使用硬编码清单。
<!-- END UNITY_AGENT_BRIDGE -->
