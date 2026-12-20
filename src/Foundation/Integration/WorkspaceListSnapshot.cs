using System;
using System.Collections.Generic;
using HarmonyLib;

namespace KingdomFoundation.Api
{
    // Preserve stable snapshots while avoiding repeated copies of unchanged native collections.
    internal sealed class WorkspaceListSnapshot<TNative, TIdentity>
    {
        private static readonly AccessTools.FieldRef<List<TNative>, int> Version = AccessTools.FieldRefAccess<List<TNative>, int>("_version");
        private readonly List<TNative> items;
        private readonly Func<TNative, TIdentity> wrap;
        private int revision;
        private IReadOnlyList<TIdentity> snapshot;

        internal WorkspaceListSnapshot(List<TNative> items, Func<TNative, TIdentity> wrap)
        { this.items = items; this.wrap = wrap; }

        internal IReadOnlyList<TIdentity> Read()
        {
            int current = Version(items);
            if (snapshot != null && current == revision) return snapshot;
            var values = new TIdentity[items.Count];
            for (int i = 0; i < values.Length; i++) values[i] = wrap(items[i]);
            snapshot = Array.AsReadOnly(values);
            revision = current;
            return snapshot;
        }
    }
}
