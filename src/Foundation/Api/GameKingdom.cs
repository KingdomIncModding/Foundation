using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Assets.Source.Player;

namespace KingdomFoundation.Api
{
    /// <summary>Opaque kingdom identity usable while a native load is still returning its player object.</summary>
    public sealed class GameKingdom
    {
        private static readonly ConditionalWeakTable<GamePlayer,GameKingdom> Cache=new ConditionalWeakTable<GamePlayer,GameKingdom>();
        internal GamePlayer Native {get;}
        private readonly WorkspaceListSnapshot<Assets.Source.Flow.FlowDiagram, GameWorkspace> workspaces;
        private GameKingdom(GamePlayer native){Native=native;workspaces = new WorkspaceListSnapshot<Assets.Source.Flow.FlowDiagram, GameWorkspace>(native.Flows, GameWorkspace.Wrap);}
        internal static GameKingdom Wrap(GamePlayer native)=>native==null ? null : Cache.GetValue(native,value=>new GameKingdom(value));
        public IReadOnlyList<WorkspaceObject> Buildings=>Array.AsReadOnly(Native.Flows.SelectMany(flow=>flow.Elements).Select(GameWorkspaceAccess.IdentityFor).ToArray());
        /// <summary>Cached stable workspace snapshot, refreshed when membership or order changes.</summary>
        public IReadOnlyList<GameWorkspace> Workspaces=>workspaces.Read();
        public static int CurrencyCount=>Enum.GetValues(typeof(GameCurrency)).Length;
        public int CurrentWorkspace=>Native.CurrentFlow;
        public GameWorkspace ActiveWorkspace=>GameWorkspace.Wrap(Native.ActiveFlow);
        public System.Collections.Generic.IReadOnlyList<string> AvailableUpgrades(string buildingType)=>Native.GetAvailableFlowUpgrades(buildingType).ToArray();
        public int UpgradeSlotCount(string buildingType)=>Native.GetUpgradeSlotCount(buildingType);
        /// <summary>
        /// Returns the native placed element count used for cost/refund scaling. For <see cref="FrameworkWorkspaceNode"/>
        /// types hosted by Foundation, counts are isolated per registered element type ID.
        /// </summary>
        public int ElementCount(WorkspaceObject element)
        {
            if (element?.Native is Assets.Source.Flow.FlowElement flowElement)
                return Native.GetElementCount(flowElement);
            throw new ArgumentException("Expected a workspace building object.", nameof(element));
        }
        /// <summary>Returns the placed stack count for a hosted or native building definition ID across all workspaces.</summary>
        public int ElementCount(string elementTypeId)
        {
            if (string.IsNullOrWhiteSpace(elementTypeId)) return 0;
            int total = 0;
            foreach (var flow in Native.Flows)
            {
                if (flow?.Elements == null) continue;
                foreach (var element in flow.Elements)
                    if (string.Equals(element.ElementType, elementTypeId, StringComparison.Ordinal))
                        total += element.StackSize;
            }
            return total;
        }
        public long GetCurrency(int index) => Native.GetCurrency(GameCurrencyMap.Resolve((GameCurrency)index));
        public void AddCurrency(int index,long delta,bool countAsIncome=false) => Native.AddCurrency(GameCurrencyMap.Resolve((GameCurrency)index),delta,countAsIncome);
        public bool HasResearch(GameResearchNode research)=>research!=null && Native.HasTech(research.Native);
        public bool CanAfford(GameMoney price)=>price!=null && Native.CanAfford(price.Native);
        public void UnlockResearch(GameResearchNode research,bool notify=true)
        {if(research==null)throw new ArgumentNullException(nameof(research));Native.AddTech(research.Native,notify);}
    }
}
