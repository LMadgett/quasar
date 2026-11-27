using System;
using Godot;

namespace Quasar.View;

/// <summary>
/// 3D orbit camera supporting yaw/pitch orbit, panning, logarithmic zoom, and body following.
/// </summary>
public partial class OrbitCamera : Camera3D
{
    [Export] public float MinDistance = 0.2f;
    [Export] public float MaxDistance = 120.0f;
    [Export] public float OrbitSensitivity = 0.0055f;
    [Export] public float ZoomFactor = 0.88f;

    private float _yaw = 0.45f;
    private float _pitch = 0.55f;
    private float _distance = 6.5f;
    private float _targetDistance = 6.5f;

    private Vector3 _panOffset = Vector3.Zero;
    private Vector3 _focusWorldPos = Vector3.Zero;

    private bool _orbiting;
    private bool _panning;

    public int FollowBodyId { get; private set; }

    public event Action<Vector2>? LeftClicked;

    public void SetFollowBody(int bodyId)
    {
        FollowBodyId = bodyId;
        _panOffset = Vector3.Zero;
    }

    public void ResetView(float distance = 6.5f)
    {
        FollowBodyId = 0;
        _panOffset = Vector3.Zero;
        _yaw = 0.45f;
        _pitch = 0.55f;
        _distance = distance;
        _targetDistance = distance;
    }

    public void UpdateTargetPosition(Vector3 targetWorldPos, double delta)
    {
        float t = 1.0f - Mathf.Exp(-12.0f * (float)delta);
        _focusWorldPos = _focusWorldPos.Lerp(targetWorldPos + _panOffset, t);
        _distance = Mathf.Lerp(_distance, _targetDistance, t);

        float cosPitch = Mathf.Cos(_pitch);
        Vector3 offset = new(
            _distance * cosPitch * Mathf.Sin(_yaw),
            _distance * Mathf.Sin(_pitch),
            _distance * cosPitch * Mathf.Cos(_yaw));

        GlobalPosition = _focusWorldPos + offset;
        LookAt(_focusWorldPos, Vector3.Up);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.ShiftPressed)
                {
                    _panning = mb.Pressed;
                    _orbiting = false;
                }
                else
                {
                    _orbiting = mb.Pressed;
                    _panning = false;
                }
            }
            else if (mb.ButtonIndex == MouseButton.Middle)
            {
                _panning = mb.Pressed;
            }
            else if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            {
                _targetDistance = Mathf.Clamp(_targetDistance * ZoomFactor, MinDistance, MaxDistance);
            }
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
            {
                _targetDistance = Mathf.Clamp(_targetDistance / ZoomFactor, MinDistance, MaxDistance);
            }
            else if (mb.ButtonIndex == MouseButton.Left && mb.Pressed)
            {
                LeftClicked?.Invoke(mb.Position);
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (_orbiting)
            {
                _yaw -= mm.Relative.X * OrbitSensitivity;
                _pitch = Mathf.Clamp(_pitch + mm.Relative.Y * OrbitSensitivity, -1.48f, 1.48f);
            }
            else if (_panning)
            {
                float panScale = _distance * 0.0018f;
                Vector3 right = GlobalBasis.X;
                Vector3 up = GlobalBasis.Y;
                _panOffset -= right * mm.Relative.X * panScale;
                _panOffset += up * mm.Relative.Y * panScale;
            }
        }
    }
}
