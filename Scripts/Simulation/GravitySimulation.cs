using System;
using System.Collections.Generic;

namespace Quasar.Simulation;

/// <summary>
/// Mutual N-body gravity solver using substepped Velocity Verlet in SI units.
/// </summary>
public sealed class GravitySimulation
{
    private readonly List<CelestialBody> _bodies = new();
    private readonly List<Vector3D> _previousAccelerations = new();
    private int _nextId = 1;

    public IReadOnlyList<CelestialBody> Bodies => _bodies;
    public double SimulationTimeSeconds { get; private set; }
    public double SofteningMeters { get; set; } = 1.0e6;
    public bool MergeOnCollision { get; set; } = true;

    public event Action<CelestialBody>? BodyAdded;
    public event Action<int>? BodyRemoved;
    public event Action? BodiesReset;

    public void Clear()
    {
        _bodies.Clear();
        _previousAccelerations.Clear();
        _nextId = 1;
        SimulationTimeSeconds = 0.0;
        BodiesReset?.Invoke();
    }

    public CelestialBody AddBody(
        string name,
        double massKg,
        double radiusMeters,
        Vector3D positionMeters,
        Vector3D velocityMetersPerSec,
        Godot.Color color,
        bool isEmissive = false,
        bool isCompactObject = false,
        bool isBlackHole = false,
        bool recomputeAccelerations = true)
    {
        var body = new CelestialBody(
            _nextId++,
            name,
            massKg,
            radiusMeters,
            positionMeters,
            velocityMetersPerSec,
            color,
            isEmissive,
            isCompactObject,
            isBlackHole);

        _bodies.Add(body);
        if (recomputeAccelerations)
        {
            ComputeAccelerations();
        }
        BodyAdded?.Invoke(body);
        return body;
    }

    public void InitializeAccelerations()
    {
        ComputeAccelerations();
    }

    /// <summary>
    /// Advances the simulation by totalDtSeconds using fixed-cap substeps for stability.
    /// </summary>
    public void Advance(double totalDtSeconds, double maxSubstepSeconds = 3600.0, int maxSubsteps = 250)
    {
        if (totalDtSeconds <= 0.0 || _bodies.Count == 0)
        {
            return;
        }

        int substeps = Math.Clamp((int)Math.Ceiling(totalDtSeconds / maxSubstepSeconds), 1, maxSubsteps);
        double dt = totalDtSeconds / substeps;

        for (int s = 0; s < substeps; s++)
        {
            StepVerlet(dt);
        }
    }

    public double TotalMassKg()
    {
        double total = 0.0;
        for (int i = 0; i < _bodies.Count; i++)
        {
            total += _bodies[i].Mass;
        }
        return total;
    }

    private void StepVerlet(double dt)
    {
        int count = _bodies.Count;
        double halfDtSq = 0.5 * dt * dt;

        EnsureAccelerationBuffer(count);
        for (int i = 0; i < count; i++)
        {
            CelestialBody b = _bodies[i];
            _previousAccelerations[i] = b.Acceleration;
            b.Position += b.Velocity * dt + b.Acceleration * halfDtSq;
        }

        ComputeAccelerations();

        double halfDt = 0.5 * dt;
        for (int i = 0; i < count; i++)
        {
            CelestialBody b = _bodies[i];
            b.Velocity += (_previousAccelerations[i] + b.Acceleration) * halfDt;
        }

        if (MergeOnCollision && ResolveCollisions())
        {
            ComputeAccelerations();
        }

        SimulationTimeSeconds += dt;
    }

    private void ComputeAccelerations()
    {
        int count = _bodies.Count;
        for (int i = 0; i < count; i++)
        {
            _bodies[i].Acceleration = Vector3D.Zero;
        }

        double softeningSq = SofteningMeters * SofteningMeters;

        for (int i = 0; i < count; i++)
        {
            CelestialBody bi = _bodies[i];
            for (int j = i + 1; j < count; j++)
            {
                CelestialBody bj = _bodies[j];
                Vector3D diff = bj.Position - bi.Position;
                double distSq = diff.LengthSquared + softeningSq;
                double invDist = 1.0 / Math.Sqrt(distSq);
                double invDist3 = invDist * invDist * invDist;
                double gInvDist3 = PhysicalConstants.G * invDist3;

                bi.Acceleration += diff * (gInvDist3 * bj.Mass);
                bj.Acceleration -= diff * (gInvDist3 * bi.Mass);
            }
        }
    }

    private bool ResolveCollisions()
    {
        bool anyMerged = false;
        var removedIndices = new HashSet<int>();

        for (int i = 0; i < _bodies.Count; i++)
        {
            if (removedIndices.Contains(i))
            {
                continue;
            }

            for (int j = i + 1; j < _bodies.Count; j++)
            {
                if (removedIndices.Contains(j))
                {
                    continue;
                }

                CelestialBody a = _bodies[i];
                CelestialBody b = _bodies[j];
                double sumRadii = a.Radius + b.Radius;
                if (Vector3D.DistanceSquared(a.Position, b.Position) > sumRadii * sumRadii)
                {
                    continue;
                }

                // Larger mass absorbs smaller mass (tie-break by lower index).
                int survivorIdx = a.Mass >= b.Mass ? i : j;
                int absorbedIdx = survivorIdx == i ? j : i;

                MergePair(_bodies[survivorIdx], _bodies[absorbedIdx]);
                removedIndices.Add(absorbedIdx);
                anyMerged = true;

                if (absorbedIdx == i)
                {
                    break;
                }
            }
        }

        if (!anyMerged)
        {
            return false;
        }

        // Remove in descending index order to preserve earlier indices.
        var sorted = new List<int>(removedIndices);
        sorted.Sort((x, y) => y.CompareTo(x));
        foreach (int idx in sorted)
        {
            int removedId = _bodies[idx].Id;
            _bodies.RemoveAt(idx);
            BodyRemoved?.Invoke(removedId);
        }

        return true;
    }

    private static void MergePair(CelestialBody survivor, CelestialBody absorbed)
    {
        double totalMass = survivor.Mass + absorbed.Mass;
        survivor.Position = (survivor.Position * survivor.Mass + absorbed.Position * absorbed.Mass) / totalMass;
        survivor.Velocity = (survivor.Velocity * survivor.Mass + absorbed.Velocity * absorbed.Mass) / totalMass;
        survivor.Mass = totalMass;
        survivor.IsEmissive = survivor.IsEmissive || absorbed.IsEmissive;

        if (survivor.IsCompactObject)
        {
            survivor.Radius = Math.Max(survivor.Radius, survivor.SchwarzschildRadius);
        }
        else
        {
            survivor.Radius = Math.Cbrt(
                survivor.Radius * survivor.Radius * survivor.Radius +
                absorbed.Radius * absorbed.Radius * absorbed.Radius);
        }
    }

    private void EnsureAccelerationBuffer(int count)
    {
        while (_previousAccelerations.Count < count)
        {
            _previousAccelerations.Add(Vector3D.Zero);
        }
    }
}
