using System;

namespace Quasar.Simulation;

/// <summary>
/// Double-precision 3D vector for astrophysical simulation in SI units.
/// </summary>
public readonly struct Vector3D : IEquatable<Vector3D>
{
    public readonly double X;
    public readonly double Y;
    public readonly double Z;

    public static readonly Vector3D Zero = new(0.0, 0.0, 0.0);

    public Vector3D(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public double LengthSquared => X * X + Y * Y + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);

    public Vector3D Normalized()
    {
        double len = Length;
        return len > 0.0 ? this / len : Zero;
    }

    public static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vector3D Cross(Vector3D a, Vector3D b) => new(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);

    public static double DistanceSquared(Vector3D a, Vector3D b) => (a - b).LengthSquared;
    public static double Distance(Vector3D a, Vector3D b) => (a - b).Length;

    public Godot.Vector3 ToGodotVector3(double scale = 1.0) =>
        new((float)(X * scale), (float)(Y * scale), (float)(Z * scale));

    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3D operator -(Vector3D v) => new(-v.X, -v.Y, -v.Z);
    public static Vector3D operator *(Vector3D v, double s) => new(v.X * s, v.Y * s, v.Z * s);
    public static Vector3D operator *(double s, Vector3D v) => new(v.X * s, v.Y * s, v.Z * s);
    public static Vector3D operator /(Vector3D v, double s) => new(v.X / s, v.Y / s, v.Z / s);

    public bool Equals(Vector3D other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
    public override bool Equals(object? obj) => obj is Vector3D other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => $"({X:G4}, {Y:G4}, {Z:G4})";
}
