using FrooxEngine;
using HarmonyLib;
using MonkeyLoader.Logging;
using MonkeyLoader.Resonite.Events;
using MonkeyLoader.Resonite.UI.Inspectors;

namespace MonkeyLoader.Resonite.UI.ContextMenus
{
    [HarmonyPatchCategory(nameof(ContextMenuInjector))]
    [HarmonyPatch(typeof(ContextMenuExtensions), nameof(ContextMenuExtensions.OpenContextMenu))]
    internal sealed class ContextMenuInjector : ResoniteAsyncEventSourceMonkey<ContextMenuInjector, ContextMenuItemsGenerationEvent>
    {
        protected override bool OnLoaded()
        {
            ContextMenuPaginationExtensions.GetDefaultMaxItems = static () => ContextMenusConfig.Instance.ContextMenuItemLimit;
            ContextMenuPaginationExtensions.GetLimitContextMenuItems = static () => ContextMenusConfig.Instance.LimitContextMenuItems;

            ContextMenuItemsGenerationEvent.AddConcreteEvent<InspectorMemberActions>(static contextMenu => new InspectorMemberActionsMenuItemsGenerationEvent(contextMenu), true);

            ContextMenuItemsGenerationEvent.AddConcreteEvent(typeof(FieldDriveReceiver<>), DriveReceiverMenuItemsGenerationEvent.CreateForDriveReceiver);
            ContextMenuItemsGenerationEvent.AddConcreteEvent(typeof(ReferenceDriveReceiver<>), DriveReceiverMenuItemsGenerationEvent.CreateForDriveReceiver);

            return base.OnLoaded();
        }

        [HarmonyPostfix]
        private static void OpenContextMenuPostfixAsync(ContextMenu? __result, GrabbableInfo __state)
        {
            var contextMenu = __result;

            if (contextMenu is null)
                return;

            // RunSynchronously to add items after the vanilla implementation
            contextMenu.RunSynchronouslyAsync(async () =>
            {
                var eventData = ContextMenuItemsGenerationEvent.CreateFor(contextMenu, __state);
                Logger.Info(() => $"Dispatching CM event: {eventData.GetType().CompactDescription()}");

                // ContextMenuItemsGenerationEvent is a SubscribableBaseEvent and will trigger derived handlers
                await DispatchAsync(eventData);

                if (ContextMenusConfig.Instance.LimitContextMenuItems)
                    eventData.ContextMenu.TryAddPagination(ContextMenusConfig.Instance.ContextMenuItemLimit);

                if (!Logger.ShouldLog(LoggingLevel.Debug))
                    return;

                Logger.Debug(() => "Dropped grabbables:");
                Logger.Debug(eventData.LastDroppedGrabbables.Grabbables.Select(item => item.ParentHierarchyToString()).ToArray());

                Logger.Debug(() => "Dropped values:");
                Logger.Debug(eventData.LastDroppedGrabbables.BoxedValues);

                Logger.Debug(() => "Dropped references:");
                Logger.Debug(eventData.LastDroppedGrabbables.UntypedReferences.Select(FieldExtensions.GetReferenceLabel));

                Logger.Debug(() => "Dropped delegates:");
                Logger.Debug(eventData.LastDroppedGrabbables.UntypedDelegates.Select(del => $"{del.Method.CompactDescription()} on {(del.Target as IWorldElement).GetReferenceLabel()}"));
            });
        }

        [HarmonyPrefix]
        private static void OpenContextMenuPrefix(out GrabbableInfo __state)
            => __state = InteractionHandlerContextMenuInjector.GetLastDroppedGrabbables(TimeSpan.FromMilliseconds(250));
    }
}