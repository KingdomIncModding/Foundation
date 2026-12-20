using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Assets.Behaviour.UI;
using Assets.Behaviour.UI.MainMenu;
using Assets.Source.Player;
using Assets.Source.Util;
using BepInEx;
using HarmonyLib;
using LightJson;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KingdomFoundation
{
    internal sealed class ModManagerChecks
    {
        private readonly List<string> checks = new List<string>();
        private readonly List<string> exceptions = new List<string>();
        private string error;
        private string directory;
        private string scratchPluginsDir;

        private void Assert(bool condition, string description)
        {
            if (!condition)
                throw new InvalidOperationException(description);
            checks.Add(description);
        }

        private void ObserveErrors(string message, string stack, LogType type)
        {
            if (type == LogType.Exception)
                exceptions.Add(message + "\n" + stack);
        }

        private void Step(Action action)
        {
            if (error != null)
                return;
            try
            {
                action();
            }
            catch (Exception failure)
            {
                error = failure.ToString();
            }
        }

        internal IEnumerator Run()
        {
            Application.logMessageReceived += ObserveErrors;
            directory = Path.Combine(Paths.GameRootPath, "modmanager-results");
            Directory.CreateDirectory(directory);
            scratchPluginsDir = Path.Combine(Paths.GameRootPath, "_Mods", "Foundation", "Verification", "ModManagerSmokePlugins");

            yield return new WaitForSecondsRealtime(4f);

            MainMenuModManagerUI modManager = null;

            Step(() =>
            {
                Assert(GamePlayer.Current == null && !SaveGame.LoadLatestSave(), "Smoke isolation keeps player saves untouched");
                Assert(MainMenuUI.Instance != null, "MainMenuUI is active");
                modManager = MainMenuUI.Instance.GetComponent<MainMenuModManagerUI>();
                Assert(modManager != null && modManager.ModsMenuButton != null, "Main Menu has Mods button attached");
                var label = modManager.ModsMenuButton.GetComponentInChildren<TMP_Text>(true);
                Assert(label != null && label.text == "Mods", "Main Menu button displays 'Mods'");
                Capture("modmanager-mainmenu.png");
                Click(modManager.ModsMenuButton);
            });
            yield return null;

            Step(() =>
            {
                Assert(modManager.IsOpen, "Clicking Mods opens the Mod Manager panel");
                Assert(modManager.DiscoveredMods.Any(m => m.IsCoreFramework && string.Equals(m.Guid, FoundationPlugin.Id, StringComparison.OrdinalIgnoreCase)),
                    "Real plugin discovery includes Foundation marked as Core Framework");
                Assert(modManager.DiscoveredMods.All(m => !string.Equals(m.Guid, Core.FoundationCorePlugin.Id, StringComparison.OrdinalIgnoreCase)),
                    "Discovery omits the internal Foundation Core companion");
                Assert(modManager.ApplyButton != null && !modManager.ApplyButton.interactable,
                    "Apply button starts disabled when there are no pending changes");
                Capture("modmanager-panel.png");
            });

            // Prepare isolated scratch plugins folder using Foundation.dll + 0Harmony.dll (never touching other mods)
            string alphaDll = null;
            string alphaDisabled = null;
            string betaDll = null;
            string betaDisabled = null;

            Step(() =>
            {
                if (Directory.Exists(scratchPluginsDir))
                    Directory.Delete(scratchPluginsDir, true);
                Directory.CreateDirectory(scratchPluginsDir);

                string foundationDll = typeof(FoundationPlugin).Assembly.Location;
                string harmonyDll = Path.Combine(Paths.BepInExRootPath, "core", "0Harmony.dll");

                string alphaDir = Path.Combine(scratchPluginsDir, "AlphaMod");
                string betaDir = Path.Combine(scratchPluginsDir, "BetaMod");
                string libDir = Path.Combine(scratchPluginsDir, "HelperLib");
                Directory.CreateDirectory(alphaDir);
                Directory.CreateDirectory(betaDir);
                Directory.CreateDirectory(libDir);

                alphaDll = Path.Combine(alphaDir, "AlphaMod.dll");
                alphaDisabled = alphaDll + ".disabled";
                betaDll = Path.Combine(betaDir, "BetaMod.dll");
                betaDisabled = betaDll + ".disabled";

                File.Copy(foundationDll, alphaDll, true);
                File.WriteAllText(Path.Combine(alphaDir, "AlphaMod.dll.vortex_backup"), "backup");
                File.Copy(foundationDll, betaDisabled, true);
                if (File.Exists(harmonyDll))
                    File.Copy(harmonyDll, Path.Combine(libDir, "0Harmony.dll"), true);

                ModManagerService.ResetForTest();
                ModManagerService.PluginRootOverrideForTest = scratchPluginsDir;
                ModManagerService.SuppressRestartProcessForTest = true;

                modManager.ReloadModsAndResetStaged();
                Assert(modManager.DiscoveredMods.Count == 2, "Isolated scan discovers both .dll and .dll.disabled mods while ignoring non-plugin DLLs and backups (found=" + modManager.DiscoveredMods.Count + ")");
                var alpha = modManager.DiscoveredMods.First(m => string.Equals(m.BaseDllPath, Path.GetFullPath(alphaDll), StringComparison.OrdinalIgnoreCase));
                var beta = modManager.DiscoveredMods.First(m => string.Equals(m.BaseDllPath, Path.GetFullPath(betaDll), StringComparison.OrdinalIgnoreCase));
                Assert(alpha.IsEnabledOnDisk && !beta.IsEnabledOnDisk, "Enabled (.dll) and Disabled (.dll.disabled) states are detected accurately");

                var toggles = modManager.PanelRoot.GetComponentsInChildren<Toggle>(true).Where(t => t.name == "ModToggle").ToArray();
                Assert(toggles.Length == 2, "Both discovered test mods render toggle rows");
                toggles[0].isOn = !toggles[0].isOn;
                toggles[1].isOn = !toggles[1].isOn;
            });
            yield return null;

            Step(() =>
            {
                Assert(modManager.ApplyButton.interactable, "Toggling mods enables the Apply button");
                Capture("modmanager-pending.png");
                Click(modManager.ApplyButton);
            });
            yield return null;

            Step(() =>
            {
                Assert(UIAlertWindow.Active, "Clicking Apply opens the Restart Required warning dialog");
                var alert = AccessTools.Field(typeof(UIAlertWindow), "_instance").GetValue(null) as UIAlertWindow;
                var buttonsParent = AccessTools.Field(typeof(UIAlertWindow), "_buttonsParent").GetValue(alert) as RectTransform;
                var btns = buttonsParent.GetComponentsInChildren<Button>(true)
                    .OrderBy(b => ((RectTransform)b.transform).position.x)
                    .ToArray();
                var labels = btns.Select(b => b.GetComponentInChildren<TMP_Text>(true).text).ToArray();
                Assert(labels.Length == 3 && labels[0] == "Restart Now" && labels[1] == "Restart Later" && labels[2] == "Cancel",
                    "Warning dialog displays buttons left-to-right as Restart Now | Restart Later | Cancel (got: " + string.Join(" | ", labels) + ")");

                var bodyText = AccessTools.Field(typeof(UIAlertWindow), "_body").GetValue(alert) as TMP_Text;
                var windowBody = (RectTransform)bodyText.transform.parent;
                var bodyCorners = new Vector3[4];
                windowBody.GetWorldCorners(bodyCorners);
                foreach (var btn in btns)
                {
                    var btnCorners = new Vector3[4];
                    ((RectTransform)btn.transform).GetWorldCorners(btnCorners);
                    Assert(btnCorners[0].x >= bodyCorners[0].x - 1f && btnCorners[2].x <= bodyCorners[2].x + 1f,
                        "Warning dialog button fits inside WindowBody: " + btn.GetComponentInChildren<TMP_Text>(true).text);
                }

                Capture("modmanager-warning.png");
                Click(btns[2]); // Cancel
            });
            yield return null;

            Step(() =>
            {
                Assert(!UIAlertWindow.Active, "Cancel closes the warning dialog");
                Assert(modManager.IsOpen, "Cancel keeps the Mod Manager panel open");
                Assert(File.Exists(alphaDll) && !File.Exists(alphaDisabled) && File.Exists(betaDisabled) && !File.Exists(betaDll),
                    "Cancel does not rename any mod files on disk");
                Click(modManager.ApplyButton);
            });
            yield return null;

            Step(() =>
            {
                Assert(UIAlertWindow.Active, "Apply opens warning dialog again");
                var alert = AccessTools.Field(typeof(UIAlertWindow), "_instance").GetValue(null) as UIAlertWindow;
                var buttonsParent = AccessTools.Field(typeof(UIAlertWindow), "_buttonsParent").GetValue(alert) as RectTransform;
                var laterBtn = buttonsParent.GetComponentsInChildren<Button>(true)
                    .First(b => b.GetComponentInChildren<TMP_Text>(true).text == "Restart Later");
                Click(laterBtn);
            });
            yield return null;

            Step(() =>
            {
                Assert(!UIAlertWindow.Active && !modManager.IsOpen, "Restart Later closes warning and returns to Main Menu");
                Assert(!File.Exists(alphaDll) && File.Exists(alphaDisabled), "Disabling renames AlphaMod.dll to AlphaMod.dll.disabled");
                Assert(File.Exists(betaDll) && !File.Exists(betaDisabled), "Enabling renames BetaMod.dll.disabled to BetaMod.dll");
                Assert(ModManagerService.TestRestartInvocations == 0, "Restart Later does not restart the game");

                // Re-open and test Restart Now flow
                Click(modManager.ModsMenuButton);
            });
            yield return null;

            Step(() =>
            {
                Assert(modManager.IsOpen, "Mods panel re-opens cleanly");
                var alphaRow = modManager.PanelRoot.GetComponentsInChildren<TMP_Text>(true)
                    .First(t => t.name == "Details" && t.text.IndexOf("AlphaMod.dll.disabled", StringComparison.OrdinalIgnoreCase) >= 0)
                    .transform.parent;
                var alphaToggle = alphaRow.GetComponentInChildren<Toggle>(true);
                alphaToggle.isOn = true;
            });
            yield return null;

            Step(() =>
            {
                Click(modManager.ApplyButton);
            });
            yield return null;

            Step(() =>
            {
                var alert = AccessTools.Field(typeof(UIAlertWindow), "_instance").GetValue(null) as UIAlertWindow;
                var buttonsParent = AccessTools.Field(typeof(UIAlertWindow), "_buttonsParent").GetValue(alert) as RectTransform;
                var nowBtn = buttonsParent.GetComponentsInChildren<Button>(true)
                    .First(b => b.GetComponentInChildren<TMP_Text>(true).text == "Restart Now");
                Click(nowBtn);
            });
            yield return null;

            Step(() =>
            {
                Assert(File.Exists(alphaDll) && !File.Exists(alphaDisabled), "Restart Now applies the re-enable rename back to AlphaMod.dll");
                Assert(ModManagerService.TestRestartInvocations == 1, "Restart Now invokes the game restart routine once");
                Assert(exceptions.Count == 0, "Zero Unity exceptions during Mod Manager checks");
            });

            // Clean up scratch directory and restore state
            try
            {
                ModManagerService.PluginRootOverrideForTest = null;
                ModManagerService.SuppressRestartProcessForTest = false;
                ModManagerService.ResetForTest();
                if (Directory.Exists(scratchPluginsDir))
                    Directory.Delete(scratchPluginsDir, true);
            }
            catch { }

            var report = new JsonObject
            {
                { "passed", error == null && exceptions.Count == 0 },
                { "version", FoundationPlugin.Version },
                { "count", checks.Count },
                { "checks", new JsonArray(checks.Select(c => (JsonValue)c).ToArray()) },
                { "error", error ?? "" },
                { "exceptions", new JsonArray(exceptions.Select(c => (JsonValue)c).ToArray()) }
            };
            File.WriteAllText(Path.Combine(directory, "modmanager-tests.json"), report.ToString());
            Application.logMessageReceived -= ObserveErrors;
            Application.Quit();
        }

        private void Click(Selectable control)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)control.transform;
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var data = new PointerEventData(EventSystem.current)
            {
                position = point,
                button = PointerEventData.InputButton.Left
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            Assert(hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Selectable>() == control,
                "Real UI pointer reaches " + control.name + "; hits=" + string.Join(",", hits.Select(h => h.gameObject.name)));
            ExecuteEvents.Execute(control.gameObject, data, ExecuteEvents.pointerClickHandler);
        }

        private void Capture(string name)
        {
            Canvas.ForceUpdateCanvases();
            var camera = Resources.FindObjectsOfTypeAll<Camera>().First(c => c.enabled && c.gameObject.activeInHierarchy);
            var canvases = Resources.FindObjectsOfTypeAll<Canvas>().Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            var target = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
            var old = RenderTexture.active;
            var oldTarget = camera.targetTexture;
            var oldMask = camera.cullingMask;
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            try
            {
                foreach (var canvas in canvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 10;
                }

                camera.cullingMask = -1;
                camera.targetTexture = target;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(directory, name), ImageConversion.EncodeToPNG(texture));
            }
            finally
            {
                camera.targetTexture = oldTarget;
                camera.cullingMask = oldMask;
                foreach (var canvas in canvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    canvas.worldCamera = null;
                }

                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(texture);
            }
        }
    }
}
