using System;

namespace KingdomFoundation
{
    /// <summary>
    /// Represents a discovered BepInEx mod DLL (.dll or .dll.disabled) managed from the Main Menu.
    /// </summary>
    public sealed class ManagedModEntry
    {
        public string Guid { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }

        /// <summary>Canonical path ending in .dll (without .disabled).</summary>
        public string BaseDllPath { get; set; }

        /// <summary>Actual path currently on disk (.dll or .dll.disabled).</summary>
        public string CurrentPath { get; set; }

        /// <summary>Filename on disk (e.g. Example.dll or Example.dll.disabled).</summary>
        public string FileName { get; set; }

        /// <summary>Relative subfolder inside BepInEx/plugins, if any.</summary>
        public string RelativeFolder { get; set; }

        /// <summary>True when the file on disk currently ends with .dll (not .dll.disabled).</summary>
        public bool IsEnabledOnDisk { get; set; }

        /// <summary>True when this plugin DLL was loaded by BepInEx during startup.</summary>
        public bool IsLoadedAtStartup { get; set; }

        /// <summary>True for Foundation itself, which hosts the Mod Manager and cannot be disabled here.</summary>
        public bool IsCoreFramework { get; set; }

        /// <summary>
        /// If a Windows file lock prevented renaming live, this holds the desired state queued to apply on exit.
        /// </summary>
        public bool? QueuedOnExitEnabled { get; set; }

        /// <summary>The effective enabled state after disk and queued-on-exit renames.</summary>
        public bool EffectiveEnabled => QueuedOnExitEnabled ?? IsEnabledOnDisk;

        /// <summary>True when effective enabled state differs from what was loaded at game startup.</summary>
        public bool RequiresRestart => EffectiveEnabled != IsLoadedAtStartup;

        /// <summary>Target filename corresponding to a desired enabled state.</summary>
        public string GetDisplayFileName(bool enabled)
        {
            string baseName = System.IO.Path.GetFileName(BaseDllPath ?? CurrentPath ?? "");
            return enabled ? baseName : baseName + ".disabled";
        }
    }
}
