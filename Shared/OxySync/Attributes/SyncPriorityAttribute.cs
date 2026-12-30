using System;

namespace Shared.OxySync.Attributes
{
    /// <summary>
    /// Marks an OxySync behaviour as latency/importance critical.
    /// Positive priorities are processed before the normal rotating budget pass,
    /// highest priority first. Default priority is 0 (normal lane).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class SyncPriorityAttribute : Attribute
    {
        public int Priority { get; }

        public SyncPriorityAttribute(int priority)
        {
            Priority = priority;
        }
    }
}
