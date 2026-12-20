using Assets.Behaviour.UI.MainMenu;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(MainMenuUI), nameof(MainMenuUI.ShowOptions))]
    internal static class MainMenuUIShowOptionsModManagerPatch
    {
        static void Postfix(MainMenuUI __instance)
        {
            __instance.GetComponent<MainMenuModManagerUI>()?.HideImmediate();
        }
    }
}
