using System;
using System.Collections.Generic;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Renders a CelestialBody as a 3D sphere with optional emission and an orbit trail.
/// </summary>
public partial class BodyVisual : Node3D
{
    private const int MaxTrailPoints = 200;
    private const float MinTrailSampleDistance = 0.02f;

    public int BodyId { get; private set; }

    private MeshInstance3D _sphereMesh = null!;
    private MeshInstance3D? _lensingMesh;
    private ShaderMaterial? _lensingMaterial;
    private StandardMaterial3D _material = null!;
    private OmniLight3D? _starLight;
    private double _visualTime;

    private MeshInstance3D _trailMeshInstance = null!;
    private ImmediateMesh _trailMesh = null!;
    private readonly List<Vector3> _trailPoints = new(MaxTrailPoints);
    private Color _baseColor;
    private bool _trailsEnabled = true;

    public void Initialize(CelestialBody body, double metersToScene, bool exaggeratedRadius, bool trailsEnabled)
    {
        BodyId = body.Id;
        Name = $"Body_{body.Id}_{body.Name}";
        _baseColor = body.Color;
        _trailsEnabled = trailsEnabled;

        _sphereMesh = new MeshInstance3D
        {
            Mesh = new SphereMesh
            {
                Radius = 1.0f,
                Height = 2.0f,
                RadialSegments = 24,
                Rings = 12
            }
        };

        _material = new StandardMaterial3D
        {
            AlbedoColor = body.Color,
            Roughness = 0.65f,
            Metallic = 0.1f
        };

        if (body.IsBlackHole)
        {
            _sphereMesh.Visible = false;

            Shader? lensShader = ResourceLoader.Load<Shader>("res://Shaders/black_hole_lensing.gdshader");
            if (lensShader != null)
            {
                _lensingMaterial = new ShaderMaterial { Shader = lensShader, RenderPriority = 10 };
                _lensingMesh = new MeshInstance3D
                {
                    Name = "GravitationalLensing",
                    Mesh = new SphereMesh
                    {
                        Radius = 1.0f,
                        Height = 2.0f,
                        RadialSegments = 32,
                        Rings = 16
                    },
                    MaterialOverride = _lensingMaterial,
                    SortingOffset = 10.0f,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                AddChild(_lensingMesh);
            }

            _starLight = new OmniLight3D
            {
                LightColor = new Color(1.0f, 0.72f, 0.42f),
                LightEnergy = 2.4f,
                OmniRange = 30.0f,
                OmniAttenuation = 0.7f
            };
            AddChild(_starLight);
        }
        else if (body.IsEmissive)
        {
            _material.EmissionEnabled = true;
            _material.Emission = body.Color;
            _material.EmissionEnergyMultiplier = 1.6f; // Lower than a flat 3.5: bloom turned big stars into huge white blobs.

            _starLight = new OmniLight3D
            {
                LightColor = body.Color,
                LightEnergy = 4.0f,
                OmniRange = 60.0f,
                OmniAttenuation = 0.6f
            };
            AddChild(_starLight);
        }

        _sphereMesh.MaterialOverride = _material;
        AddChild(_sphereMesh);

        SetupTrail();
        SyncFromBody(body, metersToScene, exaggeratedRadius, recordTrail: true);
    }

    public override void _Process(double delta)
    {
        _visualTime += delta;
        if (_lensingMaterial != null)
        {
            _lensingMaterial.SetShaderParameter("time_sec", (float)_visualTime);
        }
    }

    public void SetTrailsEnabled(bool enabled)
    {
        _trailsEnabled = enabled;
        _trailMeshInstance.Visible = enabled;
        if (!enabled)
        {
            _trailPoints.Clear();
            _trailMesh.ClearSurfaces();
        }
    }

    public void SyncFromBody(CelestialBody body, double metersToScene, bool exaggeratedRadius, bool recordTrail)
    {
        Vector3 scenePos = body.Position.ToGodotVector3(metersToScene);
        Position = scenePos;

        float visualRadius = ComputeVisualRadius(body, metersToScene, exaggeratedRadius);
        _sphereMesh.Scale = Vector3.One * visualRadius;
        if (_lensingMesh != null && _lensingMaterial != null)
        {
            float outerRadius = visualRadius * 6.5f;
            _lensingMesh.Scale = Vector3.One * outerRadius;
            _lensingMaterial.SetShaderParameter("shadow_radius", visualRadius * 1.15f);
            _lensingMaterial.SetShaderParameter("outer_radius", outerRadius);
        }

        if (_trailsEnabled && recordTrail)
        {
            if (_trailPoints.Count == 0 ||
                _trailPoints[^1].DistanceSquaredTo(scenePos) >= MinTrailSampleDistance * MinTrailSampleDistance)
            {
                if (_trailPoints.Count >= MaxTrailPoints)
                {
                    _trailPoints.RemoveAt(0);
                }
                _trailPoints.Add(scenePos);
                RebuildTrailMesh();
            }
        }
    }

    private void SetupTrail()
    {
        _trailMesh = new ImmediateMesh();
        var trailMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = false
        };

        _trailMeshInstance = new MeshInstance3D
        {
            Name = "OrbitTrail",
            TopLevel = true,
            Mesh = _trailMesh,
            MaterialOverride = trailMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = _trailsEnabled
        };
        AddChild(_trailMeshInstance);
    }

    private void RebuildTrailMesh()
    {
        _trailMesh.ClearSurfaces();
        if (_trailPoints.Count < 2)
        {
            return;
        }

        _trailMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        int count = _trailPoints.Count;
        for (int i = 0; i < count; i++)
        {
            float alpha = (float)i / (count - 1);
            Color c = new(_baseColor.R, _baseColor.G, _baseColor.B, alpha * 0.75f);
            _trailMesh.SurfaceSetColor(c);
            _trailMesh.SurfaceAddVertex(_trailPoints[i]);
        }
        _trailMesh.SurfaceEnd();
    }

    private static float ComputeVisualRadius(CelestialBody body, double metersToScene, bool exaggeratedRadius)
    {
        if (!exaggeratedRadius)
        {
            return Mathf.Max(0.002f, (float)(body.Radius * metersToScene));
        }

        if (body.IsBlackHole)
        {
            return Mathf.Clamp((float)(body.Radius * metersToScene * 1.8), 0.035f, 0.45f);
        }

        double earthRatio = Math.Max(0.1, body.Radius / PhysicalConstants.EarthRadius);
        float r = (float)(0.022 * Math.Pow(earthRatio, 0.34));
        return Mathf.Clamp(r, 0.014f, 0.28f);
    }
}
