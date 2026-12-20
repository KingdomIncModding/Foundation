using System;
using System.Collections.Generic;

namespace KingdomFoundation.Api
{
    /// <summary>Foundation-owned native hooks; feature handlers remain in the subscribing mod.</summary>
    public interface IGameHookRegistry
    {
        IReadOnlyList<string> UnavailableHooks { get; }
        bool IsAvailable(string hookId);
        IDisposable Subscribe(string modId, string hookId, Action<GameHookCall> before = null,
            Action<GameHookCall> after = null, int priority = 0);
        /// <summary>Skip invocation capture while a cheap, side-effect-free interest predicate is false. Rechecked at each dispatch.</summary>
        IDisposable SubscribeWhen(string modId, string hookId, Func<bool> isInterested, Action<GameHookCall> before = null,
            Action<GameHookCall> after = null, int priority = 0);
        IDisposable SubscribeFiltered(string modId, string hookId, GameHookFilter filter, Action<GameHookCall> before = null,
            Action<GameHookCall> after = null, int priority = 0);
    }
}
