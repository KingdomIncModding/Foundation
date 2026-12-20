using Assets.Behaviour.UI.MainMenu;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(MainMenuUI), "Start")]
    internal static class MainMenuUIStartModManagerPatch
    {
        static void Postfix(MainMenuUI __instance)
        {
            MainMenuModManagerUI.Attach(__instance);
        }
    }
}
