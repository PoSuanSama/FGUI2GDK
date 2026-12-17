using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AgentBridge;
using Cysharp.Threading.Tasks;
using ET.Client;
using Game;
using UnityEditor;
using UnityEngine;

namespace ET
{
    public static partial class FairyFiberLifecycleSmokeTest
    {
        private const string C07SettingsDescriptor = "Assets/Res/UI/FairyGUI/FairySettingsForm.json";
        private const string C07AchievementDescriptor = "Assets/Res/UI/FairyGUI/FairyAchievementForm.json";
        private const string C07InventoryDescriptor = "Assets/Res/UI/FairyGUI/FairyInventoryForm.json";
        private const string C07OverlayDescriptor = "Assets/Res/UI/FairyGUI/FairyInventoryOverlayForm.json";
        private const string C07HudDescriptor = "Assets/Res/UI/FairyGUI/FairyHudForm.json";

        [AgentCallable("C07：单实例 Flow 以 UI ID 统一身份，同 owner 重开置顶、跨 owner 拒绝、关闭重开新 serial，详情多实例独立关闭。", 180)]
        public static async UniTask RunFairyFormFlowSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("C07 form-flow smoke test requires PlayMode.");
            }

            ABatchTestFixture fixture = await BeginABatchTestAsync("form-flow test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            Func<string, CancellationToken, UniTask> originalHook =
                FairyUIManager.BeforeDescriptorLoadForTesting;
            FairyUIManager uiManager = FairyUIManager.Instance;
            AssertC07(uiManager != null, "fixture", "FairyUIManager.Instance is null after bootstrap.");

            TestOwner ownerA = null;
            TestOwner ownerB = null;
            try
            {
                ownerA = await CreateABatchOwnerAsync("FairyC07FlowOwnerA");
                ownerB = await CreateABatchOwnerAsync("FairyC07FlowOwnerB");
                FairySettingsModel sharedSettings = FairySettingsModel.Shared;

                // 1) Generated config identity: DescriptorAssetName is derived from AssetName by the generator.
                int[] configuredIds =
                {
                    UGFUIFormId.DialogForm,
                    UGFUIFormId.FairyDemoForm,
                    UGFUIFormId.FairyInventoryForm,
                    UGFUIFormId.FairyItemDetailForm,
                    UGFUIFormId.FairyInventoryOverlayForm,
                    UGFUIFormId.FairyRuntimeInspectorForm,
                    UGFUIFormId.FairySettingsForm,
                    UGFUIFormId.FairyAchievementForm,
                    UGFUIFormId.FairyHudForm,
                };
                foreach (int uiId in configuredIds)
                {
                    FairyUIFormConfig config = RequireC07Config(uiId, "registry consistency");
                    string derivedDescriptor = FairyUIFormAssets.GetDescriptorAssetName(config.AssetName);
                    AssertC07(
                        !string.IsNullOrWhiteSpace(config.DescriptorAssetName) &&
                        string.Equals(config.DescriptorAssetName, derivedDescriptor, StringComparison.Ordinal) &&
                        config.DescriptorAssetName.EndsWith(".json", StringComparison.Ordinal) &&
                        config.DescriptorAssetName.IndexOf('\\') < 0,
                        "registry consistency",
                        $"UI id {uiId} ({config.CSName}) DescriptorAssetName='{config.DescriptorAssetName}' differs from derived '{derivedDescriptor}'.");
                }

                AssertC07(
                    RequireC07Config(UGFUIFormId.FairySettingsForm, "registry consistency").DescriptorAssetName == C07SettingsDescriptor &&
                    RequireC07Config(UGFUIFormId.FairyAchievementForm, "registry consistency").DescriptorAssetName == C07AchievementDescriptor &&
                    RequireC07Config(UGFUIFormId.FairyInventoryForm, "registry consistency").DescriptorAssetName == C07InventoryDescriptor &&
                    RequireC07Config(UGFUIFormId.FairyInventoryOverlayForm, "registry consistency").DescriptorAssetName == C07OverlayDescriptor &&
                    RequireC07Config(UGFUIFormId.FairyHudForm, "registry consistency").DescriptorAssetName == C07HudDescriptor,
                    "registry consistency",
                    "Generated descriptor asset names do not match the single-instance UI descriptors under test.");

                AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "initial baseline");
                AssertC07OwnerState(ownerA.Owner, 0, 0, "initial baseline", "ownerA");
                AssertC07OwnerState(ownerB.Owner, 0, 0, "initial baseline", "ownerB");

                // 2) The single-instance entry rejects unknown ids, multi-instance ids and foreign open data before loading.
                await ExpectC07FlowRejectsAsync(
                    ownerA.Owner,
                    99999,
                    new FairySettingsOpenData(ownerA.Owner, sharedSettings),
                    "unknown ui id");
                await ExpectC07FlowRejectsAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairyItemDetailForm,
                    new FairyItemDetailOpenData(ownerA.Owner, BuildC07Item(), 0),
                    "multi-instance id");
                await ExpectC07FlowRejectsArgumentExceptionAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairySettingsForm,
                    new FairySettingsOpenData(ownerB.Owner, sharedSettings),
                    "foreign open data");
                AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "rejected invalid opens");
                AssertC07OwnerState(ownerA.Owner, 0, 0, "rejected invalid opens", "ownerA");
                AssertC07OwnerState(ownerB.Owner, 0, 0, "rejected invalid opens", "ownerB");

                // 3) Rapid same-owner opens during loading coalesce onto one pending open and one window.
                FairyC07OpenGate gate = new FairyC07OpenGate();
                bool gateReleased = false;
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) => gate.WaitAsync(assetName, token);
                try
                {
                    UniTask<int> firstOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        ownerA.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(ownerA.Owner, sharedSettings));
                    await WaitC07GateEnteredAsync(gate, "same-owner loading coalescing");
                    AssertC07(
                        uiManager.LoadingUIFormCount == baseline.LoadingForms + 1 &&
                        uiManager.IsLoadingUIForm(C07SettingsDescriptor) &&
                        uiManager.GetUIForm(C07SettingsDescriptor) == null,
                        "same-owner loading coalescing",
                        $"Expected exactly one pending Settings descriptor load, loading={uiManager.LoadingUIFormCount}, baseline={baseline.LoadingForms}, isLoading={uiManager.IsLoadingUIForm(C07SettingsDescriptor)}.");
                    AssertC07OwnerState(ownerA.Owner, 0, 1, "same-owner loading coalescing", "ownerA before release");
                    AssertC07OwnerState(ownerB.Owner, 0, 0, "same-owner loading coalescing", "ownerB before release");

                    UniTask<int> secondOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        ownerA.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(ownerA.Owner, sharedSettings));
                    await UniTask.Yield(PlayerLoopTiming.Update);
                    AssertC07(
                        uiManager.LoadingUIFormCount == baseline.LoadingForms + 1 &&
                        uiManager.IsLoadingUIForm(C07SettingsDescriptor),
                        "same-owner loading coalescing",
                        $"Second same-owner open created another descriptor load: loading={uiManager.LoadingUIFormCount}, baseline={baseline.LoadingForms}.");
                    AssertC07OwnerState(ownerA.Owner, 0, 1, "same-owner loading coalescing", "ownerA with second waiter");

                    await ExpectC07FlowRejectsAsync(
                        ownerB.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(ownerB.Owner, sharedSettings),
                        "cross-owner during loading");
                    await ExpectC07FlowRejectsAsync(
                        () => FairySettingsFlow.OpenAsync(ownerB.Owner),
                        "cross-owner wrapper during loading");
                    AssertC07OwnerState(ownerB.Owner, 0, 0, "same-owner loading coalescing", "ownerB after rejected load");
                    AssertC07(
                        uiManager.LoadingUIFormCount == baseline.LoadingForms + 1 &&
                        uiManager.IsLoadingUIForm(C07SettingsDescriptor),
                        "same-owner loading coalescing",
                        "A rejected cross-owner open disturbed the in-flight descriptor load.");

                    gate.Release();
                    gateReleased = true;
                    int firstSerial = await firstOpen;
                    int secondSerial = await secondOpen;
                    FairyUIForm settings = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "same-owner loading coalescing");
                    AssertC07(
                        firstSerial > 0 &&
                        firstSerial == secondSerial &&
                        settings.SerialId == firstSerial &&
                        ownerA.Owner.OwnsFairyUIForm(firstSerial),
                        "same-owner loading coalescing",
                        $"Coalesced opens did not resolve to one owned window: first={firstSerial}, second={secondSerial}, form={settings.SerialId}, ownerAOwned={ownerA.Owner.GetOwnedFairyUIFormCount()}.");
                    AssertC07OwnerState(ownerA.Owner, 1, 0, "same-owner loading coalescing", "ownerA after coalesced load");
                    AssertC07OwnerState(ownerB.Owner, 0, 0, "same-owner loading coalescing", "ownerB after coalesced load");
                    AssertC07RuntimeState(uiManager, baseline, 1, 0, baseline.DetailCount, "same-owner loading coalescing");

                    bool closed = ownerA.Owner.CloseFairyUIForm(firstSerial);
                    AssertC07(closed, "same-owner loading coalescing", "Owner could not close its coalesced Settings window.");
                    await WaitForUIFormClosedAsync(uiManager, firstSerial);
                    AssertC07(
                        uiManager.GetUIForm(C07SettingsDescriptor) == null &&
                        !uiManager.HasUIForm(firstSerial) &&
                        !ownerA.Owner.OwnsFairyUIForm(firstSerial),
                        "same-owner loading coalescing",
                        "Coalesced Settings window was not released after Close.");
                    AssertC07OwnerState(ownerA.Owner, 0, 0, "same-owner loading coalescing", "ownerA after closing coalesced load");
                    AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "same-owner loading coalescing cleanup");
                }
                finally
                {
                    FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                    if (!gateReleased)
                    {
                        gate.Release();
                    }
                }

                // 4) Settings/Achievement share the Default group: reopening refocuses the same form to the top.
                await FairySettingsFlow.OpenAsync(ownerA.Owner);
                FairyUIForm settingsForm = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "Settings open");
                int settingsSerial = settingsForm.SerialId;
                await FairyAchievementFlow.OpenAsync(ownerA.Owner);
                FairyUIForm achievementForm = RequireC07Form(uiManager, UGFUIFormId.FairyAchievementForm, "Achievement open");
                int achievementSerial = achievementForm.SerialId;
                AssertC07(
                    settingsSerial > 0 &&
                    achievementSerial != settingsSerial &&
                    achievementForm.DepthInUIGroup > settingsForm.DepthInUIGroup,
                    "Settings/Achievement open",
                    $"Expected Achievement above Settings: settings serial={settingsSerial} depth={settingsForm.DepthInUIGroup}, achievement serial={achievementSerial} depth={achievementForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 2, 0, "Settings/Achievement open", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 2, 0, baseline.DetailCount, "Settings/Achievement open");

                await FairyAchievementFlow.OpenAsync(ownerA.Owner);
                FairyUIForm achievementAgain = RequireC07Form(uiManager, UGFUIFormId.FairyAchievementForm, "Achievement reopen");
                AssertC07(
                    ReferenceEquals(achievementAgain, achievementForm) &&
                    achievementAgain.SerialId == achievementSerial &&
                    achievementAgain.DepthInUIGroup > settingsForm.DepthInUIGroup,
                    "Achievement reopen",
                    $"Reopening Achievement did not keep its instance and topmost depth: serial={achievementAgain.SerialId}, depth={achievementAgain.DepthInUIGroup}, settingsDepth={settingsForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 2, 0, "Achievement reopen", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 2, 0, baseline.DetailCount, "Achievement reopen");

                int directSettingsSerial = await FairyFormFlow.OpenSingleInstanceAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairySettingsForm,
                    new FairySettingsOpenData(ownerA.Owner, sharedSettings));
                FairyUIForm settingsAgain = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "Settings direct reopen");
                AssertC07(
                    directSettingsSerial == settingsSerial &&
                    ReferenceEquals(settingsAgain, settingsForm) &&
                    settingsAgain.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Settings direct reopen",
                    $"Direct Flow reopen did not return and refocus the original Settings form: returned={directSettingsSerial}, expected={settingsSerial}, depth={settingsAgain.DepthInUIGroup}, achievementDepth={achievementForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 2, 0, "Settings direct reopen", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 2, 0, baseline.DetailCount, "Settings direct reopen");

                // 5) Inventory joins the same single-instance entry and owner identity.
                await FairyInventoryFlow.OpenInventoryAsync(ownerA.Owner);
                FairyUIForm inventoryForm = RequireC07Form(uiManager, UGFUIFormId.FairyInventoryForm, "Inventory open");
                int inventorySerial = inventoryForm.SerialId;
                AssertC07(
                    inventorySerial > 0 &&
                    inventoryForm.DepthInUIGroup > settingsForm.DepthInUIGroup &&
                    inventoryForm.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Inventory open",
                    $"Expected Inventory above Settings/Achievement: inventory serial={inventorySerial} depth={inventoryForm.DepthInUIGroup}, settings={settingsForm.DepthInUIGroup}, achievement={achievementForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 3, 0, "Inventory open", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 3, 0, baseline.DetailCount, "Inventory open");

                await FairySettingsFlow.OpenAsync(ownerA.Owner);
                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "Settings reopen over Inventory"), settingsForm) &&
                    settingsForm.SerialId == settingsSerial &&
                    settingsForm.DepthInUIGroup > inventoryForm.DepthInUIGroup &&
                    inventoryForm.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Settings reopen over Inventory",
                    $"Reopening Settings did not bring it above Inventory: settingsDepth={settingsForm.DepthInUIGroup}, inventoryDepth={inventoryForm.DepthInUIGroup}, achievementDepth={achievementForm.DepthInUIGroup}.");
                await FairyInventoryFlow.OpenInventoryAsync(ownerA.Owner);
                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryForm, "Inventory reopen"), inventoryForm) &&
                    inventoryForm.SerialId == inventorySerial &&
                    inventoryForm.DepthInUIGroup > settingsForm.DepthInUIGroup &&
                    settingsForm.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Inventory reopen",
                    $"Reopening Inventory did not bring it above Settings: inventoryDepth={inventoryForm.DepthInUIGroup}, settingsDepth={settingsForm.DepthInUIGroup}, achievementDepth={achievementForm.DepthInUIGroup}.");
                int directInventorySerial = await FairyFormFlow.OpenSingleInstanceAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairyInventoryForm,
                    new FairyInventoryOpenData(ownerA.Owner));
                AssertC07(
                    directInventorySerial == inventorySerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryForm, "Inventory direct reopen"), inventoryForm) &&
                    inventoryForm.DepthInUIGroup > settingsForm.DepthInUIGroup,
                    "Inventory direct reopen",
                    $"Direct Flow reopen did not return and refocus the original Inventory form: returned={directInventorySerial}, expected={inventorySerial}, depth={inventoryForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 3, 0, "Inventory reopen", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 3, 0, baseline.DetailCount, "Inventory reopen");

                // 6) Overlay/Hud share the fullscreen Pop layer; reopening refocuses within that layer.
                await FairyInventoryFlow.OpenOverlayAsync(ownerA.Owner);
                FairyUIForm overlayForm = RequireC07Form(uiManager, UGFUIFormId.FairyInventoryOverlayForm, "Overlay open");
                int overlaySerial = overlayForm.SerialId;
                await FairyHudFlow.OpenAsync(ownerA.Owner);
                FairyUIForm hudForm = RequireC07Form(uiManager, UGFUIFormId.FairyHudForm, "Hud open");
                int hudSerial = hudForm.SerialId;
                AssertC07(
                    overlaySerial > 0 &&
                    hudSerial > 0 &&
                    hudSerial != overlaySerial &&
                    hudForm.DepthInUIGroup > overlayForm.DepthInUIGroup,
                    "Overlay/Hud open",
                    $"Expected Hud above Overlay: hud serial={hudSerial} depth={hudForm.DepthInUIGroup}, overlay serial={overlaySerial} depth={overlayForm.DepthInUIGroup}.");

                int directHudSerial = await FairyFormFlow.OpenSingleInstanceAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairyHudForm,
                    new FairyHudOpenData(ownerA.Owner));
                AssertC07(
                    directHudSerial == hudSerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyHudForm, "Hud direct reopen"), hudForm) &&
                    hudForm.DepthInUIGroup > overlayForm.DepthInUIGroup,
                    "Hud direct reopen",
                    $"Direct Flow reopen did not return and refocus the original Hud form: returned={directHudSerial}, expected={hudSerial}, depth={hudForm.DepthInUIGroup}, overlayDepth={overlayForm.DepthInUIGroup}.");

                await FairyInventoryFlow.OpenOverlayAsync(ownerA.Owner);
                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryOverlayForm, "Overlay reopen"), overlayForm) &&
                    overlayForm.SerialId == overlaySerial &&
                    overlayForm.DepthInUIGroup > hudForm.DepthInUIGroup,
                    "Overlay reopen",
                    $"Reopening Overlay did not bring it above Hud: overlayDepth={overlayForm.DepthInUIGroup}, hudDepth={hudForm.DepthInUIGroup}.");
                int directOverlaySerial = await FairyFormFlow.OpenSingleInstanceAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairyInventoryOverlayForm,
                    new FairyInventoryOverlayOpenData(ownerA.Owner));
                AssertC07(
                    directOverlaySerial == overlaySerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryOverlayForm, "Overlay direct reopen"), overlayForm) &&
                    overlayForm.DepthInUIGroup > hudForm.DepthInUIGroup,
                    "Overlay direct reopen",
                    $"Direct Flow reopen did not return and refocus the original Overlay form: returned={directOverlaySerial}, expected={overlaySerial}, depth={overlayForm.DepthInUIGroup}, hudDepth={hudForm.DepthInUIGroup}.");

                await FairyHudFlow.OpenAsync(ownerA.Owner);
                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyHudForm, "Hud wrapper reopen"), hudForm) &&
                    hudForm.SerialId == hudSerial &&
                    hudForm.DepthInUIGroup > overlayForm.DepthInUIGroup,
                    "Hud wrapper reopen",
                    $"Reopening Hud did not bring it above Overlay: hudDepth={hudForm.DepthInUIGroup}, overlayDepth={overlayForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 5, 0, "Overlay/Hud open", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 5, 0, baseline.DetailCount, "Overlay/Hud open");

                // 7) Another owner cannot take over any single-instance window, through wrappers or the unified Flow.
                await ExpectC07FlowRejectsAsync(() => FairySettingsFlow.OpenAsync(ownerB.Owner), "cross-owner Settings wrapper");
                await ExpectC07FlowRejectsAsync(() => FairyAchievementFlow.OpenAsync(ownerB.Owner), "cross-owner Achievement wrapper");
                await ExpectC07FlowRejectsAsync(() => FairyHudFlow.OpenAsync(ownerB.Owner), "cross-owner Hud wrapper");
                await ExpectC07FlowRejectsAsync(() => FairyInventoryFlow.OpenInventoryAsync(ownerB.Owner), "cross-owner Inventory wrapper");
                await ExpectC07FlowRejectsAsync(() => FairyInventoryFlow.OpenOverlayAsync(ownerB.Owner), "cross-owner Overlay wrapper");
                await ExpectC07FlowRejectsAsync(
                    ownerB.Owner,
                    UGFUIFormId.FairySettingsForm,
                    new FairySettingsOpenData(ownerB.Owner, sharedSettings),
                    "cross-owner Settings direct");
                await ExpectC07FlowRejectsAsync(
                    ownerB.Owner,
                    UGFUIFormId.FairyAchievementForm,
                    new FairyAchievementOpenData(ownerB.Owner),
                    "cross-owner Achievement direct");
                await ExpectC07FlowRejectsAsync(
                    ownerB.Owner,
                    UGFUIFormId.FairyHudForm,
                    new FairyHudOpenData(ownerB.Owner),
                    "cross-owner Hud direct");
                await ExpectC07FlowRejectsAsync(
                    ownerB.Owner,
                    UGFUIFormId.FairyInventoryForm,
                    new FairyInventoryOpenData(ownerB.Owner),
                    "cross-owner Inventory direct");
                await ExpectC07FlowRejectsAsync(
                    ownerB.Owner,
                    UGFUIFormId.FairyInventoryOverlayForm,
                    new FairyInventoryOverlayOpenData(ownerB.Owner),
                    "cross-owner Overlay direct");

                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "cross-owner verification"), settingsForm) &&
                    settingsForm.SerialId == settingsSerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyAchievementForm, "cross-owner verification"), achievementForm) &&
                    achievementForm.SerialId == achievementSerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryForm, "cross-owner verification"), inventoryForm) &&
                    inventoryForm.SerialId == inventorySerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryOverlayForm, "cross-owner verification"), overlayForm) &&
                    overlayForm.SerialId == overlaySerial &&
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyHudForm, "cross-owner verification"), hudForm) &&
                    hudForm.SerialId == hudSerial &&
                    ownerA.Owner.OwnsFairyUIForm(settingsSerial) &&
                    ownerA.Owner.OwnsFairyUIForm(achievementSerial) &&
                    ownerA.Owner.OwnsFairyUIForm(inventorySerial) &&
                    ownerA.Owner.OwnsFairyUIForm(overlaySerial) &&
                    ownerA.Owner.OwnsFairyUIForm(hudSerial) &&
                    !ownerB.Owner.OwnsFairyUIForm(settingsSerial) &&
                    !ownerB.Owner.OwnsFairyUIForm(achievementSerial) &&
                    !ownerB.Owner.OwnsFairyUIForm(inventorySerial) &&
                    !ownerB.Owner.OwnsFairyUIForm(overlaySerial) &&
                    !ownerB.Owner.OwnsFairyUIForm(hudSerial),
                    "cross-owner verification",
                    "Rejected cross-owner opens changed the original window instances, serials or ownership.");
                AssertC07OwnerState(ownerA.Owner, 5, 0, "cross-owner verification", "ownerA");
                AssertC07OwnerState(ownerB.Owner, 0, 0, "cross-owner verification", "ownerB");
                AssertC07RuntimeState(uiManager, baseline, 5, 0, baseline.DetailCount, "cross-owner verification");
                AssertC07(
                    inventoryForm.DepthInUIGroup > settingsForm.DepthInUIGroup &&
                    settingsForm.DepthInUIGroup > achievementForm.DepthInUIGroup &&
                    hudForm.DepthInUIGroup > overlayForm.DepthInUIGroup,
                    "cross-owner verification",
                    $"Rejected cross-owner opens changed window order: inventory={inventoryForm.DepthInUIGroup}, settings={settingsForm.DepthInUIGroup}, achievement={achievementForm.DepthInUIGroup}, hud={hudForm.DepthInUIGroup}, overlay={overlayForm.DepthInUIGroup}.");

                // 8) Close through the unified Flow releases only that window; reopening yields a new serial.
                FairySettingsFormComponent settingsComponent = settingsForm.Presenter as FairySettingsFormComponent;
                AssertC07(
                    settingsComponent != null &&
                    settingsComponent.OpenData != null &&
                    ReferenceEquals(settingsComponent.OpenData.UIForm, settingsForm),
                    "Settings close/reopen",
                    "Settings presenter does not expose the open data attached by FairyFormFlow.");
                FairyFormFlow.Close(settingsComponent.OpenData);
                await WaitForUIFormClosedAsync(uiManager, settingsSerial);
                AssertC07(
                    uiManager.GetUIForm(C07SettingsDescriptor) == null &&
                    !uiManager.HasUIForm(settingsSerial) &&
                    !ownerA.Owner.OwnsFairyUIForm(settingsSerial),
                    "Settings close/reopen",
                    "FairyFormFlow.Close did not release the Settings window.");
                AssertC07OwnerState(ownerA.Owner, 4, 0, "Settings close/reopen", "ownerA after close");
                AssertC07OwnerState(ownerB.Owner, 0, 0, "Settings close/reopen", "ownerB after close");
                AssertC07RuntimeState(uiManager, baseline, 4, 0, baseline.DetailCount, "Settings close/reopen");

                FairySettingsOpenData reopenedSettingsData = new FairySettingsOpenData(ownerA.Owner, sharedSettings);
                int reopenedSettingsSerial = await FairyFormFlow.OpenSingleInstanceAsync(
                    ownerA.Owner,
                    UGFUIFormId.FairySettingsForm,
                    reopenedSettingsData);
                FairyUIForm reopenedSettings = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "Settings reopened");
                AssertC07(
                    reopenedSettingsSerial > 0 &&
                    reopenedSettingsSerial != settingsSerial &&
                    reopenedSettings.SerialId == reopenedSettingsSerial &&
                    !ReferenceEquals(reopenedSettings, settingsForm) &&
                    ReferenceEquals(reopenedSettingsData.UIForm, reopenedSettings) &&
                    ReferenceEquals(((FairySettingsFormComponent)reopenedSettings.Presenter).OpenData, reopenedSettingsData) &&
                    ownerA.Owner.OwnsFairyUIForm(reopenedSettingsSerial),
                    "Settings reopened",
                    $"Reopening Settings did not create a new owned instance: old={settingsSerial}, new={reopenedSettingsSerial}, reported={reopenedSettings.SerialId}, dataAttached={ReferenceEquals(reopenedSettingsData.UIForm, reopenedSettings)}.");
                AssertC07(
                    reopenedSettings.DepthInUIGroup > inventoryForm.DepthInUIGroup &&
                    inventoryForm.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Settings reopened",
                    $"Reopened Settings is not topmost in Default: settings={reopenedSettings.DepthInUIGroup}, inventory={inventoryForm.DepthInUIGroup}, achievement={achievementForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 5, 0, "Settings reopened", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 5, 0, baseline.DetailCount, "Settings reopened");

                // Close/re-open again through the flow wrappers; repeated Close stays a safe no-op.
                FairyFormFlow.Close(reopenedSettingsData);
                await WaitForUIFormClosedAsync(uiManager, reopenedSettingsSerial);
                FairyInventoryFlow.Close(reopenedSettingsData);
                FairyFormFlow.Close(reopenedSettingsData);
                FairyFormFlow.Close(null);
                AssertC07(
                    ownerA.Owner.GetOwnedFairyUIFormCount() == 4 &&
                    ownerA.Owner.GetPendingFairyUIOpenCount() == 0 &&
                    uiManager.GetUIForm(C07SettingsDescriptor) == null,
                    "Settings repeated close",
                    $"Repeated Close after release changed ownership: owned={ownerA.Owner.GetOwnedFairyUIFormCount()}, pending={ownerA.Owner.GetPendingFairyUIOpenCount()}.");
                AssertC07RuntimeState(uiManager, baseline, 4, 0, baseline.DetailCount, "Settings repeated close");

                await FairySettingsFlow.OpenAsync(ownerA.Owner);
                FairyUIForm thirdSettings = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "Settings third open");
                int thirdSettingsSerial = thirdSettings.SerialId;
                AssertC07(
                    thirdSettingsSerial > 0 &&
                    thirdSettingsSerial != reopenedSettingsSerial &&
                    thirdSettingsSerial != settingsSerial &&
                    ownerA.Owner.OwnsFairyUIForm(thirdSettingsSerial) &&
                    thirdSettings.DepthInUIGroup > inventoryForm.DepthInUIGroup &&
                    inventoryForm.DepthInUIGroup > achievementForm.DepthInUIGroup,
                    "Settings third open",
                    $"Wrapper reopen after Close did not produce a new topmost instance: old={settingsSerial}, second={reopenedSettingsSerial}, third={thirdSettingsSerial}, depth={thirdSettings.DepthInUIGroup}, inventoryDepth={inventoryForm.DepthInUIGroup}.");
                AssertC07OwnerState(ownerA.Owner, 5, 0, "Settings third open", "ownerA");
                AssertC07RuntimeState(uiManager, baseline, 5, 0, baseline.DetailCount, "Settings third open");

                // 9) Multi-instance details stay independent: each closes alone and notifies the detail registry once.
                int detailBaseline = FairyInventoryFlow.OpenDetailCount;
                AssertC07(
                    detailBaseline == baseline.DetailCount,
                    "multi-instance details",
                    $"Detail registry baseline is {detailBaseline}, runtime baseline reported {baseline.DetailCount}.");
                FairyInventoryItemData item = BuildC07Item();
                HashSet<int> knownDetailSerials = new HashSet<int>(
                    FairyInventoryFlow.OpenDetailForms.Select(detail => detail.SerialId));
                await FairyInventoryFlow.OpenDetailAsync(ownerA.Owner, item);
                FairyUIForm detailA1 = FindC07NewDetail(knownDetailSerials, "first ownerA detail");
                await FairyInventoryFlow.OpenDetailAsync(ownerA.Owner, item);
                FairyUIForm detailA2 = FindC07NewDetail(knownDetailSerials, "second ownerA detail");
                await FairyInventoryFlow.OpenDetailAsync(ownerB.Owner, item);
                FairyUIForm detailB = FindC07NewDetail(knownDetailSerials, "ownerB detail");
                AssertC07(
                    detailA1.SerialId != detailA2.SerialId &&
                    detailA1.SerialId != detailB.SerialId &&
                    detailA2.SerialId != detailB.SerialId &&
                    !ReferenceEquals(detailA1, detailA2) &&
                    !ReferenceEquals(detailA2, detailB),
                    "multi-instance details",
                    $"Details did not get independent instances: A1={detailA1.SerialId}, A2={detailA2.SerialId}, B={detailB.SerialId}.");
                AssertC07(
                    FairyInventoryFlow.OpenDetailCount == detailBaseline + 3 &&
                    FairyInventoryFlow.OpenDetailForms.Count(detail =>
                        detail.SerialId == detailA1.SerialId ||
                        detail.SerialId == detailA2.SerialId ||
                        detail.SerialId == detailB.SerialId) == 3,
                    "multi-instance details",
                    $"Detail registry did not record all three details: count={FairyInventoryFlow.OpenDetailCount}, expected={detailBaseline + 3}.");
                AssertC07(
                    ownerA.Owner.OwnsFairyUIForm(detailA1.SerialId) &&
                    ownerA.Owner.OwnsFairyUIForm(detailA2.SerialId) &&
                    ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) &&
                    !ownerA.Owner.OwnsFairyUIForm(detailB.SerialId) &&
                    !ownerB.Owner.OwnsFairyUIForm(detailA1.SerialId) &&
                    !ownerB.Owner.OwnsFairyUIForm(detailA2.SerialId) &&
                    ownerA.Owner.GetOwnedFairyUIFormCount() == 7 &&
                    ownerB.Owner.GetOwnedFairyUIFormCount() == 1,
                    "multi-instance details",
                    $"Detail ownership is wrong: ownerA owned={ownerA.Owner.GetOwnedFairyUIFormCount()} (expected 7), ownerB owned={ownerB.Owner.GetOwnedFairyUIFormCount()} (expected 1).");
                AssertC07RuntimeState(uiManager, baseline, 8, 0, detailBaseline + 3, "multi-instance details opened");

                bool closedA1 = ownerA.Owner.CloseFairyUIForm(detailA1.SerialId);
                AssertC07(closedA1, "multi-instance details", "Owner A could not close its first detail.");
                await WaitC07DetailCountAsync(detailBaseline + 2, "closing ownerA first detail");
                AssertC07(
                    !uiManager.HasUIForm(detailA1.SerialId) &&
                    !ownerA.Owner.OwnsFairyUIForm(detailA1.SerialId) &&
                    !FairyInventoryFlow.OpenDetailForms.Any(detail => detail.SerialId == detailA1.SerialId) &&
                    uiManager.HasUIForm(detailA2.SerialId) &&
                    ownerA.Owner.OwnsFairyUIForm(detailA2.SerialId) &&
                    uiManager.HasUIForm(detailB.SerialId) &&
                    ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) &&
                    ownerA.Owner.GetOwnedFairyUIFormCount() == 6 &&
                    ownerB.Owner.GetOwnedFairyUIFormCount() == 1,
                    "closing ownerA first detail",
                    $"Closing A1 disturbed other details: A1 loaded={uiManager.HasUIForm(detailA1.SerialId)}, A2 loaded={uiManager.HasUIForm(detailA2.SerialId)}, B loaded={uiManager.HasUIForm(detailB.SerialId)}, ownerA owned={ownerA.Owner.GetOwnedFairyUIFormCount()}, ownerB owned={ownerB.Owner.GetOwnedFairyUIFormCount()}, detailCount={FairyInventoryFlow.OpenDetailCount}.");
                AssertC07RuntimeState(uiManager, baseline, 7, 0, detailBaseline + 2, "closing ownerA first detail");

                bool closedB = ownerB.Owner.CloseFairyUIForm(detailB.SerialId);
                AssertC07(closedB, "multi-instance details", "Owner B could not close its detail.");
                await WaitC07DetailCountAsync(detailBaseline + 1, "closing ownerB detail");
                AssertC07(
                    !uiManager.HasUIForm(detailB.SerialId) &&
                    !ownerB.Owner.OwnsFairyUIForm(detailB.SerialId) &&
                    !FairyInventoryFlow.OpenDetailForms.Any(detail => detail.SerialId == detailB.SerialId) &&
                    uiManager.HasUIForm(detailA2.SerialId) &&
                    ownerA.Owner.OwnsFairyUIForm(detailA2.SerialId) &&
                    ownerA.Owner.GetOwnedFairyUIFormCount() == 6 &&
                    ownerB.Owner.GetOwnedFairyUIFormCount() == 0,
                    "closing ownerB detail",
                    $"Closing B disturbed A2: A2 loaded={uiManager.HasUIForm(detailA2.SerialId)}, A2 owned={ownerA.Owner.OwnsFairyUIForm(detailA2.SerialId)}, ownerA owned={ownerA.Owner.GetOwnedFairyUIFormCount()}, ownerB owned={ownerB.Owner.GetOwnedFairyUIFormCount()}, detailCount={FairyInventoryFlow.OpenDetailCount}.");
                AssertC07RuntimeState(uiManager, baseline, 6, 0, detailBaseline + 1, "closing ownerB detail");

                bool closedA2 = ownerA.Owner.CloseFairyUIForm(detailA2.SerialId);
                AssertC07(closedA2, "multi-instance details", "Owner A could not close its second detail.");
                await WaitC07DetailCountAsync(detailBaseline, "closing ownerA second detail");
                AssertC07(
                    !uiManager.HasUIForm(detailA2.SerialId) &&
                    !ownerA.Owner.OwnsFairyUIForm(detailA2.SerialId) &&
                    FairyInventoryFlow.OpenDetailCount == detailBaseline &&
                    FairyInventoryFlow.OpenDetailCount == baseline.DetailCount &&
                    ownerA.Owner.GetOwnedFairyUIFormCount() == 5 &&
                    ownerB.Owner.GetOwnedFairyUIFormCount() == 0,
                    "closing ownerA second detail",
                    $"Details were not fully released: count={FairyInventoryFlow.OpenDetailCount}, expected={detailBaseline}, ownerA owned={ownerA.Owner.GetOwnedFairyUIFormCount()}, ownerB owned={ownerB.Owner.GetOwnedFairyUIFormCount()}.");
                AssertC07RuntimeState(uiManager, baseline, 5, 0, baseline.DetailCount, "multi-instance details released");
                AssertC07(
                    ReferenceEquals(RequireC07Form(uiManager, UGFUIFormId.FairyInventoryForm, "details cleanup"), inventoryForm) &&
                    inventoryForm.SerialId == inventorySerial,
                    "details cleanup",
                    "Closing multi-instance details disturbed the open Inventory single-instance window.");
            }
            finally
            {
                FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                if (ownerA != null)
                {
                    await RemoveABatchOwnerAsync(ownerA);
                }

                if (ownerB != null)
                {
                    await RemoveABatchOwnerAsync(ownerB);
                }

                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        [AgentCallable("C07-pending: 单实例 Flow 合并等待者同步重入重开，以及加载失败/取消传播与清理。", 180)]
        public static async UniTask RunFairyFormFlowPendingSmokeTest()
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("C07 pending form-flow smoke test requires PlayMode.");
            }

            ABatchTestFixture fixture = await BeginABatchTestAsync("form-flow pending test");
            UIComponent mainOwner = fixture.MainOwner;
            bool restoreMain = fixture.RestoreMain;
            FairyRuntimeBaseline baseline = fixture.Baseline;
            Func<string, CancellationToken, UniTask> originalHook =
                FairyUIManager.BeforeDescriptorLoadForTesting;
            FairyUIManager uiManager = FairyUIManager.Instance;
            AssertC07(uiManager != null, "form-flow pending fixture", "FairyUIManager.Instance is null after bootstrap.");

            TestOwner owner = null;
            try
            {
                owner = await CreateABatchOwnerAsync("FairyC07FlowPendingOwner");
                FairySettingsModel settings = FairySettingsModel.Shared;
                AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "pending initial baseline");
                AssertC07OwnerState(owner.Owner, 0, 0, "pending initial baseline", "owner");

                // 1) A coalesced waiter synchronously closes and reopens the same UI before the first opener returns.
                FairyC07OpenGate reentrantGate = new FairyC07OpenGate();
                bool reentrantGateCompleted = false;
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) => reentrantGate.WaitAsync(assetName, token);
                try
                {
                    UniTask<int> firstOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await WaitC07GateEnteredAsync(reentrantGate, "coalesced reentrant reopen");
                    UniTask<int> secondOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await UniTask.Yield(PlayerLoopTiming.Update);
                    FairySettingsOpenData reentrantData = new FairySettingsOpenData(owner.Owner, settings);
                    UniTask<(int CoalescedSerial, int ReopenedSerial)> reentrantOpen = ReopenC07AfterCoalescedOpenAsync(
                        secondOpen,
                        owner.Owner,
                        reentrantData);
                    reentrantGate.Release();
                    reentrantGateCompleted = true;

                    int firstSerial = await firstOpen;
                    (int secondSerial, int reentrantSerial) = await reentrantOpen;
                    FairyUIForm reentrantForm = RequireC07Form(
                        uiManager,
                        UGFUIFormId.FairySettingsForm,
                        "coalesced reentrant reopen");
                    AssertC07(
                        firstSerial > 0 &&
                        secondSerial == firstSerial &&
                        reentrantSerial != firstSerial &&
                        reentrantForm.SerialId == reentrantSerial &&
                        ReferenceEquals(reentrantData.UIForm, reentrantForm) &&
                        ReferenceEquals(((FairySettingsFormComponent)reentrantForm.Presenter).OpenData, reentrantData) &&
                        !uiManager.HasUIForm(firstSerial) &&
                        ReferenceEquals(uiManager.GetUIForm(C07SettingsDescriptor), reentrantForm) &&
                        owner.Owner.OwnsFairyUIForm(reentrantSerial) &&
                        !owner.Owner.OwnsFairyUIForm(firstSerial),
                        "coalesced reentrant reopen",
                        $"Coalesced waiter did not reopen a fresh Settings form: first={firstSerial}, second={secondSerial}, reentrant={reentrantSerial}, loaded={reentrantForm.SerialId}, attached={ReferenceEquals(reentrantData.UIForm, reentrantForm)}.");
                    AssertC07OwnerState(owner.Owner, 1, 0, "coalesced reentrant reopen", "owner after reentrant open");
                    AssertC07RuntimeState(uiManager, baseline, 1, 0, baseline.DetailCount, "coalesced reentrant reopen");

                    bool closed = owner.Owner.CloseFairyUIForm(reentrantSerial);
                    AssertC07(closed, "coalesced reentrant reopen", "Owner could not close the reentrant Settings form.");
                    await WaitForUIFormClosedAsync(uiManager, reentrantSerial);
                    AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "coalesced reentrant cleanup");
                    AssertC07OwnerState(owner.Owner, 0, 0, "coalesced reentrant cleanup", "owner after reentrant cleanup");
                }
                finally
                {
                    FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                    if (!reentrantGateCompleted)
                    {
                        reentrantGate.Release();
                    }
                }

                // 2) A load failure reaches both the initiating caller and its coalesced waiter.
                string failureMessage = "C07 injected descriptor load failure.";
                FairyC07OpenGate failureGate = new FairyC07OpenGate();
                bool failureGateCompleted = false;
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) => failureGate.WaitAsync(assetName, token);
                try
                {
                    UniTask<int> firstOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await WaitC07GateEnteredAsync(failureGate, "load failure with waiter");
                    UniTask<int> secondOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await UniTask.Yield(PlayerLoopTiming.Update);
                    failureGate.Fail(new InvalidOperationException(failureMessage));
                    failureGateCompleted = true;
                    await ExpectC07FlowFailsAsync(firstOpen, failureMessage, "load failure initiator");
                    await ExpectC07FlowFailsAsync(secondOpen, failureMessage, "load failure coalesced waiter");
                    AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "load failure with waiter");
                    AssertC07OwnerState(owner.Owner, 0, 0, "load failure with waiter", "owner after load failure");
                }
                finally
                {
                    FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                    if (!failureGateCompleted)
                    {
                        failureGate.Release();
                    }
                }

                // 3) Without waiters, the initiator still observes the original failure and the pending entry is cleaned up.
                FairyC07OpenGate soloFailureGate = new FairyC07OpenGate();
                bool soloFailureGateCompleted = false;
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) => soloFailureGate.WaitAsync(assetName, token);
                try
                {
                    UniTask<int> soloOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await WaitC07GateEnteredAsync(soloFailureGate, "load failure without waiter");
                    soloFailureGate.Fail(new InvalidOperationException(failureMessage));
                    soloFailureGateCompleted = true;
                    await ExpectC07FlowFailsAsync(soloOpen, failureMessage, "load failure initiator without waiter");
                    AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "load failure without waiter");
                    AssertC07OwnerState(owner.Owner, 0, 0, "load failure without waiter", "owner after solo failure");
                }
                finally
                {
                    FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                    if (!soloFailureGateCompleted)
                    {
                        soloFailureGate.Release();
                    }
                }

                // 4) A canceled load without waiters propagates cancellation and does not poison a later open.
                FairyC07OpenGate cancelGate = new FairyC07OpenGate();
                bool cancelGateCompleted = false;
                FairyUIManager.BeforeDescriptorLoadForTesting = (assetName, token) => cancelGate.WaitAsync(assetName, token);
                try
                {
                    UniTask<int> canceledOpen = FairyFormFlow.OpenSingleInstanceAsync(
                        owner.Owner,
                        UGFUIFormId.FairySettingsForm,
                        new FairySettingsOpenData(owner.Owner, settings));
                    await WaitC07GateEnteredAsync(cancelGate, "load cancellation without waiter");
                    cancelGate.Cancel();
                    cancelGateCompleted = true;
                    await ExpectC07FlowCanceledAsync(canceledOpen, "load cancellation without waiter");
                    AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "load cancellation without waiter");
                    AssertC07OwnerState(owner.Owner, 0, 0, "load cancellation without waiter", "owner after cancellation");
                }
                finally
                {
                    FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                    if (!cancelGateCompleted)
                    {
                        cancelGate.Release();
                    }
                }

                AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "pending failed opens cleanup");
                AssertC07OwnerState(owner.Owner, 0, 0, "pending failed opens cleanup", "owner after failed opens");
                await FairySettingsFlow.OpenAsync(owner.Owner);
                FairyUIForm reopened = RequireC07Form(uiManager, UGFUIFormId.FairySettingsForm, "reopen after failed opens");
                AssertC07(
                    reopened.SerialId > 0 && owner.Owner.OwnsFairyUIForm(reopened.SerialId),
                    "reopen after failed opens",
                    "A failed or canceled single-instance open left a stale pending identity.");
                AssertC07OwnerState(owner.Owner, 1, 0, "reopen after failed opens", "owner after reopen");
                AssertC07RuntimeState(uiManager, baseline, 1, 0, baseline.DetailCount, "reopen after failed opens");
                bool finalClosed = owner.Owner.CloseFairyUIForm(reopened.SerialId);
                AssertC07(finalClosed, "reopen after failed opens", "Owner could not close the Settings form after reopening.");
                await WaitForUIFormClosedAsync(uiManager, reopened.SerialId);
                AssertC07RuntimeState(uiManager, baseline, 0, 0, baseline.DetailCount, "pending smoke cleanup");
                AssertC07OwnerState(owner.Owner, 0, 0, "pending smoke cleanup", "owner at pending smoke cleanup");
            }
            finally
            {
                FairyUIManager.BeforeDescriptorLoadForTesting = originalHook;
                if (owner != null)
                {
                    await RemoveABatchOwnerAsync(owner);
                }

                await RestoreABatchMainDemoAsync(uiManager, mainOwner, restoreMain);
            }
        }

        private static async UniTask<(int CoalescedSerial, int ReopenedSerial)> ReopenC07AfterCoalescedOpenAsync(
            UniTask<int> coalescedOpen,
            UIComponent owner,
            FairySettingsOpenData openData)
        {
            int serial = await coalescedOpen;
            if (!owner.CloseFairyUIForm(serial))
            {
                throw new InvalidOperationException(
                    $"Coalesced waiter could not close the first Settings form '{serial}' before reopening.");
            }

            int reopenedSerial = await FairyFormFlow.OpenSingleInstanceAsync(
                owner,
                UGFUIFormId.FairySettingsForm,
                openData);
            return (serial, reopenedSerial);
        }

        private static async UniTask ExpectC07FlowFailsAsync(UniTask<int> open, string expectedMessage, string phase)
        {
            try
            {
                int serial = await open;
                throw new InvalidOperationException($"{phase}: expected failure '{expectedMessage}', but open returned serial {serial}.");
            }
            catch (InvalidOperationException exception) when (exception.Message == expectedMessage)
            {
            }
        }

        private static async UniTask ExpectC07FlowCanceledAsync(UniTask<int> open, string phase)
        {
            try
            {
                int serial = await open;
                throw new InvalidOperationException($"{phase}: expected cancellation, but open returned serial {serial}.");
            }
            catch (OperationCanceledException)
            {
            }
        }

        private sealed class FairyC07OpenGate
        {
            public readonly UniTaskCompletionSource<bool> Entered =
                new UniTaskCompletionSource<bool>();
            private readonly UniTaskCompletionSource<bool> m_Release =
                new UniTaskCompletionSource<bool>();

            public async UniTask WaitAsync(string assetName, CancellationToken token)
            {
                if (!string.Equals(assetName, C07SettingsDescriptor, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"C07 expected descriptor '{C07SettingsDescriptor}' but observed '{assetName}'.");
                }

                CancellationTokenRegistration registration =
                    token.Register(() => m_Release.TrySetCanceled(token));
                Entered.TrySetResult(true);
                try
                {
                    await m_Release.Task;
                }
                finally
                {
                    registration.Dispose();
                }
            }

            public void Release()
            {
                m_Release.TrySetResult(true);
            }

            public void Fail(Exception exception)
            {
                m_Release.TrySetException(exception);
            }

            public void Cancel()
            {
                m_Release.TrySetCanceled();
            }
        }

        private static async UniTask WaitC07GateEnteredAsync(FairyC07OpenGate gate, string phase)
        {
            for (int frame = 0; frame < 300; frame++)
            {
                if (gate.Entered.Task.Status == UniTaskStatus.Succeeded)
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new TimeoutException($"{phase}: did not reach the descriptor-load test gate.");
        }

        private static async UniTask WaitC07DetailCountAsync(int expectedCount, string phase)
        {
            for (int frame = 0; frame < 120; frame++)
            {
                if (FairyInventoryFlow.OpenDetailCount == expectedCount)
                {
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            throw new InvalidOperationException(
                $"{phase}: detail count is {FairyInventoryFlow.OpenDetailCount}, expected {expectedCount}.");
        }

        private static FairyUIFormConfig RequireC07Config(int uiId, string phase)
        {
            FairyUIFormConfig config = FairyUIFormConfigRegistry.GetOrDefault(uiId);
            if (config == null)
            {
                throw new InvalidOperationException(
                    $"{phase}: UI id '{uiId}' is missing from FairyUIFormConfigRegistry.");
            }

            return config;
        }

        private static FairyUIForm RequireC07Form(FairyUIManager uiManager, int uiId, string phase)
        {
            FairyUIFormConfig config = RequireC07Config(uiId, phase);
            FairyUIForm form = uiManager.GetUIForm(config.DescriptorAssetName);
            if (form == null)
            {
                throw new InvalidOperationException(
                    $"{phase}: UI id {uiId} ({config.CSName}) has no loaded form at '{config.DescriptorAssetName}'.");
            }

            return form;
        }

        private static FairyInventoryItemData BuildC07Item()
        {
            DRInventory row = Tables.Instance.DTInventory.DataList[0];
            return new FairyInventoryItemData(
                row.Id,
                row.Name,
                (FairyInventoryCategory)row.Category,
                row.Count,
                row.Description);
        }

        private static FairyUIForm FindC07NewDetail(HashSet<int> knownDetailSerials, string phase)
        {
            FairyUIForm detail = FairyInventoryFlow.OpenDetailForms
                .FirstOrDefault(form => !knownDetailSerials.Contains(form.SerialId));
            if (detail == null)
            {
                throw new InvalidOperationException(
                    $"{phase}: no new multi-instance detail form appeared in FairyInventoryFlow.OpenDetailForms.");
            }

            knownDetailSerials.Add(detail.SerialId);
            return detail;
        }

        private static void AssertC07(bool condition, string phase, string detail)
        {
            if (!condition)
            {
                throw new InvalidOperationException($"{phase}: {detail}");
            }
        }

        private static void AssertC07OwnerState(
            UIComponent owner,
            int expectedOwned,
            int expectedPending,
            string phase,
            string label)
        {
            if (owner == null ||
                owner.IsDisposed ||
                owner.GetOwnedFairyUIFormCount() != expectedOwned ||
                owner.GetPendingFairyUIOpenCount() != expectedPending)
            {
                throw new InvalidOperationException(
                    $"{phase}: {label} owner state mismatch: owned={owner?.GetOwnedFairyUIFormCount()}, expectedOwned={expectedOwned}, pending={owner?.GetPendingFairyUIOpenCount()}, expectedPending={expectedPending}, disposed={owner?.IsDisposed}.");
            }
        }

        private static void AssertC07RuntimeState(
            FairyUIManager uiManager,
            FairyRuntimeBaseline baseline,
            int expectedLoadedDelta,
            int expectedLoadingDelta,
            int expectedDetailCount,
            string phase)
        {
            int loaded = uiManager.GetAllLoadedUIForms().Length;
            int expectedLoaded = baseline.LoadedForms + expectedLoadedDelta;
            int expectedLoading = baseline.LoadingForms + expectedLoadingDelta;
            if (loaded != expectedLoaded ||
                uiManager.LoadingUIFormCount != expectedLoading ||
                FairyInventoryFlow.OpenDetailCount != expectedDetailCount)
            {
                throw new InvalidOperationException(
                    $"{phase}: runtime state mismatch: loaded={loaded} (expected {expectedLoaded}), loading={uiManager.LoadingUIFormCount} (expected {expectedLoading}), details={FairyInventoryFlow.OpenDetailCount} (expected {expectedDetailCount}).");
            }
        }

        private static async UniTask ExpectC07FlowRejectsAsync(
            UIComponent owner,
            int uiId,
            FairyFormInstanceData openData,
            string phase)
        {
            try
            {
                int serial = await FairyFormFlow.OpenSingleInstanceAsync(owner, uiId, openData);
                throw new InvalidOperationException(
                    $"{phase}: single-instance open for UI id {uiId} unexpectedly succeeded with serial {serial}.");
            }
            catch (InvalidOperationException exception) when (!exception.Message.StartsWith(phase + ":", StringComparison.Ordinal))
            {
                return;
            }
        }

        private static async UniTask ExpectC07FlowRejectsArgumentExceptionAsync(
            UIComponent owner,
            int uiId,
            FairyFormInstanceData openData,
            string phase)
        {
            try
            {
                int serial = await FairyFormFlow.OpenSingleInstanceAsync(owner, uiId, openData);
                throw new InvalidOperationException(
                    $"{phase}: single-instance open for UI id {uiId} unexpectedly accepted foreign open data and returned serial {serial}.");
            }
            catch (ArgumentException)
            {
                return;
            }
        }

        private static async UniTask ExpectC07FlowRejectsAsync(Func<UniTask> openAsync, string phase)
        {
            try
            {
                await openAsync();
                throw new InvalidOperationException(
                    $"{phase}: single-instance wrapper unexpectedly succeeded.");
            }
            catch (InvalidOperationException exception) when (!exception.Message.StartsWith(phase + ":", StringComparison.Ordinal))
            {
                return;
            }
        }
    }
}
