using System;
using System.Collections.Generic;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Interactive "spawn a star" tool. Flow: click a point in the disk plane, then press-and-drag in the scene to
/// aim a velocity arrow (the arrow tip follows the cursor), then confirm. While aiming it draws the arrow, rings
/// marking circular and escape speed, and a predicted orbit (two-body, ignoring other bodies).
/// All positions/velocities are stored relative to the most massive body.
/// </summary>
public partial class StarSpawner : Node3D
{
    public enum SpawnPhase { Off, PlacePosition, Aim }

    public enum VelocityPreset { Prograde, Retrograde, AtRest }

    /// <summary>Two-body orbit of the star about the primary for the current position/velocity/mass.</summary>
    public sealed class OrbitInfo
    {
        public double Radius;
        public double Speed;
        public double CircularSpeed;
        public double EscapeSpeed;
        public bool Bound;
        public bool Plunges;
        public double Eccentricity;
        public double PeriapsisMeters;
        public double ApoapsisMeters;
        public double PeriodSeconds;
    }

    private const float ReferenceLengthFraction = 0.13f;   // length of the "circular speed" arrow, as a fraction of camera distance
    private const double MaxSpeedInCircular = 4.0;         // arrow can be dragged out to this many circular speeds
    private const int MaxPredictionSteps = 2400;

    private SimulationManager _sim = null!;

    private MeshInstance3D _marker = null!;
    private MeshInstance3D _handle = null!;
    private MeshInstance3D _arrow = null!;
    private MeshInstance3D _rings = null!;
    private MeshInstance3D _prediction = null!;
    private ImmediateMesh _arrowMesh = null!;
    private ImmediateMesh _ringMesh = null!;
    private ImmediateMesh _predictionMesh = null!;
    private StandardMaterial3D _markerMat = null!;

    private double _speed;
    private double _dirX = 1.0;
    private double _dirZ;
    private double _tiltDeg;
    private double _massSolar = 1.0;

    private bool _dragging;
    private bool _dragMoved;
    private Vector2 _dragStart;
    private bool _dirty = true;
    private int _spawnedCount;

    private Vector3 _overlayCirc;
    private Vector3 _overlayEsc;
    private Vector3 _overlayTip;
    private bool _overlayValid;

    public SpawnPhase Phase { get; private set; } = SpawnPhase.Off;
    public bool IsActive => Phase != SpawnPhase.Off;

    /// <summary>Spawn position, metres, relative to the primary body.</summary>
    public Vector3D OffsetMeters { get; private set; }

    /// <summary>Spawn velocity, m/s, relative to the primary body.</summary>
    public Vector3D VelocityMetersPerSec { get; private set; }

    /// <summary>Latest orbit summary (null until a position has been placed).</summary>
    public OrbitInfo? Info { get; private set; }

    public double MassSolar
    {
        get => _massSolar;
        set
        {
            _massSolar = Math.Clamp(value, 0.05, 150.0);
            _dirty = true;
        }
    }

    /// <summary>Elevation of the velocity vector out of the disk plane, in degrees (keeps the speed).</summary>
    public double TiltDegrees
    {
        get => _tiltDeg;
        set
        {
            _tiltDeg = Math.Clamp(value, -89.0, 89.0);
            ApplyVelocity();
        }
    }

    /// <summary>Main-sequence radius (solar radii) for a given mass (solar masses).</summary>
    public static double StarRadiusSolar(double massSolar) =>
        massSolar < 1.0 ? Math.Pow(massSolar, 0.8) : Math.Pow(massSolar, 0.57);

    /// <summary>Approximate main-sequence colour: M dwarfs orange-red, Sun yellow-white, O/B stars blue-white.</summary>
    public static Color StarColor(double massSolar)
    {
        float t = (float)Math.Clamp((Math.Log10(massSolar) + 1.0) / 2.5, 0.0, 1.0); // 0.1 -> 0, ~30 -> 1
        Color red = new(1.0f, 0.55f, 0.32f);
        Color sun = new(1.0f, 0.93f, 0.78f);
        Color blue = new(0.68f, 0.8f, 1.0f);
        return t < 0.4f ? red.Lerp(sun, t / 0.4f) : sun.Lerp(blue, (t - 0.4f) / 0.6f);
    }

    public void Initialize(SimulationManager sim)
    {
        _sim = sim;

        _markerMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.55f, 1.0f, 0.7f, 0.95f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = true
        };

        _marker = new MeshInstance3D
        {
            Name = "SpawnMarker",
            Mesh = new TorusMesh { InnerRadius = 0.78f, OuterRadius = 1.0f, Rings = 32, RingSegments = 6 },
            MaterialOverride = _markerMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false
        };
        AddChild(_marker);

        _handle = new MeshInstance3D
        {
            Name = "SpawnArrowHandle",
            Mesh = new SphereMesh { Radius = 1.0f, Height = 2.0f, RadialSegments = 16, Rings = 8 },
            MaterialOverride = _markerMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false
        };
        AddChild(_handle);

        _arrowMesh = new ImmediateMesh();
        _arrow = MakeOverlay("SpawnVelocityArrow", _arrowMesh);
        _ringMesh = new ImmediateMesh();
        _rings = MakeOverlay("SpawnSpeedRings", _ringMesh);
        _predictionMesh = new ImmediateMesh();
        _prediction = MakeOverlay("SpawnPredictedOrbit", _predictionMesh);
    }

    private MeshInstance3D MakeOverlay(string name, ImmediateMesh mesh)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
        var instance = new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false
        };
        AddChild(instance);
        return instance;
    }

    // ------------------------------------------------------------------ public control API

    /// <summary>Start (or restart) placing a star: the next left-click in the scene chooses its position.</summary>
    public void Begin()
    {
        Phase = SpawnPhase.PlacePosition;
        _dragging = false;
        Info = null;
    }

    public void Cancel()
    {
        Phase = SpawnPhase.Off;
        _dragging = false;
        Info = null;
    }

    public void ResetNumbering() => _spawnedCount = 0;

    /// <summary>Sets the velocity to a circular orbit (either direction) or to zero, keeping the current tilt.</summary>
    public void ApplyPreset(VelocityPreset preset)
    {
        if (Phase != SpawnPhase.Aim)
        {
            return;
        }

        CelestialBody? primary = _sim.GetPrimaryBody();
        if (primary == null)
        {
            return;
        }

        double vCirc = CircularSpeed(primary);
        double rXz = Math.Sqrt(OffsetMeters.X * OffsetMeters.X + OffsetMeters.Z * OffsetMeters.Z);
        double tx = rXz > 0.0 ? -OffsetMeters.Z / rXz : 1.0;
        double tz = rXz > 0.0 ? OffsetMeters.X / rXz : 0.0;

        switch (preset)
        {
            case VelocityPreset.Prograde:
                _dirX = tx;
                _dirZ = tz;
                _speed = vCirc;
                break;
            case VelocityPreset.Retrograde:
                _dirX = -tx;
                _dirZ = -tz;
                _speed = vCirc;
                break;
            default:
                _speed = 0.0;
                break;
        }
        ApplyVelocity();
    }

    /// <summary>Adds the star to the simulation and ends the spawn flow.</summary>
    public CelestialBody? Confirm()
    {
        CelestialBody? primary = _sim.GetPrimaryBody();
        if (Phase != SpawnPhase.Aim || primary == null)
        {
            return null;
        }

        _spawnedCount++;
        CelestialBody star = _sim.Simulation.AddBody(
            $"Star {_spawnedCount} ({_massSolar:G3} M_sun)",
            _massSolar * PhysicalConstants.SolarMass,
            StarRadiusSolar(_massSolar) * PhysicalConstants.SolarRadius,
            primary.Position + OffsetMeters,
            primary.Velocity + VelocityMetersPerSec,
            StarColor(_massSolar),
            isEmissive: true);

        _sim.SelectBody(star.Id);
        Cancel();
        return star;
    }

    /// <summary>Screen-overlay anchor points (scene space) for the HUD's text labels.</summary>
    public bool TryGetOverlay(out Vector3 circularRingPoint, out Vector3 escapeRingPoint, out Vector3 tip)
    {
        circularRingPoint = _overlayCirc;
        escapeRingPoint = _overlayEsc;
        tip = _overlayTip;
        return _overlayValid;
    }

    // ------------------------------------------------------------------ input

    /// <summary>Called by the manager for a left-button press in the scene while the tool is active.</summary>
    public void HandleLeftPress(Vector2 screenPos)
    {
        CelestialBody? primary = _sim.GetPrimaryBody();
        if (primary == null)
        {
            return;
        }

        if (Phase == SpawnPhase.PlacePosition)
        {
            Vector3 primaryScene = primary.Position.ToGodotVector3(_sim.MetersToScene);
            if (!TryRayToPlane(screenPos, primaryScene.Y, out Vector3 hit))
            {
                return;
            }

            double toMeters = 1.0 / _sim.MetersToScene;
            Vector3D offset = new((hit.X - primaryScene.X) * toMeters, 0.0, (hit.Z - primaryScene.Z) * toMeters);
            if (offset.Length < primary.Radius * 1.5)
            {
                return; // Too close to the centre to be meaningful.
            }

            OffsetMeters = offset;
            Phase = SpawnPhase.Aim;
            _dirty = true;
            ApplyPreset(VelocityPreset.Prograde);

            // Keep pressing and drag straight away to aim; a plain click leaves the circular default.
            _dragging = true;
            _dragMoved = false;
            _dragStart = screenPos;
        }
        else if (Phase == SpawnPhase.Aim)
        {
            _dragging = true;
            _dragMoved = true;
            _dragStart = screenPos;
            AimTowards(screenPos, Input.IsKeyPressed(Key.Shift));
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Phase == SpawnPhase.Off)
        {
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.Keycode == Key.Escape)
            {
                Cancel();
                GetViewport().SetInputAsHandled();
            }
            else if ((key.Keycode == Key.Enter || key.Keycode == Key.KpEnter) && Phase == SpawnPhase.Aim)
            {
                Confirm();
                GetViewport().SetInputAsHandled();
            }
        }
        else if (@event is InputEventMouseMotion mm && _dragging)
        {
            if ((mm.ButtonMask & MouseButtonMask.Left) == 0)
            {
                _dragging = false; // Button was released over the HUD or outside the window.
                return;
            }

            if (!_dragMoved && mm.Position.DistanceTo(_dragStart) < 6.0f)
            {
                return;
            }
            _dragMoved = true;
            AimTowards(mm.Position, mm.ShiftPressed);
        }
        else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
        {
            _dragging = false;
        }
    }

    // ------------------------------------------------------------------ aiming maths

    private double Mu(CelestialBody primary) =>
        PhysicalConstants.G * (primary.Mass + _massSolar * PhysicalConstants.SolarMass);

    private double CircularSpeed(CelestialBody primary)
    {
        double r = OffsetMeters.Length;
        return r > 0.0 ? Math.Sqrt(Mu(primary) / r) : 0.0;
    }

    private float ReferenceLength(float cameraDistance) => Mathf.Max(0.005f, ReferenceLengthFraction * cameraDistance);

    private bool TryRayToPlane(Vector2 screenPos, float planeY, out Vector3 hit)
    {
        hit = Vector3.Zero;
        Vector3 origin = _sim.Camera.ProjectRayOrigin(screenPos);
        Vector3 dir = _sim.Camera.ProjectRayNormal(screenPos);
        if (Mathf.Abs(dir.Y) < 1e-4f)
        {
            return false; // Looking edge-on: the ray never meets the disk plane.
        }

        float t = (planeY - origin.Y) / dir.Y;
        if (t <= 0.0f)
        {
            return false; // Plane is behind the camera.
        }

        hit = origin + dir * t;
        return true;
    }

    /// <summary>Points the velocity arrow at the cursor: arrow length encodes speed (circular-speed ring = v_circ).</summary>
    private void AimTowards(Vector2 screenPos, bool snapToCircular)
    {
        CelestialBody? primary = _sim.GetPrimaryBody();
        if (primary == null)
        {
            return;
        }

        Vector3 spawnScene = (primary.Position + OffsetMeters).ToGodotVector3(_sim.MetersToScene);
        if (!TryRayToPlane(screenPos, spawnScene.Y, out Vector3 hit))
        {
            return;
        }

        Vector3 d = hit - spawnScene;
        d.Y = 0.0f;
        float len = d.Length();
        double vCirc = CircularSpeed(primary);
        float refLen = ReferenceLength(_sim.Camera.GlobalPosition.DistanceTo(spawnScene));

        if (snapToCircular)
        {
            // Lock to a circular orbit, prograde or retrograde depending on which side of the tangent you aim.
            double rXz = Math.Sqrt(OffsetMeters.X * OffsetMeters.X + OffsetMeters.Z * OffsetMeters.Z);
            double tx = rXz > 0.0 ? -OffsetMeters.Z / rXz : 1.0;
            double tz = rXz > 0.0 ? OffsetMeters.X / rXz : 0.0;
            double sign = (d.X * tx + d.Z * tz) >= 0.0 ? 1.0 : -1.0;
            _dirX = tx * sign;
            _dirZ = tz * sign;
            _speed = vCirc;
        }
        else if (len < 0.03f * refLen)
        {
            _speed = 0.0; // Cursor on the marker: leave the star at rest.
        }
        else
        {
            _dirX = d.X / len;
            _dirZ = d.Z / len;
            _speed = Math.Min(len / refLen * vCirc, MaxSpeedInCircular * vCirc);
        }
        ApplyVelocity();
    }

    private void ApplyVelocity()
    {
        double t = _tiltDeg * Math.PI / 180.0;
        double c = Math.Cos(t);
        double s = Math.Sin(t);
        VelocityMetersPerSec = new Vector3D(_dirX * c, s, _dirZ * c) * _speed;
        _dirty = true;
    }

    // ------------------------------------------------------------------ preview drawing

    public override void _Process(double delta)
    {
        if (_sim == null || _marker == null)
        {
            return;
        }

        CelestialBody? primary = _sim.GetPrimaryBody();
        bool aiming = Phase == SpawnPhase.Aim && primary != null;
        bool placing = Phase == SpawnPhase.PlacePosition && primary != null;

        _overlayValid = aiming;
        _marker.Visible = aiming || placing;
        _handle.Visible = aiming;
        _arrow.Visible = aiming;
        _rings.Visible = aiming;
        _prediction.Visible = aiming;

        if (placing)
        {
            UpdateHoverMarker(primary!);
            return;
        }
        if (!aiming)
        {
            return;
        }

        if (_dirty)
        {
            RebuildOrbit(primary!);
            _dirty = false;
        }

        Vector3 primaryScene = primary!.Position.ToGodotVector3(_sim.MetersToScene);
        Vector3 spawnScene = (primary.Position + OffsetMeters).ToGodotVector3(_sim.MetersToScene);
        Vector3 camPos = _sim.Camera.GlobalPosition;
        float camDist = camPos.DistanceTo(spawnScene);
        float refLen = ReferenceLength(camDist);
        double vCirc = CircularSpeed(primary);

        _marker.Position = spawnScene;
        _marker.Scale = Vector3.One * Mathf.Max(0.004f, camDist * 0.012f);
        _prediction.Position = primaryScene;

        // Speed rings (horizontal): circular speed and escape speed.
        _ringMesh.ClearSurfaces();
        AddRing(spawnScene, refLen, new Color(0.45f, 1.0f, 0.65f, 0.55f));
        AddRing(spawnScene, refLen * 1.41421356f, new Color(1.0f, 0.68f, 0.35f, 0.45f));

        // Label anchors: side of the rings facing the camera's right.
        Vector3 right = _sim.Camera.GlobalBasis.X;
        right.Y = 0.0f;
        right = right.LengthSquared() > 1e-6f ? right.Normalized() : Vector3.Right;
        _overlayCirc = spawnScene + right * refLen;
        _overlayEsc = spawnScene + right * (refLen * 1.41421356f);

        // Velocity arrow + draggable handle at its tip.
        _arrowMesh.ClearSurfaces();
        Vector3 tip = spawnScene;
        if (_speed > 0.0 && vCirc > 0.0)
        {
            Vector3 dir = VelocityMetersPerSec.ToGodotVector3(1.0).Normalized();
            float arrowLen = (float)(_speed / vCirc) * refLen;
            tip = spawnScene + dir * arrowLen;
            DrawArrow(spawnScene, tip, camPos, camDist, ArrowColor());
        }
        _overlayTip = tip;
        _handle.Position = tip;
        _handle.Scale = Vector3.One * Mathf.Max(0.003f, camDist * 0.0095f);
    }

    private void UpdateHoverMarker(CelestialBody primary)
    {
        Vector3 primaryScene = primary.Position.ToGodotVector3(_sim.MetersToScene);
        Vector2 mouse = GetViewport().GetMousePosition();
        if (TryRayToPlane(mouse, primaryScene.Y, out Vector3 hit))
        {
            float camDist = _sim.Camera.GlobalPosition.DistanceTo(hit);
            _marker.Visible = true;
            _marker.Position = hit;
            _marker.Scale = Vector3.One * Mathf.Max(0.004f, camDist * 0.012f);
        }
        else
        {
            _marker.Visible = false;
        }
    }

    private Color ArrowColor()
    {
        if (Info == null)
        {
            return new Color(0.55f, 1.0f, 0.7f, 0.95f);
        }
        if (Info.Plunges)
        {
            return new Color(1.0f, 0.4f, 0.35f, 0.95f);
        }
        return Info.Bound ? new Color(0.55f, 1.0f, 0.7f, 0.95f) : new Color(1.0f, 0.75f, 0.4f, 0.95f);
    }

    private void AddRing(Vector3 centre, float radius, Color colour)
    {
        const int segments = 72;
        _ringMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        for (int i = 0; i <= segments; i++)
        {
            float a = i * Mathf.Tau / segments;
            _ringMesh.SurfaceSetColor(colour);
            _ringMesh.SurfaceAddVertex(centre + new Vector3(Mathf.Cos(a) * radius, 0.0f, Mathf.Sin(a) * radius));
        }
        _ringMesh.SurfaceEnd();
    }

    /// <summary>Camera-facing flat arrow (a ribbon shaft plus a triangular head), so it stays visible at any zoom.</summary>
    private void DrawArrow(Vector3 start, Vector3 tip, Vector3 camPos, float camDist, Color colour)
    {
        Vector3 dir = tip - start;
        float len = dir.Length();
        if (len < 1e-6f)
        {
            return;
        }
        dir /= len;

        Vector3 view = (start - camPos).Normalized();
        Vector3 side = dir.Cross(view);
        if (side.LengthSquared() < 1e-8f)
        {
            return; // Pointing straight at or away from the camera.
        }
        side = side.Normalized();

        float halfWidth = camDist * 0.0032f;
        float headLen = Mathf.Min(len * 0.45f, camDist * 0.05f);
        float headHalf = halfWidth * 3.4f;
        Vector3 neck = tip - dir * headLen;
        Vector3 w = side * halfWidth;
        Vector3 h = side * headHalf;

        _arrowMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        AddVertex(_arrowMesh, start + w, colour);
        AddVertex(_arrowMesh, start - w, colour);
        AddVertex(_arrowMesh, neck + w, colour);
        AddVertex(_arrowMesh, start - w, colour);
        AddVertex(_arrowMesh, neck - w, colour);
        AddVertex(_arrowMesh, neck + w, colour);
        AddVertex(_arrowMesh, neck + h, colour);
        AddVertex(_arrowMesh, neck - h, colour);
        AddVertex(_arrowMesh, tip, colour);
        _arrowMesh.SurfaceEnd();
    }

    private static void AddVertex(ImmediateMesh mesh, Vector3 p, Color c)
    {
        mesh.SurfaceSetColor(c);
        mesh.SurfaceAddVertex(p);
    }

    // ------------------------------------------------------------------ orbit summary + predicted path

    private void RebuildOrbit(CelestialBody primary)
    {
        double starMass = _massSolar * PhysicalConstants.SolarMass;
        double mu = PhysicalConstants.G * (primary.Mass + starMass);
        double collisionRadius = primary.Radius + StarRadiusSolar(_massSolar) * PhysicalConstants.SolarRadius;

        Vector3D r0 = OffsetMeters;
        Vector3D v0 = VelocityMetersPerSec;
        double r = r0.Length;
        double speed = v0.Length;

        double energy = 0.5 * speed * speed - mu / r;
        double h2 = Vector3D.Cross(r0, v0).LengthSquared;
        double ecc = Math.Sqrt(Math.Max(0.0, 1.0 + 2.0 * energy * h2 / (mu * mu)));
        bool bound = energy < 0.0;
        double semiMajor = bound ? -mu / (2.0 * energy) : double.PositiveInfinity;
        double periapsis = h2 / (mu * (1.0 + ecc));

        Info = new OrbitInfo
        {
            Radius = r,
            Speed = speed,
            CircularSpeed = Math.Sqrt(mu / r),
            EscapeSpeed = Math.Sqrt(2.0 * mu / r),
            Bound = bound,
            Plunges = periapsis <= collisionRadius,
            Eccentricity = ecc,
            PeriapsisMeters = periapsis,
            ApoapsisMeters = bound ? semiMajor * (1.0 + ecc) : double.PositiveInfinity,
            PeriodSeconds = bound ? Math.Tau * Math.Sqrt(semiMajor * semiMajor * semiMajor / mu) : double.PositiveInfinity
        };

        // Integrate the relative two-body orbit (kick-drift-kick, step ~2% of the local dynamical time).
        double x = r0.X, y = r0.Y, z = r0.Z;
        double vx = v0.X, vy = v0.Y, vz = v0.Z;
        double maxRadius = Math.Max(8.0 * PhysicalConstants.AU, 6.0 * r);
        double scale = _sim.MetersToScene;
        var points = new List<Vector3>(MaxPredictionSteps + 1)
        {
            new Vector3((float)(x * scale), (float)(y * scale), (float)(z * scale))
        };

        double swept = 0.0;
        for (int i = 0; i < MaxPredictionSteps; i++)
        {
            double rr = Math.Sqrt(x * x + y * y + z * z);
            double dt = 0.02 * Math.Sqrt(rr * rr * rr / mu);
            double k = 0.5 * dt * mu / (rr * rr * rr);
            vx -= x * k;
            vy -= y * k;
            vz -= z * k;

            double px = x, py = y, pz = z;
            x += vx * dt;
            y += vy * dt;
            z += vz * dt;

            double r2 = Math.Sqrt(x * x + y * y + z * z);
            k = 0.5 * dt * mu / (r2 * r2 * r2);
            vx -= x * k;
            vy -= y * k;
            vz -= z * k;

            double cx = py * z - pz * y;
            double cy = pz * x - px * z;
            double cz = px * y - py * x;
            double crossLen = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            swept += Math.Atan2(crossLen, px * x + py * y + pz * z);

            points.Add(new Vector3((float)(x * scale), (float)(y * scale), (float)(z * scale)));
            if (r2 <= collisionRadius || r2 > maxRadius || swept >= Math.Tau * 1.02)
            {
                break;
            }
        }

        _predictionMesh.ClearSurfaces();
        if (points.Count < 2)
        {
            return;
        }

        Color baseColour = ArrowColor();
        _predictionMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        for (int i = 0; i < points.Count; i++)
        {
            float fade = 0.9f - 0.55f * i / (points.Count - 1);
            _predictionMesh.SurfaceSetColor(new Color(baseColour.R, baseColour.G, baseColour.B, fade));
            _predictionMesh.SurfaceAddVertex(points[i]);
        }
        _predictionMesh.SurfaceEnd();
    }
}
