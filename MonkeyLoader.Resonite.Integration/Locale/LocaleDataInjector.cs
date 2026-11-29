using Elements.Core;
using FrooxEngine;
using HarmonyLib;
using MonkeyLoader.Meta;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;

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

        private static async Task LoadModLocalesAsync(LocaleResource localeResource, LocaleVariantDescriptor variant, bool hadData)
        {
            var localeCodes = new List<string>();
            localeCodes.AddUnique(variant.LocaleCode);
            localeCodes.AddUnique(Elements.Assets.LocaleResource.GetMainLanguage(variant.LocaleCode));
            localeCodes.AddUnique(LocaleExtensions.FallbackLocaleCode);

            await LoadLocalesAsync(localeResource.Data, localeCodes);

            if (hadData)
                localeResource.OnLoadStateChanged();
        }

        /// <remarks>
        /// <see cref="LocaleResource.LoadTargetVariant"/> is compiled with .NET 11 runtime-async,
        /// so the mod locale loading has to be awaited inside of the method itself:
        /// <list type="bullet">
        ///     <item>Remember whether the resource had data at the start.</item>
        ///     <item>Remove the vanilla <see cref="Asset.OnLoadStateChanged"/> call.</item>
        ///     <item>Await loading the mod locales before returning, which triggers the load state change.</item>
        /// </list>
        /// </remarks>
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> LoadTargetVariantTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var onLoadStateChangeMethod = AccessTools.Method(typeof(Asset), nameof(Asset.OnLoadStateChanged));
            var getDataMethod = AccessTools.PropertyGetter(typeof(LocaleResource), nameof(LocaleResource.Data));
            var loadModLocalesMethod = AccessTools.Method(typeof(LocaleDataInjector), nameof(LoadModLocalesAsync));

            var hadDataLocal = generator.DeclareLocal(typeof(bool));

            IEnumerable<CodeInstruction> GetInstructions()
            {
                // hadData = this.Data != null;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, getDataMethod);
                yield return new CodeInstruction(OpCodes.Ldnull);
                yield return new CodeInstruction(OpCodes.Cgt_Un);
                yield return new CodeInstruction(OpCodes.Stloc, hadDataLocal);

                foreach (var instruction in instructions)
                {
                    if (instruction.Calls(onLoadStateChangeMethod))
                        yield return new CodeInstruction(OpCodes.Pop).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    else
                        yield return instruction;
                }
            }

            // await LoadModLocalesAsync(this, variant, hadData);
            return RuntimeAsyncPatching.AwaitBeforeReturn(GetInstructions(), () =>
            [
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldloc, hadDataLocal),
                new CodeInstruction(OpCodes.Call, loadModLocalesMethod)
            ]);
        }
    }
}