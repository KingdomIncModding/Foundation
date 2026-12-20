using Assets.Behaviour.UI.MainMenu;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(MainMenuUI), nameof(MainMenuUI.ShowLoadGame))]
    internal static class MainMenuUIShowLoadGameModManagerPatch
    {
        static void Postfix(MainMenuUI __instance)
        {
            __instance.GetComponent<MainMenuModManagerUI>()?.HideImmediate();
        }
    }
}
