using System;

namespace ONI_Together.Networking.OxySync.Attributes
{
    /// <summary>
    /// Opts a syncer into the event-driven lane: it is only processed when it marks a
    /// field dirty (or once at registration), instead of being polled with the normal lane.
    /// The syncer must call MarkSyncVarAsDirty/MarkAllDirty whenever a SyncVar changes.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
    internal sealed class EventDrivenSyncAttribute : Attribute
    {
    }
}
