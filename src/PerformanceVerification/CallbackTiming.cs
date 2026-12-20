using System.Reflection;

namespace KingdomFoundation.PerformanceVerification
{
    internal sealed class CallbackTiming
    {
        internal MethodBase Method;
        internal long Ticks;
        internal long Calls;
    }
}
