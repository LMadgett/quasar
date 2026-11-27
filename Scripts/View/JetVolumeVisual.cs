using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Drives <see cref="JetSimulation"/> (relativistic hydrodynamics of the jet in the IGM) and renders the result as an
/// optically thin synchrotron volume.  The simulation runs on its own accelerated clock.
/// </summary>
public partial class JetVolumeVisual : Node3D
{
    JetSimulation _sim = null!;
    MeshInstance3D _box = null!;
    ShaderMaterial _mat = null!;
    ImageTexture? _tex;
    Image? _img;
    float[] _data = Array.Empty<float>();
    readonly Stopwatch _clock = new();
    double _peak = 1e-12;
    double _igm = 1.0;
    bool _dirty = true;

    /// <summary>Simulation steps attempted per rendered frame (also capped by a wall-clock budget).</summary>
    public int StepsPerFrame { get; set; } = 40;
    public double BudgetMs { get; set; } = 9.0;
    public double IgmDensity
    {
        get => _igm;
        set { if (Math.Abs(value - _igm) > 1e-9) { _igm = value; Restart(); } }
    }
    public double HeadDistanceAu => _sim.HeadDistance;
    public double SimTime => _sim.Time;
    public double PowerScale => _sim.PowerScale;
    public double DomainHeightAu => _sim.DomainHeight;
    public bool Finished => _sim.HeadDistance > 0.9 * _sim.DomainHeight;

    public override void _Ready()
    {
        _sim = new JetSimulation(igmDensity: _igm);
        _data = new float[_sim.PhysR * _sim.PhysZ * 4];

        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/jet_volume.gdshader") };
        _mat.SetShaderParameter("extent", new Vector2((float)_sim.DomainRadius, (float)_sim.DomainHeight));
        _mat.SetShaderParameter("d0", new Vector2((float)_sim.FirstCellR, (float)_sim.FirstCellZ));
        _mat.SetShaderParameter("growth", new Vector2((float)_sim.GrowthR, (float)_sim.GrowthZ));
        _mat.SetShaderParameter("ncell", new Vector2(_sim.PhysR, _sim.PhysZ));
        _box = new MeshInstance3D
        {
            Name = "JetVolumeBox",
            Mesh = new BoxMesh { Size = new Vector3((float)(2 * _sim.DomainRadius), (float)(2 * _sim.DomainHeight), (float)(2 * _sim.DomainRadius)) },
            MaterialOverride = _mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_box);
    }

    public void Restart()
    {
        _sim?.Reset(_igm);
        _peak = 1e-12;
        _dirty = true;
    }

    public void Sync(Vector3 bhPos, double eddingtonRatio, double spin, bool hasBlackHole, bool enabled, bool paused)
    {
        if (!hasBlackHole || !enabled) { Visible = false; return; }
        Visible = true;
        GlobalPosition = bhPos;

        // Blandford-Znajek-like coupling: jet power rises with spin^2 and accretion rate.
        double power = Math.Sqrt(Math.Max(eddingtonRatio, 0.0)) * 1.45 * (0.25 + 0.75 * spin * spin);
        _sim.PowerScale = Math.Clamp(power, 0.15, 2.5);

        if (!paused && !Finished)
        {
            _clock.Restart();
            for (int i = 0; i < StepsPerFrame; i++)
            {
                _sim.Step();
                _dirty = true;
                if (_clock.Elapsed.TotalMilliseconds > BudgetMs) break;
            }
        }
        if (_dirty) { Upload(); _dirty = false; }
    }

    void Upload()
    {
        int nR = _sim.PhysR, nZ = _sim.PhysZ;
        double peak = 0.0;
        for (int j = 0; j < nZ; j++)
            for (int i = 0; i < nR; i++)
            {
                _sim.GetCell(i, j, out double rho, out double p, out double f, out double age);
                double e = f * Math.Pow(p, 1.2);
                if (e > peak) peak = e;
                int c = (j * nR + i) * 4;
                _data[c] = (float)e;
                _data[c + 1] = (float)age;
                _data[c + 2] = (float)f;
                _data[c + 3] = (float)rho;
            }
        // slowly tracking normalisation so the picture keeps its dynamic range as the jet evolves
        _peak = peak > _peak ? 0.5 * _peak + 0.5 * peak : 0.98 * _peak + 0.02 * peak;
        byte[] bytes = MemoryMarshal.AsBytes(_data.AsSpan()).ToArray();
        if (_img == null)
        {
            _img = Image.CreateFromData(nR, nZ, false, Image.Format.Rgbaf, bytes);
            _tex = ImageTexture.CreateFromImage(_img);
        }
        else
        {
            _img.SetData(nR, nZ, false, Image.Format.Rgbaf, bytes);
            _tex!.Update(_img);
        }
        _mat.SetShaderParameter("data", _tex);
        _mat.SetShaderParameter("gain", (float)(1.0 / Math.Max(_peak, 1e-30)));
    }
}
