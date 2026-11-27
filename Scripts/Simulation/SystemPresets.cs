using System;
using Godot;

namespace Quasar.Simulation;

/// <summary>
/// Preconfigured realistic-scale N-body systems.
/// </summary>
public static class SystemPresets
{
    public enum PresetKind
    {
        BlackHoleAccretion = 0,
        InnerSolarSystem = 1,
        MassiveStarPerturbers = 2,
        BinaryStarsDisk = 3,
        ProtoAccretionDisk = 4
    }

    public static string GetDisplayName(PresetKind kind) => kind switch
    {
        PresetKind.BlackHoleAccretion => "Quasar + Accretion Disk (25,000)",
        PresetKind.InnerSolarSystem => "Inner Solar System",
        PresetKind.MassiveStarPerturbers => "Massive Star + Perturbers",
        PresetKind.BinaryStarsDisk => "Binary Stars + Ring",
        PresetKind.ProtoAccretionDisk => "Proto-Accretion Disk (100 Bodies)",
        _ => kind.ToString()
    };

    public static double GetRecommendedSecondsPerSecond(PresetKind kind) => kind switch
    {
        PresetKind.BlackHoleAccretion => 1200.0,                    // 20 min/s (~15 substeps/frame at 60fps)
        PresetKind.InnerSolarSystem => 15.0 * PhysicalConstants.Day,
        PresetKind.MassiveStarPerturbers => 10.0 * PhysicalConstants.Day,
        PresetKind.BinaryStarsDisk => 12.0 * PhysicalConstants.Day,
        PresetKind.ProtoAccretionDisk => 8.0 * PhysicalConstants.Day,
        _ => 10.0 * PhysicalConstants.Day
    };

    public static void Load(GravitySimulation sim, AccretionDisk disk, PresetKind kind)
    {
        sim.Clear();
        disk.Clear();
        switch (kind)
        {
            case PresetKind.BlackHoleAccretion:
                LoadBlackHoleAccretion(sim, disk);
                break;
            case PresetKind.InnerSolarSystem:
                LoadInnerSolarSystem(sim);
                break;
            case PresetKind.MassiveStarPerturbers:
                LoadMassiveStarPerturbers(sim);
                break;
            case PresetKind.BinaryStarsDisk:
                LoadBinaryStarsDisk(sim);
                break;
            case PresetKind.ProtoAccretionDisk:
                LoadProtoAccretionDisk(sim);
                break;
        }
        sim.InitializeAccelerations();
    }

    private static void LoadBlackHoleAccretion(GravitySimulation sim, AccretionDisk disk)
    {
        // 10^6 M_sun intermediate/supermassive black hole: r_s ~ 0.0197 AU, ISCO = 3 r_s ~ 0.059 AU.
        double bhMass = 1.0e6 * PhysicalConstants.SolarMass;
        double rs = PhysicalConstants.SchwarzschildRadius(bhMass);

        sim.AddBody("SMBH (10^6 M_sun)", bhMass, rs,
            Vector3D.Zero, Vector3D.Zero, Colors.Black,
            isEmissive: false, isCompactObject: true, isBlackHole: true, recomputeAccelerations: false);

        // Add a massive perturbing companion star / compact object at 3.5 AU to excite spiral arms.
        AddOrbiter(sim, "Perturbing Star (50 M_sun)", 50.0 * PhysicalConstants.SolarMass,
            4.0 * PhysicalConstants.SolarRadius, 3.5 * PhysicalConstants.AU, bhMass,
            inclinationDeg: 3.5, eccentricity: 0.12, angleRad: 0.4, new Color(0.75f, 0.88f, 1.0f));

        disk.InitializeDisk(
            count: 25000,
            centralMassKg: bhMass,
            innerRadiusMeters: rs * 1.3,
            outerRadiusMeters: 2.6 * PhysicalConstants.AU,
            // Disk mass sets the steady accretion rate (M_dot ~ M_disk), hence L/L_Edd. 4e-4 M_sun gives ~1 L_Edd
            // (a typical quasar); the old 0.05 M_sun gave ~125 L_Edd.
            totalDiskMassKg: 0.0004 * PhysicalConstants.SolarMass,
            thicknessRatio: 0.032);
    }

    private static void LoadInnerSolarSystem(GravitySimulation sim)
    {
        double sunMass = PhysicalConstants.SolarMass;
        sim.AddBody("Sun", sunMass, PhysicalConstants.SolarRadius,
            Vector3D.Zero, Vector3D.Zero, new Color(1.0f, 0.88f, 0.55f),
            isEmissive: true, recomputeAccelerations: false);

        AddOrbiter(sim, "Mercury", 3.301e23, 2.4397e6, 0.387 * PhysicalConstants.AU, sunMass,
            inclinationDeg: 7.0, eccentricity: 0.205, angleRad: 0.3, new Color(0.72f, 0.68f, 0.64f));
        AddOrbiter(sim, "Venus", 4.867e24, 6.0518e6, 0.723 * PhysicalConstants.AU, sunMass,
            inclinationDeg: 3.4, eccentricity: 0.007, angleRad: 1.9, new Color(0.92f, 0.78f, 0.52f));
        AddOrbiter(sim, "Earth", PhysicalConstants.EarthMass, PhysicalConstants.EarthRadius, 1.0 * PhysicalConstants.AU, sunMass,
            inclinationDeg: 0.0, eccentricity: 0.017, angleRad: 3.4, new Color(0.28f, 0.62f, 0.98f));
        AddOrbiter(sim, "Mars", 6.417e23, 3.3895e6, 1.524 * PhysicalConstants.AU, sunMass,
            inclinationDeg: 1.85, eccentricity: 0.093, angleRad: 5.1, new Color(0.88f, 0.42f, 0.26f));
        AddOrbiter(sim, "Jupiter", PhysicalConstants.JupiterMass, PhysicalConstants.JupiterRadius, 5.204 * PhysicalConstants.AU, sunMass,
            inclinationDeg: 1.3, eccentricity: 0.049, angleRad: 0.9, new Color(0.86f, 0.74f, 0.58f));
    }

    private static void LoadMassiveStarPerturbers(GravitySimulation sim)
    {
        double centralMass = 5.0 * PhysicalConstants.SolarMass;
        sim.AddBody("Central Star (5 M_sun)", centralMass, 2.5 * PhysicalConstants.SolarRadius,
            Vector3D.Zero, Vector3D.Zero, new Color(0.75f, 0.88f, 1.0f),
            isEmissive: true, recomputeAccelerations: false);

        AddOrbiter(sim, "Gas Giant A", 4.0 * PhysicalConstants.JupiterMass, 1.2 * PhysicalConstants.JupiterRadius,
            1.4 * PhysicalConstants.AU, centralMass, 2.0, 0.12, 0.0, new Color(0.95f, 0.65f, 0.35f));
        AddOrbiter(sim, "Gas Giant B", 2.5 * PhysicalConstants.JupiterMass, 1.05 * PhysicalConstants.JupiterRadius,
            2.8 * PhysicalConstants.AU, centralMass, -4.5, 0.25, 2.3, new Color(0.45f, 0.75f, 0.95f));
        AddOrbiter(sim, "Rogue Perturber", 8.0 * PhysicalConstants.JupiterMass, 1.4 * PhysicalConstants.JupiterRadius,
            4.5 * PhysicalConstants.AU, centralMass, 14.0, 0.45, 4.1, new Color(0.95f, 0.35f, 0.45f));

        var rng = new Random(42);
        for (int i = 0; i < 35; i++)
        {
            double distAu = 0.7 + rng.NextDouble() * 4.5;
            double mass = (0.2 + rng.NextDouble() * 15.0) * PhysicalConstants.EarthMass;
            double radius = PhysicalConstants.EarthRadius * Math.Cbrt(mass / PhysicalConstants.EarthMass);
            double inc = (rng.NextDouble() - 0.5) * 16.0;
            double ecc = rng.NextDouble() * 0.2;
            double angle = rng.NextDouble() * Math.Tau;
            Color col = new Color(
                0.55f + (float)rng.NextDouble() * 0.4f,
                0.55f + (float)rng.NextDouble() * 0.4f,
                0.65f + (float)rng.NextDouble() * 0.35f);

            AddOrbiter(sim, $"Planetesimal {i + 1}", mass, radius,
                distAu * PhysicalConstants.AU, centralMass, inc, ecc, angle, col);
        }
    }

    private static void LoadBinaryStarsDisk(GravitySimulation sim)
    {
        double m1 = 1.4 * PhysicalConstants.SolarMass;
        double m2 = 0.8 * PhysicalConstants.SolarMass;
        double totalM = m1 + m2;
        double separation = 0.6 * PhysicalConstants.AU;

        double r1 = separation * (m2 / totalM);
        double r2 = separation * (m1 / totalM);
        double vRel = Math.Sqrt(PhysicalConstants.G * totalM / separation);
        double v1 = vRel * (m2 / totalM);
        double v2 = vRel * (m1 / totalM);

        sim.AddBody("Primary Star", m1, 1.2 * PhysicalConstants.SolarRadius,
            new Vector3D(-r1, 0, 0), new Vector3D(0, 0, -v1), new Color(1.0f, 0.86f, 0.55f),
            isEmissive: true, recomputeAccelerations: false);
        sim.AddBody("Secondary Star", m2, 0.85 * PhysicalConstants.SolarRadius,
            new Vector3D(r2, 0, 0), new Vector3D(0, 0, v2), new Color(1.0f, 0.58f, 0.38f),
            isEmissive: true, recomputeAccelerations: false);

        var rng = new Random(1337);
        for (int i = 0; i < 30; i++)
        {
            double distAu = 1.6 + rng.NextDouble() * 3.0;
            double mass = (0.5 + rng.NextDouble() * 40.0) * PhysicalConstants.EarthMass;
            double radius = PhysicalConstants.EarthRadius * Math.Cbrt(mass / PhysicalConstants.EarthMass);
            double inc = (rng.NextDouble() - 0.5) * 10.0;
            double ecc = rng.NextDouble() * 0.1;
            double angle = rng.NextDouble() * Math.Tau;
            Color col = new Color(0.45f, 0.78f, 0.96f);

            AddOrbiter(sim, $"Body {i + 1}", mass, radius,
                distAu * PhysicalConstants.AU, totalM, inc, ecc, angle, col);
        }
    }

    private static void LoadProtoAccretionDisk(GravitySimulation sim)
    {
        double centralMass = 10.0 * PhysicalConstants.SolarMass;
        sim.AddBody("Central Core (10 M_sun)", centralMass, 3.0 * PhysicalConstants.SolarRadius,
            Vector3D.Zero, Vector3D.Zero, new Color(0.85f, 0.92f, 1.0f),
            isEmissive: true, isCompactObject: true, recomputeAccelerations: false);

        var rng = new Random(2026);
        for (int i = 0; i < 100; i++)
        {
            double distAu = 0.5 + Math.Pow(rng.NextDouble(), 1.3) * 5.0;
            double mass = (0.5 + rng.NextDouble() * 300.0) * PhysicalConstants.EarthMass;
            double radius = PhysicalConstants.EarthRadius * Math.Cbrt(mass / PhysicalConstants.EarthMass);
            double inc = (rng.NextDouble() - 0.5) * 8.0;
            double ecc = rng.NextDouble() * 0.15;
            double angle = rng.NextDouble() * Math.Tau;

            // Inner bodies warmer, outer bodies cooler.
            float t = (float)Math.Clamp((distAu - 0.5) / 5.0, 0.0, 1.0);
            Color col = new Color(1.0f, 0.45f, 0.25f).Lerp(new Color(0.35f, 0.7f, 1.0f), t);

            AddOrbiter(sim, $"Clump {i + 1}", mass, radius,
                distAu * PhysicalConstants.AU, centralMass, inc, ecc, angle, col);
        }
    }

    private static void AddOrbiter(
        GravitySimulation sim,
        string name,
        double massKg,
        double radiusMeters,
        double semiMajorAxisMeters,
        double centralMassKg,
        double inclinationDeg,
        double eccentricity,
        double angleRad,
        Color color)
    {
        // Start at periapsis r_p = a * (1 - e), speed v_p = sqrt(G*M*(1+e) / r_p).
        double rPeri = semiMajorAxisMeters * (1.0 - eccentricity);
        double vPeri = Math.Sqrt(PhysicalConstants.G * centralMassKg * (1.0 + eccentricity) / rPeri);

        double incRad = inclinationDeg * (Math.PI / 180.0);
        double cosA = Math.Cos(angleRad);
        double sinA = Math.Sin(angleRad);
        double cosI = Math.Cos(incRad);
        double sinI = Math.Sin(incRad);

        // Orbital plane position (x, 0, z) rotated around X by inclination.
        Vector3D pos = new(
            rPeri * cosA,
            rPeri * sinA * sinI,
            rPeri * sinA * cosI);

        Vector3D vel = new(
            -vPeri * sinA,
            vPeri * cosA * sinI,
            vPeri * cosA * cosI);

        sim.AddBody(name, massKg, radiusMeters, pos, vel, color,
            isEmissive: false, recomputeAccelerations: false);
    }
}
