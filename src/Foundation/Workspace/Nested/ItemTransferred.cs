using System;
using Assets.Source.Flow;
using Assets.Source.Items;
using Assets.Behaviour.Flow;
using HarmonyLib;
using KingdomFoundation.Api;

namespace KingdomFoundation
{
    [HarmonyPatch(typeof(WorldFlowPipe), nameof(WorldFlowPipe.ItemTransferred))]
    internal static class ItemTransferred
    {
        private static void Postfix(WorldFlowPipe __instance, InventoryItem item)
        {
            // Native FlowPipe.Update only calls this after the destination accepts
            // the item and the source consumes it. It is not a rate limit.
            if (__instance == null)
                return;
            var pipe = __instance.Pipe;
            if (pipe == null)
                return;

            try
            {
                KingdomFoundation.Machines.FoundationMachineApi.Telemetry.OnTransfer(pipe);
            }
            catch (Exception ex)
            {
                KingdomFoundation.Machines.MachineRuntime.ReportCallbackError("Native transfer observer", ex);
            }

            if (item == null)
                return;

            try
            {
                FoundationApi.FlowOperationsInternal.Record(pipe);
                FoundationApi.FlowEvents.RaiseItemTransferred(pipe, item);
            }
            catch (Exception error)
            {
                FoundationApi.Report(error);
            }
        }
    }
}
