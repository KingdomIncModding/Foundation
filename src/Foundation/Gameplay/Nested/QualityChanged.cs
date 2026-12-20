using System;
using Assets.Source.Adventure;
using Assets.Source.Flow;
using Assets.Source.Flow.Elements;
using Assets.Source.Items;
using Assets.Source.Player;
using HarmonyLib;
using KingdomFoundation.Api;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(InventoryItem), nameof(InventoryItem.SetQuality))]
    internal static class QualityChanged
    {
        static void Prefix(InventoryItem __instance, out float __state) => __state = FoundationEventBus.HasSubscribers<ItemQualityChangedEvent>() ? __instance.Quality : float.NaN;
        static void Postfix(InventoryItem __instance, float __state)
        {
            if (!float.IsNaN(__state) && __state != __instance.Quality)
                global::KingdomFoundation.GameplayIntegration.Publish(new ItemQualityChangedEvent(__instance, __state, __instance.Quality));
        }
    }
}
