using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Utils;
using ONI_Together_DedicatedServer;
using ONI_Together_DedicatedServer.ONI;
using ONI_Together_DedicatedServer.Security;
using ONI_Together_DedicatedServer.Transports;
using Shared.Networking.Dedicated;
using Xunit;

public sealed class RelayEndToEndTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "oni-relay-" + Guid.NewGuid().ToString("N"));
    private readonly DedicatedLiteNetLibServer _server = new();
    private readonly List<FakePeer> _peers = new();
    private readonly DedicatedConfig _config;
    private int _port;
    private SaveFile? _colony = new("My Base.sav", MakeBytes(100_000));

    public RelayEndToEndTests()
    {
        ServerConfiguration.InitializePaths(_root, Path.Combine(_root, "saves"));
        _config = ServerConfiguration.Instance.Config;
        _port = FreeUdpPort();
        _config.Ip = "0.0.0.0";
        _config.Port = _port;
        _config.MaxLobbySize = 4;
        _config.DiscoveryEnabled = false;
        _server.ColonyProvider = () => _colony;
        Assert.True(_server.Start());
    }

    public void Dispose()
    {
        foreach (var peer in _peers)
            peer.Net.Stop();
        _server.Stop();
        ServerConfiguration.InitializePaths();
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void First_peer_hosts_and_is_told_about_the_stored_colony()
    {
        var master = Join(token: 1);

        var frame = master.WaitFrame(this, RelayFrameType.MasterAssigned);
        using var reader = RelayProtocol.ReadBody(frame);
        Assert.Equal(RelayProtocol.Version, reader.ReadInt32());
        Assert.True(reader.ReadBoolean());
        Assert.Equal("My Base", reader.ReadString());
        Assert.Equal(100_000, reader.ReadInt32());
    }

    [Fact]
    public void Players_are_refused_until_the_host_is_ready_then_get_the_ids_a_direct_host_would_give()
    {
        var master = Join(token: 1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);

        AssertRefused(Connect(token: 2));

        Ready(master);
        var client = Join(token: 2);

        Assert.Equal((ulong)client.Server!.RemoteId + 2, PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerJoined)));
    }

    [Fact]
    public void Client_packets_reach_only_the_host_and_host_packets_reach_only_their_target()
    {
        var (master, first, firstId) = HostWithOneClient();
        var second = Join(token: 3);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        byte[] fromClient = { 11, 22, 33, 44, 55 };
        first.Send(fromClient);
        var inbound = master.WaitFrame(this, RelayFrameType.FromPeer);
        Assert.True(RelayProtocol.TryReadPeerData(inbound, out ulong sender, out byte[] payload));
        Assert.Equal(firstId, sender);
        Assert.Equal(fromClient, payload);

        byte[] toClient = { 99, 88, 77, 66 };
        master.Send(RelayProtocol.PeerData(RelayFrameType.ToPeer, firstId, toClient));
        Pump(() => first.Received.Count > 0);
        Assert.Equal(toClient, first.Received.Dequeue());

        PumpFor(150);
        Assert.Empty(second.Received);
    }

    [Fact]
    public void A_burst_of_reliable_packets_arrives_completely_and_in_order()
    {
        var (master, client, _) = HostWithOneClient();

        for (int i = 0; i < 2000; i++)
            client.Send(BitConverter.GetBytes(i));

        var seen = new List<int>();
        Pump(() =>
        {
            while (master.Received.Count > 0)
            {
                RelayProtocol.TryReadPeerData(master.Received.Dequeue(), out _, out byte[] payload);
                seen.Add(BitConverter.ToInt32(payload));
            }
            return seen.Count >= 2000;
        });

        Assert.Equal(Enumerable.Range(0, 2000), seen);
    }

    [Fact]
    public void Large_unreliable_host_packets_still_arrive()
    {
        var (master, client, clientId) = HostWithOneClient();
        byte[] payload = MakeBytes(1000);

        master.Send(RelayProtocol.PeerData(RelayFrameType.ToPeer, clientId, payload), DeliveryMethod.ReliableOrdered);

        Pump(() => client.Received.Count > 0);
        Assert.Equal(payload, client.Received.Dequeue());
    }

    [Fact]
    public void Host_downloads_the_stored_colony_unchanged()
    {
        var master = Join(token: 1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));

        var (name, data) = ReceiveSave(master);

        Assert.Equal("My Base", name);
        Assert.Equal(_colony!.Data, data);
    }

    [Fact]
    public void Host_upload_replaces_the_colony_but_a_client_cannot_upload()
    {
        var uploads = new List<SaveFile>();
        _server.ColonyReceived += uploads.Add;
        var (master, client, _) = HostWithOneClient();

        foreach (byte[] frame in RelayProtocol.SaveFrames("Evil", FakeSave(5000)))
            client.Send(frame);
        PumpFor(200);
        Assert.Empty(uploads);
        master.Received.Clear();

        byte[] save = FakeSave(200_000);
        foreach (byte[] frame in RelayProtocol.SaveFrames("My Base", save))
            master.Send(frame, channel: RelayProtocol.SaveChannel(0));

        Pump(() => uploads.Count > 0);
        Assert.Equal("My Base.sav", uploads[0].Name);
        Assert.Equal(save, uploads[0].Data);
    }

    [Fact]
    public void When_the_host_leaves_a_connected_player_takes_over_and_the_others_wait()
    {
        _server.PreloadTime = TimeSpan.FromMilliseconds(200);
        var (master, first, firstId) = HostWithOneClient();
        var second = Join(token: 3);
        ulong secondId = PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerJoined));

        master.Server!.Disconnect();
        Pump(() => first.Has(RelayFrameType.MasterAssigned) || second.Has(RelayFrameType.MasterAssigned));
        bool firstTakesOver = first.Has(RelayFrameType.MasterAssigned);
        var heir = firstTakesOver ? first : second;
        var other = firstTakesOver ? second : first;
        ulong otherId = firstTakesOver ? secondId : firstId;

        other.WaitFrame(this, RelayFrameType.HostLost);
        Assert.False(other.Disconnected);
        Assert.False(_server.HostReady);

        heir.Received.Clear();
        heir.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        Assert.Equal(_colony!.Data, ReceiveSave(heir).data);
        heir.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 1);
        Assert.False(other.Disconnected);

        var back = Join(firstTakesOver ? 2UL : 3UL);
        back.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(back);

        Assert.Equal(otherId, PeerIdIn(back.WaitFrame(this, RelayFrameType.PeerJoined)));
        other.WaitFrame(this, RelayFrameType.HostChanged);

        other.Send(new byte[] { 1, 2, 3, 4, 5 });
        RelayProtocol.TryReadPeerData(back.WaitFrame(this, RelayFrameType.FromPeer), out ulong sender, out _);
        Assert.Equal(otherId, sender);
        back.Send(RelayProtocol.PeerData(RelayFrameType.ToPeer, otherId, new byte[] { 9, 9, 9, 9 }));
        Pump(() => other.Received.Any(d => d.Length == 4));
    }

    [Fact]
    public void A_crashed_host_is_replaced_too()
    {
        var (master, client, _) = HostWithOneClient();
        _config.TimeoutSeconds = 5;
        _server.ReloadConfiguration();

        _peers.Remove(master);
        master.Net.Stop(false);
        var watch = Stopwatch.StartNew();
        _config.HostTimeoutSeconds = 2;
        Pump(() => client.Has(RelayFrameType.MasterAssigned), 12000);
        Assert.InRange(watch.ElapsedMilliseconds, 1000, 4500);
    }

    [Fact]
    public void If_the_new_host_fails_the_next_player_takes_over()
    {
        var (master, first, _) = HostWithOneClient();
        var second = Join(token: 3);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        master.Server!.Disconnect();
        Pump(() => first.Has(RelayFrameType.MasterAssigned) || second.Has(RelayFrameType.MasterAssigned));
        var heir = first.Has(RelayFrameType.MasterAssigned) ? first : second;
        var other = heir == first ? second : first;

        heir.Server!.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
        Pump(() => other.Has(RelayFrameType.MasterAssigned));
    }

    [Fact]
    public void A_new_host_that_never_returns_from_loading_is_replaced()
    {
        _server.LoadingSilence = TimeSpan.FromMilliseconds(700);
        var (master, first, _) = HostWithOneClient();
        var second = Join(token: 3);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        master.Server!.Disconnect();
        Pump(() => first.Has(RelayFrameType.MasterAssigned) || second.Has(RelayFrameType.MasterAssigned));
        var heir = first.Has(RelayFrameType.MasterAssigned) ? first : second;
        var other = heir == first ? second : first;
        heir.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        PumpFor(150);
        heir.Server!.Disconnect();

        Pump(() => other.Has(RelayFrameType.MasterAssigned));
    }

    [Fact]
    public void A_new_host_that_hangs_is_replaced()
    {
        _server.TakeoverTime = TimeSpan.FromMilliseconds(700);
        var (master, first, _) = HostWithOneClient();
        var second = Join(token: 3);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        master.Server!.Disconnect();
        Pump(() => first.Has(RelayFrameType.MasterAssigned) && second.Has(RelayFrameType.MasterAssigned));
    }

    [Fact]
    public void The_fastest_player_takes_over()
    {
        var master = Join(token: 1, score: 100);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var slow = Join(token: 2, score: 50);
        var fast = Join(token: 3, score: 200);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        master.Server!.Disconnect();
        Pump(() => fast.Has(RelayFrameType.MasterAssigned));
        Assert.False(slow.Has(RelayFrameType.MasterAssigned));
        slow.WaitFrame(this, RelayFrameType.HostLost);
    }

    [Fact]
    public void A_faster_player_who_joins_later_becomes_the_host_and_the_old_host_stays()
    {
        _server.PreloadTime = TimeSpan.FromMilliseconds(200);
        _server.HandoverDelay = TimeSpan.FromMilliseconds(200);
        var old = Join(token: 1, score: 100);
        old.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(old);
        var fast = Join(token: 2, score: 160);

        old.WaitFrame(this, RelayFrameType.HandOver);
        old.Send(RelayProtocol.Signal(RelayFrameType.HandedOver));

        fast.WaitFrame(this, RelayFrameType.MasterAssigned);
        old.WaitFrame(this, RelayFrameType.HostLost);
        Assert.False(old.Disconnected);

        Ready(fast);
        ulong oldId = (ulong)old.Server!.RemoteId + 2;
        Assert.Equal(oldId, PeerIdIn(fast.WaitFrame(this, RelayFrameType.PeerJoined)));
        old.WaitFrame(this, RelayFrameType.HostChanged);

        old.Send(new byte[] { 1, 2, 3, 4, 5 });
        RelayProtocol.TryReadPeerData(fast.WaitFrame(this, RelayFrameType.FromPeer), out ulong sender, out _);
        Assert.Equal(oldId, sender);
    }

    [Theory]
    [InlineData(115, true)]
    [InlineData(500, false)]
    public void No_handover_for_a_small_advantage_or_when_switched_off(int score, bool enabled)
    {
        _config.PreferFastestHost = enabled;
        _server.HandoverDelay = TimeSpan.FromMilliseconds(100);
        var master = Join(token: 1, score: 100);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        Join(token: 2, score: score);

        PumpFor(600);
        Assert.False(master.Has(RelayFrameType.HandOver));
    }

    [Fact]
    public void The_old_default_timeout_is_replaced_once()
    {
        var old = new DedicatedConfig { TimeoutSeconds = 30 };
        old.Upgrade();
        Assert.Equal(10, old.TimeoutSeconds);

        old.TimeoutSeconds = 30;
        old.Upgrade();
        Assert.Equal(30, old.TimeoutSeconds);
    }

    [Fact]
    public void A_stored_upload_is_confirmed_to_the_host()
    {
        var (master, _, _) = HostWithOneClient();

        foreach (byte[] frame in RelayProtocol.SaveFrames("My Base", FakeSave(100_000)))
            master.Send(frame, channel: RelayProtocol.SaveChannel(0));

        master.WaitFrame(this, RelayFrameType.SaveStored);
    }

    [Fact]
    public void The_host_slot_is_reserved_while_the_host_loads_the_colony()
    {
        var master = Join(token: 1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(master);

        master.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 0);

        AssertRefused(Connect(token: 2));

        var back = Join(token: 1);
        back.WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void The_host_can_kick_a_player()
    {
        var (master, client, clientId) = HostWithOneClient();

        master.Send(RelayProtocol.PeerEvent(RelayFrameType.KickPeer, clientId));

        Pump(() => client.Disconnected);
        Assert.Equal(clientId, PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerLeft)));
    }

    [Fact]
    public void A_player_who_cannot_load_the_colony_is_refused_with_the_reason()
    {
        _colony = new SaveFile("Rocket Base.sav", ColonyDlcTests.FakeSave("[\"\",\"EXPANSION1_ID\"]"));

        var baseGame = Connect(token: 1);
        AssertRefused(baseGame);
        Assert.Equal(RelayRejectCode.NeedsSpacedOut, baseGame.RejectCode);
        Assert.Contains("Spaced Out!", baseGame.RejectReason);

        var owner = Connect(token: 2, "EXPANSION1_ID");
        owner.WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void A_full_server_says_so()
    {
        _config.MaxLobbySize = 1;
        Join(token: 1);

        var late = Connect(token: 2);
        AssertRefused(late);
        Assert.Equal(RelayRejectCode.ServerFull, late.RejectCode);
        Assert.Contains("full", late.RejectReason);
    }

    [Fact]
    public void Missing_content_packs_are_sent_as_ids_the_mod_can_name()
    {
        _colony = new SaveFile("Frozen.sav", ColonyDlcTests.FakeSave("[\"\",\"DLC2_ID\",\"DLC3_ID\"]"));

        var player = Connect(token: 1, "DLC2_ID");
        AssertRefused(player);
        Assert.Equal(RelayRejectCode.MissingDlc, player.RejectCode);
        Assert.Equal(new[] { "DLC3_ID" }, player.RejectArgs);
    }

    [Fact]
    public void A_host_that_cannot_load_the_colony_frees_the_slot_at_once()
    {
        var master = Join(token: 1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(master);

        master.Server!.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
        master.Net.Stop();
        Pump(() => _server.GetPlayers().Count == 0);

        var next = Join(token: 2);
        next.WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void A_mod_without_a_relay_hello_is_refused()
    {
        var old = NewPeer();
        old.Server = old.Net.Connect("127.0.0.1", _port, RelayProtocol.ConnectionKey);

        AssertRefused(old);
    }

    [Fact]
    public void The_dlc_list_sent_by_the_mod_is_enforced()
    {
        _config.DlcCheckMode = DlcCheckMode.Required;
        _config.RequiredDlcIds = new[] { "EXPANSION1_ID" };

        AssertRefused(Connect(token: 1));

        var owner = Connect(token: 2, "EXPANSION1_ID");
        Pump(() => owner.Connected);
    }

    private (FakePeer master, FakePeer client, ulong clientId) HostWithOneClient()
    {
        var master = Join(token: 1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var client = Join(token: 2);
        ulong id = PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerJoined));
        return (master, client, id);
    }

    private void Ready(FakePeer master)
    {
        master.Send(RelayProtocol.Signal(RelayFrameType.HostReady));
        Pump(() => _server.HostReady);
    }

    private (string name, byte[] data) ReceiveSave(FakePeer master)
    {
        var assembler = new RelaySaveAssembler(10_000_000);
        string name = string.Empty;
        byte[] data = Array.Empty<byte>();
        Pump(() =>
        {
            while (master.Received.Count > 0)
            {
                if (assembler.Accept(master.Received.Dequeue(), out var n, out var d))
                {
                    name = n;
                    data = d;
                    return true;
                }
            }
            return false;
        });
        return (name, data);
    }

    private static ulong PeerIdIn(byte[] frame) => BitConverter.ToUInt64(frame, RelayProtocol.HeaderSize);

    private FakePeer NewPeer()
    {
        var peer = new FakePeer();
        _peers.Add(peer);
        return peer;
    }

    private FakePeer Connect(ulong token, params string[] dlc) => Connect(token, 0, dlc);

    private FakePeer Connect(ulong token, int score, string[] dlc)
    {
        var hello = new RelayProtocol.Hello { InstanceToken = token, Score = score };
        hello.ActiveDlcIds.AddRange(dlc);
        hello.OwnedDlcIds.AddRange(dlc);

        var writer = new NetDataWriter();
        writer.Put(RelayProtocol.ConnectionKey);
        writer.Put(hello.ToBytes());

        var peer = NewPeer();
        peer.Server = peer.Net.Connect("127.0.0.1", _port, writer);
        return peer;
    }

    private FakePeer Join(ulong token, int score = 0, params string[] mods)
    {
        var peer = Connect(token, score, Array.Empty<string>());
        peer.Mods = mods.Select(Mod).ToList();
        Pump(() => peer.Connected && peer.ColonyMods != null);
        return peer;
    }

    private FakePeer ConnectDiscord(ulong token, ulong discord)
    {
        var writer = new NetDataWriter();
        writer.Put(RelayProtocol.ConnectionKey);
        writer.Put(new RelayProtocol.Hello { InstanceToken = token, Name = "P" + token, DiscordId = discord, DiscordName = "discord" + token }.ToBytes());
        var peer = NewPeer();
        peer.Server = peer.Net.Connect("127.0.0.1", _port, writer);
        return peer;
    }

    private const ulong Anna = 100000000000000001, Ben = 100000000000000002;

    [Theory]
    [InlineData(false, false, 0UL, RelayRejectCode.Other)]
    [InlineData(true, false, Anna, RelayRejectCode.Other)]
    [InlineData(true, false, Ben, RelayRejectCode.NotWhitelisted)]
    [InlineData(true, false, 0UL, RelayRejectCode.NeedsDiscord)]
    [InlineData(false, true, Anna, RelayRejectCode.Banned)]
    [InlineData(true, true, Anna, RelayRejectCode.Banned)]
    [InlineData(false, true, Ben, RelayRejectCode.Other)]
    [InlineData(false, true, 0UL, RelayRejectCode.NeedsDiscord)]
    public void Whitelist_and_banlist_decide_by_discord_id(bool whitelist, bool ban, ulong discord, RelayRejectCode expected)
    {
        _config.WhitelistEnabled = whitelist;
        _config.Whitelist[Anna.ToString()] = "Anna";
        if (ban)
            _config.Banlist[Anna.ToString()] = "Anna";
        var peer = ConnectDiscord(1, discord);
        if (expected == RelayRejectCode.Other)
        {
            peer.WaitFrame(this, RelayFrameType.MasterAssigned);
            return;
        }
        Pump(() => peer.Disconnected);
        Assert.Equal(expected, peer.RejectCode);
    }

    [Fact]
    public void An_id_added_by_hand_gets_its_discord_name_when_the_player_joins()
    {
        ServerConfiguration.Instance.Save();
        _config.WhitelistEnabled = true;
        _config.Whitelist[Anna.ToString()] = "";
        ConnectDiscord(1, Anna).WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.Equal("discord1", _config.Whitelist[Anna.ToString()]);
        Assert.Contains("discord1", File.ReadAllText(Path.Combine(_root, "multiplayer_settings.json")));
    }

    [Fact]
    public void A_ban_disconnects_at_once_and_is_stored()
    {
        ServerConfiguration.Instance.Save();
        var console = Console(new SaveStore(Path.Combine(_root, "saves")));
        string Run(string cmd, string value) => (string?)Newtonsoft.Json.Linq.JObject.Parse(console.Execute(1, new Newtonsoft.Json.Linq.JObject { ["cmd"] = cmd, ["value"] = value }.ToString()))["result"] ?? "";
        var master = ConnectDiscord(1, Anna);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var ben = ConnectDiscord(2, Ben);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        foreach (string bad in new[] { "", "1", "abcdefghijklmnopqrs", "-00000000000000001", "00100000000000000001", "99999999999999999999" })
            Assert.Equal("invalid", Run("ban", bad));
        Assert.Equal("ok", Run("ban", Ben.ToString()));
        Pump(() => ben.Disconnected);
        Assert.Equal(RelayRejectCode.Banned, ben.RejectCode);
        Assert.False(master.Disconnected);
        var stored = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_root, "multiplayer_settings.json")))["Config"]!;
        Assert.Equal("discord2", (string?)stored["Banlist"]![Ben.ToString()]);

        Assert.Equal("ok", Run("unban", Ben.ToString()));
        Assert.Equal("ok", Run("allow", Ben.ToString()));
        Assert.True(_config.Whitelist.ContainsKey(Ben.ToString()));
        Assert.Equal("ok", Run("disallow", Ben.ToString()));
        Assert.Empty(_config.Whitelist);
        ConnectDiscord(3, Ben);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
    }

    [Theory]
    [InlineData(20, 0, 0, 1.0)]
    [InlineData(20, 0, 5_000_000, 1.0)]
    [InlineData(20, 0, 262_144, 0.25)]
    [InlineData(20, 0, 10, 0.1)]
    [InlineData(200, 0, 5_000_000, 0.7)]
    [InlineData(20, 5, 5_000_000, 0.7)]
    [InlineData(20, 20, 5_000_000, 0.4)]
    public void The_connection_counts_for_hosting(int ping, long loss, double upload, double expected) =>
        Assert.Equal(expected, ONI_Together_DedicatedServer.ONI.Player.Quality(ping, loss, upload), 3);

    [Fact]
    public void A_joining_player_is_asked_for_an_upload_test_once()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var client = Join(2);
        Pump(() => client.UploadTested);
        for (int i = 0; i < RelayProtocol.UploadTestParts; i++)
            client.Send(RelayProtocol.UploadTestPart(), DeliveryMethod.ReliableOrdered, RelayProtocol.SaveChannel(i));
        Pump(() => _server.GetPlayers().Values.Any(p => !p.IsMaster && p.Upload > 0));
        client.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 1);

        var back = Join(2);
        PumpFor(200);
        Assert.False(back.UploadTested);
        Assert.Contains(_server.GetPlayers().Values, p => !p.IsMaster && p.Upload > 0);
        Assert.False(master.Has(RelayFrameType.FromPeer));
    }

    [Fact]
    public void A_slow_connection_loses_against_a_slower_pc_when_the_host_leaves()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var fastPc = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var goodLine = Join(3, 500);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        foreach (var player in _server.GetPlayers().Values)
            player.Upload = player.Score == 900 ? 100 * 1024 : 4 * 1024 * 1024;
        master.Server!.Disconnect();
        goodLine.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.False(fastPc.Has(RelayFrameType.MasterAssigned));
    }

    private void RequirePassword(string password)
    {
        var (salt, key) = AdminAccess.Create(password);
        _server.Join.Configure(salt, key);
    }

    private void AnswerChallenge(FakePeer peer, string password)
    {
        Assert.True(RelayAdmin.TryReadChallenge(peer.WaitFrame(this, RelayFrameType.JoinChallenge), out var salt, out int iterations, out var nonce));
        byte[] key = RelayAdmin.DeriveKey(password, salt, iterations);
        byte[] mine = RelayAdmin.RandomBytes(RelayAdmin.NonceBytes);
        peer.Send(RelayAdmin.Login(mine, RelayAdmin.Proof(key, "login", nonce, mine)).As(RelayFrameType.JoinProof));
    }

    [Fact]
    public void With_the_right_join_password_a_player_hosts_and_another_joins()
    {
        RequirePassword("sesame");
        var master = Connect(1);
        AnswerChallenge(master, "sesame");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var client = Connect(2);
        AnswerChallenge(client, "sesame");
        master.WaitFrame(this, RelayFrameType.PeerJoined);
    }

    [Fact]
    public void Without_the_join_password_nothing_is_sent_and_the_slot_is_free_again()
    {
        RequirePassword("sesame");
        var sneaky = Connect(1);
        sneaky.AutoReply = false;
        Pump(() => sneaky.Has(RelayFrameType.JoinChallenge));
        sneaky.Send(ModsReplyFrame.Build(new List<RelayMod>()));
        sneaky.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        PumpFor(300);
        Assert.Null(sneaky.ColonyMods);
        Assert.False(sneaky.Has(RelayFrameType.MasterAssigned) || sneaky.Has(RelayFrameType.SaveBegin));

        AnswerChallenge(sneaky, "wrong");
        Pump(() => sneaky.Disconnected);
        Assert.Equal(RelayRejectCode.JoinPassword, sneaky.RejectCode);
        var owner = Connect(2);
        AnswerChallenge(owner, "sesame");
        owner.WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    private static byte[] ModZip(string id, params (string name, string text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        return memory.ToArray();
    }

    private ModLibrary Library()
    {
        var library = new ModLibrary(Path.Combine(_root, "mods"));
        _server.ModLibrary = library;
        _server.ModsProvider = () => library.With(null);
        return library;
    }

    private byte[] ReceiveMods(FakePeer peer)
    {
        var assembler = new RelaySaveAssembler(10_000_000);
        byte[] received = Array.Empty<byte>();
        Pump(() =>
        {
            while (peer.Received.Count > 0)
                if (assembler.Accept(peer.Received.Dequeue(), out _, out received))
                    return true;
            return false;
        });
        Assert.Equal(RelaySaveKind.Mods, assembler.Kind);
        return received;
    }

    [Fact]
    public void A_mod_library_only_takes_zips_that_stay_in_their_folder()
    {
        var library = Library();
        Assert.Null(library.With(null));
        Assert.Equal("invalid", library.Add(new RelayMod { StaticId = "Good" }, ModZip("Good", ("Bad/mod.yaml", "x"))));
        Assert.Equal("invalid", library.Add(new RelayMod { StaticId = "Good" }, ModZip("Good", ("Good/../../evil.dll", "x"))));
        Assert.Equal("invalid", library.Add(new RelayMod { StaticId = "../Good" }, ModZip("../Good", ("../Good/mod.yaml", "x"))));
        Assert.Equal("invalid", library.Add(new RelayMod { StaticId = "Good" }, new byte[] { 1, 2, 3 }));
        Assert.Equal("uploaded", library.Add(new RelayMod { StaticId = "Good", Title = "Good mod" }, ModZip("Good", ("Good/mod.yaml", "x"), ("Good/sub/a.dll", "y"))));
        Assert.Equal("Good", Assert.Single(library.With(null)!).StaticId);
        // Uploaded mods add to the colony's mods, they do not replace them
        Assert.Equal(new[] { "a", "Good" }, library.With(new[] { Mod("a") })!.Select(m => m.StaticId));
        Assert.True(library.SetEnabled("Good", false));
        Assert.Null(library.With(null));
        Assert.Equal(new[] { "a" }, library.With(new[] { Mod("a") })!.Select(m => m.StaticId));
        Assert.Null(library.Pack(new[] { "Good" }));
        Assert.True(library.Remove("Good"));
        Assert.Empty(new ModLibrary(Path.Combine(_root, "mods")).Entries);
    }

    [Fact]
    public void Players_download_missing_mods_from_the_server_not_from_the_host()
    {
        var library = Library();
        library.Add(new RelayMod { StaticId = "LocalMod", Title = "Local mod" }, ModZip("LocalMod", ("LocalMod/mod.yaml", "title: x")));
        var client = Connect(2);
        Pump(() => client.ColonyMods != null);
        Assert.Equal(new[] { "LocalMod" }, client.ColonyMods!.Offered);
        Assert.True(Assert.Single(client.ColonyMods.OfferedSizes) > 0);

        var manager = ConnectManager();
        manager.WaitFrame(this, RelayFrameType.ManageInfo);
        manager.Send(RelayProtocol.ModRequest(0, new[] { "LocalMod", "Unknown" }));
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(ReceiveMods(manager)));
        Assert.Equal("LocalMod/mod.yaml", Assert.Single(zip.Entries).FullName);

        var other = ConnectManager();
        other.WaitFrame(this, RelayFrameType.ManageInfo);
        other.Send(RelayProtocol.ModRequest(0, new[] { "Unknown" }));
        other.WaitFrame(this, RelayFrameType.ModData);
    }

    [Fact]
    public void Mods_need_the_join_password_too()
    {
        RequirePassword("sesame");
        var library = Library();
        library.Add(new RelayMod { StaticId = "LocalMod" }, ModZip("LocalMod", ("LocalMod/mod.yaml", "x")));
        var manager = ConnectManager();
        manager.WaitFrame(this, RelayFrameType.ManageInfo);

        manager.Send(RelayProtocol.ModRequest(0, new[] { "LocalMod" }));
        Pump(() => manager.Has(RelayFrameType.JoinChallenge));
        PumpFor(200);
        Assert.False(manager.Has(RelayFrameType.SaveBegin));
        AnswerChallenge(manager, "sesame");
        ReceiveMods(manager);
    }

    [Fact]
    public void Players_see_the_colonys_mods_before_they_join_behind_the_join_password()
    {
        RequirePassword("sesame");
        Require(ModCheckMode.Warn, "a");
        _config.RequiredMods = new[] { "a" };
        var manager = ConnectManager();
        manager.WaitFrame(this, RelayFrameType.ManageInfo);

        manager.Send(RelayProtocol.Signal(RelayFrameType.ModList));
        Pump(() => manager.Has(RelayFrameType.JoinChallenge));
        Assert.Null(manager.ColonyMods);
        AnswerChallenge(manager, "sesame");
        Pump(() => manager.ColonyMods != null);
        var colony = manager.ColonyMods!;
        Assert.Equal("a", Assert.Single(colony.Mods).StaticId);
        Assert.Equal(new[] { "a" }, colony.Strict);
        Assert.False(colony.MustHost);
    }

    [Fact]
    public void The_owner_uploads_a_mod_from_the_game()
    {
        var (manager, _) = Manager();
        var library = Library();
        byte[] zip = ModZip("LocalMod", ("LocalMod/mod.yaml", "x"));
        var reply = Ask(manager, 1, "modupload", "LocalMod", $"{zip.Length}:{Sha(zip)}:123:1000:1.2:Local: mod");
        Assert.Equal("upload", (string?)reply["result"]);
        int index = 0;
        foreach (byte[] frame in RelayProtocol.SaveFrames("LocalMod", zip, 1, RelaySaveKind.Upload))
            manager.Send(frame, channel: RelayProtocol.SaveChannel(index++));
        Assert.Equal("uploaded", (string?)Answer(manager)["result"]);
        var entry = Assert.Single(library.Entries);
        Assert.Equal("Local: mod", entry.Mod.Title);
        Assert.Equal("1.2", entry.Mod.Version);
        Assert.Equal(1000, entry.WorkshopUpdated);
        Assert.False(library.IsOutdated(entry));
        library.SetLatest(123, 1000);
        Assert.False(library.IsOutdated(entry));
        library.SetLatest(123, 2000);
        Assert.True(library.IsOutdated(entry));
        Assert.Equal("invalid", (string?)Ask(manager, 2, "modupload", "../x", $"{zip.Length}:{Sha(zip)}:0:0:1:x")["result"]);
    }

    [Fact]
    public void The_workshop_answer_gives_the_update_time_of_each_mod()
    {
        string json = "{\"response\":{\"result\":1,\"resultcount\":2,\"publishedfiledetails\":[{\"publishedfileid\":\"123\",\"result\":1,\"time_updated\":2000},{\"publishedfileid\":\"456\",\"result\":9}]}}";
        Assert.Equal(new[] { (123UL, 2000L) }, ONI_Together_DedicatedServer.ONI.WorkshopCheck.Parse(json));
    }

    [Fact]
    public void Too_many_wrong_join_passwords_lock_the_address()
    {
        RequirePassword("sesame");
        for (ulong i = 1; i <= 5; i++)
        {
            var peer = Connect(i);
            AnswerChallenge(peer, "wrong");
            Pump(() => peer.Disconnected);
        }
        var late = Connect(9);
        Pump(() => late.Disconnected);
        Assert.Equal(RelayRejectCode.JoinLocked, late.RejectCode);
    }

    [Fact]
    public void Players_are_warned_of_a_restart()
    {
        var (master, client, _) = HostWithOneClient();
        _server.WarnOfRestart(5);
        foreach (var peer in new[] { master, client })
            Assert.Equal(5, BitConverter.ToInt32(peer.WaitFrame(this, RelayFrameType.RestartWarning), RelayProtocol.HeaderSize));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_player_that_comes_back_replaces_its_lost_connection(bool full)
    {
        _config.TimeoutSeconds = 30;
        _server.ReloadConfiguration();
        if (full)
            _config.MaxLobbySize = 2;
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var lost = Join(2);
        ulong id = BitConverter.ToUInt64(master.WaitFrame(this, RelayFrameType.PeerJoined), RelayProtocol.HeaderSize);
        lost.Net.Stop(false);

        Join(2);
        Assert.Equal(id, BitConverter.ToUInt64(master.WaitFrame(this, RelayFrameType.PeerLeft), RelayProtocol.HeaderSize));
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        Assert.Equal(2, _server.GetPlayers().Count);
    }

    [Fact]
    public void A_host_that_comes_back_after_loading_replaces_its_lost_connection()
    {
        _config.TimeoutSeconds = 30;
        _server.ReloadConfiguration();
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(master);
        master.Net.Stop(false);

        var back = Join(1);
        back.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(back);
        Assert.Single(_server.GetPlayers());
    }

    [Fact]
    public void A_closed_tunnel_ends_the_connection_at_once()
    {
        _config.TimeoutSeconds = 30;
        _server.ReloadConfiguration();
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        string address = $"ws://127.0.0.1:{_port}";
        int port = 0;
        var tunnel = ONI_Together.Networking.Transport.Relay.RelayTunnel.Open(ref address, ref port)!;
        var writer = new NetDataWriter();
        writer.Put(RelayProtocol.ConnectionKey);
        writer.Put(new RelayProtocol.Hello { InstanceToken = 2 }.ToBytes());
        var player = NewPeer();
        player.Server = player.Net.Connect(address, port, writer);
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        tunnel.Dispose();
        var watch = Stopwatch.StartNew();
        master.WaitFrame(this, RelayFrameType.PeerLeft);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
    }

    [Theory]
    [InlineData("HardSyncInterval", "3", true)]
    [InlineData("HardSyncInterval", "-1", false)]
    [InlineData("GameTickRate", "30", true)]
    [InlineData("GameTickRate", "45", false)]
    [InlineData("PauseOnDisconnect", "true", true)]
    [InlineData("PauseOnDisconnect", "x", false)]
    public void The_host_gets_the_server_settings_and_every_change(string key, string value, bool ok)
    {
        ServerConfiguration.Instance.Save();
        _config.HardSyncInterval = 7;
        var master = Join(1);
        Assert.Equal((7, false, 60), RelayProtocol.ReadHostSettings(master.WaitFrame(this, RelayFrameType.HostSettings)));
        var console = Console(new SaveStore(Path.Combine(_root, "saves")));
        console.ConfigChanged = _server.ReloadConfiguration;
        var reply = Newtonsoft.Json.Linq.JObject.Parse(console.Execute(1, new Newtonsoft.Json.Linq.JObject { ["cmd"] = "set", ["key"] = key, ["value"] = value }.ToString()));
        Assert.Equal(ok ? "ok" : "invalid", (string?)reply["result"]);
        if (!ok)
            return;
        var expected = key switch { "HardSyncInterval" => (3, false, 60), "GameTickRate" => (7, false, 30), _ => (7, true, 60) };
        Assert.Equal(expected, RelayProtocol.ReadHostSettings(master.WaitFrame(this, RelayFrameType.HostSettings)));
    }

    private static RelayMod Mod(string id) => new() { StaticId = id, Title = id + " title" };

    private void Require(ModCheckMode mode, params string[] mods)
    {
        _config.ModCheck = mode;
        _server.ModsProvider = () => mods.Select(Mod).ToList();
    }

    [Fact]
    public void Players_are_told_the_colonys_mods_before_anything_else()
    {
        Require(ModCheckMode.Warn, "a", "b");
        _config.IgnoredMods = new[] { "b" };
        var master = Join(1, 0, "a");
        Assert.True(master.ColonyMods!.Known);
        Assert.True(master.ColonyMods.MustHost);
        Assert.Equal(new[] { "a", "b" }, master.ColonyMods.Mods.Select(m => m.StaticId));
        Assert.Equal(new[] { "b" }, master.ColonyMods.Ignored);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.Equal(new[] { "a" }, _server.HostMods.Select(m => m.StaticId));
    }

    [Fact]
    public void Nobody_hosts_without_the_colonys_mods()
    {
        Require(ModCheckMode.Warn, "a");
        var without = Join(1);
        AssertModsRefused(without, "a title");
        Join(2, 0, "a", "extra").WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void With_warn_a_player_may_join_with_other_mods_but_never_takes_over()
    {
        Require(ModCheckMode.Warn, "a");
        var master = Join(1, 0, "a");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var without = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var with = Join(3, 10, "a");
        master.WaitFrame(this, RelayFrameType.PeerJoined);

        master.Server!.Disconnect();
        with.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.False(without.Has(RelayFrameType.MasterAssigned));

        with.Server!.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
        AssertModsRefused(without, "a title");
    }

    [Fact]
    public void No_handover_to_a_faster_player_without_the_mods()
    {
        Require(ModCheckMode.Warn, "a");
        _server.HandoverDelay = TimeSpan.FromMilliseconds(100);
        var master = Join(1, 100, "a");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        Join(2, 900);
        PumpFor(500);
        Assert.False(master.Has(RelayFrameType.HandOver));
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void Strict_accepts_only_the_same_mods(string mods, bool accepted)
    {
        Require(ModCheckMode.Strict, "a");
        var master = Join(1, 0, "a");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);

        var peer = Join(2, 0, mods.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (accepted)
            master.WaitFrame(this, RelayFrameType.PeerJoined);
        else
        {
            AssertModsRefused(peer);
            Assert.False(master.Has(RelayFrameType.PeerJoined));
            Assert.False(master.Has(RelayFrameType.PeerLeft));
        }
    }

    [Fact]
    public void A_required_mod_refuses_players_even_with_warn()
    {
        Require(ModCheckMode.Warn, "a", "b");
        _config.RequiredMods = new[] { "b" };
        var master = Join(1, 0, "a", "b");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        Assert.Equal(new[] { "b" }, master.ColonyMods!.Strict);

        Join(2, 0, "b");
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        AssertModsRefused(Join(3, 0, "a"), "b title");
    }

    [Fact]
    public void The_admin_sets_a_rule_per_mod()
    {
        Require(ModCheckMode.Warn, "a", "b");
        var console = Console(new SaveStore(Path.Combine(_root, "saves")));
        string Set(string value) => (string)Newtonsoft.Json.Linq.JObject.Parse(console.Execute(1,
            new Newtonsoft.Json.Linq.JObject { ["cmd"] = "set", ["key"] = "ModRule", ["value"] = value }.ToString()))["result"]!;

        Assert.Equal("ok", Set("required:a"));
        Assert.Equal("ok", Set("ignored:b"));
        Assert.Equal(new[] { "a" }, _config.RequiredMods);
        Assert.Equal(new[] { "b" }, _config.IgnoredMods);
        Assert.Equal("ok", Set("ignored:a"));
        Assert.Empty(_config.RequiredMods);
        Assert.Equal(new[] { "b", "a" }, _config.IgnoredMods);
        Assert.Equal("ok", Set("optional:a"));
        Assert.Equal(new[] { "b" }, _config.IgnoredMods);
        Assert.Equal("invalid", Set("required:unknown"));
        Assert.Equal("invalid", Set("always:a"));
        Assert.Equal("invalid", Set("a"));
    }

    [Theory]
    [InlineData(ModCheckMode.Off, "a", "")]
    [InlineData(ModCheckMode.Strict, "a", "a")]
    public void Off_and_ignored_mods_never_refuse(ModCheckMode mode, string required, string ignored)
    {
        Require(mode, required);
        _config.IgnoredMods = new[] { ignored };
        Join(1).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void Packets_sent_before_the_mod_check_are_kept_in_order()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        master.WaitFrame(this, RelayFrameType.PlayersBack);

        var peer = Connect(2, 0, Array.Empty<string>());
        peer.AutoReply = false;
        Pump(() => peer.ColonyMods != null);
        peer.Send(new byte[] { 1, 2, 3, 4, 5 });
        peer.Send(new byte[] { 6, 2, 3, 4, 5 });
        PumpFor(150);
        Assert.Empty(master.Received);

        peer.Send(ModsReplyFrame.Build(new List<RelayMod>()));
        Pump(() => master.Received.Count >= 3);
        Assert.Equal(RelayFrameType.PeerJoined, RelayProtocol.TypeOf(master.Received.Dequeue()));
        Assert.Equal(1, master.Received.Dequeue()[RelayProtocol.PeerHeaderSize]);
        Assert.Equal(6, master.Received.Dequeue()[RelayProtocol.PeerHeaderSize]);
    }

    [Fact]
    public void A_peer_that_never_reports_its_mods_frees_the_host_slot()
    {
        _server.ModsReplyTime = TimeSpan.FromMilliseconds(200);
        var silent = Connect(1, 0, Array.Empty<string>());
        silent.AutoReply = false;
        Pump(() => silent.Disconnected);
        Join(2).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void Large_mod_lists_arrive_completely()
    {
        var many = Enumerable.Range(0, 600).Select(i => "mod-with-a-long-static-id-" + i).ToArray();
        Require(ModCheckMode.Strict, many);
        Join(1, 0, many).WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.Equal(600, _server.HostMods.Count);
    }

    private void SendSave(FakePeer peer, byte[] save, int id)
    {
        int index = 0;
        foreach (byte[] frame in RelayProtocol.SaveFrames("My Base", save, id))
            peer.Send(frame, channel: RelayProtocol.SaveChannel(index++));
    }

    private (RelaySaveKind kind, byte[] data) ReceiveDelivery(FakePeer peer)
    {
        var assembler = new RelaySaveAssembler(10_000_000);
        byte[] data = Array.Empty<byte>();
        Pump(() =>
        {
            while (peer.Received.Count > 0)
                if (assembler.Accept(peer.Received.Dequeue(), out _, out data))
                    return true;
            return false;
        });
        return (assembler.Kind, data);
    }

    [Fact]
    public void A_save_spread_over_all_channels_arrives_unchanged()
    {
        var uploads = new List<SaveFile>();
        _server.ColonyReceived += uploads.Add;
        var (master, _, _) = HostWithOneClient();
        byte[] save = FakeSave(3_000_000);
        SendSave(master, save, 1);
        Pump(() => uploads.Count == 1);
        Assert.Equal(save, uploads[0].Data);
        Assert.Equal(1, BitConverter.ToInt32(master.WaitFrame(this, RelayFrameType.SaveStored), RelayProtocol.HeaderSize));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_server_hands_the_hosts_save_to_the_player(bool askFirst)
    {
        _server.ColonyReceived += c => _colony = c;
        var (master, client, clientId) = HostWithOneClient();
        byte[] save = FakeSave(400_000);
        if (askFirst)
            master.Send(RelayProtocol.DeliverSave(clientId, 1));
        SendSave(master, save, 1);
        if (!askFirst)
        {
            master.WaitFrame(this, RelayFrameType.SaveStored);
            master.Send(RelayProtocol.DeliverSave(clientId, 1));
        }
        var (kind, data) = ReceiveDelivery(client);
        Assert.Equal(RelaySaveKind.FromHost, kind);
        Assert.Equal(save, data);
    }

    [Fact]
    public void Without_an_upload_the_host_is_told_to_send_the_save_itself()
    {
        _server.DeliveryTimeout = TimeSpan.FromMilliseconds(200);
        var (master, _, clientId) = HostWithOneClient();
        master.Send(RelayProtocol.DeliverSave(clientId, 1));
        Assert.Equal(clientId, PeerIdIn(master.WaitFrame(this, RelayFrameType.DeliverFailed)));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Players_keep_their_world_if_the_host_saved_and_left(bool saved, bool enabled, bool keeps)
    {
        _config.KeepWorldOnTakeover = enabled;
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var heir = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var other = Join(3, 1);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        if (saved)
        {
            SendSave(master, FakeSave(50_000), 1);
            master.WaitFrame(this, RelayFrameType.SaveStored);
        }
        master.Server!.Disconnect();
        heir.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.Equal(keeps, RelayProtocol.KeepsWorld(other.WaitFrame(this, RelayFrameType.HostLost)));
        PumpFor(200);
        Assert.Equal(!keeps, other.Has(RelayFrameType.SaveData));
        if (!keeps)
            return;
        Ready(heir);
        heir.WaitFrame(this, RelayFrameType.PlayersBack);
        other.WaitFrame(this, RelayFrameType.HostChanged);
    }

    [Fact]
    public void A_reported_crash_is_handled_at_once_and_everyone_reloads()
    {
        var (master, client, _) = HostWithOneClient();
        SendSave(master, FakeSave(50_000), 1);
        master.WaitFrame(this, RelayFrameType.SaveStored);
        master.Send(RelayProtocol.Signal(RelayFrameType.HostCrashed));
        var watch = Stopwatch.StartNew();
        client.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 800);
        Pump(() => master.Disconnected);
    }

    [Fact]
    public void After_a_handover_only_the_old_host_reloads()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var heir = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var other = Join(3, 1);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        SendSave(master, FakeSave(50_000), 1);
        master.WaitFrame(this, RelayFrameType.SaveStored);
        master.Send(RelayProtocol.Signal(RelayFrameType.HandedOver));
        heir.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.True(RelayProtocol.KeepsWorld(other.WaitFrame(this, RelayFrameType.HostLost)));
        Assert.False(RelayProtocol.KeepsWorld(master.WaitFrame(this, RelayFrameType.HostLost)));
        Assert.Equal(RelaySaveKind.ForTakeover, ReceiveDelivery(master).kind);
    }

    private (FakePeer master, FakePeer heir, FakePeer other) ThreePlayers()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var heir = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var other = Join(3, 1);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        return (master, heir, other);
    }

    [Fact]
    public void A_host_that_leaves_without_saving_lets_everyone_load_the_stored_colony()
    {
        var (master, heir, other) = ThreePlayers();
        SendSave(master, FakeSave(50_000), 1);
        master.WaitFrame(this, RelayFrameType.SaveStored);
        master.Server!.Disconnect(RelayProtocol.Signal(RelayFrameType.HostAborted));
        heir.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.False(RelayProtocol.KeepsWorld(other.WaitFrame(this, RelayFrameType.HostLost)));
    }

    private (FakePeer host, FakePeer waiting, ulong token) TakeOverWithPreload()
    {
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var heir = Join(2, 900);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var other = Join(3, 1);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        master.Server!.Disconnect();
        heir.WaitFrame(this, RelayFrameType.MasterAssigned);
        other.WaitFrame(this, RelayFrameType.HostLost);
        var (kind, data) = ReceiveDelivery(other);
        Assert.Equal(RelaySaveKind.ForTakeover, kind);
        Assert.Equal(_colony!.Data, data);
        heir.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(heir);
        return (heir, other, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Waiting_players_load_at_the_same_time_as_the_new_host(bool hostFirst)
    {
        var (heir, other, token) = TakeOverWithPreload();
        heir.Server!.Disconnect();
        other.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 0);
        AssertRefused(Connect(9));

        FakePeer host, back;
        if (hostFirst)
        {
            host = Join(2);
            host.WaitFrame(this, RelayFrameType.MasterAssigned);
            Ready(host);
            PumpFor(150);
            Assert.False(host.Has(RelayFrameType.PlayersBack));
            back = Join(token);
        }
        else
        {
            back = Join(token);
            back.WaitFrame(this, RelayFrameType.HostLost);
            Assert.False(back.Has(RelayFrameType.MasterAssigned));
            host = Join(2);
            host.WaitFrame(this, RelayFrameType.MasterAssigned);
            Ready(host);
            back.WaitFrame(this, RelayFrameType.HostChanged);
        }
        Pump(() => host.Has(RelayFrameType.PeerJoined) && host.Has(RelayFrameType.PlayersBack));
        Assert.False(back.Has(RelayFrameType.ReloadRequired));
    }

    [Fact]
    public void A_player_who_loads_too_long_has_to_reload_from_the_host()
    {
        _server.PreloadTime = TimeSpan.FromMilliseconds(200);
        var (heir, other, token) = TakeOverWithPreload();
        other.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 1);
        Ready(heir);
        heir.WaitFrame(this, RelayFrameType.PlayersBack);
        Join(token).WaitFrame(this, RelayFrameType.ReloadRequired);
    }

    [Fact]
    public void A_player_who_is_still_connected_when_the_time_is_up_is_told_to_go_on()
    {
        _server.PreloadTime = TimeSpan.FromMilliseconds(200);
        var (heir, other, _) = TakeOverWithPreload();
        Ready(heir);
        heir.WaitFrame(this, RelayFrameType.PlayersBack);
        other.WaitFrame(this, RelayFrameType.HostChanged);
    }

    [Fact]
    public void Everyone_learns_how_many_players_are_on_the_server()
    {
        var (master, client, _) = HostWithOneClient();
        Pump(() => master.Players == 2 && client.Players == 2 && master.MaxPlayers == 4);
        Assert.NotEqual(0UL, master.SessionId);
        Assert.Equal(master.SessionId, client.SessionId);

        _config.MaxLobbySize = 6;
        Pump(() => master.MaxPlayers == 6);
        client.Server!.Disconnect();
        Pump(() => master.Players == 1);
    }

    private void AssertModsRefused(FakePeer peer, params string[] titles)
    {
        Pump(() => peer.Disconnected);
        Assert.Equal(RelayRejectCode.Mods, peer.RejectCode);
        if (titles.Length > 0)
            Assert.Equal(titles, peer.RejectArgs);
    }

    private const string Password = "only-for-tests-1";

    private AdminLoginResult Login(FakePeer peer, string password)
    {
        peer.Send(RelayProtocol.Signal(RelayFrameType.AdminHello));
        Pump(() => peer.Has(RelayFrameType.AdminChallenge) || peer.Has(RelayFrameType.AdminResult));
        if (peer.Has(RelayFrameType.AdminChallenge))
        {
            Assert.True(RelayAdmin.TryReadChallenge(peer.WaitFrame(this, RelayFrameType.AdminChallenge), out var salt, out int iterations, out var nonce));
            byte[] key = RelayAdmin.DeriveKey(password, salt, iterations);
            byte[] mine = RelayAdmin.RandomBytes(RelayAdmin.NonceBytes);
            peer.SessionKey = RelayAdmin.SessionKey(key, nonce, mine);
            peer.LoginFrame = RelayAdmin.Login(mine, RelayAdmin.Proof(key, "login", nonce, mine));
            peer.Send(peer.LoginFrame);
        }
        return RelayAdmin.ReadResult(peer.WaitFrame(this, RelayFrameType.AdminResult));
    }

    private void EnableAdmin()
    {
        var (salt, key) = AdminAccess.Create(Password);
        _server.Admin.Configure(salt, key);
        _server.AdminCommand = (id, json) => $"{id}:{json}";
    }

    [Fact]
    public void Admin_login_and_commands_work_for_the_host_and_for_players()
    {
        EnableAdmin();
        var (master, client, clientId) = HostWithOneClient();
        foreach (var (peer, id) in new[] { (master, 1UL), (client, clientId) })
        {
            Assert.Equal(AdminLoginResult.Ok, Login(peer, Password));
            peer.Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, peer.SessionKey, 1, "hello"));
            Assert.True(RelayAdmin.TryOpen(peer.WaitFrame(this, RelayFrameType.AdminReply), peer.SessionKey, 0, out _, out string reply));
            Assert.Equal($"{id}:hello", reply);
        }
        Assert.False(master.Has(RelayFrameType.FromPeer));
    }

    [Fact]
    public void Without_login_or_with_a_wrong_password_nothing_is_executed()
    {
        EnableAdmin();
        int executed = 0;
        _server.AdminCommand = (_, _) => { executed++; return ""; };
        var (_, client, _) = HostWithOneClient();

        client.Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, new byte[32], 1, "x"));
        client.WaitFrame(this, RelayFrameType.AdminResult);
        Assert.Equal(AdminLoginResult.WrongPassword, Login(client, "another-password"));
        client.Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, client.SessionKey, 1, "x"));
        client.WaitFrame(this, RelayFrameType.AdminResult);
        Assert.Equal(0, executed);
    }

    [Fact]
    public void Repeated_or_changed_admin_frames_are_ignored()
    {
        EnableAdmin();
        int executed = 0;
        _server.AdminCommand = (_, _) => { executed++; return ""; };
        var (_, client, _) = HostWithOneClient();
        Assert.Equal(AdminLoginResult.Ok, Login(client, Password));

        byte[] frame = RelayAdmin.Sealed(RelayFrameType.AdminRequest, client.SessionKey, 5, "x");
        byte[] changed = RelayAdmin.Sealed(RelayFrameType.AdminRequest, client.SessionKey, 6, "x");
        changed[^1] ^= 1;
        client.Send(frame);
        client.Send(frame);
        client.Send(changed);
        PumpFor(300);
        Assert.Equal(1, executed);
    }

    [Fact]
    public void Admin_login_locks_after_five_wrong_passwords_and_cannot_be_replayed()
    {
        EnableAdmin();
        var (_, client, _) = HostWithOneClient();
        Assert.Equal(AdminLoginResult.Ok, Login(client, Password));
        client.Send(client.LoginFrame);
        Assert.Equal(AdminLoginResult.WrongPassword, RelayAdmin.ReadResult(client.WaitFrame(this, RelayFrameType.AdminResult)));
        for (int i = 0; i < 3; i++)
            Assert.Equal(AdminLoginResult.WrongPassword, Login(client, "wrong-password"));
        Assert.Equal(AdminLoginResult.Locked, Login(client, "wrong-password"));
        Assert.Equal(AdminLoginResult.Locked, Login(client, Password));

        _server.Admin.Now = () => DateTime.UtcNow.AddMinutes(6);
        Assert.Equal(AdminLoginResult.Ok, Login(client, Password));
    }

    [Fact]
    public void Without_an_admin_password_the_login_is_off()
    {
        var (_, client, _) = HostWithOneClient();
        Assert.Equal(AdminLoginResult.Disabled, Login(client, ""));
    }

    private AdminConsole Console(SaveStore store) => new(_server, store) { Colony = () => _colony, Mods = () => _server.ModsProvider?.Invoke() };

    [Theory]
    [InlineData("MaxLobbySize", "8", true)]
    [InlineData("MaxLobbySize", "0", false)]
    [InlineData("MaxLobbySize", "16", true)]
    [InlineData("MaxLobbySize", "17", false)]
    [InlineData("MatchColonyDlc", "false", false)]
    [InlineData("BackupIntervalMinutes", "60", true)]
    [InlineData("BackupIntervalMinutes", "-1", false)]
    [InlineData("BackupKeepDays", "0", false)]
    [InlineData("RestartTimes", "4:00, 16:30", true)]
    [InlineData("RestartTimes", "", true)]
    [InlineData("RestartTimes", "25:00", false)]
    [InlineData("RestartTimes", "soon", false)]
    [InlineData("JoinPassword", "", true)]
    [InlineData("JoinPassword", "plain", false)]
    [InlineData("JoinPassword", "YQ==:YQ==", false)]
    [InlineData("TimeoutSeconds", "abc", false)]
    [InlineData("ModCheck", "Strict", true)]
    [InlineData("ModCheck", "7", false)]
    [InlineData("PreferFastestHost", "false", true)]
    [InlineData("PreferFastestHost", "maybe", false)]
    [InlineData("ServerName", " ", false)]
    [InlineData("AdminKey", "x", false)]
    [InlineData("SavesDirectory", "C:/", false)]
    public void Admin_settings_are_checked_and_only_the_changed_one_is_stored(string key, string value, bool ok)
    {
        string path = Path.Combine(_root, "multiplayer_settings.json");
        ServerConfiguration.Instance.Save();
        string before = File.ReadAllText(path);
        _config.Ip = "127.0.0.9";
        var reply = Newtonsoft.Json.Linq.JObject.Parse(Console(new SaveStore(Path.Combine(_root, "saves"))).Execute(1,
            new Newtonsoft.Json.Linq.JObject { ["cmd"] = "set", ["key"] = key, ["value"] = value }.ToString()));

        Assert.Equal(ok ? "ok" : "invalid", (string?)reply["result"]);
        var stored = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["Config"]!;
        Assert.Equal("0.0.0.0", (string?)stored["Ip"]);
        if (!ok)
            Assert.Equal(before, File.ReadAllText(path));
        Assert.DoesNotContain("AdminKey", reply.ToString());
        Assert.DoesNotContain("AdminSalt", reply.ToString());
    }

    [Fact]
    public void The_admin_can_kick_save_and_choose_the_host()
    {
        Require(ModCheckMode.Warn, "a");
        var master = Join(1, 500, "a");
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        var fast = Join(2, 900, "a");
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        var slow = Join(3, 10, "a");
        ulong slowId = PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerJoined));
        var without = Join(4);
        ulong withoutId = PeerIdIn(master.WaitFrame(this, RelayFrameType.PeerJoined));

        string Run(string cmd, object value) => (string)Newtonsoft.Json.Linq.JObject.Parse(
            Console(new SaveStore(Path.Combine(_root, "saves"))).Execute(1, $"{{\"cmd\":\"{cmd}\",\"value\":\"{value}\"}}"))["result"]!;

        Assert.Equal("ok", Run("save", ""));
        master.WaitFrame(this, RelayFrameType.SaveNow);
        Assert.Equal("invalid", Run("host", withoutId));
        Assert.Equal("invalid", Run("kick", 1));
        Assert.Equal("ok", Run("kick", withoutId));
        Pump(() => without.Disconnected);
        Assert.Equal(RelayRejectCode.Kicked, without.RejectCode);

        Assert.Equal("ok", Run("host", slowId));
        master.WaitFrame(this, RelayFrameType.HandOver);
        master.Send(RelayProtocol.Signal(RelayFrameType.HandedOver));
        slow.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.False(fast.Has(RelayFrameType.MasterAssigned));
    }

    [Fact]
    public void Everyone_is_disconnected_with_the_reason_and_nobody_takes_over()
    {
        var (master, client, _) = HostWithOneClient();
        _server.DisconnectEveryone(RelayRejectCode.Restored, "x");
        Pump(() => master.Disconnected && client.Disconnected);
        Assert.Equal(RelayRejectCode.Restored, master.RejectCode);
        Assert.Equal(RelayRejectCode.Restored, client.RejectCode);
        Assert.False(client.Has(RelayFrameType.MasterAssigned));
        Join(7).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Theory]
    [InlineData("../secret.sav")]
    [InlineData("backups/../../secret.sav")]
    [InlineData("current.sav")]
    [InlineData("")]
    public void Only_listed_backups_can_be_restored(string name)
    {
        var store = new SaveStore(Path.Combine(_root, "saves"));
        File.WriteAllBytes(Path.Combine(_root, "secret.sav"), new byte[] { 1 });
        store.SaveCurrent(new byte[] { 1 });
        store.SaveCurrent(new byte[] { 2 });
        Assert.Null(store.ReadBackup(name));
        var backup = Assert.Single(store.ListBackups());
        Assert.Equal(new byte[] { 1 }, store.ReadBackup(backup.name));
    }

    [Fact]
    public void The_mod_list_is_stored_with_the_colony_and_the_save_before_a_change_is_kept()
    {
        var store = new SaveStore(Path.Combine(_root, "saves"), 2);
        Assert.Null(store.TryReadMods("current"));
        store.WriteMods("current", new[] { new RelayMod { StaticId = "a", SteamId = 5, Title = "A", Version = "1" } });
        var mod = Assert.Single(store.TryReadMods("current")!);
        Assert.Equal(("a", 5UL, "A", "1"), (mod.StaticId, mod.SteamId, mod.Title, mod.Version));

        for (byte i = 1; i <= 4; i++)
        {
            store.SaveCurrent(new[] { i });
            store.KeepBeforeModChange("current");
            Thread.Sleep(5);
        }
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "saves", "backups"), "before-mods-*.sav").Length);
        File.WriteAllText(Path.Combine(_root, "saves", "current.json"), "{broken");
        Assert.Null(store.TryReadMods("current"));
    }

    [Fact]
    public void An_older_save_folder_is_moved_into_backups_and_one_colony_file()
    {
        string saves = Path.Combine(_root, "saves");
        Directory.CreateDirectory(Path.Combine(saves, "scheduled"));
        Directory.CreateDirectory(Path.Combine(saves, "before-mod-change"));
        File.WriteAllBytes(Path.Combine(saves, "scheduled", "20260101-000000-000.sav"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(saves, "before-mod-change", "20260102-000000-000.sav"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(saves, "current.sav"), new byte[] { 3 });
        File.WriteAllText(Path.Combine(saves, "current.colony"), "My Base");
        File.WriteAllText(Path.Combine(saves, "current.mods.json"), "[{\"StaticId\":\"a\"}]");

        var store = new SaveStore(saves);

        Assert.Equal(new[] { "backups/before-mods-20260102-000000-000.sav", "backups/timed-20260101-000000-000.sav" }, store.ListBackups().Select(b => b.name).OrderBy(n => n));
        Assert.False(Directory.Exists(Path.Combine(saves, "scheduled")));
        Assert.False(Directory.Exists(Path.Combine(saves, "before-mod-change")));
        Assert.False(File.Exists(Path.Combine(saves, "current.colony")));
        Assert.False(File.Exists(Path.Combine(saves, "current.mods.json")));
        Assert.Equal("My Base.sav", store.TryLoadColony("current")!.Name);
        Assert.Equal("a", Assert.Single(store.TryReadMods("current")!).StaticId);
    }

    [Fact]
    public void Mods_match_by_workshop_id_or_static_id()
    {
        var required = new[] { new RelayMod { StaticId = "x", SteamId = 7 }, new RelayMod { StaticId = "y" } };
        var diff = RelayMods.Compare(required, new[] { new RelayMod { StaticId = "renamed", SteamId = 7 }, new RelayMod { StaticId = "y", SteamId = 9 } }, Array.Empty<string>());
        Assert.True(diff.IsEmpty);
        Assert.Equal("x", Assert.Single(RelayMods.Compare(required, new[] { new RelayMod { StaticId = "y" } }, Array.Empty<string>()).Missing).StaticId);
        Assert.True(RelayMods.Compare(required, new[] { new RelayMod { StaticId = "y" } }, new[] { "7" }).IsEmpty);
    }

    private void AssertRefused(FakePeer peer)
    {
        Pump(() => peer.Disconnected);
        Assert.False(peer.Connected);
    }

    private void Pump(Func<bool> done, int timeout = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeout)
        {
            Tick();
            if (done())
                return;
        }
        Assert.Fail("Timed out waiting for the relay.");
    }

    private void PumpFor(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds)
            Tick();
    }

    private void Tick()
    {
        _server.Update();
        foreach (var peer in _peers)
            peer.Net.PollEvents();
        Thread.Sleep(2);
    }

    private static byte[] MakeBytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static int FreeUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    }

    private FakePeer ConnectManager(int version = RelayProtocol.Version)
    {
        var writer = new NetDataWriter();
        writer.Put(RelayProtocol.ManageKey);
        writer.Put(version);
        var peer = NewPeer();
        peer.Server = peer.Net.Connect("127.0.0.1", _port, writer);
        return peer;
    }

    private static byte[] FakeSave(int size)
    {
        byte[] header = System.Text.Encoding.UTF8.GetBytes("{\"numberOfCycles\":4,\"numberOfDuplicants\":3,\"baseName\":\"x\"}");
        var save = MakeBytes(16 + header.Length + size);
        BitConverter.GetBytes(700000).CopyTo(save, 0);
        BitConverter.GetBytes(header.Length).CopyTo(save, 4);
        BitConverter.GetBytes(1).CopyTo(save, 8);
        header.CopyTo(save, 16);
        return save;
    }

    private static string Sha(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

    private Newtonsoft.Json.Linq.JObject Ask(FakePeer peer, long counter, string command, string key = "", string value = "")
    {
        var request = new Newtonsoft.Json.Linq.JObject { ["cmd"] = command, ["key"] = key, ["value"] = value };
        peer.Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, peer.SessionKey, counter, request.ToString()));
        return Answer(peer);
    }

    private Newtonsoft.Json.Linq.JObject Answer(FakePeer peer)
    {
        Assert.True(RelayAdmin.TryOpen(peer.WaitFrame(this, RelayFrameType.AdminReply), peer.SessionKey, 0, out _, out string json));
        return Newtonsoft.Json.Linq.JObject.Parse(json);
    }

    private (FakePeer peer, SaveStore store) Manager()
    {
        EnableAdmin();
        var store = new SaveStore(Path.Combine(_root, "saves"));
        _server.AdminCommand = (_, _) => "{}";
        _server.StoreUpload = (name, data) => store.AddToLibrary(name, data) != null ? "uploaded" : "full";
        _server.ReadStored = name => store.ReadStored(name) is { } data ? new SaveFile(Path.GetFileName(name), data) : null;
        var peer = ConnectManager();
        Assert.True(ManageInfoFrame.TryParse(peer.WaitFrame(this, RelayFrameType.ManageInfo), out var info));
        Assert.Equal("My Base", info.Colony);
        Assert.True(info.HasPassword);
        Assert.Equal(AdminLoginResult.Ok, Login(peer, Password));
        return (peer, store);
    }

    [Fact]
    public void A_server_is_managed_without_joining_and_without_becoming_the_host()
    {
        var (manager, _) = Manager();
        Assert.Empty(_server.GetPlayers());
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Assert.Single(_server.GetPlayers());
        manager.Send(new byte[] { 1, 2, 3, 4, 5, 6 });
        Pump(() => manager.Disconnected && _server.ManagerCount == 0);
    }

    [Fact]
    public void An_uploaded_save_arrives_unchanged_and_can_be_downloaded_and_deleted()
    {
        var (manager, store) = Manager();
        byte[] save = FakeSave(500_000);
        Assert.Equal("upload", (string?)Ask(manager, 1, "upload", "../My/Base", $"{save.Length}:{Sha(save)}")["result"]);
        int index = 0;
        foreach (byte[] frame in RelayProtocol.SaveFrames("x", save, 1, RelaySaveKind.Upload))
            manager.Send(frame, DeliveryMethod.ReliableOrdered, RelayProtocol.SaveChannel(index++));
        Assert.Equal("uploaded", (string?)Answer(manager)["result"]);
        var stored = Assert.Single(store.ListLibrary());
        Assert.Equal(5, stored.cycle);
        Assert.Equal(save, store.ReadStored(stored.name));
        Assert.Equal(store.LibraryDirectory, Path.GetDirectoryName(Path.GetFullPath(Path.Combine(store.SavesDirectory, stored.name))));

        var reply = Ask(manager, 2, "download", "", stored.name);
        Assert.Equal(Sha(save), (string?)reply["transfer"]!["hash"]);
        var (kind, data) = ReceiveDelivery(manager);
        Assert.Equal(RelaySaveKind.Download, kind);
        Assert.Equal(save, data);

        Assert.False(store.DeleteStored("current.sav"));
        Assert.False(store.DeleteStored("library/../current.sav"));
        Assert.True(store.DeleteStored(stored.name));
        Assert.Empty(store.ListLibrary());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_changed_upload_or_a_file_that_is_no_save_is_not_stored(bool changed)
    {
        var (manager, store) = Manager();
        byte[] save = changed ? FakeSave(90_000) : new byte[90_000];
        string hash = Sha(save);
        if (changed)
            save[^1] ^= 1;
        Assert.Equal("upload", (string?)Ask(manager, 1, "upload", "x", $"{save.Length}:{hash}")["result"]);
        foreach (byte[] frame in RelayProtocol.SaveFrames("x", save, 1, RelaySaveKind.Upload))
            manager.Send(frame);
        Assert.Equal("invalid", (string?)Answer(manager)["result"]);
        Assert.Empty(store.ListLibrary());
    }

    [Fact]
    public void Without_login_nothing_is_stored_or_sent_and_the_connection_ends()
    {
        EnableAdmin();
        _server.ManagerLoginTime = TimeSpan.FromMilliseconds(600);
        int stored = 0;
        _server.StoreUpload = (_, _) => { stored++; return "uploaded"; };
        var peer = ConnectManager();
        peer.WaitFrame(this, RelayFrameType.ManageInfo);
        foreach (byte[] frame in RelayProtocol.SaveFrames("x", FakeSave(1000), 1, RelaySaveKind.Upload))
            peer.Send(frame);
        peer.Send(RelayAdmin.Sealed(RelayFrameType.AdminRequest, new byte[32], 1, "{}"));
        peer.WaitFrame(this, RelayFrameType.AdminResult);
        Pump(() => peer.Disconnected);
        Assert.Equal(0, stored);
    }

    [Fact]
    public void Management_connections_are_limited_and_take_no_player_slot()
    {
        _config.MaxLobbySize = 1;
        for (int i = 0; i < 16; i++)
            ConnectManager().WaitFrame(this, RelayFrameType.ManageInfo);
        AssertRefused(ConnectManager());
        AssertRefused(ConnectManager(99));
        Join(1).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Theory]
    [InlineData("0:")]
    [InlineData("-5:AA")]
    [InlineData("999999999:")]
    [InlineData("x")]
    public void Impossible_uploads_are_refused(string size)
    {
        var (manager, _) = Manager();
        Assert.Equal("invalid", (string?)Ask(manager, 1, "upload", "x", size + new string('A', 62))["result"]);
    }

    private FakePeer LeaveWhileLoading(ulong token)
    {
        var master = Join(token);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(master);
        master.Server!.Disconnect();
        Pump(() => _server.GetPlayers().Count == 0);
        return master;
    }

    private static void SignalLoading(FakePeer from, int port, ulong token)
    {
        var message = new NetDataWriter();
        message.Put(RelayProtocol.LoadingKey);
        message.Put(token);
        from.Net.SendUnconnectedMessage(message, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Only_a_host_that_still_loads_keeps_its_slot(ulong signalled, bool reserved)
    {
        _server.LoadingSilence = TimeSpan.FromMilliseconds(600);
        var master = LeaveWhileLoading(1);
        for (int i = 0; i < 10; i++)
        {
            SignalLoading(master, _port, signalled);
            PumpFor(150);
        }
        if (reserved)
            AssertRefused(Connect(token: 9));
        else
            Join(token: 9).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void A_restarted_game_can_host_again_soon()
    {
        _server.LoadingSilence = TimeSpan.FromMilliseconds(400);
        LeaveWhileLoading(1);
        AssertRefused(Connect(token: 9));
        PumpFor(500);
        Join(token: 9).WaitFrame(this, RelayFrameType.MasterAssigned);
    }

    [Fact]
    public void Players_behind_a_reverse_proxy_join_through_the_web_socket()
    {
        string address = $"http://127.0.0.1:{_port}/";
        int port = 1;
        using var tunnel = ONI_Together.Networking.Transport.Relay.RelayTunnel.Open(ref address, ref port);
        Assert.NotEqual(_port, port);
        int direct = _port;
        _port = port;
        var master = Join(token: 1);
        _port = direct;
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        master.Send(RelayProtocol.Signal(RelayFrameType.SaveRequest));
        ReceiveSave(master);
        Ready(master);
        var client = Join(token: 2);
        master.WaitFrame(this, RelayFrameType.PeerJoined);
        client.Send(new byte[] { 1, 2, 3, 4, 5, 6 });
        Assert.True(RelayProtocol.TryReadPeerData(master.WaitFrame(this, RelayFrameType.FromPeer), out _, out byte[] payload));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, payload);
    }

    [Fact]
    public void A_browser_gets_a_page_and_garbage_is_dropped()
    {
        using var http = new HttpClient();
        Assert.Contains("ONI Together", http.GetStringAsync($"http://127.0.0.1:{_port}/").Result);
        using var tcp = new System.Net.Sockets.TcpClient("127.0.0.1", _port);
        tcp.GetStream().Write(new byte[10_000]);
        tcp.ReceiveTimeout = 3000;
        try { Assert.Equal(0, tcp.GetStream().Read(new byte[10])); }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("10.0.0.2", "8.8.8.8", "8.8.8.8")]
    [InlineData("10.0.0.2", "1.1.1.1, 8.8.8.8", "8.8.8.8")]
    [InlineData("10.0.0.2", "", "10.0.0.2")]
    [InlineData("172.17.0.1", "8.8.8.8", "172.17.0.1")]
    public void Only_a_trusted_proxy_may_name_the_client(string remote, string forwarded, string expected) =>
        Assert.Equal(expected, WebTunnel.RealClient(System.Net.IPAddress.Parse(remote), new Dictionary<string, string> { ["x-forwarded-for"] = forwarded }, new[] { "10.0.0.2" }).ToString());

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Only_a_ready_host_can_store_a_colony(bool ready, bool stored)
    {
        int received = 0;
        _server.ColonyReceived += _ => received++;
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        if (ready)
            Ready(master);
        SendSave(master, FakeSave(5000), 1);
        PumpFor(300);
        Assert.Equal(stored ? 1 : 0, received);
    }

    [Fact]
    public void Data_that_is_no_save_does_not_replace_the_colony()
    {
        int received = 0;
        _server.ColonyReceived += _ => received++;
        var master = Join(1);
        master.WaitFrame(this, RelayFrameType.MasterAssigned);
        Ready(master);
        SendSave(master, new byte[5000], 1);
        PumpFor(300);
        Assert.Equal(0, received);
    }

    [Fact]
    public void A_mod_with_another_protocol_is_told_why_it_cannot_join()
    {
        var writer = new NetDataWriter();
        writer.Put(RelayProtocol.ConnectionKey);
        writer.Put(new RelayProtocol.Hello { InstanceToken = 5, ProtocolVersion = RelayProtocol.Version - 1 }.ToBytes());
        var peer = NewPeer();
        peer.Server = peer.Net.Connect("127.0.0.1", _port, writer);
        Pump(() => peer.Disconnected);
        Assert.Equal(RelayRejectCode.Version, peer.RejectCode);
        Assert.Equal(new[] { RelayProtocol.Version.ToString() }, peer.RejectArgs);
    }

    [Fact]
    public void Tunnels_that_send_nothing_are_closed_and_limited_per_address()
    {
        WebTunnel.IdleTime = TimeSpan.FromSeconds(2);
        try
        {
            var sockets = Enumerable.Range(0, 40).Select(_ => new System.Net.WebSockets.ClientWebSocket()).ToList();
            foreach (var socket in sockets)
                socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/"), default).Wait(3000);
            var ends = sockets.Select(s => s.ReceiveAsync(new byte[10], default).ContinueWith(t => { _ = t.Exception; })).ToArray();
            Thread.Sleep(500);
            Assert.Equal(32, ends.Count(t => !t.IsCompleted));
            Assert.True(Task.WaitAll(ends, 8000));
        }
        finally
        {
            WebTunnel.IdleTime = TimeSpan.FromSeconds(60);
        }
    }

    private sealed class FakePeer
    {
        public readonly NetManager Net;
        public readonly Queue<byte[]> Received = new();
        public NetPeer? Server;
        public bool Connected;
        public bool Disconnected;
        public string RejectReason = string.Empty;
        public RelayRejectCode RejectCode;
        public string[] RejectArgs = Array.Empty<string>();
        public List<RelayMod> Mods = new();
        public ColonyModsFrame? ColonyMods;
        public bool AutoReply = true;
        public bool UploadTested;
        public ulong SessionId;
        public int Players, MaxPlayers;
        public byte[] SessionKey = new byte[32];
        public byte[] LoginFrame = Array.Empty<byte>();

        public FakePeer()
        {
            var listener = new EventBasedNetListener();
            listener.PeerConnectedEvent += _ => Connected = true;
            listener.PeerDisconnectedEvent += (_, info) =>
            {
                Disconnected = true;
                var data = info.AdditionalData;
                if (data != null && data.TryGetString(out var key) && key == RelayProtocol.RejectKey
                    && data.TryGetInt(out int code) && data.TryGetString(out RejectReason))
                {
                    RejectCode = (RelayRejectCode)code;
                    if (data.TryGetStringArray(out string[] args))
                        RejectArgs = args;
                }
            };
            listener.NetworkReceiveEvent += (_, reader, _, _) =>
            {
                byte[] data = reader.GetRemainingBytes();
                if (RelayProtocol.IsFrame(data) && RelayProtocol.TypeOf(data) == RelayFrameType.ServerInfo)
                {
                    Assert.True(RelayProtocol.TryReadServerInfo(data, out SessionId, out Players, out MaxPlayers));
                    return;
                }
                if (RelayProtocol.IsFrame(data) && RelayProtocol.TypeOf(data) == RelayFrameType.ColonyMods)
                {
                    Assert.True(ColonyModsFrame.TryParse(data, out ColonyMods));
                    if (AutoReply)
                        Send(ModsReplyFrame.Build(Mods));
                    return;
                }
                if (RelayProtocol.IsFrame(data) && RelayProtocol.TypeOf(data) == RelayFrameType.UploadTest)
                {
                    UploadTested = true;
                    return;
                }
                Received.Enqueue(data);
            };
            Net = new NetManager(listener) { AutoRecycle = true, ChannelsCount = RelayProtocol.ChannelCount };
            Net.Start();
        }

        public void Send(byte[] data, DeliveryMethod method = DeliveryMethod.ReliableOrdered, byte channel = 0)
        {
            Server!.Send(data, channel, method);
        }

        public bool Has(RelayFrameType type) => Received.Any(d => RelayProtocol.IsFrame(d) && RelayProtocol.TypeOf(d) == type);

        public byte[] WaitFrame(RelayEndToEndTests test, RelayFrameType type)
        {
            byte[]? found = null;
            test.Pump(() =>
            {
                while (Received.Count > 0)
                {
                    var data = Received.Dequeue();
                    if (RelayProtocol.IsFrame(data) && RelayProtocol.TypeOf(data) == type)
                    {
                        found = data;
                        return true;
                    }
                }
                return false;
            });
            return found!;
        }
    }
}

namespace ONI_Together.DebugTools
{
    internal static class DebugConsole
    {
        public static void LogWarning(string text) => Console.WriteLine(text);
    }
}
