# UI 开发（ET + FairyGUI）

FairyGUI 是 GDK Player UI 的唯一视图后端，业务 UI 统一走 ET：**ModelView 放纯 C# 状态、视图字段与打开数据；HotfixView 写静态 System；Flow 负责打开、置顶与关闭**。GameHot 不再初始化 FairyGUI，也没有 `[FairyUIPresenter]`、`FairyPresenterBase` 或 Presenter 注册表。

完整的架构、发布流水线、Agent Bridge、配置来源与验证命令以 [FairyGUI 接入](FairyGUI接入.md) 为准；本文只给日常开发的最小流程。

## 目录归属

| 内容 | 路径 |
| --- | --- |
| FairyGUI XML 事实来源 | `Design/FairyGUI/GDK_FGUI/assets/**/*.xml` |
| 强类型视图绑定（生成，不手改） | `Unity/Assets/Scripts/Game/Generate/FairyGUI/Package1/` |
| UI 注册配置（唯一事实来源） | `Design/FairyGUI/ui_config.json` |
| UI 运行时注册表（生成，不手改） | `Unity/Assets/Scripts/Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs` |
| UI ID 常量（生成，不手改） | `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/UGFUIFormId.cs` |
| descriptor | `Unity/Assets/Res/UI/FairyGUI/*.json` |
| ModelView 数据 / Component / Flow | `Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Module/UI/FairyGUI/` |
| HotfixView 静态 System | `Unity/Assets/Scripts/Game/ET/Code/HotfixView/Client/Module/UI/` |
| 运行时底座（GF `IUIManager`、FairyGUI 宿主） | `Unity/Assets/Scripts/Game/UI/FairyGUI/` |

## 新增或修改界面

1. 在 `Design/FairyGUI/GDK_FGUI/assets/Package1/` 修改或新增组件 XML，通过 `Tools/FairyGUI/Publish-GDKDemo.ps1`（或项目配置的发布脚本）静默发布，获得强类型视图类。
2. 在 `Design/FairyGUI/ui_config.json` 增加/调整界面条目，运行 `pwsh -NoProfile -File Tools/FairyGUI/Generate-FairyUIFormConfig.ps1` 生成运行时注册表与 `UGFUIFormId` 常量，再运行现有 descriptor/发布流水线；不手改生成文件，也不使用 Excel/Luban UI 表。
3. ModelView 新建 `XxxFormComponent : FairyUIFormComponent`，放视图引用、事件委托、`EntityRef` 与打开数据；打开数据按需标 `[EnableClass]`。
4. HotfixView 新建 `XxxFormComponentSystem`（静态类，禁止实例/静态字段与属性，状态一律放 Component）。在 `OnViewReady` / `OnOpen` 通过 `self.Listen(view.X.onClick, self.Callback)` 绑定事件，由 Component 在 `OnClose` 与 `Dispose` 时自动解绑；HotfixView 直接调用 `EventListener.Add/Remove` 会被 `ET0800` 拦截。异步逻辑捕获 `EntityRef`。
5. 在 `FairyGUIBootstrap.InitializeAsync()` 注册工厂：

```csharp
FairyUIFormComponentRegistry.Register(
    UGFUIFormId.XxxForm,
    static owner => owner.AddChild<XxxFormComponent>());
```

6. 需要置顶/单实例语义时，写 `XxxFlow` 静态类（参考 `FairySettingsFlow`、`FairyHudFlow`），内部通过 `FairyFormFlow.OpenSingleInstanceAsync` / `Close` 或 `FairyInventoryFlow`；不要直接操作 `FairyUIManager`。

## 打开与关闭

```csharp
UIComponent owner = root.GetComponent<UIComponent>();
FairyUIForm form = await owner.OpenFairyUIFormAsync(UGFUIFormId.XxxForm, openData);
owner.CloseFairyUIForm(form.SerialId);
```

- `UIComponent` 是 UI 所有权边界：每次打开带 owner cancellation，`Destroy` 时先取消 pending、再关闭 owned、最后释放 CTS。
- `FairyUIManager` 只接受 per-open Component 工厂；未注册的 UI ID 直接报错，没有回退 Presenter。
- 内置 9 个界面：Demo、Inventory、ItemDetail、InventoryOverlay、RuntimeInspector、Dialog、Settings、Achievement、Hud。

## 生命周期

`IFairyUIFormOnViewReady` → `OnOpen` → `OnUpdate` / `OnPause` / `OnResume` / `OnCover` / `OnReveal` / `OnRefocus` → `OnClose`。`OnClose` 时自动解绑通过 `Listen(...)` 注册的事件，随后 Component 被回收，`Destroy` 负责兜底关闭。

## 硬性护栏

| 规则 | 内容 |
| --- | --- |
| `ET0700` | ET 代码禁止引用 UGUI（`UnityEngine.UI` / `UnityEngine.EventSystems`）与 `TMPro` |
| `ET0701` | 禁止业务代码直接调用 `UIPackage` 的 `AddPackage` / `RemovePackage` / `CreateObject*` / `GetItemAsset*`，统一经 `FairyUIManager` |
| `ET0702` | 禁止 `GameObject.Find*`、`Resources.Load*` |
| `ET0800` | Hotfix / HotfixView 禁止直接调用 `FairyGUI.EventListener.Add/Remove`，统一使用 `FairyUIFormComponent.Listen(...)` |
| `ET0801` | Hotfix / HotfixView 禁止直接访问 `Game.GameEntry` / `UnityGameFramework.Runtime.GameEntry`，框架服务通过 ModelView Component 方法访问 |
| `ET0703` | 守卫：禁止用 `[SuppressMessage]` 压制 `ET0700–ET0702`、`ET0800–ET0801` |
| ET0004 | Hotfix 静态 System 不得声明可变静态字段/属性或实例字段 |

规则实现位于 `Share/Analyzer/Custom/Analyzer/CustomUiBoundaryAnalyzer.cs`。修改后重建 `Share.Analyzer` 并同步 `Unity/Assets/Plugins/Share.Analyzer.dll`，再让 Unity 刷新编译。另需遵守 Unity Agent Bridge 的只读资产/CLI 约束，不手改 `.prefab`、场景或 `.meta`。

## 配置来源

- UI 安全区、分组映射等策略：`Design/Excel/ET` 对应数据表 + `settings/GDK.json`（详见 [FairyGUI 接入](FairyGUI接入.md)）。
- 纯文本业务表（示例：`Achievement.xlsx` → `DTAchievement` / `DRAchievement`）：修改 Excel 后运行 Luban，不手改 `Generate/Client/Luban/*`。

## 常见问题

- **UIGroup 不存在**：启动入口 `FairyGUIBootstrap.InitializeAsync()` 统一注册 Default / Pop / Message / Guide / RuntimeInspector，不要在业务里重复添加。
- **descriptor 校验失败**：检查 UI 表行、descriptor 与强类型绑定的 `bindingType` 是否一致，重跑发布/Luban 流水线。
- **回调收不到**：确认 UI ID 已在 `FairyGUIBootstrap` 注册工厂，并检查是否在 `OnViewReady` / `OnOpen` 中用 `self.Listen(...)` 绑定；不要再手工 `Add/Remove` EventListener。
