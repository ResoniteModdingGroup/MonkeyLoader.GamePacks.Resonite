using Elements.Core;
using FrooxEngine;
using HarmonyLib;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace MonkeyLoader.Resonite.Locale
{
    [HarmonyPatchCategory(nameof(LocaleDataInjector))]
    [HarmonyPatch(typeof(LocaleResource), nameof(LocaleResource.LoadTargetVariant))]
    internal sealed class LocaleDataInjector
        : ResoniteAsyncEventSourceMonkey<LocaleDataInjector, LocaleLoadingEvent>
    {
        internal static async Task LoadLocalesAsync(Elements.Assets.LocaleResource localeResource, IEnumerable<string> localeCodes)
        {
            foreach (var localeCode in localeCodes)
            {
                var eventData = new LocaleLoadingEvent(localeResource, localeCode, localeCode == LocaleExtensions.FallbackLocaleCode);

                await DispatchAsync(eventData);
            }
        }

        [HarmonyPostfix]
        private static void LoadTargetVariantPostfixAsync(LocaleResource __instance, LocaleVariantDescriptor variant, bool __state)
        {
            async Task Postfix()
            {
                var localeCodes = new List<string>();
                localeCodes.AddUnique(variant.LocaleCode);
                localeCodes.AddUnique(Elements.Assets.LocaleResource.GetMainLanguage(variant.LocaleCode));
                localeCodes.AddUnique(LocaleExtensions.FallbackLocaleCode);

                await LoadLocalesAsync(__instance.Data, localeCodes);

                if (__state)
                    __instance.OnLoadStateChanged();
            }

            AsyncHelpers.Await(Postfix());
        }

        [HarmonyPrefix]
        private static void LoadTargetVariantPrefix(LocaleResource __instance, out bool __state)
            => __state = __instance.Data != null;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> LoadTargetVariantTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var onLoadStateChangeMethod = AccessTools.Method(typeof(Asset), nameof(Asset.OnLoadStateChanged));

            foreach (var instruction in instructions)
            {
                if (instruction.Calls(onLoadStateChangeMethod))
                    yield return new CodeInstruction(OpCodes.Pop);
                else
                    yield return instruction;
            }
        }
    }
}