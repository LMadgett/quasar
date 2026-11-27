using System;
using System.Collections.Generic;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Bridges GravitySimulation (SI double-precision) with the Godot 3D scene.
/// </summary>
public partial class SimulationManager : Node3D
{
    public double MetersToScene { get; } = 1.0 / PhysicalConstants.AU;

    public GravitySimulation Simulation { get; } = new();
    public AccretionDisk Disk { get; } = new();
    public SystemPresets.PresetKind CurrentPreset { get; private set; } = SystemPresets.PresetKind.BlackHoleAccretion;

    public bool IsPaused { get; set; }
    public double SecondsPerSecond { get; set; } = 2400.0;
    public bool ExaggeratedRadius { get; set; } = true;
    public bool TrailsEnabled { get; private set; } = true;
    public bool RelativisticJetsEnabled { get; set; } = true;
    public int SelectedBodyId { get; private set; }

    public OrbitCamera Camera { get; private set; } = null!;

    private readonly Dictionary<int, BodyVisual> _visuals = new();
    private Node3D _bodiesRoot = null!;
    private AccretionDiskVisual _diskVisual = null!;
    private JetVolumeVisual _jetVisual = null!;
    private SmoothedDiskVisual _smoothDisk = null!;

    public enum DiskRenderMode { Smooth, Particles, Both }
    public DiskRenderMode RenderMode { get; set; } = DiskRenderMode.Smooth;
    public JetVolumeVisual Jet => _jetVisual;

    public event Action<int>? SelectedBodyChanged;
    public event Action? PresetLoaded;

    /// <summary>Interactive star-spawn tool (position click, drag-to-aim velocity arrow).</summary>
    public StarSpawner Spawner { get; } = new() { Name = "StarSpawner" };

    public override void _Ready()
    {
        _bodiesRoot = new Node3D { Name = "Bodies" };
        AddChild(_bodiesRoot);

        _diskVisual = new AccretionDiskVisual { Name = "AccretionDiskVisual" };
        AddChild(_diskVisual);

        _smoothDisk = new SmoothedDiskVisual { Name = "SmoothedDisk" };
        AddChild(_smoothDisk);

        _jetVisual = new JetVolumeVisual { Name = "JetVolume" };
        AddChild(_jetVisual);

        Camera = GetNode<OrbitCamera>("OrbitCamera");
        Camera.LeftClicked += OnLeftClick;

        Simulation.BodyAdded += OnBodyAdded;
        Simulation.BodyRemoved += OnBodyRemoved;
        Simulation.BodiesReset += OnBodiesReset;

        BuildReferenceGrid();
        AddChild(Spawner);
        Spawner.Initialize(this);
        LoadPreset(CurrentPreset);
    }

    public override void _Process(double delta)
    {
        if (!IsPaused)
        {
            double simDt = delta * SecondsPerSecond;
            double maxSubstep = Disk.Capacity > 0 ? 120.0 : 3600.0;
            Simulation.Advance(simDt, maxSubstepSeconds: maxSubstep, maxSubsteps: 300);
            if (Disk.Capacity > 0)
            {
                Disk.Advance(Simulation.Bodies, simDt, maxSubstepSeconds: 4.0, maxSubsteps: 24);
            }
        }

        IReadOnlyList<CelestialBody> bodies = Simulation.Bodies;
        for (int i = 0; i < bodies.Count; i++)
        {
            CelestialBody body = bodies[i];
            if (_visuals.TryGetValue(body.Id, out BodyVisual? visual))
            {
                visual.SyncFromBody(body, MetersToScene, ExaggeratedRadius, recordTrail: !IsPaused);
            }
        }

        Vector3 bhPos = Vector3.Zero;
        bool hasBh = false;
        for (int i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].IsBlackHole)
            {
                bhPos = bodies[i].Position.ToGodotVector3(MetersToScene);
                hasBh = true;
                break;
            }
        }
        SyncDiskVisuals(bhPos);
        _jetVisual.Sync(bhPos, Disk.EddingtonRatio, Disk.BlackHoleSpin, hasBh, RelativisticJetsEnabled, IsPaused);

        Vector3 followPos = Vector3.Zero;
        if (Camera.FollowBodyId != 0 && TryGetBody(Camera.FollowBodyId, out CelestialBody? followBody))
        {
            followPos = followBody!.Position.ToGodotVector3(MetersToScene);
        }
        Camera.UpdateTargetPosition(followPos, delta);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Space)
        {
            IsPaused = !IsPaused;
            GetViewport().SetInputAsHandled();
        }
    }

    private Vector3 FindBlackHolePosition()
    {
        for (int i = 0; i < Simulation.Bodies.Count; i++)
        {
            if (Simulation.Bodies[i].IsBlackHole)
            {
                return Simulation.Bodies[i].Position.ToGodotVector3(MetersToScene);
            }
        }
        return Vector3.Zero;
    }

    private void SyncDiskVisuals(Vector3 centre)
    {
        bool particles = RenderMode != DiskRenderMode.Smooth;
        _diskVisual.Visible = particles;
        if (particles)
        {
            _diskVisual.SyncFromDisk(Disk, MetersToScene, Camera.GlobalPosition);
        }
        _smoothDisk.SyncFromDisk(Disk, MetersToScene, centre, RenderMode != DiskRenderMode.Particles);
    }

    public void LoadPreset(SystemPresets.PresetKind preset)
    {
        CurrentPreset = preset;
        Spawner.Cancel();
        Spawner.ResetNumbering();
        SecondsPerSecond = SystemPresets.GetRecommendedSecondsPerSecond(preset);
        SystemPresets.Load(Simulation, Disk, preset);
        _jetVisual.Restart();
        SyncDiskVisuals(FindBlackHolePosition());

        if (Simulation.Bodies.Count > 0)
        {
            SelectBody(Simulation.Bodies[0].Id);
            float camDist = preset switch
            {
                SystemPresets.PresetKind.BlackHoleAccretion => 4.8f,
                SystemPresets.PresetKind.InnerSolarSystem => 7.5f,
                _ => 8.5f
            };
            Camera.ResetView(camDist);
        }
        else
        {
            SelectBody(0);
            Camera.ResetView();
        }

        PresetLoaded?.Invoke();
    }

    public void DropPlungingStar()
    {
        if (Simulation.Bodies.Count == 0)
        {
            return;
        }

        CelestialBody primary = Simulation.Bodies[0];
        double r = 2.2 * PhysicalConstants.AU;
        double vCirc = PhysicalConstants.CircularOrbitSpeed(primary.Mass, r);
        var rng = new Random();
        double angle = rng.NextDouble() * Math.Tau;
        double cosA = Math.Cos(angle);
        double sinA = Math.Sin(angle);

        Vector3D pos = primary.Position + new Vector3D(r * cosA, 0.25 * PhysicalConstants.AU, r * sinA);
        Vector3D vel = primary.Velocity + new Vector3D(-vCirc * sinA * 0.55, -vCirc * 0.08, vCirc * cosA * 0.55);

        Simulation.AddBody(
            "Plunging Star (2 M_sun)",
            2.0 * PhysicalConstants.SolarMass,
            1.6 * PhysicalConstants.SolarRadius,
            pos,
            vel,
            new Color(0.85f, 0.92f, 1.0f),
            isEmissive: true);
    }

    /// <summary>
    /// The body that spawn positions and velocities are measured relative to (the most massive body).
    /// </summary>
    public CelestialBody? GetPrimaryBody()
    {
        CelestialBody? best = null;
        foreach (CelestialBody body in Simulation.Bodies)
        {
            if (best == null || body.Mass > best.Mass)
            {
                best = body;
            }
        }
        return best;
    }

    public void SetTrailsEnabled(bool enabled)
    {
        TrailsEnabled = enabled;
        foreach (BodyVisual visual in _visuals.Values)
        {
            visual.SetTrailsEnabled(enabled);
        }
    }

    public void SelectBody(int bodyId)
    {
        SelectedBodyId = bodyId;
        SelectedBodyChanged?.Invoke(bodyId);
    }

    public void FocusSelectedBody()
    {
        Camera.SetFollowBody(SelectedBodyId);
    }

    public void FocusOrigin()
    {
        Camera.SetFollowBody(0);
    }

    public bool TryGetBody(int bodyId, out CelestialBody? body)
    {
        IReadOnlyList<CelestialBody> bodies = Simulation.Bodies;
        for (int i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Id == bodyId)
            {
                body = bodies[i];
                return true;
            }
        }
        body = null;
        return false;
    }

    private void OnLeftClick(Vector2 screenPos)
    {
        if (Spawner.IsActive)
        {
            Spawner.HandleLeftPress(screenPos);
            return;
        }

        int bestId = 0;
        float bestDistSq = 28.0f * 28.0f;

        IReadOnlyList<CelestialBody> bodies = Simulation.Bodies;
        for (int i = 0; i < bodies.Count; i++)
        {
            CelestialBody body = bodies[i];
            Vector3 worldPos = body.Position.ToGodotVector3(MetersToScene);
            if (Camera.IsPositionBehind(worldPos))
            {
                continue;
            }

            Vector2 projected = Camera.UnprojectPosition(worldPos);
            float distSq = projected.DistanceSquaredTo(screenPos);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestId = body.Id;
            }
        }

        if (bestId != 0)
        {
            SelectBody(bestId);
        }
    }

    private void OnBodyAdded(CelestialBody body)
    {
        var visual = new BodyVisual();
        _bodiesRoot.AddChild(visual);
        visual.Initialize(body, MetersToScene, ExaggeratedRadius, TrailsEnabled);
        _visuals[body.Id] = visual;
    }

    private void OnBodyRemoved(int bodyId)
    {
        if (_visuals.TryGetValue(bodyId, out BodyVisual? visual))
        {
            _visuals.Remove(bodyId);
            visual.QueueFree();
        }

        if (SelectedBodyId == bodyId)
        {
            SelectBody(Simulation.Bodies.Count > 0 ? Simulation.Bodies[0].Id : 0);
        }

        if (Camera.FollowBodyId == bodyId)
        {
            Camera.SetFollowBody(0);
        }
    }

    private void OnBodiesReset()
    {
        foreach (BodyVisual visual in _visuals.Values)
        {
            visual.QueueFree();
        }
        _visuals.Clear();

        foreach (CelestialBody body in Simulation.Bodies)
        {
            OnBodyAdded(body);
        }
    }

    private void BuildReferenceGrid()
    {
        var mesh = new ImmediateMesh();
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };

        var gridNode = new MeshInstance3D
        {
            Name = "EclipticGrid",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(gridNode);

        Color ringColor = new(0.35f, 0.45f, 0.65f, 0.22f);
        float[] radiiAu = { 0.5f, 1.0f, 2.0f, 4.0f, 6.0f, 8.0f };
        const int segments = 96;

        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (float r in radiiAu)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.Tau / segments;
                float a1 = (i + 1) * Mathf.Tau / segments;
                mesh.SurfaceSetColor(ringColor);
                mesh.SurfaceAddVertex(new Vector3(Mathf.Cos(a0) * r, 0f, Mathf.Sin(a0) * r));
                mesh.SurfaceSetColor(ringColor);
                mesh.SurfaceAddVertex(new Vector3(Mathf.Cos(a1) * r, 0f, Mathf.Sin(a1) * r));
            }
        }

        Color spokeColor = new(0.35f, 0.45f, 0.65f, 0.12f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8.0f;
            mesh.SurfaceSetColor(spokeColor);
            mesh.SurfaceAddVertex(Vector3.Zero);
            mesh.SurfaceSetColor(spokeColor);
            mesh.SurfaceAddVertex(new Vector3(Mathf.Cos(a) * 8.0f, 0f, Mathf.Sin(a) * 8.0f));
        }
        mesh.SurfaceEnd();
    }
}
