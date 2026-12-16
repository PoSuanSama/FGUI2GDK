# FairyGUI 接入 GDK：历史设计说明（已归档）

> 本文记录早期“保留 GF UI 壳 + Presenter”的探索方向，**已被 ET-only 实现取代**，不再作为开发指引。当前架构、目录、发布流程与护栏一律以 [FairyGUI 接入](FairyGUI接入.md) 和 [UI 开发](UI开发.md) 为准。

## 早期方向（仅作历史背景）

- 曾计划保留 GF `UIComponent` / `UIManager` 作为 UI 管理壳，FairyGUI 只替换 UGUI 渲染层。
- 曾计划由 `MonoUIForm` / `UGFUIForm` / `[FairyUIPresenter]` / `FairyUIPresenterRegistry` 承载业务表现层。
- 这些桥接层、Presenter 注册表与 GameHot UI 路径已全部移除，不再存在兼容层。

## 当前实现摘要

- **视图后端**：FairyGUI（XML 事实来源 + 官方强类型绑定）是 GDK Player UI 的唯一后端；GF `IUIManager` 仅保留 UI ID、UIGroup、serial、多实例、深度与生命周期语义。
- **业务分层**：ModelView 放纯 C# 的 `FairyUIFormComponent`、数据与 Flow；HotfixView 写静态 System；`UIComponent` 为 owner，统一管理打开取消令牌与 owned 窗体。
- **打开链**：`UIComponent.OpenFairyUIFormAsync` → `FairyUIFormService` → `FairyUIManager` → `FairyUIFormComponentRegistry` → GF `OpenUIForm`。UI ID 必须在 `FairyGUIBootstrap.InitializeAsync` 登记，未登记会直接报错，没有回退 Presenter。
- **运行时底座**：`FairyUIPackageManager` 负责包加载/引用计数，`FairySound` / `FairyLocalization` / `FairyInputService` 承接服务访问。
- **配置与发布**：`Design/FairyGUI/ui_config.json` → 运行时 `FairyUIFormConfigRegistry` / descriptor / `UGFUIFormId`；发布由 FairyGUI Editor CLI 驱动，GameHot 侧不再初始化 FairyGUI。
- **编译期护栏**：`ET0700`（禁 UGUI/TMPro 引用，ET 代码）、`ET0701`（禁业务直接调用 `UIPackage` 的 `Add/RemovePackage`、`CreateObject*`、`GetItemAsset*`）、`ET0702`（禁 `GameObject.Find*` / `Resources.Load*`）、`ET0800`（Hotfix/HotfixView 禁直接调用 `EventListener.Add/Remove`，统一用 `Listen(...)` 自动解绑）、`ET0801`（Hotfix/HotfixView 禁直接访问 `GameEntry`，统一经 ModelView Component 方法）、`ET0703`（禁止用 `SuppressMessage` 绕过上述规则）。
- **验证入口**：`ET.FairyFormsSmokeTest`（成就 / 对话框 / HUD / 设置）、`FairyFiberLifecycleSmokeTest`、`FairyInventorySmokeTest`、`FairyUIFormSkeletonSelfCheck` 等，命令与最新状态见 [FairyGUI 接入](FairyGUI接入.md)。
