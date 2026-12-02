using FrooxEngine;
using HarmonyLib;
using MonkeyLoader.Meta;
using MonkeyLoader.Patching;
using MonkeyLoader.Resonite.Configuration;
using MonkeyLoader.Resonite.DataFeeds;
using MonkeyLoader.Resonite.Features.FrooxEngine;
using System.Diagnostics;

namespace MonkeyLoader.Resonite
{
    // TODO: Add an event after InitializePostfixAsync is done?
    [HarmonyPatch(typeof(Engine))]
    [HarmonyPatchCategory(nameof(EngineInitHook))]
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

        private static async Task InitializePostfixAsync()
        {
            // Run OnEngineReady hooks of ResoniteMonkeys
            SharedConfig.Initialize();
            await RunEngineReadyHooksAsync();

            // Set up calling the Engine hooks for hot (re)loading
            Mod.Loader.ModsRan += LateRunEngineHooks;

            // We prevent the real call of this, so must do it ourselves
            LoadProgressReporter.EngineReady();
        }

        private static async Task InitializeRenderSystemPostfixAsync()
        {
            // Hooking after InitializeRenderSystem now, as that seems like a useful thing to have in place
            // and is likely where the code was running before too, since that method doesn't actually use await itself.
            Logger.Info(() => "Engine started initializing! Adding shutdown hooks and executing EngineInit hooks on ResoniteMonkeys!");

            Mod.Loader.Logging.Controller.Handler += ResoniteLoggingHandler.Instance;

            Engine.Current.OnShutdownRequest += OnEngineShutdownRequested;
            Engine.Current.OnShutdown += OnEngineShutdown;

            // We add a total of 5 phases - this must match the real count
            LoadProgressReporter.AddFixedPhases(5);

            // Run OnEngineInit hooks of ResoniteMonkeys
            await RunEngineInitHooksAsync();
        }

        [HarmonyTranspiler]
        [HarmonyPatch(nameof(Engine.InitializeRenderSystem))]
        private static IEnumerable<CodeInstruction> InitializeRenderSystemTranspiler(IEnumerable<CodeInstruction> instructions)
            => instructions.AwaitBeforeReturn(InitializeRenderSystemPostfixAsync);

        [HarmonyTranspiler]
        [HarmonyPatch(nameof(Engine.Initialize))]
        private static IEnumerable<CodeInstruction> InitializeTranspiler(IEnumerable<CodeInstruction> instructions)
            => instructions.AwaitBeforeReturn(InitializePostfixAsync);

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