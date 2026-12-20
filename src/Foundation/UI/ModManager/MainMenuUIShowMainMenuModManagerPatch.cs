using Assets.Behaviour.UI.MainMenu;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(MainMenuUI), nameof(MainMenuUI.ShowMainMenu))]
    internal static class MainMenuUIShowMainMenuModManagerPatch
    {
        static void Postfix(MainMenuUI __instance)
        {
            __instance.GetComponent<MainMenuModManagerUI>()?.HideImmediate();
        }
    }
}
