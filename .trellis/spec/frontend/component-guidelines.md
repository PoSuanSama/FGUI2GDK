# Components, UI, And Entities

## Current Shape

- FairyGUI is the only player UI backend. UI business runs on ET: ModelView owns state and contracts, HotfixView holds static `[EntitySystem]` implementations. There is no GameHot presenter, no per-form MonoBehaviour, and no UGUI host object.
- `FairyUIManager` is the pure C# window stack for UI IDs, groups, serials, depth/focus, pause-cover and lifecycle (it does not drive GF `IUIManager`). It loads only view-independent descriptors and creates the per-open Component presenter through `FairyUIFormComponentRegistry`; there is no class-presenter fallback.
- UI registration is text-first: [ui_config.json](../../../Design/FairyGUI/ui_config.json) generates [FairyUIFormConfig.Generated.cs](../../../Unity/Assets/Scripts/Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs) and [UGFUIFormId.cs](../../../Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/UGFUIFormId.cs). Never edit either generated file or any file under `/Generate/`.
- The full contract, validation commands, and guard list are in [FairyGUI接入.md](../../../Book/FairyGUI接入.md). This page only records the placement rules.

## FairyGUI Forms

1. Put form state in a ModelView component under `Game/ET/Code/ModelView/Client/Module/UI/FairyGUI/`:

   ```csharp
   [ChildOf(typeof(UIComponent))]
   public class FairyTestFormComponent : FairyUIFormComponent, IAwake, IFairyUIFormOnViewReady, IFairyUIFormOnOpen, IFairyUIFormOnClose
   {
       public UITestView View;
       public EventCallback1 ConfirmClick;
       public EntityRef<FairyTestFormComponent> SelfRef;
   }
   ```

   Fields allowed here: cached generated view, opening data, counters, and event delegates. Do not add MonoBehaviours or serialized Inspector fields.

2. Put behavior in a static `[EntitySystemOf]` + `[FriendOf]` System under `Game/ET/Code/HotfixView/Client/Module/UI/`. Do not declare instance or static fields/properties there (`ET0004`); use `const` or move state to the ModelView component.

3. Bind events in `OnViewReady` with `self.Listen(view.Button.onClick, callback)`. `FairyUIFormComponent` unsubscribes automatically in `OnClose` and `Dispose`. Do not add direct `EventListener.Add/Remove` in HotfixView/Hotfix (`ET0800`). Asynchronous callbacks capture `EntityRef<T>` and exit when the component is gone.

4. Open forms through [UIComponentSystem](../../../Unity/Assets/Scripts/Game/ET/Code/HotfixView/Client/Module/UI/UIComponentSystem.cs): `owner.OpenFairyUIFormAsync(uiId, userData)` or the ModelView flows (`FairyFormFlow`, `FairyInventoryFlow`, `FairyDialogFlow`, ...). Opening data types belong in ModelView (`[EnableClass]` when they carry ET data). Register every new form in `Design/FairyGUI/ui_config.json` and regenerate `FairyUIFormComponentRegistry.Generated.cs` with `Generate-FairyUIFormConfig.ps1`; `FairyGUIBootstrap.InitializeAsync()` only calls the generated `RegisterAll()`, and `FairyUIManager` rejects an unregistered ID.

5. Keep GameHot out of the UI path. `Game/Hot/Code/UI` is not a home for new UI code, `HotEntry` does not initialize FairyGUI, and `[FairyUIPresenter]` / `FairyPresenterBase` / `FairyUIPresenterRegistry` no longer exist.

6. Package loading belongs to `FairyPackageManager` / `FairyUIManager`. Business code must not call `UIPackage.AddPackage/RemovePackage/CreateObject` (`ET0701`). Never touch the host's private root, group objects, or pooled form instances directly; use the ET/ModelView flow APIs.

7. HotfixView must not call `UnityGameFramework.Runtime.GameEntry`. A callback that needs host services (for example pause/resume) calls a ModelView component method such as `FairyDialogFormComponent.PauseGameIfRequested()`.

## Entities (GameHot And ET)

- GameHot entities live in `Game/Hot/Code/Entity`: `EntityLogic` for behavior, `EntityData` for opening payloads. Follow the GameHot lifecycle (`OnInit/OnShow/OnUpdate/OnHide/OnRecycle`) and open them through `GameEntry.Entity` with generated `EntityId` constants.
- ET entities live under `Game/ET/Code/{Model,ModelView,Hotfix,HotfixView}`. Model/ModelView declares data and contracts; Hotfix/HotfixView holds static Systems. Use generated IDs instead of raw numbers and never hand-edit their sources.
- The ET GF entity bridge under `Game/ET/Loader/UGF/Entity` exists for world entities; it is not a pattern to copy for UI. UI does not create Mono GameObjects.

## Avoid

- A second UI stack, presenter registry, page router, or component container that only forwards to another one.
- Putting mutable lifecycle state in a HotfixView System or suppressing a guard instead of moving the state.
- Calling `GameEntry` from HotfixView/Hotfix (`ET0801`) or `Resources.Load*`/`GameObject.Find*` from business code (`ET0702`).
- Adding UGUI/TMPro namespaces or code back into UI/business assemblies (`ET0700`).
- Manual `UIPackage` lifetime calls or retaining raw `FairyUIForm` / `GObject` references across frames instead of ET-owned state.
- Hand-editing generated views, IDs, descriptors, registry files, or Unity assets and their `.meta` separately. Change the XML/config/generator and regenerate.

## Verification

- Run `pwsh -NoProfile -File Tools/Shell/Verify-GDKGuards.ps1` after touching code, config, or analyzers; it covers analyzer tests, generated UI config/descriptor drift and change-path guard.
- Compile through Unity Agent Bridge and confirm zero errors; a `.NET` build or analyzer test does not prove Unity compiles.
- For UI changes, run the PlayMode checks listed in [FairyGUI接入.md](../../../Book/FairyGUI接入.md) (forms smoke, input, layout audit) and report any skipped check honestly.
