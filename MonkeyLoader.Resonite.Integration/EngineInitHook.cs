using FrooxEngine;
using HarmonyLib;
using MonkeyLoader.Meta;
using MonkeyLoader.Patching;
using MonkeyLoader.Resonite.Configuration;
using MonkeyLoader.Resonite.DataFeeds;
using MonkeyLoader.Resonite.Features.FrooxEngine;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;

namespace MonkeyLoader.Resonite
{
    // TODO: Add an event after InitializePostfixAsync is done?
    [HarmonyPatchCategory(nameof(EngineInitHook))]
    [HarmonyPatch(typeof(Engine), nameof(Engine.Initialize))]
    internal sealed class EngineInitHook : ConfiguredMonkey<EngineInitHook, LoadingConfig>
    {
        private static IResoniteMonkeyInternal[] ResoniteMonkeys
        {
            get
            {
                var monkeys = Mod.Loader.Mods
                    .GetMonkeysAscending()
                    .OfType<IResoniteMonkeyInternal>()
                    .ToArray();

                return monkeys;
            }
        }

        protected override IEnumerable<IFeaturePatch> GetFeaturePatches()
        {
            yield return new FeaturePatch<EngineInitialization>(PatchCompatibility.HookOnly);
        }

        private static Task? _engineInitHooksTask;

        private static async Task EngineInitializedAsync()
        {
            // Make sure the OnEngineInit hooks of ResoniteMonkeys are done
            if (_engineInitHooksTask is not null)
                await _engineInitHooksTask;
            else
                await RunEngineInitHooksAsync();

            // Run OnEngineReady hooks of ResoniteMonkeys
            SharedConfig.Initialize();
            await RunEngineReadyHooksAsync();

            // Set up calling the Engine hooks for hot (re)loading
            Mod.Loader.ModsRan += LateRunEngineHooks;

            // We prevent the real call of this, so must do it ourselves
            LoadProgressReporter.EngineReady();
        }

        /// <remarks>
        /// <see cref="Engine.Initialize"/> is compiled with .NET 11 runtime-async, so a postfix can't await
        /// anything. Instead, the hooks get injected into the method itself:
        /// <list type="bullet">
        ///     <item>The EngineInit hooks are started before its first await,
        ///     so they run alongside the rest of the Engine's initialization, as they did before.</item>
        ///     <item>The Engine's initialization only completes after awaiting the EngineInit hooks
        ///     and then running the EngineReady hooks.</item>
        /// </list>
        /// </remarks>
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> InitializeTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var startEngineInitHooksMethod = AccessTools.Method(typeof(EngineInitHook), nameof(StartEngineInitHooks));
            var engineInitializedMethod = AccessTools.Method(typeof(EngineInitHook), nameof(EngineInitializedAsync));

            var codes = instructions.ToList();

            // The task to await is already on the stack, so the call doesn't interfere with it
            var firstAwaitIndex = codes.FindIndex(instruction => instruction.Calls(RuntimeAsyncPatching.AwaitTaskMethod));

            if (firstAwaitIndex < 0)
            {
                Logger.Warn(() => "Couldn't find the first await in Engine.Initialize - starting EngineInit hooks at the beginning instead!");
                codes.Insert(0, new CodeInstruction(OpCodes.Call, startEngineInitHooksMethod));
            }
            else
            {
                codes.Insert(firstAwaitIndex, new CodeInstruction(OpCodes.Call, startEngineInitHooksMethod));
            }

            return RuntimeAsyncPatching.AwaitBeforeReturn(codes,
                () => [new CodeInstruction(OpCodes.Call, engineInitializedMethod)]);
        }

        private static void StartEngineInitHooks()
        {
            // Run OnEngineInit hooks of ResoniteMonkeys
            _engineInitHooksTask ??= RunEngineInitHooksAsync();
        }

        [HarmonyPrefix]
        private static void InitializePrefix(Engine __instance)
        {
            Logger.Info(() => "Engine started initializing! Adding shutdown hooks and executing EngineInit hooks on ResoniteMonkeys!");

            Mod.Loader.Logging.Controller.Handler += ResoniteLoggingHandler.Instance;

            __instance.OnShutdownRequest += OnEngineShutdownRequested;
            __instance.OnShutdown += OnEngineShutdown;

            // We add a total of 5 phases - this must match the real count
            LoadProgressReporter.AddFixedPhases(5);
        }

        private static void LateRunEngineHooks(MonkeyLoader loader, IEnumerable<Mod> mods)
        {
            var resoniteMonkeys = mods.GetMonkeysAscending()
                .OfType<IResoniteMonkeyInternal>()
                .ToArray();

            Logger.Trace(() => "Late-running EngineInit hooks in this order:");
            Logger.Trace(resoniteMonkeys);

            var sw = Stopwatch.StartNew();

            foreach (var resoniteMonkey in resoniteMonkeys)
                resoniteMonkey.EngineInit();

            Logger.Info(() => $"Done late-executing EngineInit hooks on ResoniteMonkeys in {sw.ElapsedMilliseconds}ms!");

            // ------------------------------------------------------------------------------------------------ //

            Logger.Trace(() => "Late-running EngineReady hooks in this order:");
            Logger.Trace(resoniteMonkeys);

            sw.Restart();

            foreach (var resoniteMonkey in resoniteMonkeys)
                resoniteMonkey.EngineReady();

            Logger.Info(() => $"Done late-executing EngineReady hooks on ResoniteMonkeys in {sw.ElapsedMilliseconds}ms!");

            Task.Run(async () =>
            {
                Mod.Loader.LogPotentialConflicts();

                Logger.Info(() => "Triggering reloading of fallback locale data for mods!");
                await LocaleExtensions.ReloadLocalesAsync();
            });
        }

        private static void OnEngineShutdown()
        {
            Logger.Info(() => "Engine shutdown has been triggered! Passing shutdown through to MonkeyLoader!");

            Mod.Loader.Shutdown();
        }

        private static void OnEngineShutdownRequested(string reason)
        {
            Logger.Info(() => "Engine shutdown has been requested! Executing EngineShutdownRequested hooks on ResoniteMonkeys!");

            var resoniteMonkeys = ResoniteMonkeys;
            Logger.Trace(() => "Running EngineShutdownRequested hooks in this order:");
            Logger.Trace(resoniteMonkeys);

            var sw = Stopwatch.StartNew();

            foreach (var resoniteMonkey in resoniteMonkeys)
                resoniteMonkey.EngineShutdownRequested(reason);

            Logger.Info(() => $"Done executing EngineShutdownRequested hooks on ResoniteMonkeys in {sw.ElapsedMilliseconds}ms!");
        }

        private static async Task RunEngineInitHooksAsync()
        {
            // This won't work if injectors get added in hot-loaded mods
            var dynamicModBuilder = new DynamicMod.Builder(Mod.GetLocaleKey("DataFeedInjectors"), new Version(1, 1, 0))
            {
                Description = "Contains the dynamically collected Monkeys that handle injecting elements into their respective DataFeed.",
                Title = "DataFeed Injectors",
                ProjectUrl = Mod.ProjectUrl,
                // IconPath = Mod.IconPath,
                IconUrl = Mod.IconUrl,
                Authors = ["Banane9"],
                IsGamePack = true
            };
            dynamicModBuilder.AddMonkeys(DataFeedInjectorManager.MonkeyTypes);

            dynamicModBuilder.CreateAndRunFor(Mod.Loader);

            var resoniteMonkeys = ResoniteMonkeys;
            Logger.Trace(() => "Running EngineInit hooks in this order:");
            Logger.Trace(resoniteMonkeys);

            LoadProgressReporter.AdvanceFixedPhase("Executing EngineInit Hooks…");

            var sw = Stopwatch.StartNew();

            foreach (var resoniteMonkey in resoniteMonkeys)
            {
                LoadProgressReporter.SetSubphase($"{resoniteMonkey.Mod.Id}{Environment.NewLine}  {resoniteMonkey.Name}");
                await LoadProgressReporter.RunForPrettySplashAsync(50, resoniteMonkey.EngineInit);
            }

            Logger.Info(() => $"Done executing EngineInit hooks on ResoniteMonkeys in {sw.ElapsedMilliseconds}ms!");
        }

        private static async Task RunEngineReadyHooksAsync()
        {
            Logger.Info(() => "Engine is done initializing! Executing EngineReady hooks on ResoniteMonkeys!");

            var resoniteMonkeys = ResoniteMonkeys;
            Logger.Trace(() => "Running EngineReady hooks in this order:");
            Logger.Trace(resoniteMonkeys);

            LoadProgressReporter.AdvanceFixedPhase("Executing EngineReady Hooks…");
            var sw = Stopwatch.StartNew();

            foreach (var resoniteMonkey in resoniteMonkeys)
            {
                LoadProgressReporter.SetSubphase($"{resoniteMonkey.Mod.Id}{Environment.NewLine}  {resoniteMonkey.Name}");
                await LoadProgressReporter.RunForPrettySplashAsync(50, resoniteMonkey.EngineReady);
            }

            LoadProgressReporter.AdvanceFixedPhase("Determining potential Mod conflicts…");
            await LoadProgressReporter.RunForPrettySplashAsync(200, Mod.Loader.LogPotentialConflicts);

            Logger.Info(() => $"Done executing EngineReady hooks on ResoniteMonkeys in {sw.ElapsedMilliseconds}ms!");

            LoadProgressReporter.AdvanceFixedPhase("Loading Fallback Locale Data for Mods…");
            sw.Restart();

            await LoadProgressReporter.RunForPrettySplashAsync(200, LocaleExtensions.LoadFallbackLocaleAsync);
            Logger.Info(() => $"Done loading fallback locale data for mods in {sw.ElapsedMilliseconds}ms!");

            LoadProgressReporter.AdvanceFixedPhase("Mods Fully Loaded");
        }
    }
}