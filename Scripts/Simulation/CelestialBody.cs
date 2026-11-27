using Godot;

namespace Quasar.Simulation;

/// <summary>
/// Represents a gravitating body in SI units.
/// </summary>
public sealed class CelestialBody
{
    public int Id { get; }
    public string Name { get; set; }
    public double Mass { get; set; }
    public double Radius { get; set; }
    public Vector3D Position { get; set; }
    public Vector3D Velocity { get; set; }
    public Vector3D Acceleration { get; set; }
    public Color Color { get; set; }
    public bool IsEmissive { get; set; }
    public bool IsCompactObject { get; set; }
    public bool IsBlackHole { get; set; }

    public double SchwarzschildRadius => PhysicalConstants.SchwarzschildRadius(Mass);

    public CelestialBody(
        int id,
        string name,
        double massKg,
        double radiusMeters,
        Vector3D positionMeters,
        Vector3D velocityMetersPerSec,
        Color color,
        bool isEmissive = false,
        bool isCompactObject = false,
        bool isBlackHole = false)
    {
        Id = id;
        Name = name;
        Mass = massKg;
        Radius = radiusMeters;
        Position = positionMeters;
        Velocity = velocityMetersPerSec;
        Color = color;
        IsEmissive = isEmissive;
        IsCompactObject = isCompactObject || isBlackHole;
        IsBlackHole = isBlackHole;
    }
}
