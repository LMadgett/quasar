using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Quasar.Simulation;

/// <summary>
/// High-count plasma/gas particle accretion disk coupled to massive N-body attractors.
/// Supports Keplerian shear viscosity, thermal blackbody coloring, and black hole capture.
/// </summary>
public sealed class AccretionDisk
{
    public struct Particle
    {
        public Vector3D Position;
        public Vector3D Velocity;
        public double Mass;
        public double TemperatureKelvin;
        public bool Alive;
    }

    private Particle[] _particles = Array.Empty<Particle>();
    private readonly Random _rng = new(9001);
    private double _thicknessRatio = 0.035;

    public int Capacity => _particles.Length;
    public int AliveCount { get; private set; }
    public double TotalAccretedMassKg { get; private set; }
    public double SmoothedAccretionRateKgPerSec { get; private set; }
    public long TotalAccretedCount { get; private set; }

    public double LuminosityWatts { get; private set; }
    public double EddingtonLuminosityWatts { get; private set; }
    public double EddingtonRatio { get; private set; }

    /// <summary>
    /// Dimensionless alpha-like viscosity strength (0 = pure ballistic N-body, ~0.01-0.2 = inward spiral).
    /// </summary>
    public double Viscosity { get; set; } = 0.04;

    /// <summary>
    /// Fluid gas pressure strength pushing particles out of over-dense regions (0 = collisionless, ~0.5-1.5 = fluid).
    /// </summary>
    public double PressureStrength { get; set; } = 0.65;

    /// <summary>
    /// Dimensionless black hole spin a* in [0, 0.998], controlling ISCO radius and radiative efficiency.
    /// </summary>
    public double BlackHoleSpin { get; set; } = 0.7;

    /// <summary>
    /// Applies outward Eddington radiation pressure from accretion luminosity.
    /// </summary>
    public bool RadiationPressureEnabled { get; set; } = true;

    /// <summary>
    /// When true, accreted particles are replenished at the outer disk rim to sustain steady inflow.
    /// </summary>
    public bool ContinuousInflow { get; set; } = true;

    public double InnerRadiusMeters { get; private set; }
    public double OuterRadiusMeters { get; private set; }
    public double ReferenceCentralMassKg { get; private set; }
    public double ParticleMassKg { get; private set; }

    public ReadOnlySpan<Particle> Particles => _particles;

    public void Clear()
    {
        _particles = Array.Empty<Particle>();
        AliveCount = 0;
        TotalAccretedMassKg = 0.0;
        SmoothedAccretionRateKgPerSec = 0.0;
        TotalAccretedCount = 0;
        LuminosityWatts = 0.0;
        EddingtonLuminosityWatts = 0.0;
        EddingtonRatio = 0.0;
    }

    public void InitializeDisk(
        int count,
        double centralMassKg,
        double innerRadiusMeters,
        double outerRadiusMeters,
        double totalDiskMassKg,
        double thicknessRatio = 0.035)
    {
        _particles = new Particle[count];
        InnerRadiusMeters = innerRadiusMeters;
        OuterRadiusMeters = outerRadiusMeters;
        ReferenceCentralMassKg = centralMassKg;
        ParticleMassKg = count > 0 ? totalDiskMassKg / count : 0.0;
        _thicknessRatio = thicknessRatio;
        TotalAccretedMassKg = 0.0;
        TotalAccretedCount = 0;

        // Start the disk already in its steady state: seed M_dot (and hence L and the radiation-pressure
        // gravity reduction) with the analytic steady-state value, iterating the weak L -> g_eff -> M_dot feedback.
        // Otherwise the luminosity ramps up from zero and the effective gravity changes under every particle at
        // once, which kicks the whole disk onto phase-coherent epicycles (the source of the old ring artefacts).
        SmoothedAccretionRateKgPerSec = 0.0;
        EddingtonRatio = 0.0;
        for (int iter = 0; iter < 8; iter++)
        {
            SmoothedAccretionRateKgPerSec = SteadyStateAccretionRate(count * ParticleMassKg, GravityScale());
            UpdateLuminosity(centralMassKg);
        }

        double gScale = GravityScale();
        for (int i = 0; i < count; i++)
        {
            SpawnParticle(ref _particles[i], randomRadius: true, Vector3D.Zero, Vector3D.Zero, centralMassKg, gScale);
        }
        AliveCount = count;
    }

    /// <summary>
    /// Fraction of the local Keplerian speed at which gas drifts inward. Real alpha-disks drift at
    /// ~alpha (h/r)^2 v_K, which would take ~10^4 orbits; this is a time-accelerated stand-in that scales with viscosity.
    /// </summary>
    private double DriftFraction => 0.03 * Math.Min(1.0, Viscosity * 10.0);

    /// <summary>
    /// Effective-gravity multiplier from radiation pressure (1 = none, 0.85 = strongest allowed).
    /// </summary>
    private double GravityScale() =>
        RadiationPressureEnabled ? 1.0 - 0.15 * Math.Tanh(EddingtonRatio * 0.5) : 1.0;

    /// <summary>
    /// Steady-state accretion rate of a disk with constant mass flux. With inflow speed v_r = f v_K the
    /// steady surface density is Sigma ~ r^-1/2, i.e. dN/dr ~ r^1/2, giving
    /// M_dot = 1.5 f M_disk sqrt(g G M) / (r_out^1.5 - r_in^1.5).
    /// </summary>
    private double SteadyStateAccretionRate(double diskMassKg, double gScale)
    {
        double rIn15 = Math.Pow(InnerRadiusMeters, 1.5);
        double rOut15 = Math.Pow(OuterRadiusMeters, 1.5);
        if (rOut15 <= rIn15)
        {
            return 0.0;
        }
        return 1.5 * DriftFraction * diskMassKg * Math.Sqrt(gScale * PhysicalConstants.G * ReferenceCentralMassKg)
               / (rOut15 - rIn15);
    }

    private void UpdateLuminosity(double centralMassKg)
    {
        double efficiency = PhysicalConstants.KerrEfficiency(BlackHoleSpin);
        LuminosityWatts = PhysicalConstants.AccretionLuminosity(SmoothedAccretionRateKgPerSec, efficiency);
        EddingtonLuminosityWatts = PhysicalConstants.EddingtonLuminosity(centralMassKg);
        EddingtonRatio = EddingtonLuminosityWatts > 0.0 ? LuminosityWatts / EddingtonLuminosityWatts : 0.0;
    }

    /// <summary>
    /// Advances all disk particles under mutual gravity from massive bodies plus viscous drag/heating.
    /// </summary>
    public void Advance(IReadOnlyList<CelestialBody> attractors, double totalDtSeconds, double maxSubstepSeconds = 4.0, int maxSubsteps = 24)
    {
        if (_particles.Length == 0 || attractors.Count == 0 || totalDtSeconds <= 0.0)
        {
            return;
        }

        int substeps = Math.Clamp((int)Math.Ceiling(totalDtSeconds / maxSubstepSeconds), 1, maxSubsteps);
        double dt = totalDtSeconds / substeps;

        CelestialBody primary = FindPrimaryAttractor(attractors);
        double accretedThisCall = 0.0;

        for (int s = 0; s < substeps; s++)
        {
            StepParticles(attractors, primary, dt, ref accretedThisCall);
        }

        // Time-based exponential moving average of accretion rate (kg/s) over ~6 hours of sim time.
        double instantRate = accretedThisCall / totalDtSeconds;
        double tau = 21600.0;
        double alpha = 1.0 - Math.Exp(-totalDtSeconds / tau);
        SmoothedAccretionRateKgPerSec = SmoothedAccretionRateKgPerSec * (1.0 - alpha) + instantRate * alpha;

        UpdateLuminosity(primary.Mass);

        int alive = 0;
        for (int i = 0; i < _particles.Length; i++)
        {
            if (_particles[i].Alive)
            {
                alive++;
            }
        }
        AliveCount = alive;
    }

    private void StepParticles(
        IReadOnlyList<CelestialBody> attractors,
        CelestialBody primary,
        double dt,
        ref double accretedMass)
    {
        int count = _particles.Length;
        int attractorCount = attractors.Count;
        double softeningSq = Math.Pow(primary.Radius * 0.25, 2.0);
        double captureRadius = primary.IsBlackHole
            ? primary.SchwarzschildRadius * Math.Max(1.25, PhysicalConstants.KerrIscoInRs(BlackHoleSpin))
            : primary.Radius;
        double captureRadiusSq = captureRadius * captureRadius;
        double visc = Viscosity;
        double pressure = PressureStrength;
        // Thin-disk self-shielding: radial radiation pressure is gently capped at 15% so the disk stays bound.
        // The same effective gravity g_eff = (1 - eddFactor) GM is used for the force, the equilibrium (target)
        // orbital speed and newly spawned particles, so circular orbits really are equilibria.
        double gScale = GravityScale();
        double eddFactor = 1.0 - gScale;
        double gmEff = PhysicalConstants.G * primary.Mass * gScale;
        double driftFraction = DriftFraction;

        double stepAccretedMass = 0.0;
        long stepAccretedCount = 0;
        object lockObj = new();

        Parallel.For(0, count, () => (mass: 0.0, cnt: 0L), (i, _, local) =>
        {
            ref Particle p = ref _particles[i];
            if (!p.Alive)
            {
                return local;
            }

            Vector3D acc = Vector3D.Zero;
            for (int a = 0; a < attractorCount; a++)
            {
                CelestialBody body = attractors[a];
                Vector3D diff = body.Position - p.Position;
                double distSq = diff.LengthSquared + softeningSq;
                double invDist = 1.0 / Math.Sqrt(distSq);
                double invDist3 = invDist * invDist * invDist;
                double gravFactor = PhysicalConstants.G * body.Mass * invDist3;

                // Outward radiation pressure reduces effective gravity of the accreting primary.
                if (eddFactor > 0.0 && ReferenceEquals(body, primary))
                {
                    gravFactor *= (1.0 - eddFactor);
                }

                acc += diff * gravFactor;
            }

            // Semi-implicit Euler (fast and stable with viscous damping at substeps).
            p.Velocity += acc * dt;

            // Viscous angular momentum transport + fluid grid pressure/shear relative to primary attractor.
            Vector3D relPos = p.Position - primary.Position;
            Vector3D relVel = p.Velocity - primary.Velocity;
            double rSq = relPos.LengthSquared;
            double r = Math.Sqrt(rSq);

            if (r > captureRadius)
            {
                double omega = Math.Sqrt(gmEff / (rSq * r));
                double xzLen = Math.Sqrt(relPos.X * relPos.X + relPos.Z * relPos.Z);
                double shockHeat = 0.0;

                if ((visc > 0.0 || pressure > 0.0) && xzLen > 1.0)
                {
                    double dragFactor = (visc + pressure * 0.02) * omega * dt;
                    Vector3D tangent = new(-relPos.Z / xzLen, 0.0, relPos.X / xzLen);
                    Vector3D radialOut = new(relPos.X / xzLen, 0.0, relPos.Z / xzLen);
                    double vKep = Math.Sqrt(gmEff / r);
                    double vDrift = driftFraction * vKep;

                    // Viscous torque: inflow at v_r requires removing specific angular momentum l = sqrt(GM r)
                    // at dl/dt = v_r * dl/dr = v_r v_K / 2, i.e. a tangential deceleration of v_r * Omega / 2.
                    // Without it, a pull toward an inward radial velocity is just turned into an epicycle by the
                    // Coriolis force (real drift ends up ~250x slower than asked for), so the disk barely accretes.
                    p.Velocity -= tangent * (vDrift * omega * 0.5 * dt);

                    // Gas pressure/shear damps deviations from the steady state: a circular Keplerian orbit
                    // drifting inward at v_r. With the torque above, this target is an exact equilibrium,
                    // so the damping removes epicycles instead of driving them.
                    Vector3D targetVel = tangent * vKep - radialOut * vDrift;
                    Vector3D velDiff = targetVel - relVel;
                    p.Velocity += velDiff * Math.Min(0.4, dragFactor * 1.2);
                    shockHeat = Math.Min(12000.0, velDiff.LengthSquared * 1.2e-9);
                }

                // Temperature scales roughly as T ~ r^(-3/4) + viscous/shock heating (fast approximation without Pow).
                double invNormR = Math.Min(1.0, captureRadius / Math.Max(1.0, r));
                double invNormR34 = Math.Sqrt(invNormR * Math.Sqrt(invNormR));
                double baseTemp = 26000.0 * invNormR34;
                double vCircLocal = Math.Sqrt(gmEff / r);
                double speedRatioSq = relVel.LengthSquared / Math.Max(1.0, vCircLocal * vCircLocal);
                p.TemperatureKelvin = Math.Clamp(baseTemp * (0.7 + 0.3 * speedRatioSq) + shockHeat, 1500.0, 50000.0);
            }

            p.Position += p.Velocity * dt;

            // Check capture by primary (or any black hole).
            if ((p.Position - primary.Position).LengthSquared <= captureRadiusSq)
            {
                local.mass += p.Mass;
                local.cnt++;
                p.Alive = false;
            }

            return local;
        },
        local =>
        {
            if (local.cnt > 0)
            {
                lock (lockObj)
                {
                    stepAccretedMass += local.mass;
                    stepAccretedCount += local.cnt;
                }
            }
        });

        if (stepAccretedCount > 0)
        {
            primary.Mass += stepAccretedMass;
            if (primary.IsBlackHole)
            {
                primary.Radius = Math.Max(primary.Radius, primary.SchwarzschildRadius);
            }
            TotalAccretedMassKg += stepAccretedMass;
            TotalAccretedCount += stepAccretedCount;
            accretedMass += stepAccretedMass;

            if (ContinuousInflow)
            {
                for (int i = 0; i < count; i++)
                {
                    if (!_particles[i].Alive)
                    {
                        SpawnParticle(ref _particles[i], randomRadius: false,
                            primary.Position, primary.Velocity, primary.Mass, gScale);
                    }
                }
            }
        }
    }

    private void SpawnParticle(
        ref Particle p,
        bool randomRadius,
        Vector3D centerPos,
        Vector3D centerVel,
        double centralMassKg,
        double gScale)
    {
        double rIn = InnerRadiusMeters;
        double rOut = OuterRadiusMeters;
        double r;
        if (randomRadius)
        {
            // Steady-state constant-M_dot profile: dN/dr ~ r^1/2  =>  CDF ~ r^3/2.
            double rIn15 = Math.Pow(rIn, 1.5);
            double rOut15 = Math.Pow(rOut, 1.5);
            r = Math.Pow(rIn15 + _rng.NextDouble() * (rOut15 - rIn15), 2.0 / 3.0);
        }
        else
        {
            // Continuous inflow: gas enters through the outer rim.
            r = rIn + (0.95 + _rng.NextDouble() * 0.05) * (rOut - rIn);
        }

        double angle = _rng.NextDouble() * Math.Tau;
        double height = (_rng.NextDouble() - 0.5) * 2.0 * r * _thicknessRatio;
        double cosA = Math.Cos(angle);
        double sinA = Math.Sin(angle);

        p.Position = centerPos + new Vector3D(r * cosA, height, r * sinA);

        // Start on the same steady-state flow the disk relaxes toward (Keplerian under effective gravity plus
        // inward drift), with a small velocity dispersion in a random direction so particles have random
        // epicyclic phases rather than all starting at peri/apocentre together.
        double vKep = Math.Sqrt(PhysicalConstants.G * centralMassKg * gScale / r);
        double vR = -DriftFraction * vKep;
        double sigma = 0.004 * vKep;
        double vT = vKep + sigma * NextGaussian();
        vR += sigma * NextGaussian();
        double vy = (_rng.NextDouble() - 0.5) * vKep * 0.015;

        Vector3D tangent = new(-sinA, 0.0, cosA);
        Vector3D radialOut = new(cosA, 0.0, sinA);
        p.Velocity = centerVel + tangent * vT + radialOut * vR + new Vector3D(0.0, vy, 0.0);

        p.Mass = ParticleMassKg;
        p.TemperatureKelvin = 18000.0 * Math.Pow(Math.Max(1.0, r / rIn), -0.75);
        p.Alive = true;
    }

    private double NextGaussian()
    {
        double u1 = 1.0 - _rng.NextDouble();
        double u2 = _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(Math.Tau * u2);
    }

    private static CelestialBody FindPrimaryAttractor(IReadOnlyList<CelestialBody> attractors)
    {
        CelestialBody best = attractors[0];
        for (int i = 1; i < attractors.Count; i++)
        {
            if (attractors[i].IsBlackHole && !best.IsBlackHole)
            {
                best = attractors[i];
            }
            else if (attractors[i].IsBlackHole == best.IsBlackHole && attractors[i].Mass > best.Mass)
            {
                best = attractors[i];
            }
        }
        return best;
    }

    /// <summary>
    /// Maps plasma temperature (Kelvin) to an emissive blackbody-inspired RGBA color.
    /// </summary>
    public static Color TemperatureToColor(double tempKelvin)
    {
        double t = Math.Clamp((tempKelvin - 1500.0) / 22000.0, 0.0, 1.0);
        if (t < 0.35)
        {
            float k = (float)(t / 0.35);
            return new Color(0.65f, 0.12f, 0.04f).Lerp(new Color(1.0f, 0.45f, 0.10f), k);
        }
        if (t < 0.7)
        {
            float k = (float)((t - 0.35) / 0.35);
            return new Color(1.0f, 0.45f, 0.10f).Lerp(new Color(1.0f, 0.90f, 0.65f), k);
        }
        {
            float k = (float)((t - 0.7) / 0.3);
            return new Color(1.0f, 0.90f, 0.65f).Lerp(new Color(0.68f, 0.86f, 1.0f), k);
        }
    }
}
