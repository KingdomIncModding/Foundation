using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Assets.Source.Flow;
using Assets.Source.Flow.Elements;
using Assets.Source.Items;
using Assets.Source.Player;
using Assets.Source.Util;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using LightJson;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KingdomFoundation.PerformanceVerification
{
    [BepInPlugin("urakka.kingdominc.foundation.performance-verification", "Foundation Performance Verification", "1.0.0")]
    public sealed class PerformanceVerificationPlugin : BaseUnityPlugin
    {
        static readonly Dictionary<MethodBase, CallbackTiming> timings = new Dictionary<MethodBase, CallbackTiming>();
        static bool measuring;
        readonly List<string> errors = new List<string>();
        readonly Harmony safety = new Harmony("urakka.kingdominc.foundation.performance-verification");
        string output;

        void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-foundation-performance")) { enabled = false; return; }
            output = Path.Combine(Paths.GameRootPath, "performance-results");
            Directory.CreateDirectory(output);
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            foreach (var name in new[] { "Store", "DoSave", "StoreAutosaveState" })
                safety.Patch(AccessTools.Method(typeof(SaveGame), name), prefix: new HarmonyMethod(GetType(), nameof(Skip)));
            safety.Patch(AccessTools.Method(typeof(SaveGame), "LoadLatestSave"), prefix: new HarmonyMethod(GetType(), nameof(False)));
            safety.Patch(AccessTools.Method(typeof(SteamManager), "Awake"), prefix: new HarmonyMethod(GetType(), nameof(Skip)));
            safety.Patch(AccessTools.PropertyGetter(typeof(SteamManager), "Initialized"), prefix: new HarmonyMethod(GetType(), nameof(False)));
            safety.Patch(AccessTools.Method(typeof(SteamAchievement), "Trigger"), prefix: new HarmonyMethod(GetType(), nameof(Skip)));
            safety.Patch(AccessTools.Method(typeof(Assets.Behaviour.UI.MainMenu.MainMenuUI), "Update"), prefix: new HarmonyMethod(GetType(), nameof(Skip)));
            SaveGame.SavesPath = Path.Combine(output, "Saves");
            Directory.CreateDirectory(SaveGame.SavesPath);
            AccessTools.Field(typeof(SaveGame), "SavesDir").SetValue(null, new DirectoryInfo(SaveGame.SavesPath));
            Application.logMessageReceived += Observe;
            StartCoroutine(Run());
        }

        static bool Skip() => false;
        static bool False(ref bool __result) { __result = false; return false; }
        void Observe(string message, string stack, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception) && errors.Count < 32) errors.Add(message + "\n" + stack);
        }

        IEnumerator Run()
        {
            yield return new WaitForSecondsRealtime(5);
            var result = new JsonObject();
            try
            {
                if (GamePlayer.Current != null) throw new InvalidOperationException("A user kingdom was unexpectedly loaded.");
                var fixture = Path.Combine(Paths.GameRootPath, "benchmark-input.save");
                if (File.Exists(fixture))
                {
                    new SaveGameFile(new FileInfo(fixture)).LoadSaveGame();
                    result["copiedSave"] = true;
                    SceneManager.LoadScene("Game");
                }
                else
                {
                    result["simulation"] = MeasureSimulation();
                    CreateVisualWorld();
                }
            }
            catch (Exception ex) { result["failure"] = ex.ToString(); }
            if (!result.ContainsKey("failure"))
            {
                yield return new WaitForSecondsRealtime(2);
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                for (int i = 0; i < 120; i++) yield return null;
                var frameTimes = new double[Environment.GetCommandLineArgs().Contains("-profile-only") ? 30 : 360];
                long previousFrame = Stopwatch.GetTimestamp();
                for (int i = 0; i < frameTimes.Length; i++)
                {
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    frameTimes[i] = (now - previousFrame) * 1000.0 / Stopwatch.Frequency;
                    previousFrame = now;
                }
                var sortedFrames = frameTimes.OrderBy(value => value).ToArray();
                result["uninstrumentedFrames"] = new JsonObject {
                    ["samples"] = frameTimes.Length, ["meanMilliseconds"] = frameTimes.Average(),
                    ["medianMilliseconds"] = sortedFrames[sortedFrames.Length / 2], ["p95Milliseconds"] = sortedFrames[(int)(sortedFrames.Length * .95)],
                    ["meanFps"] = 1000.0 / frameTimes.Average(), ["vSyncCount"] = QualitySettings.vSyncCount,
                    ["targetFrameRate"] = Application.targetFrameRate, ["timeScale"] = Time.timeScale,
                    ["width"] = Screen.width, ["height"] = Screen.height
                };
                result["world"] = new JsonObject { ["workspaces"] = GamePlayer.Current.Flows.Count,
                    ["buildings"] = GamePlayer.Current.Flows.Sum(flow => flow.Elements.Count),
                    ["pipes"] = GamePlayer.Current.Flows.Sum(flow => flow.Pipes.Count),
                    ["currentWorkspace"] = GamePlayer.Current.CurrentFlow, ["zoom"] = GamePlayer.Current.ActiveFlow.Zoom,
                    ["cameraX"] = GamePlayer.Current.ActiveFlow.CameraPos.x, ["cameraY"] = GamePlayer.Current.ActiveFlow.CameraPos.y };
                try { InstallCallbackTiming(); }
                catch (Exception ex) { result["failure"] = ex.ToString(); }
                for (int i = 0; i < 60; i++) yield return null;
                measuring = true;
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 180; i++) yield return null;
                timer.Stop();
                measuring = false;
                result["syntheticMillisecondsPerFrame"] = timer.Elapsed.TotalMilliseconds / 180;
                result["callbacks"] = new JsonArray(timings.Values.OrderByDescending(value => value.Ticks).Select(value => (JsonValue)new JsonObject {
                    ["method"] = value.Method.DeclaringType.FullName + "." + value.Method.Name,
                    ["calls"] = value.Calls, ["totalMilliseconds"] = value.Ticks * 1000.0 / Stopwatch.Frequency
                }).ToArray());
            }
            result["errors"] = new JsonArray(errors.Select(value => (JsonValue)value).ToArray());
            result["plugins"] = new JsonArray(Chainloader.PluginInfos.Values.Select(value => (JsonValue)(value.Metadata.Name + " " + value.Metadata.Version)).ToArray());
            result["saveFilesWritten"] = Directory.EnumerateFiles(SaveGame.SavesPath).Count();
            result["passed"] = !result.ContainsKey("failure") && errors.Count == 0 && Directory.EnumerateFiles(SaveGame.SavesPath).Count() == 0;
            File.WriteAllText(Path.Combine(output, "results.json"), result.ToString());
            Application.logMessageReceived -= Observe;
            Application.Quit();
        }

        static JsonObject MeasureSimulation()
        {
            var result = new JsonObject();
            foreach (bool blocked in new[] { false, true })
            {
                var player = new GamePlayer();
                var flow = new FlowDiagram();
                player.Flows.Add(flow);
                GamePlayer.Current = player;
                var item = new ItemType("foundation_performance_fixture");
                int count = blocked ? 250 : 1000;
                for (int i = 0; i < count; i++)
                {
                    if (!blocked) { flow.Elements.Add(new Collector()); continue; }
                    var spawner = new DevSpawner { Item = item };
                    spawner.Outputs[0].BufferSize = 16;
                    for (int j = 0; j < 16; j++) spawner.Outputs[0].BufferedItems.Add(new InventoryItem(item));
                    flow.Elements.Add(spawner);
                }
                for (int i = 0; i < 20; i++) flow.Update(1f / 60f);
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 240; i++) flow.Update(1f / 60f);
                timer.Stop();
                result[blocked ? "blocked250Buffers16" : "idle1000Collectors"] = timer.Elapsed.TotalMilliseconds / 240;
            }
            GamePlayer.Current = null;
            return result;
        }

        static void CreateVisualWorld()
        {
            var player = GamePlayer.CreateNewPlayer();
            var flow = player.Flows[0];
            flow.Elements.Clear(); flow.Pipes.Clear(); flow.Decorations.Clear();
            flow.Label = "Isolated performance fixture";
            for (int i = 0; i < 500; i++)
                flow.Elements.Add(new Collector { Position = new Vector2Int((i % 25) * 192, -(i / 25) * 192) });
            SceneManager.LoadScene("Game");
        }

        void InstallCallbackTiming()
        {
            var assemblies = Chainloader.PluginInfos.Values.Where(value => value.Instance != null).Select(value => value.Instance.GetType().Assembly).Distinct();
            foreach (var assembly in assemblies)
                foreach (var type in assembly.GetTypes().Where(type => typeof(MonoBehaviour).IsAssignableFrom(type) && type != GetType()))
                    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Where(method => (method.Name == "Update" || method.Name == "LateUpdate") && method.GetParameters().Length == 0 && !method.IsAbstract))
                    {
                        TimeMethod(method);
                    }
            TimeMethod(AccessTools.Method(typeof(GamePlayer), "Update"));
            // Include third-party native hook handlers; these costs are not visible in MonoBehaviour callbacks.
            foreach (var original in Harmony.GetAllPatchedMethods().ToArray())
            {
                var patches = Harmony.GetPatchInfo(original);
                foreach (var patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Finalizers))
                    if (patch.owner != safety.Id && patch.PatchMethod != null && !patch.PatchMethod.IsGenericMethod)
                        TimeMethod(patch.PatchMethod);
            }
            foreach (var specification in new[] {
                "KingdomFoundation.Api.GameExecutionHooks|BeginScope|Ended",
                "KingdomGlobalLedger.LedgerObserver|Begin|End",
                "KingdomGlobalLedger.LedgerBook|RecordBatch",
                "KingdomGlobalLedger.LedgerLocations|Reconcile",
                "BalancedContainers.ProductionRateTracker|BeginBuildingActivity|EndBuildingActivity"
            })
            {
                var parts = specification.Split('|');
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(parts[0], false)).FirstOrDefault(value => value != null);
                if (type == null) continue;
                for (int i = 1; i < parts.Length; i++) TimeMethod(AccessTools.Method(type, parts[i]));
            }
        }

        void TimeMethod(MethodBase method)
        {
            if (method == null || timings.ContainsKey(method)) return;
            timings[method] = new CallbackTiming { Method = method };
            safety.Patch(method, prefix: new HarmonyMethod(GetType(), nameof(BeginTiming)), postfix: new HarmonyMethod(GetType(), nameof(EndTiming)));
        }

        static void BeginTiming(out long __state) => __state = measuring ? Stopwatch.GetTimestamp() : 0;
        static void EndTiming(MethodBase __originalMethod, long __state)
        {
            if (__state == 0) return;
            long elapsed = Stopwatch.GetTimestamp() - __state;
            var timing = timings[__originalMethod]; timing.Ticks += elapsed; timing.Calls++;
        }
    }
}
