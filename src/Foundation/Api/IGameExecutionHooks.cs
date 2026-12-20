using System;

namespace KingdomFoundation.Api
{
    /// <summary>Observe native execution, including exceptional exits, without replacing feature behavior.</summary>
    public interface IGameExecutionHooks
    {
        /// <summary>Observe building activity without allocating public invocation objects on each update.</summary>
        IDisposable SubscribeActivity(string modId, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end);
        /// <summary>Capture a scope only when the interest predicate accepts the activity. Rejected scopes receive no callbacks.</summary>
        IDisposable SubscribeActivity(string modId, Func<GameActivityCall, bool> isInterested, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end);
        /// <summary>Observe an external mod activity method with value metadata and exception-safe completion.</summary>
        IDisposable SubscribeActivityExternal(string modId, System.Reflection.MethodBase method, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end);
        IDisposable Subscribe(string modId, string hookId, Func<GameExecutionCall, object> begin, Action<GameExecutionCall, object> end);
        /// <summary>Observe an optional mod's method. Native game targets must use Foundation's stable hook identifiers.</summary>
        IDisposable SubscribeExternal(string modId, System.Reflection.MethodBase method, Func<GameExecutionCall, object> begin, Action<GameExecutionCall, object> end);
    }
}
