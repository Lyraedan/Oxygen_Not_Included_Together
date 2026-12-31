using System;

namespace Shared.OxySync.Attributes
{
    /// <summary>
    /// Opts an OxySync behaviour into the event-driven lane. It is only processed when it
    /// marks a SyncVar dirty (or once at registration) instead of being polled with the
    /// normal lane. The behaviour must call MarkSyncVarAsDirty/MarkAllDirty whenever a
    /// SyncVar changes.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class EventDrivenSyncAttribute : Attribute
    {
    }
}
