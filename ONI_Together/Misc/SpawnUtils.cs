using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;
using UnityEngine;

namespace ONI_Together.Misc;

public static class SpawnUtils
{
    private static NetworkIdentity AssignIdentity(GameObject go)
    {
        var identity = go.AddOrGet<NetworkIdentity>();
        if (identity.NetId == 0)
            identity.RegisterIdentity();
        return identity;
    }
    
    /// <summary>
    /// Spawns a prefab by <see cref="GameObject"/> on the host, assigns it a <see cref="NetworkIdentity"/>,
    /// and broadcasts a <see cref="SpawnPrefabPacket"/> to all clients so they replicate the spawn.
    /// Uses <c>Util.KInstantiate</c> under the hood with network sync built in.
    /// </summary>
    /// <param name="tag">The prefab tag to spawn.</param>
    /// <param name="position">World position for the new GameObject.</param>
    /// <returns>The spawned GameObject on the host, or <c>null</c> if not host or prefab not found.</returns>
    [API_Method]
    public static GameObject KNetInstantiate(GameObject prefab, Vector3 position, bool isActive = true)
    {
        if (!MultiplayerSession.IsHost) return null;
        
        var go = Util.KInstantiate(prefab, position);
        go.SetActive(isActive);
        BroadcastSpawn(go, isActive);
        return go;
    }

    /// <summary>
    /// Gives an object the host has already spawned a <see cref="NetworkIdentity"/> and broadcasts a
    /// <see cref="SpawnPrefabPacket"/> so the clients spawn it too. For objects the game creates
    /// itself, e.g. <c>Scenario.SpawnPrefab</c> (see ScenarioSpawnPrefabPatch).
    /// </summary>
    /// <param name="go">The GameObject the host has spawned.</param>
    /// <param name="isActive">Whether the clients should spawn it active.</param>
    /// <returns>The object's NetId, or 0 if it could not be registered or not the host.</returns>
    [API_Method]
    public static int BroadcastSpawn(GameObject go, bool isActive = true)
    {
        if (!MultiplayerSession.IsHost) return 0;
        
        if (go == null)
            return 0;

        if (GroundItemPresenceDomain.IsGroundItemCandidate(go))
        {
            var groundIdentity = AssignIdentity(go);
            if (groundIdentity.NetId == 0)
                return 0;
            if (GroundItemLifecycleSyncer.Instance != null && GroundItemPresenceDomain.IsGroundItem(go))
                GroundItemLifecycleSyncer.Instance.BroadcastSpawn(go);
            return groundIdentity.NetId;
        }

        var identity = AssignIdentity(go);
        if (identity.NetId == 0)
            return 0;

        SpawnPrefabPacket packet = new SpawnPrefabPacket(identity.NetId, go.PrefabID().GetHashCode(), go.transform.position);
        packet.IsActive = isActive;
        packet.SetPrimaryData(go.GetComponent<PrimaryElement>());
        PacketSender.SendToAllClients(packet);
        return identity.NetId;
    }

    /// <summary>
    /// Spawns a duplicant from a personality ID on the host and replicates it to all clients.
    /// </summary>
    [API_Method]
    public static GameObject SpawnMinion(string personalityId, Vector3 position, string name = null, int voiceIdx = -1)
    {
        if (!MultiplayerSession.IsHost || string.IsNullOrEmpty(personalityId))
            return null;

        var personalities = Db.Get()?.Personalities;
        if (personalities == null)
            return null;
        var personality = personalities.TryGet(personalityId);
        if (personality == null)
            personality = personalities.TryGet(new HashedString(personalityId));
        if (personality == null)
            return null;

        var stats = new MinionStartingStats(personality);
        if (!string.IsNullOrEmpty(name))
            stats.Name = name;
        if (voiceIdx >= 0)
            stats.voiceIdx = voiceIdx;
        return SpawnMinion(stats, position);
    }

    /// <summary>
    /// Spawns a duplicant from <see cref="MinionStartingStats"/> on the host with multiplayer components
    /// and broadcasts an exact-stats spawn to all clients. Entity lifecycle reconciliation remains the
    /// fallback/adoption path if the broadcast is missed.
    /// </summary>
    [API_Method]
    public static GameObject SpawnMinion(MinionStartingStats stats, Vector3 position)
    {
        if (!MultiplayerSession.IsHost || stats == null || stats.personality == null)
            return null;

        GameObject prefab = Assets.GetPrefab(BaseMinionConfig.GetMinionIDForModel(stats.personality.model));
        if (prefab == null)
            return null;

        GameObject go = Util.KInstantiate(prefab);
        if (go == null)
            return null;

        go.name = prefab.name;
        if (Immigration.Instance != null)
            Immigration.Instance.ApplyDefaultPersonalPriorities(go);
        go.transform.SetLocalPosition(position);

        go.SetActive(true);
        stats.Apply(go);

        var identity = go.AddOrGet<NetworkIdentity>();
        if (identity.NetId == 0)
            identity.RegisterIdentity();
        if (identity.NetId == 0)
            return go;

        var entry = ImmigrantOptionEntry.FromGameDeliverable(stats);
        if (!entry.IsValid)
            return go;

        var minionIdentity = go.GetComponent<MinionIdentity>();
        PacketSender.SendToAllClients(new MinionSpawnPacket
        {
            NetId = identity.NetId,
            Pos = go.transform.position,
            ArrivalTime = minionIdentity != null ? minionIdentity.arrivalTime : 0f,
            SkillPoints = 0,
            EntityData = entry
        });
        return go;
    }

    /// <summary>
    /// Spawns an element resource (e.g. ore from digging) on the host, assigns it a
    /// <see cref="NetworkIdentity"/>, and broadcasts a <see cref="SpawnPrefabPacket"/> to all clients.
    /// Uses <c>element.substance.SpawnResource</c> under the hood so temperature, mass, and disease
    /// data are preserved identically on both sides.
    /// </summary>
    /// <param name="elementHash">The <see cref="SimHashes"/> value of the element (cast to <c>int</c>). Use <c>(int)element.id</c>.</param>
    /// <param name="position">World position for the new resource.</param>
    /// <param name="mass">Mass of the resource in kg.</param>
    /// <param name="temperature">Temperature of the resource.</param>
    /// <param name="diseaseIdx">Disease index (0 = no disease).</param>
    /// <param name="diseaseCount">Disease germ count.</param>
    /// <returns>The spawned GameObject on the host, or <c>null</c> if not host or element not found.</returns>
    [API_Method]
    public static GameObject KNetInstantiate(int elementHash, Vector3 position, float mass, float temperature, byte diseaseIdx, int diseaseCount)
    {
        if (!MultiplayerSession.IsHost) return null;

        Element element = ElementLoader.GetElement(new Tag(elementHash));
        if (element == null) return null;
        
        var go = element.substance.SpawnResource(position, mass, temperature, diseaseIdx, diseaseCount);
        BroadcastResourceSpawn(go);
        return go;
    }

    /// <summary>
    /// Returns the existing NetId of an object the host has already removed from its world and broadcasts
    /// an <see cref="EntityRemovalPacket"/> so clients destroy their copy. Does not attach a
    /// <see cref="NetworkIdentity"/>; objects created through <see cref="BroadcastSpawn"/> or the normal
    /// spawn paths already have one.
    /// </summary>
    /// <param name="go">The GameObject the host has removed.</param>
    /// <returns><c>true</c> if a removal packet was sent; <c>false</c> if not the host or the object has no NetId.</returns>
    [API_Method]
    public static bool BroadcastRemoval(GameObject go)
    {
        if (!MultiplayerSession.IsHost)
            return false;

        if (go == null)
            return false;

        var identity = go.GetExistingNetIdentity();
        if (identity == null || identity.NetId == 0)
            return false;

        PacketSender.SendToAllClients(new EntityRemovalPacket { NetId = identity.NetId });
        return true;
    }

    /// <summary>
    /// The resource version of <see cref="BroadcastSpawn"/>: gives an element resource the host has already
    /// spawned (e.g. with <c>Substance.SpawnResource</c>) a <see cref="NetworkIdentity"/> and broadcasts a
    /// <see cref="SpawnPrefabPacket"/> with the element, mass, temperature and disease of its
    /// <see cref="PrimaryElement"/>, so the clients spawn the same resource. Anything that is not an element
    /// resource is sent as a prefab spawn (<see cref="BroadcastSpawn"/>).
    /// </summary>
    /// <param name="go">The resource GameObject the host has spawned.</param>
    /// <returns>The object's NetId, or 0 if it could not be registered or not the host.</returns>
    [API_Method]
    public static int BroadcastResourceSpawn(GameObject go)
    {
        if (!MultiplayerSession.IsHost) return 0;
        
        if (go == null)
            return 0;

        if (GroundItemPresenceDomain.IsGroundItemCandidate(go))
        {
            var groundIdentity = AssignIdentity(go);
            if (groundIdentity.NetId == 0)
                return 0;
            if (GroundItemLifecycleSyncer.Instance != null && GroundItemPresenceDomain.IsGroundItem(go))
                GroundItemLifecycleSyncer.Instance.BroadcastSpawn(go);
            return groundIdentity.NetId;
        }

        var primaryElement = go.GetComponent<PrimaryElement>();
        if (primaryElement == null || primaryElement.Element == null || go.PrefabID() != primaryElement.Element.tag)
            return BroadcastSpawn(go, go.activeSelf); // Still not 100% sure about this fallback, but I'll leave it here

        var identity = AssignIdentity(go);
        if (identity.NetId == 0)
            return 0;

        SpawnPrefabPacket packet = new SpawnPrefabPacket(identity.NetId, (int)primaryElement.ElementID, go.transform.position,
            primaryElement.Mass, primaryElement.Temperature, primaryElement.DiseaseIdx, primaryElement.DiseaseCount);
        PacketSender.SendToAllClients(packet);
        return identity.NetId;
    }
}