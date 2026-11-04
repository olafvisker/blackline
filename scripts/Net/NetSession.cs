using System;
using System.Collections.Generic;
using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Level;
using Blackline.Settings;
using Godot;

namespace Blackline.Net;

/// <summary>
/// Direct-IP multiplayer over ENet. Every player simulates their own drone or bird locally (so their
/// controls never lag) and broadcasts its pose ~30 times a second; everyone else shows it as a
/// smoothed puppet with a name tag. The host decides the map and seed: joining (or the host
/// starting another flight) loads it for everybody. Lives at /root/Net so RPC paths match on all peers.
/// </summary>
public partial class NetSession : Node
{
    public const int DefaultPort = 24680;
    private const int MaxPlayers = 8;
    private const double SendInterval = 1.0 / 30.0;
    private const double StaleSeconds = 1.5;

    public static NetSession Instance { get; private set; }
    /// <summary>Last connection message (for the menu and HUD), e.g. "Host left".</summary>
    public static string Status { get; private set; } = "";
    public static event Action Changed;

    public bool IsHost { get; private set; }
    public bool Connected { get; private set; }
    public string LocalName { get; private set; } = "Pilot";

    /// <summary>How far in the past other players are drawn, so there is always a newer snapshot to blend towards.</summary>
    private const double InterpolationDelay = 0.1;

    private struct Snapshot
    {
        public double Time; // sender clock (s)
        public Vector3 Position, Velocity;
        public Quaternion Rotation;
    }

    private sealed class Remote
    {
        public string Name = "Pilot";
        public int Kind = -1;
        public float Flap, Fold, Phase;
        public double Received = -100.0;
        /// <summary>Local clock minus sender clock, tracked as the smallest seen (least network delay).</summary>
        public double ClockOffset = double.MaxValue;
        public readonly List<Snapshot> Snapshots = new();
        public Node3D Puppet;
        public Label3D Tag;
        public int PuppetKind = -1;
    }

    private readonly Dictionary<long, Remote> _remotes = new();
    private double _sendTimer;

    /// <summary>Names of everyone in the session, you first.</summary>
    public IEnumerable<string> PlayerNames()
    {
        yield return LocalName + (IsHost ? " (host)" : "");
        foreach ((long id, Remote remote) in _remotes)
            yield return id == 1 ? remote.Name + " (host)" : remote.Name;
    }

    public int PlayerCount => _remotes.Count + 1;

    /// <summary>Spawn position index so players do not start inside each other (host = 0).</summary>
    public int SpawnSlot => IsHost || !Connected ? 0 : 1 + (int)(Multiplayer.GetUniqueId() % 7);

    /// <summary>Positions of the other players' craft (birds flee them like drones).</summary>
    public IEnumerable<Vector3> RemotePositions()
    {
        foreach (Remote remote in _remotes.Values)
            if (remote.Puppet != null && IsInstanceValid(remote.Puppet))
                yield return remote.Puppet.GlobalPosition;
    }

    // ---------------------------------------------------------------- starting and stopping

    public static Error Host(string name, int port)
    {
        NetSession session = Create(name);
        var peer = new ENetMultiplayerPeer();
        Error error = peer.CreateServer(port, MaxPlayers);
        if (error != Error.Ok)
        {
            Leave($"Could not host on port {port} ({error})");
            return error;
        }
        session.Multiplayer.MultiplayerPeer = peer;
        session.IsHost = true;
        session.Connected = true;
        SetStatus($"Hosting on port {port}");
        return Error.Ok;
    }

    /// <param name="address">IP or host name, optionally with :port.</param>
    public static Error Join(string name, string address)
    {
        string host = address.Trim();
        int port = DefaultPort;
        int colon = host.LastIndexOf(':');
        if (colon > 0 && int.TryParse(host[(colon + 1)..], out int parsed))
        {
            port = parsed;
            host = host[..colon];
        }
        if (host == "")
            host = "127.0.0.1";

        NetSession session = Create(name);
        var peer = new ENetMultiplayerPeer();
        Error error = peer.CreateClient(host, port);
        if (error != Error.Ok)
        {
            Leave($"Could not connect to {host}:{port} ({error})");
            return error;
        }
        session.Multiplayer.MultiplayerPeer = peer;
        SetStatus($"Connecting to {host}:{port}...");
        return Error.Ok;
    }

    public static void Leave(string status = "")
    {
        if (Instance != null)
        {
            NetSession session = Instance;
            Instance = null;
            session.ClearRemotes();
            session.Multiplayer.MultiplayerPeer?.Close();
            session.Multiplayer.MultiplayerPeer = null;
            session.QueueFree();
        }
        SetStatus(status);
    }

    private static NetSession Create(string name)
    {
        Leave();
        var tree = (SceneTree)Engine.GetMainLoop();
        Instance = new NetSession { Name = "Net", LocalName = Sanitise(name), ProcessMode = ProcessModeEnum.Always };
        tree.Root.AddChild(Instance);
        return Instance;
    }

    private static string Sanitise(string name)
    {
        name = name.Trim();
        if (name.Length > 16)
            name = name[..16];
        return name == "" ? "Pilot" : name;
    }

    private static void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    public override void _Ready()
    {
        Multiplayer.PeerConnected += OnPeerConnected;
        Multiplayer.PeerDisconnected += OnPeerDisconnected;
        Multiplayer.ConnectedToServer += () =>
        {
            Connected = true;
            SetStatus("Connected - waiting for the host's map");
        };
        // Deferred: the peer must not be torn down inside its own signal.
        Multiplayer.ConnectionFailed += () => Callable.From(() => Leave("Could not connect")).CallDeferred();
        Multiplayer.ServerDisconnected += () => Callable.From(() => Leave("The host left")).CallDeferred();
    }

    private void OnPeerConnected(long id)
    {
        _remotes[id] = new Remote();
        RpcId(id, MethodName.Hello, LocalName);
        if (IsHost)
            RpcId(id, MethodName.Welcome, UserSettings.MapIndex, UserSettings.MapSeed);
        Changed?.Invoke();
    }

    private void OnPeerDisconnected(long id)
    {
        if (_remotes.Remove(id, out Remote remote))
            FreePuppet(remote);
        Changed?.Invoke();
    }

    /// <summary>Called when a level has loaded here; the host pulls everyone onto its map.</summary>
    public void LevelStarted()
    {
        if (IsHost)
            Rpc(MethodName.Welcome, UserSettings.MapIndex, UserSettings.MapSeed);
    }

    // ---------------------------------------------------------------- RPCs

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Hello(string name)
    {
        long id = Multiplayer.GetRemoteSenderId();
        if (!_remotes.TryGetValue(id, out Remote remote))
            _remotes[id] = remote = new Remote();
        remote.Name = Sanitise(name);
        if (remote.Tag != null && IsInstanceValid(remote.Tag))
            remote.Tag.Text = remote.Name;
        Changed?.Invoke();
    }

    /// <summary>From the host: the map and seed everyone flies.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Welcome(int mapIndex, int seed)
    {
        mapIndex = Mathf.Clamp(mapIndex, 0, GameCatalog.Maps.Length - 1);
        bool sameMap = DroneSelector.Active != null && UserSettings.MapIndex == mapIndex
            && (UserSettings.MapSeed == seed || !GameCatalog.Maps[mapIndex].Seeded);
        UserSettings.MapIndex = mapIndex;
        UserSettings.MapSeed = seed;
        SetStatus($"In {GameCatalog.Maps[mapIndex].Name}");
        if (sameMap)
            return;
        GetTree().Paused = false;
        GetTree().ChangeSceneToFile(GameCatalog.Maps[mapIndex].ScenePath);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 1)]
    private void State(double time, int kind, Vector3 position, Quaternion rotation, Vector3 velocity, float flap, float fold, float phase)
    {
        if (!_remotes.TryGetValue(Multiplayer.GetRemoteSenderId(), out Remote remote))
            return;
        double now = Now();
        remote.Kind = kind;
        remote.Flap = flap;
        remote.Fold = fold;
        remote.Received = now;
        // Clock offset: the smallest (local - sender) seen is the one with the least network delay.
        // It creeps up slowly so clock drift and route changes are followed.
        remote.ClockOffset = Math.Min(remote.ClockOffset + 0.002, now - time);

        List<Snapshot> list = remote.Snapshots;
        if (list.Count > 0 && time <= list[^1].Time)
            return; // out of order
        list.Add(new Snapshot { Time = time, Position = position, Velocity = velocity, Rotation = rotation.Normalized() });
        if (list.Count > 32)
            list.RemoveAt(0);
    }

    private static double Now() => Time.GetTicksUsec() / 1_000_000.0;

    // ---------------------------------------------------------------- per frame

    public override void _Process(double delta)
    {
        if (!Connected)
            return;
        DroneSelector level = DroneSelector.Active;
        SendOwnState(level, delta);
        UpdatePuppets(level, (float)delta);
    }

    private void SendOwnState(DroneSelector level, double delta)
    {
        _sendTimer -= delta;
        if (_sendTimer > 0.0 || level?.Current is not { } craft || !IsInstanceValid(craft) || _remotes.Count == 0)
            return;
        _sendTimer = SendInterval;

        Vector3 velocity = Vector3.Zero;
        float flap = 0f, fold = 0f, phase = 0f;
        if (craft is DroneBody drone)
        {
            velocity = drone.LinearVelocity;
            foreach (Motor motor in drone.Motors)
                flap += motor.Output / drone.Motors.Length;
        }
        else if (craft is BirdBody bird)
        {
            velocity = bird.Velocity;
            flap = bird.WingFlap;
            fold = bird.Fold;
            phase = bird.FlapPhase;
        }
        Rpc(MethodName.State, Now(), level.Index, craft.GlobalPosition, craft.GlobalBasis.GetRotationQuaternion(), velocity, flap, fold, phase);
    }

    private void UpdatePuppets(DroneSelector level, float dt)
    {
        double now = Now();
        Node world = level?.GetParent();
        foreach (Remote remote in _remotes.Values)
        {
            if (world == null || now - remote.Received > StaleSeconds || remote.Kind < 0 || remote.Snapshots.Count == 0)
            {
                FreePuppet(remote);
                continue;
            }
            Sample(remote, now - remote.ClockOffset - InterpolationDelay, out Vector3 position, out Quaternion rotation);
            if (remote.Puppet == null || !IsInstanceValid(remote.Puppet) || remote.PuppetKind != remote.Kind)
                SpawnPuppet(remote, world, position, rotation);

            Node3D puppet = remote.Puppet;
            puppet.GlobalTransform = new Transform3D(new Basis(rotation), position);
            remote.Phase += Mathf.Tau * (2.2f + 3.3f * remote.Flap) * dt;
            Puppet.Animate(puppet, remote.Flap, remote.Fold, remote.Phase, dt);
            float lift = puppet is BirdBody ? 0.6f : 0.35f;
            remote.Tag.GlobalPosition = position + Vector3.Up * lift;
        }
    }

    /// <summary>
    /// Pose at sender time <paramref name="t"/>: cubic Hermite between the two snapshots around it
    /// (positions and velocities, so curves stay curves), or a short extrapolation past the newest one.
    /// </summary>
    private static void Sample(Remote remote, double t, out Vector3 position, out Quaternion rotation)
    {
        List<Snapshot> list = remote.Snapshots;
        // Drop snapshots that are entirely in the past (keep one before t).
        while (list.Count > 2 && list[1].Time <= t)
            list.RemoveAt(0);

        Snapshot a = list[0];
        if (list.Count == 1 || t <= a.Time)
        {
            // Only one snapshot (extrapolate a little), or t before the oldest (hold it).
            float ahead = (float)Math.Clamp(t - a.Time, 0.0, 0.25);
            position = a.Position + a.Velocity * ahead;
            rotation = a.Rotation;
            return;
        }
        Snapshot b = list[1];
        if (t >= b.Time)
        {
            float ahead = (float)Math.Min(t - b.Time, 0.25);
            position = b.Position + b.Velocity * ahead;
            rotation = b.Rotation;
            return;
        }
        float span = (float)(b.Time - a.Time);
        float s = (float)((t - a.Time) / span);
        float s2 = s * s, s3 = s2 * s;
        position = a.Position * (2f * s3 - 3f * s2 + 1f) + a.Velocity * (span * (s3 - 2f * s2 + s))
            + b.Position * (-2f * s3 + 3f * s2) + b.Velocity * (span * (s3 - s2));
        rotation = a.Rotation.Slerp(b.Rotation, s);
    }

    private void SpawnPuppet(Remote remote, Node world, Vector3 position, Quaternion rotation)
    {
        FreePuppet(remote);
        remote.Puppet = Puppet.Spawn(remote.Kind, world, keepSound: true);
        remote.Puppet.GlobalTransform = new Transform3D(new Basis(rotation), position);
        remote.PuppetKind = remote.Kind;
        remote.Tag = new Label3D
        {
            Text = remote.Name,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FixedSize = true,
            PixelSize = 0.0006f,
            FontSize = 36,
            OutlineSize = 10,
            NoDepthTest = true,
            Modulate = new Color(1f, 1f, 1f, 0.95f),
        };
        world.AddChild(remote.Tag);
    }

    private static void FreePuppet(Remote remote)
    {
        if (remote.Puppet != null && IsInstanceValid(remote.Puppet))
            remote.Puppet.QueueFree();
        if (remote.Tag != null && IsInstanceValid(remote.Tag))
            remote.Tag.QueueFree();
        remote.Puppet = null;
        remote.Tag = null;
        remote.PuppetKind = -1;
    }

    private void ClearRemotes()
    {
        foreach (Remote remote in _remotes.Values)
            FreePuppet(remote);
        _remotes.Clear();
    }
}
