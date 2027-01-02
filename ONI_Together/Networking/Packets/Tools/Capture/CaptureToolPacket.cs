using System.IO;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using Steamworks;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Tools.Capture;

public class CaptureToolPacket : IPacket
{
    public static bool ProcessingIncoming;
    private ulong        SenderId = MultiplayerSession.LocalUserID;
    private Vector2         Min;
    private Vector2         Max;
    private PrioritySetting Priority;

    public CaptureToolPacket()
    {
    }

    public CaptureToolPacket(Vector2 min, Vector2 max)
    {
        using var _ = Profiler.Scope();

        Min = min;
        Max = max;
    }

    public void Serialize(BinaryWriter writer)
    {
        using var _ = Profiler.Scope();

        if (ToolMenu.Instance?.PriorityScreen != null)
            Priority = ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority();

        writer.Write(SenderId);
        writer.Write(Min);
        writer.Write(Max);
        writer.Write((int)Priority.priority_class);
        writer.Write(Priority.priority_value);
    }

    public void Deserialize(BinaryReader reader)
    {
        using var _ = Profiler.Scope();

        SenderId = reader.ReadUInt64();
        Min      = reader.ReadVector2();
        Max      = reader.ReadVector2();
        Priority = new PrioritySetting((PriorityScreen.PriorityClass)reader.ReadInt32(), reader.ReadInt32());
    }

    public void OnDispatched()
    {
        using var _ = Profiler.Scope();
        ProcessingIncoming = true;
        try
        {

        var priorityScreen = ToolMenu.Instance?.PriorityScreen;
        if (priorityScreen == null)
        {
            DebugConsole.LogWarning("[CaptureToolPacket] PriorityScreen is null in OnDispatched; applying capture without overriding priority");
            CaptureTool.MarkForCapture(Min, Max, true);
            return;
        }

        Traverse        lastSelectedPriority = Traverse.Create(priorityScreen).Field("lastSelectedPriority");
        PrioritySetting prioritySetting      = lastSelectedPriority.GetValue<PrioritySetting>();

        lastSelectedPriority.SetValue(Priority);
        try
        {
            CaptureTool.MarkForCapture(Min, Max, true);
        }
        finally
        {
            lastSelectedPriority.SetValue(prioritySetting);
        }
        }
        finally
        {
            ProcessingIncoming = false;
        }
    }
}
