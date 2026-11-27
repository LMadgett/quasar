using System;
using Godot;
using Quasar.Simulation;

namespace Quasar.View;

/// <summary>
/// Renders tens of thousands of accretion disk plasma particles in a single MultiMesh draw call,
/// with per-particle relativistic Doppler beaming.
/// </summary>
public partial class AccretionDiskVisual : MultiMeshInstance3D
{
    private int _capacity;

    public override void _Ready()
    {
        var sphere = new SphereMesh
        {
            Radius = 0.0040f,
            Height = 0.0080f,
            RadialSegments = 6,
            Rings = 3
        };

        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true
        };
        sphere.Material = mat;

        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = sphere
        };

        CastShadow = ShadowCastingSetting.Off;
    }

    public void SyncFromDisk(AccretionDisk disk, double metersToScene, Vector3 cameraPosScene)
    {
        ReadOnlySpan<AccretionDisk.Particle> particles = disk.Particles;
        int count = particles.Length;

        if (_capacity != count)
        {
            _capacity = count;
            Multimesh.InstanceCount = count;
        }

        for (int i = 0; i < count; i++)
        {
            ref readonly AccretionDisk.Particle p = ref particles[i];
            if (!p.Alive)
            {
                Multimesh.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero));
                continue;
            }

            Vector3 pos = p.Position.ToGodotVector3(metersToScene);
            Vector3 velDir = p.Velocity.ToGodotVector3(1.0).Normalized();
            Vector3 toCam = (cameraPosScene - pos).Normalized();
            float doppler = velDir.Dot(toCam);
            float beaming = Mathf.Clamp(1.0f + 0.48f * doppler, 0.45f, 1.75f);

            Color baseCol = AccretionDisk.TemperatureToColor(p.TemperatureKelvin);
            if (doppler > 0.0f)
            {
                baseCol = baseCol.Lerp(new Color(0.75f, 0.88f, 1.0f), doppler * 0.25f);
            }

            float boost = (p.TemperatureKelvin > 10000.0 ? 2.1f : 1.25f) * beaming;
            Color hdrCol = new(baseCol.R * boost, baseCol.G * boost, baseCol.B * boost, 1.0f);

            Multimesh.SetInstanceTransform(i, new Transform3D(Basis.Identity, pos));
            Multimesh.SetInstanceColor(i, hdrCol);
        }
    }
}
