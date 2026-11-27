using System;
using Godot;

namespace Quasar.View;

/// <summary>
/// Renders twin collimated relativistic polar jets (shader cones + 1,500-particle outflow stream)
/// driven by the black hole's Eddington ratio.
/// </summary>
public partial class RelativisticJetVisual : Node3D
{
    private const int JetParticleCount = 1500;

    private struct JetParticle
    {
        public Vector3 Pos;
        public Vector3 Vel;
        public float Age;
        public float MaxAge;
    }

    private MeshInstance3D _northJet = null!;
    private MeshInstance3D _southJet = null!;
    private ShaderMaterial? _jetMat;

    private MultiMeshInstance3D _jetParticlesMesh = null!;
    private readonly JetParticle[] _jetParticles = new JetParticle[JetParticleCount];
    private readonly Random _rng = new(777);

    private double _visualTime;
    private float _smoothedPower;

    public override void _Ready()
    {
        Shader? jetShader = ResourceLoader.Load<Shader>("res://Shaders/relativistic_jet.gdshader");
        if (jetShader != null)
        {
            _jetMat = new ShaderMaterial { Shader = jetShader };
        }

        var coneMesh = new CylinderMesh
        {
            TopRadius = 0.22f,
            BottomRadius = 0.022f,
            Height = 5.5f,
            RadialSegments = 24,
            Rings = 8,
            CapTop = false,
            CapBottom = false
        };

        _northJet = new MeshInstance3D
        {
            Name = "NorthJet",
            Mesh = coneMesh,
            MaterialOverride = _jetMat,
            Position = new Vector3(0.0f, 2.75f, 0.0f),
            SortingOffset = 5.0f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_northJet);

        _southJet = new MeshInstance3D
        {
            Name = "SouthJet",
            Mesh = coneMesh,
            MaterialOverride = _jetMat,
            Position = new Vector3(0.0f, -2.75f, 0.0f),
            RotationDegrees = new Vector3(180.0f, 0.0f, 0.0f),
            SortingOffset = 5.0f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_southJet);

        SetupJetParticles();
        Visible = false;
    }

    public override void _Process(double delta)
    {
        _visualTime += delta;
        if (!Visible)
        {
            return;
        }

        if (_jetMat != null)
        {
            _jetMat.SetShaderParameter("time_sec", (float)_visualTime);
        }

        UpdateJetParticles((float)delta);
    }

    public void SyncFromQuasar(Vector3 bhWorldPos, double eddingtonRatio, bool hasBlackHole, bool jetsEnabled, double delta)
    {
        if (!hasBlackHole || !jetsEnabled)
        {
            Visible = false;
            _smoothedPower = 0.0f;
            return;
        }

        GlobalPosition = bhWorldPos;

        float targetPower = eddingtonRatio > 0.0001
            ? Mathf.Clamp((float)(Math.Sqrt(eddingtonRatio) * 1.45), 0.15f, 2.5f)
            : 0.0f;

        float t = 1.0f - Mathf.Exp(-3.0f * (float)delta);
        _smoothedPower = Mathf.Lerp(_smoothedPower, targetPower, t);

        Visible = _smoothedPower > 0.01f;
        if (Visible && _jetMat != null)
        {
            _jetMat.SetShaderParameter("jet_power", _smoothedPower);
            float lengthScale = Mathf.Clamp(0.6f + _smoothedPower * 0.65f, 0.6f, 2.0f);
            Scale = new Vector3(1.0f, lengthScale, 1.0f);
        }
    }

    private void SetupJetParticles()
    {
        var sphere = new SphereMesh
        {
            Radius = 0.0055f,
            Height = 0.011f,
            RadialSegments = 6,
            Rings = 3
        };
        sphere.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true
        };

        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            InstanceCount = JetParticleCount,
            Mesh = sphere
        };

        _jetParticlesMesh = new MultiMeshInstance3D
        {
            Name = "JetParticleStream",
            Multimesh = mm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_jetParticlesMesh);

        for (int i = 0; i < JetParticleCount; i++)
        {
            RespawnJetParticle(ref _jetParticles[i], randomAge: true);
        }
    }

    private void UpdateJetParticles(float dt)
    {
        MultiMesh mm = _jetParticlesMesh.Multimesh;
        float speedScale = 0.7f + _smoothedPower * 0.8f;

        for (int i = 0; i < JetParticleCount; i++)
        {
            ref JetParticle p = ref _jetParticles[i];
            p.Age += dt * speedScale;
            if (p.Age >= p.MaxAge)
            {
                RespawnJetParticle(ref p, randomAge: false);
            }
            p.Pos += p.Vel * (dt * speedScale);

            float lifeFrac = p.Age / p.MaxAge;
            float fade = (1.0f - lifeFrac) * Mathf.Clamp(_smoothedPower, 0.0f, 1.5f);
            float scale = (1.0f - lifeFrac * 0.5f) * Mathf.Clamp(_smoothedPower, 0.2f, 1.4f);

            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * scale), p.Pos));
            Color c = new Color(0.75f, 0.90f, 1.0f).Lerp(new Color(0.35f, 0.52f, 1.0f), lifeFrac);
            mm.SetInstanceColor(i, new Color(c.R * fade * 2.2f, c.G * fade * 2.2f, c.B * fade * 2.4f, 1.0f));
        }
    }

    private void RespawnJetParticle(ref JetParticle p, bool randomAge)
    {
        float sign = _rng.NextDouble() < 0.5 ? 1.0f : -1.0f;
        float angle = (float)(_rng.NextDouble() * Math.Tau);
        float rBase = (float)(_rng.NextDouble() * 0.025);

        p.Pos = new Vector3(Mathf.Cos(angle) * rBase, sign * 0.04f, Mathf.Sin(angle) * rBase);

        float speedY = 2.6f + (float)_rng.NextDouble() * 3.2f;
        float spread = 0.035f + (float)_rng.NextDouble() * 0.05f;
        p.Vel = new Vector3(Mathf.Cos(angle) * spread, sign * speedY, Mathf.Sin(angle) * spread);

        p.MaxAge = 0.85f + (float)_rng.NextDouble() * 0.85f;
        p.Age = randomAge ? (float)_rng.NextDouble() * p.MaxAge : 0.0f;
    }
}
