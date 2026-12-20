using System;

namespace KingdomFoundation.Api
{
    internal sealed class GameExecutionSubscription : IDisposable
    {
        internal readonly string ModId;
        internal readonly Func<GameExecutionCall, object> Begin;
        internal readonly Action<GameExecutionCall, object> End;
        internal readonly Func<GameActivityCall, object> ActivityBegin;
        internal readonly Action<GameActivityCall, object> ActivityEnd;
        internal readonly Func<GameActivityCall, bool> ActivityFilter;
        private readonly Action<GameExecutionSubscription> remove;
        internal volatile bool Active = true;
        internal GameExecutionSubscription(string modId, Func<GameExecutionCall, object> begin, Action<GameExecutionCall, object> end, Action<GameExecutionSubscription> remove,
            Func<GameActivityCall, object> activityBegin = null, Action<GameActivityCall, object> activityEnd = null, Func<GameActivityCall, bool> activityFilter = null)
        { ModId = modId; Begin = begin; End = end; this.remove = remove; ActivityBegin = activityBegin; ActivityEnd = activityEnd; ActivityFilter = activityFilter; }
        public void Dispose() { if (!Active) return; Active = false; remove(this); }
    }
}
