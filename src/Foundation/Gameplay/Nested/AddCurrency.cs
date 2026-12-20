using System;
using Assets.Source.Adventure;
using Assets.Source.Items;
using Assets.Source.Items.Type;
using Assets.Source.Player;
using HarmonyLib;
using KingdomFoundation.Api;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(GamePlayer), nameof(GamePlayer.AddCurrency), new[] { typeof(Currency), typeof(long), typeof(bool) })]
    internal static class AddCurrency
    {
        static void Prefix(GamePlayer __instance, Currency c, out long __state) => __state = FoundationEventBus.HasSubscribers<CurrencyChangedEvent>() ? __instance.GetCurrency(c) : long.MinValue;
        static void Postfix(GamePlayer __instance, Currency c, long __state)
        {
            if (__state == long.MinValue) return;
            var current = __instance.GetCurrency(c);
            if (current != __state)
                global::KingdomFoundation.GameEventIntegration.Publish(new CurrencyChangedEvent(__instance, c, __state, current));
        }
    }
}
