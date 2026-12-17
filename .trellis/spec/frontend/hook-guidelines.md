# UI and Runtime Hook Contracts

This page describes the contracts that are actually wired today. Historical presenter/Mono adapters are gone; see [FairyGUI接入.md](../../../Book/FairyGUI接入.md) for the architecture and guard table.

## Opening And Ownership

- ET business opens UI through `UIComponent.OpenFairyUIFormAsync(uiId, userData)` or a ModelView flow (`FairyFormFlow`, `FairyInventoryFlow`, `FairyDialogFlow`, `FairyHudFlow`, ...). Do not call `FairyUIFormService` or `FairyUIManager.Instance.OpenFairyUIFormAsync` from business code.
- `UIComponent` owns all pending opens and opened serials. Each open has one CTS: it sits in `PendingFairyUIOpens` until the form exists, then in `OwnedFairyUIForms[serialId]`. The same token is passed as the form's owner cancellation token.
- `UIComponentSystem` installs the `UIComponentFairyUIBridge` delegates on `Awake`, and closes/cancels all pending and owned forms on `Destroy`. After every `await`, hold the owner by `EntityRef<UIComponent>` and check availability before using it.
- `CloseFairyUIForm(owner, serialId)` and `RefocusFairyUIForm(owner, serialId, userData)` operate only on serials recorded in that owner's `OwnedFairyUIForms`; never close another owner's pooled form by raw serial.
- `FairyUIManager.OpenFairyUIFormAsync` requires an explicit per-open Component presenter factory. It never falls back to a class presenter. The factory is created by `UIComponentSystem` from `FairyUIFormComponentRegistry`.
- Form registrations are data-driven: declare the UI in [ui_config.json](../../../Design/FairyGUI/ui_config.json), run `Generate-FairyUIFormConfig.ps1`, and let `FairyGUIBootstrap.InitializeAsync()` call the generated `FairyUIFormComponentRegistryGenerated.RegisterAll()`. `FairyGUIBootstrap` itself only wires runtime bridges, package preparation, and standard group names; do not hand-edit generated registration code.

## Form Lifecycle Contract

- ModelView form components derive from `FairyUIFormComponent` and declare their state as instance fields. HotfixView Systems are static and stateless (`ET0004`).
- Every concrete form component needs its own exact-type `[EntitySystem] Destroy`; ET `TypeSystems` do not dispatch a base-type Destroy to a derived component. The standard pattern is:

  ```csharp
  [EntitySystem]
  private static void Destroy(this FairyMyFormComponent self)
  {
      UIComponentSystem.CloseFairyUIFormBeforeComponentDestroy(self, FairyUIFormOnClose);
  }
  ```

  `CloseFairyUIFormBeforeComponentDestroy` cancels the form context lifetime, runs the form's close cleanup when the view is ready, clears component references, and closes the host serial through the owning `UIComponent`.
- Callback order: `OnViewReady` (view exists, form may not yet be opened), `OnOpen`, then `OnPause/OnResume`, `OnCover/OnReveal`, `OnRefocus`, `OnUpdate`, `OnClose`. `FairyUIFormComponent` clears its form/context/view references and disposes itself after `OnClose`.
- Register UI callbacks with `self.Listen(eventListener, callback)` or `self.Listen(EventListener, EventCallback0/1)`. Listeners are removed in reverse order on `OnClose`/`Dispose`. Do not write direct `EventListener.Add/Remove` in Hotfix/HotfixView (`ET0800`); it bypasses automatic cleanup.
- Asynchronous click handlers capture `EntityRef<T>` and exit when the target is gone. Check `self.Available`/entity validity instead of holding raw form or `GObject` references across awaits.
- HotfixView must not use `GameEntry`. Host services needed by a view callback are wrapped in a ModelView method, for example `FairyDialogFormComponent.PauseGameIfRequested()` / `ResumeGameIfRequested()`.

## Package And Asset Ownership

- `FairyPackageManager` is the only code that calls `UIPackage.AddPackage/RemovePackage/CreateObject`; `FairyUIForm` and `FairyUIManager` own per-form leases. Business code must not manage package lifetime (`ET0701`).
- `FairyUIManager` and `FairyUIForm` never create a GameObject or Canvas host. `AttachStageToBuiltinUI` only places the shared FairyGUI stage under the host framework's existing UI root.
- `FairyPackageManager` reads `Assets/Res/UI/FairyGUI/catalog.json` and an app-local state file; it validates package identities, asset kinds, and required runtime assets before exposing a package. Do not duplicate or bypass those checks in callers.
- Use `FairyUIManager.WarmPackageAsync` / `IsPackageWarm` (or the inventory warm list) for preloading. Never edit generated descriptors; change XML/config and regenerate.

## ET Runtime Shutdown And Restart

- `FairyUIManager.ETRuntimeShutdownCompleted` is a one-shot event for a completed ET runtime shutdown; `NotifyETRuntimeShutdownCompleted()` drains it and stops on subscriber failures (aggregated).
- Runner shutdown order: `OnShutdown` -> `World.Dispose()` -> `FairyUIManager.Shutdown()` -> `NotifyETRuntimeShutdownCompleted()`.
- `FairyGUIBootstrap.InitializeAsync()` is synchronous (`UniTask.CompletedTask` with no generation counter): it subscribes to the shutdown-completed event, calls the generated `RegisterAll()`, installs the package preparation delegate, initializes the UI manager, sound bridge, input service, and standard groups, then marks itself initialized. `FairyUIManager.Initialize()` is idempotent; runtime shutdown resets bootstrap's `s_Initialized` flag through `HandleETRuntimeShutdownCompleted`.
- On lifecycle reset, `FairyGUIBootstrap` clears its factory registry, resets `UIComponentFairyUIBridge`, and unsets its `PreparePackage` delegate only if it still owns it. `FairyUIManager.Shutdown()` clears pending opens, closes forms, detaches events, and shuts down input, sound, localization warm state, and packages in that order.

## Runtime Guards

Run `pwsh -NoProfile -File Tools/Shell/Verify-GDKGuards.ps1` after touching these contracts. It runs the analyzer test harness, checks generated UI config and descriptor drift, and validates the change set (`-SkipGuard` only skips the final change-path guard).

| Rule | Contract |
| --- | --- |
| `ET0700` | UI/business assemblies must not use types or `using` directives from `UnityEngine.UI`, `UnityEngine.EventSystems`, or `TMPro`. FairyGUI is the only UI backend. |
| `ET0701` | Business code must not call `FairyGUI.UIPackage.AddPackage/RemovePackage/CreateObject/GetItemAsset*`; package lifetime and object creation belong to the manager. |
| `ET0702` | Business code must not call `GameObject.Find*` or `Resources.Load*`; pass dependencies explicitly. |
| `ET0703`–`ET0799` | A `[SuppressMessage]` that tries to suppress `ET0700`–`ET0702`, `ET0800`, or `ET0801` is itself reported as an error. Fix the code instead. |
| `ET0800` | Hotfix assemblies must not call `FairyGUI.EventListener.Add/Remove` directly; use `FairyUIFormComponent.Listen` so disposal is automatic. |
| `ET0801` | Hotfix assemblies must not access `Game.GameEntry` or `UnityGameFramework.Runtime.GameEntry`. |
| `ET0004` | Hotfix/HotfixView static Systems must not declare instance/static fields or mutable state; state belongs in ModelView. |


A `.NET` analyzer test run does not replace Unity compilation or PlayMode validation. Follow [FairyGUI接入.md](../../../Book/FairyGUI接入.md) for the Unity bridge sequence and smoke tests.
