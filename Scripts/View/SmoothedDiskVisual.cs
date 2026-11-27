using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Continuous (SPH-style) rendering of the particle accretion disk.
///
/// Particles are deposited on a log-polar grid and the field is reconstructed with an *adaptive* kernel: in every
/// cell the smoothing length is the smallest one (of a ladder of triangular kernels) that still contains about
/// <see cref="NeighbourTarget"/> particles, exactly the "h from local number density" rule of gather-SPH.
/// Dense inner regions therefore keep fine detail (spiral wakes, gaps carved by the perturber) while the sparse
/// outer disk is smoothed more heavily instead of showing individual particles.
/// The result (density contrast, temperature, scale height) is uploaded as a float texture and drawn as a
/// continuous, optically-thick-with-coverage surface by <c>smooth_disk.gdshader</c>.
/// </summary>
public partial class SmoothedDiskVisual : Node3D
{
    public const int NPhi = 384;
    public const int NRad = 192;
    public double NeighbourTarget { get; set; } = 40.0;
    public float Intensity { get; set; } = 2.4f;
    public float OpticalDepth { get; set; } = 1.6f;

    static readonly int[] Ladder = { 0, 1, 2, 4, 8, 16, 32 };   // kernel half-width in phi cells

    ShaderMaterial[] _mats = null!;
    ImageTexture? _tex;
    Image? _img;
    float[] _texData = new float[NPhi * NRad * 4];

    readonly float[] _cnt = new float[NPhi * NRad];
    readonly float[] _sT = new float[NPhi * NRad];
    readonly float[] _sY2 = new float[NPhi * NRad];
    readonly float[][] _lvCnt = new float[Ladder.Length][];
    readonly float[][] _lvT = new float[Ladder.Length][];
    readonly float[][] _lvY2 = new float[Ladder.Length][];
    readonly float[] _tmpA = new float[NPhi * NRad];
    readonly float[] _tmpB = new float[NPhi * NRad];
    readonly double[] _ringMean = new double[NRad];

    public override void _Ready()
    {
        for (int l = 0; l < Ladder.Length; l++)
        {
            _lvCnt[l] = new float[NPhi * NRad];
            _lvT[l] = new float[NPhi * NRad];
            _lvY2[l] = new float[NPhi * NRad];
        }

        var shader = GD.Load<Shader>("res://Shaders/smooth_disk.gdshader");
        var mesh = BuildMesh();
        _mats = new ShaderMaterial[3];
        for (int k = 0; k < 3; k++)
        {
            _mats[k] = new ShaderMaterial { Shader = shader };
            _mats[k].SetShaderParameter("layer", (float)(k - 1));
            _mats[k].SetShaderParameter("layer_weight", k == 1 ? 1.0f : 0.5f);
            var mi = new MeshInstance3D
            {
                Name = $"DiskSheet{k}",
                Mesh = mesh,
                MaterialOverride = _mats[k],
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                ExtraCullMargin = 4096.0f
            };
            AddChild(mi);
        }
    }

    static ArrayMesh BuildMesh()
    {
        int nx = NPhi + 1, ny = NRad + 1;
        var verts = new Vector3[nx * ny];
        var uvs = new Vector2[nx * ny];
        var idx = new int[NPhi * NRad * 6];
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int v = j * nx + i;
                verts[v] = Vector3.Zero;                       // real position is computed in the vertex shader
                uvs[v] = new Vector2((float)i / NPhi, (float)j / NRad);
            }
        int t = 0;
        for (int j = 0; j < NRad; j++)
            for (int i = 0; i < NPhi; i++)
            {
                int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                idx[t++] = a; idx[t++] = c; idx[t++] = b;
                idx[t++] = b; idx[t++] = c; idx[t++] = d;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.CustomAabb = new Aabb(new Vector3(-50, -50, -50), new Vector3(100, 100, 100));
        return mesh;
    }

    /// <summary>Rebuild the smoothed field from the particles and upload it.  Call once per frame while visible.</summary>
    public void SyncFromDisk(AccretionDisk disk, double metersToScene, Vector3 centreScene, bool visible)
    {
        Visible = visible;
        if (!visible || _mats == null || disk.Capacity == 0) { Visible = false; return; }
        GlobalPosition = centreScene;

        double rIn = Math.Max(disk.InnerRadiusMeters * metersToScene * 0.85, 1e-6);
        double rOut = Math.Max(disk.OuterRadiusMeters * metersToScene * 1.15, rIn * 1.5);
        double lnIn = Math.Log(rIn), dLn = (Math.Log(rOut) - lnIn) / NRad;
        double dPhi = 2.0 * Math.PI / NPhi;

        Array.Clear(_cnt); Array.Clear(_sT); Array.Clear(_sY2);

        // ---- deposit (cloud-in-cell in log r, phi) --------------------------------------------------
        ReadOnlySpan<AccretionDisk.Particle> ps = disk.Particles;
        double lSum = 0.0; int lN = 0;
        for (int n = 0; n < ps.Length; n++)
        {
            ref readonly var p = ref ps[n];
            if (!p.Alive) continue;
            double x = p.Position.X * metersToScene - centreScene.X;
            double y = p.Position.Y * metersToScene - centreScene.Y;
            double z = p.Position.Z * metersToScene - centreScene.Z;
            double r = Math.Sqrt(x * x + z * z);
            if (r <= rIn || r >= rOut) continue;
            double phi = Math.Atan2(z, x); if (phi < 0) phi += 2.0 * Math.PI;
            double fr = (Math.Log(r) - lnIn) / dLn - 0.5;
            double fp = phi / dPhi - 0.5;
            int ir = (int)Math.Floor(fr), ip = (int)Math.Floor(fp);
            double ar = fr - ir, ap = fp - ip;
            float T = (float)p.TemperatureKelvin, y2 = (float)(y * y);
            for (int a = 0; a < 2; a++)
            {
                int rr = ir + a; if (rr < 0 || rr >= NRad) continue;
                double wr = a == 0 ? 1 - ar : ar;
                for (int b = 0; b < 2; b++)
                {
                    int pp = ((ip + b) % NPhi + NPhi) % NPhi;
                    float w = (float)(wr * (b == 0 ? 1 - ap : ap));
                    int c = rr * NPhi + pp;
                    _cnt[c] += w; _sT[c] += w * T; _sY2[c] += w * y2;
                }
            }
            // orbital sense from specific angular momentum about the disk axis
            lSum += z * p.Velocity.X - x * p.Velocity.Z; lN++;
        }
        float spinSign = lSum >= 0 ? 1.0f : -1.0f;

        // ---- kernel ladder ---------------------------------------------------------------------------
        Array.Copy(_cnt, _lvCnt[0], _cnt.Length);
        Array.Copy(_sT, _lvT[0], _cnt.Length);
        Array.Copy(_sY2, _lvY2[0], _cnt.Length);
        Parallel.For(1, Ladder.Length, l =>
        {
            int kp = Ladder[l], kr = Math.Max(1, (int)Math.Round(kp * 0.6));
            float[] ta = new float[NPhi * NRad], tb = new float[NPhi * NRad];
            Triangular(_cnt, _lvCnt[l], ta, tb, kp, kr);
            Triangular(_sT, _lvT[l], ta, tb, kp, kr);
            Triangular(_sY2, _lvY2[l], ta, tb, kp, kr);
        });

        // ---- adaptive selection (smoothing length from local density) -------------------------------
        float[] dens = _tmpA;      // per-cell mean count after adaptive smoothing
        float[] temp = _tmpB;
        var hArr = new float[NPhi * NRad];
        double target = NeighbourTarget;
        Parallel.For(0, NRad, ir =>
        {
            for (int ip = 0; ip < NPhi; ip++)
            {
                int c = ir * NPhi + ip;
                int L = Ladder.Length - 1;
                double sPrev = 0.0;
                int lSel = L; double frac = 1.0;
                for (int l = 0; l < Ladder.Length; l++)
                {
                    int kp = Ladder[l], kr = l == 0 ? 0 : Math.Max(1, (int)Math.Round(kp * 0.6));
                    double nEff = (2 * kp + 1) * (2 * kr + 1) * (l == 0 ? 1.0 : 0.67);
                    double s = _lvCnt[l][c] * nEff;
                    if (s >= target)
                    {
                        lSel = l;
                        frac = l == 0 ? 1.0 : Math.Clamp((target - sPrev) / Math.Max(s - sPrev, 1e-9), 0.0, 1.0);
                        break;
                    }
                    sPrev = s;
                }
                int l0 = Math.Max(lSel - 1, 0);
                float f1 = (float)frac, f0 = 1.0f - f1;
                float n0 = _lvCnt[l0][c], n1 = _lvCnt[lSel][c];
                float m = f0 * n0 + f1 * n1;
                float st = f0 * _lvT[l0][c] + f1 * _lvT[lSel][c];
                float sy = f0 * _lvY2[l0][c] + f1 * _lvY2[lSel][c];
                dens[c] = m;
                temp[c] = m > 1e-6f ? st / m : 0f;
                hArr[c] = m > 1e-6f ? MathF.Sqrt(Math.Max(sy / m, 0f)) : 0f;
            }
        });

        // azimuthal mean density at each radius = reference profile, local contrast = density / reference
        Parallel.For(0, NRad, ir =>
        {
            double s = 0; for (int ip = 0; ip < NPhi; ip++) s += dens[ir * NPhi + ip];
            _ringMean[ir] = s / NPhi;
        });
        // the reference itself is smoothed radially so that real radial gaps still show up as contrast
        Parallel.For(0, NRad, ir =>
        {
            double refv = 0; double wsum = 0;
            for (int d = -12; d <= 12; d++)
            {
                int q = ir + d; if (q < 0 || q >= NRad) continue;
                double w = Math.Exp(-0.5 * d * d / 36.0);
                refv += w * _ringMean[q]; wsum += w;
            }
            refv = Math.Max(refv / wsum, 1e-4);
            for (int ip = 0; ip < NPhi; ip++)
            {
                int c = ir * NPhi + ip;
                float contrast = (float)(dens[c] / refv);
                _texData[c * 4 + 0] = contrast;
                float cT = MathF.Pow(Math.Clamp(contrast, 0.05f, 25f), 0.25f);
                _texData[c * 4 + 1] = temp[c] * cT;
                _texData[c * 4 + 2] = hArr[c];
                _texData[c * 4 + 3] = 1f;
            }
        });

        // ---- upload ----------------------------------------------------------------------------------
        byte[] bytes = MemoryMarshal.AsBytes(_texData.AsSpan()).ToArray();
        if (_img == null)
        {
            _img = Image.CreateFromData(NPhi, NRad, false, Image.Format.Rgbaf, bytes);
            _tex = ImageTexture.CreateFromImage(_img);
        }
        else
        {
            _img.SetData(NPhi, NRad, false, Image.Format.Rgbaf, bytes);
            _tex!.Update(_img);
        }
        foreach (var m in _mats)
        {
            m.SetShaderParameter("data", _tex);
            m.SetShaderParameter("r_in", (float)rIn);
            m.SetShaderParameter("r_out", (float)rOut);
            m.SetShaderParameter("spin_sign", spinSign);
            m.SetShaderParameter("intensity", Intensity);
            m.SetShaderParameter("tau_scale", OpticalDepth);
        }
    }

    // two box passes in each direction = triangular kernel, normalised (zero padding in radius, periodic in phi)
    static void Triangular(float[] src, float[] dst, float[] ta, float[] tb, int kp, int kr)
    {
        BoxPhi(src, ta, kp); BoxPhi(ta, tb, kp);
        BoxRad(tb, ta, kr); BoxRad(ta, dst, kr);
    }

    static void BoxPhi(float[] src, float[] dst, int k)
    {
        float inv = 1.0f / (2 * k + 1);
        Parallel.For(0, NRad, ir =>
        {
            int o = ir * NPhi;
            float s = 0;
            for (int d = -k; d <= k; d++) s += src[o + ((d % NPhi) + NPhi) % NPhi];
            for (int ip = 0; ip < NPhi; ip++)
            {
                dst[o + ip] = s * inv;
                s += src[o + (ip + k + 1) % NPhi] - src[o + (((ip - k) % NPhi) + NPhi) % NPhi];
            }
        });
    }

    static void BoxRad(float[] src, float[] dst, int k)
    {
        float inv = 1.0f / (2 * k + 1);
        Parallel.For(0, NPhi, ip =>
        {
            float s = 0;
            for (int d = 0; d <= k; d++) if (d < NRad) s += src[d * NPhi + ip];
            for (int ir = 0; ir < NRad; ir++)
            {
                dst[ir * NPhi + ip] = s * inv;
                int add = ir + k + 1, rem = ir - k;
                if (add < NRad) s += src[add * NPhi + ip];
                if (rem >= 0) s -= src[rem * NPhi + ip];
            }
        });
    }
}
