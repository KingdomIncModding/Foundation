using System;

namespace KingdomFoundation.Api
{
    /// <summary>Value metadata for a building activity scope. Safe to retain after the callback.</summary>
    public readonly struct GameActivityCall
    {
        public object Subject { get; }
        public string Operation { get; }
        public float Delta { get; }
        public bool OriginalRan { get; }
        public Exception Exception { get; }

        internal GameActivityCall(object subject, string operation, float delta, bool originalRan = false, Exception exception = null)
        { Subject = subject; Operation = operation; Delta = delta; OriginalRan = originalRan; Exception = exception; }
    }
}
