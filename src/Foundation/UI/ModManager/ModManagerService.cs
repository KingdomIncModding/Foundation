using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using LightJson;
using Mono.Cecil;
using UnityEngine;

namespace KingdomFoundation
{
    /// <summary>
    /// Discovers installed BepInEx mods (.dll and .dll.disabled), applies enable/disable renames,
    /// tracks restart requirements, and relaunches the game cleanly.
    /// </summary>
    public static class ModManagerService
    {
        public const string DisabledSuffix = ".disabled";

        public sealed class ApplyResult
        {
            public int AppliedImmediately { get; set; }
            public int QueuedForExit { get; set; }
            public List<string> Errors { get; } = new List<string>();
            public bool Succeeded => Errors.Count == 0;
            public int TotalChanged => AppliedImmediately + QueuedForExit;
        }

        private sealed class DeferredRename
        {
            public string SourcePath;
            public string TargetPath;
            public bool DesiredEnabled;
        }

        private static readonly object sync = new object();
        private static readonly HashSet<string> startupLoadedBasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, PluginInfo> loadedPluginsByBasePath = new Dictionary<string, PluginInfo>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DeferredRename> deferredRenames = new Dictionary<string, DeferredRename>(StringComparer.OrdinalIgnoreCase);

        private static bool startupLocked;
        private static bool quittingHooked;
        private static bool restartingViaHelper;

        internal static string PluginRootOverrideForTest { get; set; }
        internal static bool SuppressRestartProcessForTest { get; set; }
        internal static int TestRestartInvocations { get; private set; }

        public static event Action StateChanged;

        public static string PluginRootPath =>
            !string.IsNullOrEmpty(PluginRootOverrideForTest) ? PluginRootOverrideForTest : Paths.PluginPath;

        public static bool HasPendingRestart
        {
            get
            {
                var mods = DiscoverMods();
                return mods.Any(m => m.RequiresRestart);
            }
        }

        public static void EnsureStartupSnapshot()
        {
            lock (sync)
            {
                if (startupLocked)
                    return;

                foreach (var pair in Chainloader.PluginInfos)
                {
                    var info = pair.Value;
                    if (info?.Metadata == null || string.IsNullOrEmpty(info.Location))
                        continue;
                    if (string.Equals(info.Metadata.GUID, Core.FoundationCorePlugin.Id, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string basePath = NormalizeBaseDllPath(info.Location);
                    if (string.IsNullOrEmpty(basePath))
                        continue;

                    startupLoadedBasePaths.Add(basePath);
                    if (!loadedPluginsByBasePath.ContainsKey(basePath)
                        || string.Equals(info.Metadata.GUID, FoundationPlugin.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        loadedPluginsByBasePath[basePath] = info;
                    }
                }
            }
        }

        public static string NormalizeBaseDllPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            try
            {
                string full = Path.GetFullPath(path);
                if (full.EndsWith(".dll" + DisabledSuffix, StringComparison.OrdinalIgnoreCase))
                    return full.Substring(0, full.Length - DisabledSuffix.Length);
                if (full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    return full;
                return full;
            }
            catch
            {
                return path;
            }
        }

        public static bool IsDisabledDllPath(string path)
        {
            return !string.IsNullOrEmpty(path)
                && path.EndsWith(".dll" + DisabledSuffix, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsEnabledDllPath(string path)
        {
            return !string.IsNullOrEmpty(path)
                && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        }

        public static List<ManagedModEntry> DiscoverMods()
        {
            EnsureStartupSnapshot();

            string root = PluginRootPath;
            bool usingOverride = !string.IsNullOrEmpty(PluginRootOverrideForTest);
            string foundationLocation = null;
            try
            {
                foundationLocation = NormalizeBaseDllPath(typeof(FoundationPlugin).Assembly.Location);
            }
            catch { }

            var byBasePath = new Dictionary<string, ManagedModEntry>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
            {
                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories);
                }
                catch
                {
                    files = Array.Empty<string>();
                }

                // Process enabled .dll files before .dll.disabled so if both exist in a folder, the active one wins cleanly.
                var candidates = files
                    .Where(f => IsEnabledDllPath(f) || IsDisabledDllPath(f))
                    .OrderBy(f => IsDisabledDllPath(f) ? 1 : 0)
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (string filePath in candidates)
                {
                    string fullPath;
                    try { fullPath = Path.GetFullPath(filePath); }
                    catch { continue; }

                    bool isDisabled = IsDisabledDllPath(fullPath);
                    string basePath = NormalizeBaseDllPath(fullPath);
                    if (string.IsNullOrEmpty(basePath) || byBasePath.ContainsKey(basePath))
                        continue;

                    PluginInfo loadedInfo = null;
                    bool loadedAtStartup = false;
                    if (!usingOverride)
                    {
                        lock (sync)
                        {
                            loadedAtStartup = startupLoadedBasePaths.Contains(basePath);
                            loadedPluginsByBasePath.TryGetValue(basePath, out loadedInfo);
                        }
                    }

                    var entry = BuildModEntry(root, fullPath, basePath, !isDisabled, loadedAtStartup, loadedInfo, foundationLocation, usingOverride);
                    if (entry != null)
                        byBasePath[basePath] = entry;
                }
            }

            // Include any loaded plugin whose DLL might sit outside the scanned root (only in live mode).
            if (!usingOverride)
            {
                lock (sync)
                {
                    foreach (var kv in loadedPluginsByBasePath)
                    {
                        if (byBasePath.ContainsKey(kv.Key))
                            continue;
                        var info = kv.Value;
                        if (info == null || string.IsNullOrEmpty(info.Location))
                            continue;
                        string fullPath = info.Location;
                        bool existsEnabled = File.Exists(fullPath);
                        bool existsDisabled = !existsEnabled && File.Exists(kv.Key + DisabledSuffix);
                        if (!existsEnabled && !existsDisabled)
                            continue;

                        string actualPath = existsEnabled ? fullPath : (kv.Key + DisabledSuffix);
                        var entry = BuildModEntry(root, actualPath, kv.Key, existsEnabled, true, info, foundationLocation, false);
                        if (entry != null)
                            byBasePath[kv.Key] = entry;
                    }
                }
            }

            lock (sync)
            {
                foreach (var entry in byBasePath.Values)
                {
                    if (deferredRenames.TryGetValue(entry.BaseDllPath, out var pending))
                    {
                        if (pending.DesiredEnabled == entry.IsEnabledOnDisk)
                            deferredRenames.Remove(entry.BaseDllPath);
                        else
                            entry.QueuedOnExitEnabled = pending.DesiredEnabled;
                    }
                }
            }

            var result = byBasePath.Values.ToList();
            result.Sort((a, b) =>
            {
                if (a.IsCoreFramework != b.IsCoreFramework)
                    return a.IsCoreFramework ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        private static ManagedModEntry BuildModEntry(
            string pluginRoot,
            string actualPath,
            string basePath,
            bool isEnabledOnDisk,
            bool loadedAtStartup,
            PluginInfo loadedInfo,
            string foundationBasePath,
            bool usingOverride)
        {
            string guid = null;
            string name = null;
            string version = null;
            string author = null;
            string description = null;
            bool isConfirmedPlugin = false;

            if (loadedInfo?.Metadata != null)
            {
                guid = loadedInfo.Metadata.GUID;
                name = loadedInfo.Metadata.Name;
                version = loadedInfo.Metadata.Version?.ToString();
                isConfirmedPlugin = true;
            }
            else
            {
                if (TryInspectBepInPluginWithCecil(actualPath, out var cecilGuid, out var cecilName, out var cecilVersion, out bool cecilParsedOk))
                {
                    guid = cecilGuid;
                    name = cecilName;
                    version = cecilVersion;
                    isConfirmedPlugin = true;
                }
                else if (cecilParsedOk)
                {
                    // Valid .NET assembly with zero [BepInPlugin] classes (e.g., helper/dependency library DLL).
                    // Skip unless it was explicitly renamed to .dll.disabled by the user.
                    if (isEnabledOnDisk)
                        return null;
                }
                else
                {
                    // Native or unreadable DLL: ignore active non-managed DLLs, keep explicitly disabled .dll.disabled files.
                    if (isEnabledOnDisk)
                        return null;
                }
            }

            // Enrich from sibling mod.json if present.
            TryReadSiblingModJson(actualPath, out var jsonName, out var jsonVersion, out var jsonAuthor, out var jsonDescription);
            if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(jsonName))
                name = jsonName;
            if (string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(jsonVersion))
                version = jsonVersion;
            author = jsonAuthor;
            description = jsonDescription;

            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(basePath);

            if (string.IsNullOrWhiteSpace(guid))
                guid = isConfirmedPlugin ? name : Path.GetFileNameWithoutExtension(basePath);

            bool isCore = !usingOverride && (
                string.Equals(guid, FoundationPlugin.Id, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(foundationBasePath) && string.Equals(basePath, foundationBasePath, StringComparison.OrdinalIgnoreCase)));

            string relativeFolder = "";
            try
            {
                string dir = Path.GetDirectoryName(actualPath) ?? "";
                string normRoot = Path.GetFullPath(pluginRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (dir.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase) && dir.Length > normRoot.Length)
                    relativeFolder = dir.Substring(normRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch { }

            return new ManagedModEntry
            {
                Guid = guid,
                Name = name,
                Version = version ?? "",
                Author = author ?? "",
                Description = description ?? "",
                BaseDllPath = basePath,
                CurrentPath = actualPath,
                FileName = Path.GetFileName(actualPath),
                RelativeFolder = relativeFolder,
                IsEnabledOnDisk = isEnabledOnDisk,
                IsLoadedAtStartup = loadedAtStartup,
                IsCoreFramework = isCore
            };
        }

        private static bool TryInspectBepInPluginWithCecil(
            string filePath,
            out string guid,
            out string name,
            out string version,
            out bool parsedSuccessfully)
        {
            guid = null;
            name = null;
            version = null;
            parsedSuccessfully = false;

            try
            {
                // Read all bytes into memory so we NEVER hold a file lock on disk.
                byte[] raw = File.ReadAllBytes(filePath);
                using var ms = new MemoryStream(raw, writable: false);
                var readerParams = new ReaderParameters { ReadSymbols = false };
                using var assembly = AssemblyDefinition.ReadAssembly(ms, readerParams);
                parsedSuccessfully = true;

                string fallbackGuid = null;
                string fallbackName = null;
                string fallbackVersion = null;

                foreach (var type in assembly.MainModule.Types)
                {
                    if (!type.HasCustomAttributes)
                        continue;

                    foreach (var attr in type.CustomAttributes)
                    {
                        if (attr.AttributeType == null)
                            continue;
                        string attrFull = attr.AttributeType.FullName;
                        if (attrFull != "BepInEx.BepInPlugin" && attr.AttributeType.Name != "BepInPlugin")
                            continue;

                        if (attr.ConstructorArguments.Count < 3)
                            continue;

                        string g = attr.ConstructorArguments[0].Value as string;
                        string n = attr.ConstructorArguments[1].Value as string;
                        string v = attr.ConstructorArguments[2].Value as string;
                        if (string.IsNullOrWhiteSpace(g))
                            continue;

                        // Skip internal FoundationCorePlugin companion when scanning Foundation.dll
                        if (string.Equals(g, Core.FoundationCorePlugin.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            fallbackGuid = g;
                            fallbackName = n;
                            fallbackVersion = v;
                            continue;
                        }

                        guid = g;
                        name = n;
                        version = v;
                        return true;
                    }
                }

                if (!string.IsNullOrEmpty(fallbackGuid))
                {
                    guid = fallbackGuid;
                    name = fallbackName;
                    version = fallbackVersion;
                    return true;
                }

                return false;
            }
            catch
            {
                parsedSuccessfully = false;
                return false;
            }
        }

        private static void TryReadSiblingModJson(
            string dllPath,
            out string name,
            out string version,
            out string author,
            out string description)
        {
            name = null;
            version = null;
            author = null;
            description = null;

            try
            {
                string dir = Path.GetDirectoryName(dllPath);
                if (string.IsNullOrEmpty(dir))
                    return;

                // Only attach sibling mod.json when it sits in the mod's own subfolder (not directly in BepInEx/plugins).
                string root = PluginRootPath;
                if (!string.IsNullOrEmpty(root))
                {
                    string normDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string normRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(normDir, normRoot, StringComparison.OrdinalIgnoreCase))
                        return;
                }

                string modJsonPath = Path.Combine(dir, "mod.json");
                if (!File.Exists(modJsonPath))
                    return;

                var parsed = JsonValue.Parse(File.ReadAllText(modJsonPath));
                if (!parsed.IsJsonObject)
                    return;

                var obj = parsed.AsJsonObject;
                if (obj.ContainsKey("name") && obj["name"].IsString)
                    name = obj["name"].AsString;
                if (obj.ContainsKey("version") && obj["version"].IsString)
                    version = obj["version"].AsString;
                if (obj.ContainsKey("author") && obj["author"].IsString)
                    author = obj["author"].AsString;
                if (obj.ContainsKey("description") && obj["description"].IsString)
                    description = obj["description"].AsString;
            }
            catch { }
        }

        public static ApplyResult ApplyChanges(IReadOnlyDictionary<string, bool> desiredEnabledByBasePath)
        {
            EnsureStartupSnapshot();
            lock (sync)
            {
                startupLocked = true;
            }

            var result = new ApplyResult();
            if (desiredEnabledByBasePath == null || desiredEnabledByBasePath.Count == 0)
                return result;

            var discovered = DiscoverMods().ToDictionary(m => m.BaseDllPath, StringComparer.OrdinalIgnoreCase);

            foreach (var kv in desiredEnabledByBasePath)
            {
                string basePath = NormalizeBaseDllPath(kv.Key);
                bool wantEnabled = kv.Value;

                if (string.IsNullOrEmpty(basePath) || !discovered.TryGetValue(basePath, out var entry))
                    continue;

                if (entry.IsCoreFramework)
                    continue;

                if (entry.EffectiveEnabled == wantEnabled)
                    continue;

                string enabledPath = entry.BaseDllPath;
                string disabledPath = entry.BaseDllPath + DisabledSuffix;
                string sourcePath = wantEnabled ? disabledPath : enabledPath;
                string targetPath = wantEnabled ? enabledPath : disabledPath;

                // If disk is already in the desired state and there was only a queued-on-exit rename, just cancel the queue.
                if (entry.IsEnabledOnDisk == wantEnabled)
                {
                    lock (sync)
                    {
                        deferredRenames.Remove(basePath);
                    }
                    result.AppliedImmediately++;
                    continue;
                }

                if (!File.Exists(sourcePath))
                {
                    // Fallback to entry.CurrentPath if exact casing or location differed.
                    if (!string.IsNullOrEmpty(entry.CurrentPath) && File.Exists(entry.CurrentPath))
                        sourcePath = entry.CurrentPath;
                    else
                    {
                        result.Errors.Add($"{entry.Name}: file not found ({Path.GetFileName(sourcePath)})");
                        continue;
                    }
                }

                try
                {
                    if (File.Exists(targetPath) && !string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
                        File.Delete(targetPath);

                    File.Move(sourcePath, targetPath);
                    lock (sync)
                    {
                        deferredRenames.Remove(basePath);
                    }
                    result.AppliedImmediately++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Windows locked the loaded DLL handle. Queue it for immediate execution once the game exits.
                    lock (sync)
                    {
                        deferredRenames[basePath] = new DeferredRename
                        {
                            SourcePath = sourcePath,
                            TargetPath = targetPath,
                            DesiredEnabled = wantEnabled
                        };
                    }
                    EnsureQuittingHook();
                    result.QueuedForExit++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{entry.Name}: {ex.Message}");
                }
            }

            StateChanged?.Invoke();
            return result;
        }

        private static void EnsureQuittingHook()
        {
            lock (sync)
            {
                if (quittingHooked)
                    return;
                quittingHooked = true;
                Application.quitting += OnApplicationQuitting;
            }
        }

        private static void OnApplicationQuitting()
        {
            if (restartingViaHelper)
                return;

            List<DeferredRename> pending;
            lock (sync)
            {
                if (deferredRenames.Count == 0)
                    return;
                pending = deferredRenames.Values.ToList();
                deferredRenames.Clear();
            }

            try
            {
                LaunchExitHelper(pending, relaunchGame: false);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("[Foundation ModManager] Failed to launch deferred rename helper on quit: " + ex);
            }
        }

        public static bool RestartGame()
        {
            if (SuppressRestartProcessForTest)
            {
                TestRestartInvocations++;
                return true;
            }

            List<DeferredRename> pending;
            lock (sync)
            {
                pending = deferredRenames.Values.ToList();
                deferredRenames.Clear();
                restartingViaHelper = true;
            }

            try
            {
                LaunchExitHelper(pending, relaunchGame: true);
                Application.Quit();
                return true;
            }
            catch (Exception ex)
            {
                restartingViaHelper = false;
                UnityEngine.Debug.LogError("[Foundation ModManager] Failed to restart game: " + ex);
                return false;
            }
        }

        private static void LaunchExitHelper(List<DeferredRename> pendingRenames, bool relaunchGame)
        {
            int pid = Process.GetCurrentProcess().Id;
            string exePath = ResolveGameExecutablePath();
            string workingDir = !string.IsNullOrEmpty(Paths.GameRootPath)
                ? Paths.GameRootPath
                : (Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory);

            string scriptPath = Path.Combine(Path.GetTempPath(), $"KingdomInc_ModManager_{pid}_{Guid.NewGuid():N}.cmd");
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("setlocal enableextensions");
            sb.AppendLine("set /a tries=0");
            sb.AppendLine(":waitloop");
            sb.AppendLine($"tasklist /FI \"PID eq {pid}\" 2>nul | find /I \"{pid}\" >nul");
            sb.AppendLine("if errorlevel 1 goto proceed");
            sb.AppendLine("set /a tries+=1");
            sb.AppendLine("if %tries% GEQ 100 goto proceed");
            sb.AppendLine("ping 127.0.0.1 -n 1 -w 300 >nul");
            sb.AppendLine("goto waitloop");
            sb.AppendLine(":proceed");
            sb.AppendLine("ping 127.0.0.1 -n 1 -w 400 >nul");

            if (pendingRenames != null)
            {
                foreach (var rename in pendingRenames)
                {
                    if (string.IsNullOrWhiteSpace(rename.SourcePath) || string.IsNullOrWhiteSpace(rename.TargetPath))
                        continue;
                    string src = EscapeBatchPath(rename.SourcePath);
                    string dst = EscapeBatchPath(rename.TargetPath);
                    sb.AppendLine($"if exist \"{src}\" move /Y \"{src}\" \"{dst}\" >nul 2>&1");
                }
            }

            if (relaunchGame && !string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                string safeDir = EscapeBatchPath(workingDir);
                string safeExe = EscapeBatchPath(exePath);
                string preservedArgs = BuildPreservedLaunchArgs();
                if (string.IsNullOrEmpty(preservedArgs))
                    sb.AppendLine($"start \"\" /D \"{safeDir}\" \"{safeExe}\"");
                else
                    sb.AppendLine($"start \"\" /D \"{safeDir}\" \"{safeExe}\" {preservedArgs}");
            }

            sb.AppendLine("del \"%~f0\" >nul 2>&1");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{scriptPath}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = workingDir
            };
            Process.Start(psi);
        }

        private static string ResolveGameExecutablePath()
        {
            try
            {
                string fromProcess = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(fromProcess) && File.Exists(fromProcess))
                    return fromProcess;
            }
            catch { }

            if (!string.IsNullOrEmpty(Paths.ExecutablePath) && File.Exists(Paths.ExecutablePath))
                return Paths.ExecutablePath;

            if (!string.IsNullOrEmpty(Paths.GameRootPath))
            {
                string fallback = Path.Combine(Paths.GameRootPath, "KingdomInc.exe");
                if (File.Exists(fallback))
                    return fallback;
            }

            return null;
        }

        private static string BuildPreservedLaunchArgs()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                if (args == null || args.Length <= 1)
                    return "";

                var kept = new List<string>();
                for (int i = 1; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.IsNullOrWhiteSpace(arg))
                        continue;
                    if (arg.StartsWith("-foundation-", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (arg.IndexOf(' ') >= 0)
                        kept.Add("\"" + arg.Replace("\"", "\\\"") + "\"");
                    else
                        kept.Add(arg);
                }
                return string.Join(" ", kept);
            }
            catch
            {
                return "";
            }
        }

        private static string EscapeBatchPath(string path)
        {
            return (path ?? "").Replace("%", "%%");
        }

        internal static void ResetForTest()
        {
            lock (sync)
            {
                deferredRenames.Clear();
                restartingViaHelper = false;
                TestRestartInvocations = 0;
            }
        }
    }
}
