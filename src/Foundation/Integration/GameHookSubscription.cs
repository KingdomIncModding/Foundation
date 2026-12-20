using System;

namespace KingdomFoundation.Api
{
    internal sealed class GameHookSubscription : IDisposable
    {
        internal string ModId;
        internal string HookId;
        internal Action<GameHookCall> Before;
        internal Action<GameHookCall> After;
        internal int Priority;
        internal long Sequence;
        internal bool Active = true;
        internal GameHookFilter Filter;
        internal Func<bool> IsInterested;
        private readonly GameHookRegistry owner;
        internal GameHookSubscription(GameHookRegistry owner) { this.owner = owner; }
        public void Dispose() { if (!Active) return; Active = false; owner.Remove(this); }
    }
}
