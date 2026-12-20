using Assets.Behaviour.UI;
using HarmonyLib;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(UIAlertWindow), nameof(UIAlertWindow.Hide))]
    internal static class UIAlertWindowHideModManagerPatch
    {
        static void Postfix()
        {
            MainMenuModManagerUI.RestoreAlertWindowWidth();
        }
    }
}
