using System;

namespace Quasar.Simulation;

/// <summary>
/// Astrophysical constants in SI units (meters, kilograms, seconds).
/// </summary>
public static class PhysicalConstants
{
    public const double G = 6.67430e-11;              // m^3 kg^-1 s^-2
    public const double SpeedOfLight = 299792458.0;   // m/s
    public const double ProtonMass = 1.6726219e-27;   // kg
    public const double ThomsonCrossSection = 6.6524587e-29; // m^2

    public const double SolarMass = 1.98847e30;       // kg
    public const double SolarLuminosity = 3.828e26;   // W
    public const double JupiterMass = 1.89813e27;     // kg
    public const double EarthMass = 5.9722e24;        // kg

    public const double SolarRadius = 6.9634e8;       // m
    public const double JupiterRadius = 6.9911e7;     // m
    public const double EarthRadius = 6.371e6;        // m

    public const double AU = 1.495978707e11;          // m
    public const double Day = 86400.0;                // s
    public const double Year = 31557600.0;            // s (Julian year, 365.25 days)

    /// <summary>
    /// Schwarzschild radius r_s = 2GM / c^2 in meters.
    /// </summary>
    public static double SchwarzschildRadius(double massKg) =>
        2.0 * G * massKg / (SpeedOfLight * SpeedOfLight);

    /// <summary>
    /// Circular orbital speed v = sqrt(GM / r) in m/s.
    /// </summary>
    public static double CircularOrbitSpeed(double centralMassKg, double radiusMeters) =>
        radiusMeters > 0.0 ? Math.Sqrt(G * centralMassKg / radiusMeters) : 0.0;

    /// <summary>
    /// Eddington luminosity L_Edd = 4 * pi * G * M * m_p * c / sigma_T in Watts.
    /// </summary>
    public static double EddingtonLuminosity(double massKg) =>
        4.0 * Math.PI * G * massKg * ProtonMass * SpeedOfLight / ThomsonCrossSection;

    /// <summary>
    /// Radiative accretion luminosity L = eta * M_dot * c^2 in Watts.
    /// </summary>
    public static double AccretionLuminosity(double mDotKgPerSec, double efficiency = 0.10) =>
        efficiency * mDotKgPerSec * SpeedOfLight * SpeedOfLight;

    /// <summary>
    /// Approximate Kerr radiative efficiency eta(a*) from 0.057 (a*=0) up to 0.42 (a*=1).
    /// </summary>
    public static double KerrEfficiency(double spinA)
    {
        double a = Math.Clamp(spinA, 0.0, 0.998);
        return 0.057 + 0.363 * Math.Pow(a, 2.2);
    }

    /// <summary>
    /// Prograde Kerr ISCO radius in units of r_s (3.0 at a*=0 down to ~0.62 at a*=0.998).
    /// </summary>
    public static double KerrIscoInRs(double spinA)
    {
        double a = Math.Clamp(spinA, 0.0, 0.998);
        return 3.0 - 2.38 * Math.Pow(a, 0.85);
    }
}
