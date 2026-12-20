using System;
using System.Collections.Generic;

namespace KingdomFoundation.Api
{
    // Only internal bookkeeping is pooled. Public invocation objects retain their original lifetime.
    internal sealed class GameExecutionFrame
    {
        [ThreadStatic] private static Stack<GameExecutionFrame> pool;
        internal GameExecutionSubscription[] Observers;
        internal object[] States = Array.Empty<object>();
        internal GameExecutionCall Legacy;
        internal object Subject;
        internal string Operation;
        internal float Delta;

        internal static GameExecutionFrame Rent(GameExecutionSubscription[] observers)
        {
            var frame = pool != null && pool.Count > 0 ? pool.Pop() : new GameExecutionFrame();
            frame.Observers = observers;
            if (frame.States.Length < observers.Length) frame.States = new object[observers.Length];
            for (int i = 0; i < observers.Length; i++) frame.States[i] = GameExecutionCall.BeginFailed;
            return frame;
        }

        internal void Release()
        {
            Array.Clear(States, 0, Observers.Length);
            Observers = null;
            Legacy = null;
            Subject = null;
            Operation = null;
            Delta = 0;
            if (pool == null) pool = new Stack<GameExecutionFrame>();
            if (pool.Count < 64) pool.Push(this);
        }
    }
}
