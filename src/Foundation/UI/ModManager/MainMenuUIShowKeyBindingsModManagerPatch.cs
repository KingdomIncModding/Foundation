using Assets.Behaviour.UI.MainMenu;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(MainMenuUI), nameof(MainMenuUI.ShowKeyBindings))]
    internal static class MainMenuUIShowKeyBindingsModManagerPatch
    {
        static void Postfix(MainMenuUI __instance)
        {
            __instance.GetComponent<MainMenuModManagerUI>()?.HideImmediate();
        }
    }
}
