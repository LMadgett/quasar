using System;
using System.Threading.Tasks;

namespace Quasar.Simulation;

/// <summary>
/// Axisymmetric special-relativistic hydrodynamics of a jet drilling into a beta-model intergalactic medium.
///
/// Units: c = 1, length in AU (scene units), time in AU/c, density in units of the central IGM density.
/// Solved in cylindrical (R, z) for one hemisphere (the counter-jet is its mirror image).
/// The grid is geometrically stretched: cells are tiny at the nozzle / axis (so the beam is launched tight, a
/// fraction of an AU wide) and grow outward, so the jet can then expand freely into the lobes.
///
/// Conserved: D, S_R, S_z, tau  (+ passive tracers D*f, D*age).
///   f   = fraction of jet material (1 in the beam, 0 in the IGM)
///   age = time since the plasma left the nozzle
/// Scheme: MUSCL (minmod) + HLL + SSP-RK2, ideal gas with Gamma = 4/3, geometric source p/R.
/// Nothing about the lobes, hotspot, cocoon or backflow is prescribed; it all emerges from the fluid equations.
/// </summary>
public sealed class JetSimulation
{
    const double Gam = 4.0 / 3.0;
    const int NG = 2;
    const double DMin = 1e-9, PMin = 1e-12;
    const double Vmax2 = 1.0 - 1.0 / (40.0 * 40.0);   // Lorentz factor cap 40
    const double Cfl = 0.3;

    struct Q
    {
        public double A, B, C, D, E, F;
        public static Q operator +(Q x, Q y) => new Q { A = x.A + y.A, B = x.B + y.B, C = x.C + y.C, D = x.D + y.D, E = x.E + y.E, F = x.F + y.F };
        public static Q operator -(Q x, Q y) => new Q { A = x.A - y.A, B = x.B - y.B, C = x.C - y.C, D = x.D - y.D, E = x.E - y.E, F = x.F - y.F };
        public static Q operator *(double s, Q x) => new Q { A = s * x.A, B = s * x.B, C = s * x.C, D = s * x.D, E = s * x.E, F = s * x.F };
    }

    static double MinMod(double a, double b) => a * b > 0 ? (Math.Abs(a) < Math.Abs(b) ? a : b) : 0.0;
    static Q MinMod(Q a, Q b) => new Q
    {
        A = MinMod(a.A, b.A), B = MinMod(a.B, b.B), C = MinMod(a.C, b.C),
        D = MinMod(a.D, b.D), E = MinMod(a.E, b.E), F = MinMod(a.F, b.F)
    };

    // ---- public configuration -------------------------------------------------------------------
    public int NR { get; }
    public int NZ { get; }
    /// <summary>Smallest cell size (sets the time step).</summary>
    public double Cell { get; private set; }
    public double FirstCellR { get; }
    public double GrowthR { get; }
    public double FirstCellZ { get; }
    public double GrowthZ { get; }
    public double CoreRadius { get; }
    public double BetaIndex { get; }
    public double AmbientTemperature { get; }
    public double NozzleRadius { get; }
    public double JetLorentz { get; }
    public double JetDensity { get; }
    public double JetPressure { get; }

    /// <summary>Scales nozzle density and pressure (jet power).  Driven by the accretion disk.</summary>
    public double PowerScale { get; set; } = 1.0;
    public double Time { get; private set; }
    public long Steps { get; private set; }
    public double TimeStep => Cfl * Cell;
    public double DomainRadius { get; private set; }
    public double DomainHeight { get; private set; }

    // ---- state ----------------------------------------------------------------------------------
    readonly int _nr, _nz, _n;
    readonly double[] _cR, _dR, _cz, _dz;
    Q[] _w, _w1, _u, _u0, _u1, _l, _fr, _fz, _sr, _sz;

    public JetSimulation(int physR = 67, int physZ = 101, double firstCellR = 0.05, double growthR = 1.05,
                         double firstCellZ = 0.1, double growthZ = 1.035, double nozzleRadius = 0.25,
                         double coreRadius = 40.0, double beta = 0.6, double ambientTemperature = 1e-5,
                         double jetLorentz = 5.0, double jetDensity = 4e-4, double jetPressure = 8e-5,
                         double igmDensity = 1.0)
    {
        NR = physR + 2 * NG; NZ = physZ + 2 * NG;
        _nr = NR; _nz = NZ; _n = NR * NZ;
        FirstCellR = firstCellR; GrowthR = growthR; FirstCellZ = firstCellZ; GrowthZ = growthZ;
        _cR = new double[NR]; _dR = new double[NR]; _cz = new double[NZ]; _dz = new double[NZ];
        BuildAxis(physR, firstCellR, growthR, _cR, _dR);
        BuildAxis(physZ, firstCellZ, growthZ, _cz, _dz);
        DomainRadius = _cR[NR - NG - 1] + 0.5 * _dR[NR - NG - 1];
        DomainHeight = _cz[NZ - NG - 1] + 0.5 * _dz[NZ - NG - 1];
        double dmin = double.MaxValue;
        for (int i = 0; i < NR; i++) dmin = Math.Min(dmin, _dR[i]);
        for (int j = 0; j < NZ; j++) dmin = Math.Min(dmin, _dz[j]);
        Cell = dmin;
        NozzleRadius = nozzleRadius; CoreRadius = coreRadius; BetaIndex = beta;
        AmbientTemperature = ambientTemperature; JetLorentz = jetLorentz; JetDensity = jetDensity; JetPressure = jetPressure;
        _w = new Q[_n]; _w1 = new Q[_n]; _u = new Q[_n]; _u0 = new Q[_n]; _u1 = new Q[_n];
        _l = new Q[_n]; _fr = new Q[_n]; _fz = new Q[_n]; _sr = new Q[_n]; _sz = new Q[_n];
        Reset(igmDensity);
    }

    /// <summary>Cell centres / widths for n physical cells with geometric growth, plus mirrored inner and replicated outer ghosts.</summary>
    static void BuildAxis(int n, double d0, double g, double[] c, double[] d)
    {
        double face = 0.0, w = d0;
        for (int k = 0; k < n; k++)
        {
            c[NG + k] = face + 0.5 * w; d[NG + k] = w;
            face += w; w *= g;
        }
        for (int k = 0; k < NG; k++)
        {
            c[NG - 1 - k] = -c[NG + k]; d[NG - 1 - k] = d[NG + k];
            c[NG + n + k] = c[NG + n - 1] + d[NG + n - 1] * (k + 1);
            d[NG + n + k] = d[NG + n - 1];
        }
    }

    int Ix(int i, int j) => i * _nz + j;

    /// <summary>Restart with a fresh ambient medium.  <paramref name="igmDensity"/> multiplies the IGM density (and pressure).</summary>
    public void Reset(double igmDensity)
    {
        igmDensity = Math.Max(igmDensity, 1e-3);
        for (int i = 0; i < _nr; i++)
            for (int j = 0; j < _nz; j++)
            {
                double R = _cR[i], z = _cz[j];
                double r2 = R * R + z * z;
                double rho = igmDensity * Math.Pow(1.0 + r2 / (CoreRadius * CoreRadius), -1.5 * BetaIndex);
                _w[Ix(i, j)] = new Q { A = rho, B = 0, C = 0, D = rho * AmbientTemperature, E = 0, F = 0 };
            }
        for (int k = 0; k < _n; k++) _u[k] = PrimToCons(_w[k]);
        Time = 0; Steps = 0;
    }

    // ---- microphysics ---------------------------------------------------------------------------
    static Q PrimToCons(in Q w)
    {
        double v2 = Math.Min(w.B * w.B + w.C * w.C, Vmax2);
        double W = 1.0 / Math.Sqrt(1.0 - v2);
        double h = 1.0 + Gam / (Gam - 1.0) * w.D / w.A;
        double D = w.A * W;
        double rhw2 = w.A * h * W * W;
        return new Q { A = D, B = rhw2 * w.B, C = rhw2 * w.C, D = rhw2 - w.D - D, E = D * w.E, F = D * w.F };
    }

    static Q ConsToPrim(in Q u, double pGuess)
    {
        double D = Math.Max(u.A, DMin);
        double S2 = u.B * u.B + u.C * u.C;
        double plo = Math.Max(PMin, Math.Sqrt(S2) - u.D - D) * (1 + 1e-10) + 1e-14;
        double p = Math.Max(pGuess, plo);
        for (int it = 0; it < 60; it++)
        {
            double E = u.D + D + p;
            double v2 = Math.Min(S2 / (E * E), Vmax2);
            double W = 1.0 / Math.Sqrt(1.0 - v2);
            double rho = D / W;
            double eps = (u.D + D * (1.0 - W) + p * (1.0 - W * W)) / (D * W);
            double peos = (Gam - 1.0) * rho * eps;
            double fp = peos - p;
            double pe = Math.Max(peos, 0.0);
            double hh = 1.0 + Gam / (Gam - 1.0) * pe / rho;
            double cs2 = Gam * pe / (rho * hh);
            double dfdp = v2 * cs2 - 1.0;
            double pn = Math.Max(p - fp / dfdp, plo);
            double err = Math.Abs(pn - p) / Math.Max(pn, 1e-30);
            p = pn;
            if (err < 1e-11) break;
        }
        double Ef = u.D + D + p;
        double v2f = Math.Min(S2 / (Ef * Ef), Vmax2);
        double Wf = 1.0 / Math.Sqrt(1.0 - v2f);
        double rhof = Math.Max(D / Wf, DMin);
        double vR = u.B / Ef, vz = u.C / Ef;
        double vm2 = vR * vR + vz * vz;
        if (vm2 > Vmax2)
        {
            double sc = Math.Sqrt(Vmax2 / vm2);
            vR *= sc; vz *= sc;
        }
        return new Q
        {
            A = rhof, B = vR, C = vz, D = Math.Max(p, PMin),
            E = Math.Clamp(u.E / D, 0.0, 1.0),
            F = Math.Clamp(u.F / D, 0.0, 1e9)
        };
    }

    static Q Floor(Q w)
    {
        w.A = Math.Max(w.A, DMin);
        w.D = Math.Max(w.D, PMin);
        double v2 = w.B * w.B + w.C * w.C;
        if (v2 > Vmax2)
        {
            double sc = Math.Sqrt(Vmax2 / v2);
            w.B *= sc; w.C *= sc;
        }
        return w;
    }

    static void Flux(in Q w, int dir, out Q F, out Q U)
    {
        double v2 = Math.Min(w.B * w.B + w.C * w.C, Vmax2);
        double W = 1.0 / Math.Sqrt(1.0 - v2);
        double h = 1.0 + Gam / (Gam - 1.0) * w.D / w.A;
        double D = w.A * W;
        double rhw2 = w.A * h * W * W;
        double SR = rhw2 * w.B, Sz = rhw2 * w.C;
        double vn = dir == 0 ? w.B : w.C;
        double tau = rhw2 - w.D - D;
        double FD = D * vn;
        F = new Q
        {
            A = FD,
            B = SR * vn + (dir == 0 ? w.D : 0.0),
            C = Sz * vn + (dir == 1 ? w.D : 0.0),
            D = (tau + w.D) * vn,
            E = FD * w.E,
            F = FD * w.F
        };
        U = new Q { A = D, B = SR, C = Sz, D = tau, E = D * w.E, F = D * w.F };
    }

    static void WaveSpeeds(in Q w, int dir, out double lm, out double lp)
    {
        double v2 = Math.Min(w.B * w.B + w.C * w.C, Vmax2);
        double h = 1.0 + Gam / (Gam - 1.0) * w.D / w.A;
        double cs2 = Gam * w.D / (w.A * h);
        double vn = dir == 0 ? w.B : w.C;
        double disc = Math.Sqrt(Math.Max((1 - v2) * (1 - v2 * cs2 - vn * vn * (1 - cs2)), 0.0));
        double den = 1 - v2 * cs2;
        double cs = Math.Sqrt(cs2);
        lm = (vn * (1 - cs2) - cs * disc) / den;
        lp = (vn * (1 - cs2) + cs * disc) / den;
    }

    static Q Hll(Q wL, Q wR, int dir)
    {
        wL = Floor(wL); wR = Floor(wR);
        Flux(wL, dir, out var FL, out var UL);
        Flux(wR, dir, out var FR, out var UR);
        WaveSpeeds(wL, dir, out var lmL, out var lpL);
        WaveSpeeds(wR, dir, out var lmR, out var lpR);
        double lm = Math.Min(Math.Min(lmL, lmR), 0.0);
        double lp = Math.Max(Math.Max(lpL, lpR), 0.0);
        double inv = 1.0 / Math.Max(lp - lm, 1e-12);
        return inv * ((lp * FL) - (lm * FR) + (lp * lm * (UR - UL)));
    }

    // ---- boundaries -----------------------------------------------------------------------------
    void FillGhosts(Q[] w)
    {
        int g = NG;
        // axis: mirror, radial velocity flips
        for (int k = 0; k < g; k++)
            for (int j = 0; j < _nz; j++)
            {
                var c = w[Ix(g + k, j)]; c.B = -c.B;
                w[Ix(g - 1 - k, j)] = c;
            }
        // outer R and top z: outflow
        for (int k = 0; k < g; k++)
        {
            for (int j = 0; j < _nz; j++) w[Ix(_nr - 1 - k, j)] = w[Ix(_nr - g - 1, j)];
            for (int i = 0; i < _nr; i++) w[Ix(i, _nz - 1 - k)] = w[Ix(i, _nz - g - 1)];
        }
        // equatorial plane z = 0: mirror (vz flips) + the nozzle
        double vj = Math.Sqrt(1.0 - 1.0 / (JetLorentz * JetLorentz));
        double scale = PowerScale;
        for (int k = 0; k < g; k++)
            for (int i = 0; i < _nr; i++)
            {
                var c = w[Ix(i, g + k)]; c.C = -c.C;
                double R = _cR[i];
                if (scale > 0 && R < NozzleRadius)
                    c = new Q { A = JetDensity * scale, B = 0, C = vj, D = Math.Max(JetPressure * scale, PMin), E = 1.0, F = 0.0 };
                w[Ix(i, g - 1 - k)] = c;
            }
    }

    // ---- right-hand side ------------------------------------------------------------------------
    void Rhs(Q[] w, Q[] L)
    {
        FillGhosts(w);
        int nr = _nr, nz = _nz;

        Parallel.For(1, nr - 1, i =>
        {
            for (int j = 1; j < nz - 1; j++)
            {
                int c = Ix(i, j);
                // slopes per unit length (non-uniform spacing)
                _sr[c] = MinMod((1.0 / (_cR[i] - _cR[i - 1])) * (w[c] - w[Ix(i - 1, j)]),
                                (1.0 / (_cR[i + 1] - _cR[i])) * (w[Ix(i + 1, j)] - w[c]));
                _sz[c] = MinMod((1.0 / (_cz[j] - _cz[j - 1])) * (w[c] - w[Ix(i, j - 1)]),
                                (1.0 / (_cz[j + 1] - _cz[j])) * (w[Ix(i, j + 1)] - w[c]));
            }
        });

        Parallel.For(1, nr - 2, i =>
        {
            for (int j = 1; j < nz - 1; j++)
            {
                int a = Ix(i, j), b = Ix(i + 1, j);
                _fr[a] = Hll(w[a] + (0.5 * _dR[i]) * _sr[a], w[b] - (0.5 * _dR[i + 1]) * _sr[b], 0);
            }
        });
        Parallel.For(1, nr - 1, i =>
        {
            for (int j = 1; j < nz - 2; j++)
            {
                int a = Ix(i, j), b = Ix(i, j + 1);
                _fz[a] = Hll(w[a] + (0.5 * _dz[j]) * _sz[a], w[b] - (0.5 * _dz[j + 1]) * _sz[b], 1);
            }
        });

        Parallel.For(NG, nr - NG, i =>
        {
            double Rp = _cR[i] + 0.5 * _dR[i], Rm = _cR[i] - 0.5 * _dR[i];
            double vol = 0.5 * (Rp * Rp - Rm * Rm);             // annulus area / (2 pi)
            for (int j = NG; j < nz - NG; j++)
            {
                int c = Ix(i, j);
                Q l = (-1.0 / vol) * ((Rp * _fr[c]) - (Rm * _fr[Ix(i - 1, j)]))
                    - (1.0 / _dz[j]) * (_fz[c] - _fz[Ix(i, j - 1)]);
                l.B += w[c].D * (Rp - Rm) / vol;                  // geometric pressure source
                double v2 = Math.Min(w[c].B * w[c].B + w[c].C * w[c].C, Vmax2);
                l.F += w[c].A / Math.Sqrt(1.0 - v2);              // age grows at dt: d(D*age)/dt = D
                L[c] = l;
            }
        });
    }

    // ---- time stepping --------------------------------------------------------------------------
    public void Step()
    {
        double dt = TimeStep;
        int n = _n;
        Array.Copy(_u, _u0, n);

        Rhs(_w, _l);
        Parallel.For(0, n, k => _u1[k] = _u0[k] + dt * _l[k]);
        Parallel.For(0, n, k => _w1[k] = ConsToPrim(_u1[k], _w[k].D));

        Rhs(_w1, _l);
        Parallel.For(0, n, k => _u[k] = 0.5 * _u0[k] + 0.5 * (_u1[k] + dt * _l[k]));
        Parallel.For(0, n, k =>
        {
            var w = ConsToPrim(_u[k], _w1[k].D);
            _w[k] = w;
            _u[k] = PrimToCons(w);
        });

        Time += dt;
        Steps++;
    }

    // ---- read-back for rendering / stats --------------------------------------------------------
    /// <summary>Primitive state of physical cell (iR, iz) as (rho, p, jetFraction, age).</summary>
    public void GetCell(int iR, int iz, out double rho, out double p, out double f, out double age)
    {
        var w = _w[Ix(iR + NG, iz + NG)];
        rho = w.A; p = w.D; f = w.E; age = w.F;
    }

    public int PhysR => NR - 2 * NG;
    public int PhysZ => NZ - 2 * NG;

    /// <summary>Furthest height (AU) on the axis where jet material (f > 0.5) is found: the hotspot / head position.</summary>
    public double HeadDistance
    {
        get
        {
            for (int j = NZ - NG - 1; j >= NG; j--)
                for (int i = NG; i < NG + 3; i++)
                    if (_w[Ix(i, j)].E > 0.5) return _cz[j] + 0.5 * _dz[j];
            return 0.0;
        }
    }

    /// <summary>Total energy (arbitrary units, c = 1) of jet-contaminated gas in one hemisphere.</summary>
    public double CocoonEnergy
    {
        get
        {
            double e = 0;
            for (int i = NG; i < _nr - NG; i++)
            {
                double R = _cR[i];
                for (int j = NG; j < _nz - NG; j++)
                {
                    var w = _w[Ix(i, j)];
                    if (w.E < 0.1) continue;
                    e += _u[Ix(i, j)].D * w.E * 2.0 * Math.PI * R * _dR[i] * _dz[j];
                }
            }
            return e;
        }
    }
}
