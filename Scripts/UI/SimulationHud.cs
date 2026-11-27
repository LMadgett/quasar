using System;
using Godot;
using Quasar.Simulation;
using Quasar.View;

namespace Quasar.UI;

/// <summary>
/// Minimal overlay HUD for controlling presets, time scale, toggles, and inspecting bodies.
/// </summary>
public partial class SimulationHud : Control
{
    private SimulationManager _simManager = null!;

    private OptionButton _presetOption = null!;
    private Button _pauseButton = null!;
    private HSlider _speedSlider = null!;
    private Label _speedLabel = null!;
    private CheckBox _mergeCheck = null!;
    private CheckBox _trailsCheck = null!;
    private CheckBox _exaggerateCheck = null!;
    private VBoxContainer _diskControlsBox = null!;
    private HSlider _viscositySlider = null!;
    private Label _viscosityLabel = null!;
    private HSlider _pressureSlider = null!;
    private Label _pressureLabel = null!;
    private HSlider _spinSlider = null!;
    private Label _spinLabel = null!;
    private CheckBox _inflowCheck = null!;
    private CheckBox _radPressureCheck = null!;
    private CheckBox _jetsCheck = null!;

    private Label _statsLabel = null!;
    private OptionButton _renderModeOption = null!;
    private HSlider _igmSlider = null!;
    private Label _igmLabel = null!;
    private Label _inspectorLabel = null!;

    // Star spawner
    private StarSpawner _spawner = null!;
    private VBoxContainer _spawnBody = null!;
    private Button _spawnToggleButton = null!;
    private HSlider _massSlider = null!;
    private Label _massLabel = null!;
    private Button _placeButton = null!;
    private Label _spawnHintLabel = null!;
    private Button _circularButton = null!;
    private Button _retrogradeButton = null!;
    private Button _restButton = null!;
    private HSlider _tiltSlider = null!;
    private Label _tiltLabel = null!;
    private Label _spawnInfoLabel = null!;
    private Button _spawnConfirmButton = null!;
    private Button _spawnCancelButton = null!;
    private Label _circLabel = null!;
    private Label _escLabel = null!;
    private Label _tipLabel = null!;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Layout is designed for a 1920x1080 window (project stretch mode scales it for other sizes).
        Theme = new Theme { DefaultFontSize = 18 };

        _simManager = GetNode<SimulationManager>("../..");
        _simManager.PresetLoaded += SyncControlsFromManager;
        _spawner = _simManager.Spawner;

        BuildTopLeftPanel();
        BuildTopRightPanel();
        BuildBottomLeftPanel();
        BuildBottomRightHint();

        CallDeferred(nameof(SyncControlsFromManager));
    }

    public override void _Process(double delta)
    {
        _pauseButton.Text = _simManager.IsPaused ? "Play" : "Pause";
        UpdateStats();
        UpdateInspector();
        UpdateSpawnPanel();
        UpdateSpawnOverlay();
    }

    private void BuildTopLeftPanel()
    {
        var panel = CreatePanel();
        panel.AnchorLeft = 0;
        panel.AnchorTop = 0;
        panel.OffsetLeft = 14;
        panel.OffsetTop = 14;
        AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        var presetRow = new HBoxContainer();
        presetRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(presetRow);

        _presetOption = new OptionButton();
        foreach (SystemPresets.PresetKind kind in Enum.GetValues<SystemPresets.PresetKind>())
        {
            _presetOption.AddItem(SystemPresets.GetDisplayName(kind), (int)kind);
        }
        _presetOption.ItemSelected += idx =>
        {
            var kind = (SystemPresets.PresetKind)_presetOption.GetItemId((int)idx);
            _simManager.LoadPreset(kind);
            SyncControlsFromManager();
        };
        presetRow.AddChild(_presetOption);

        var resetBtn = new Button { Text = "Reset" };
        resetBtn.Pressed += () =>
        {
            _simManager.LoadPreset(_simManager.CurrentPreset);
            SyncControlsFromManager();
        };
        presetRow.AddChild(resetBtn);

        var timeRow = new HBoxContainer();
        timeRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(timeRow);

        _pauseButton = new Button { Text = "Pause", CustomMinimumSize = new Vector2(64, 0) };
        _pauseButton.Pressed += () => _simManager.IsPaused = !_simManager.IsPaused;
        timeRow.AddChild(_pauseButton);

        _speedSlider = new HSlider
        {
            MinValue = 1.78,    // ~60 s/s
            MaxValue = 7.0,     // ~115 d/s
            Step = 0.02,
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _speedSlider.ValueChanged += val =>
        {
            _simManager.SecondsPerSecond = Math.Pow(10.0, val);
            _speedLabel.Text = FormatTimeScale(_simManager.SecondsPerSecond);
        };
        timeRow.AddChild(_speedSlider);

        _speedLabel = new Label { CustomMinimumSize = new Vector2(78, 0) };
        timeRow.AddChild(_speedLabel);

        _mergeCheck = new CheckBox { Text = "Merge on Collision" };
        _mergeCheck.Toggled += on => _simManager.Simulation.MergeOnCollision = on;
        vbox.AddChild(_mergeCheck);

        _trailsCheck = new CheckBox { Text = "Orbit Trails" };
        _trailsCheck.Toggled += on => _simManager.SetTrailsEnabled(on);
        vbox.AddChild(_trailsCheck);

        _exaggerateCheck = new CheckBox { Text = "Exaggerated Body Size" };
        _exaggerateCheck.Toggled += on => _simManager.ExaggeratedRadius = on;
        vbox.AddChild(_exaggerateCheck);

        _diskControlsBox = new VBoxContainer();
        _diskControlsBox.AddThemeConstantOverride("separation", 4);
        vbox.AddChild(_diskControlsBox);

        var viscRow = new HBoxContainer();
        viscRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(viscRow);

        viscRow.AddChild(new Label { Text = "Viscosity:" });
        _viscositySlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 0.2,
            Step = 0.005,
            CustomMinimumSize = new Vector2(110, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _viscositySlider.ValueChanged += val =>
        {
            _simManager.Disk.Viscosity = val;
            _viscosityLabel.Text = $"{val:F3}";
        };
        viscRow.AddChild(_viscositySlider);

        _viscosityLabel = new Label { CustomMinimumSize = new Vector2(44, 0) };
        viscRow.AddChild(_viscosityLabel);

        var pressRow = new HBoxContainer();
        pressRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(pressRow);

        pressRow.AddChild(new Label { Text = "Fluid Press:" });
        _pressureSlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 2.0,
            Step = 0.05,
            CustomMinimumSize = new Vector2(102, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _pressureSlider.ValueChanged += val =>
        {
            _simManager.Disk.PressureStrength = val;
            _pressureLabel.Text = $"{val:F2}";
        };
        pressRow.AddChild(_pressureSlider);

        _pressureLabel = new Label { CustomMinimumSize = new Vector2(40, 0) };
        pressRow.AddChild(_pressureLabel);

        var spinRow = new HBoxContainer();
        spinRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(spinRow);

        spinRow.AddChild(new Label { Text = "BH Spin a*:" });
        _spinSlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 0.998,
            Step = 0.01,
            CustomMinimumSize = new Vector2(102, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _spinSlider.ValueChanged += val =>
        {
            _simManager.Disk.BlackHoleSpin = val;
            _spinLabel.Text = $"{val:F2}";
        };
        spinRow.AddChild(_spinSlider);

        _spinLabel = new Label { CustomMinimumSize = new Vector2(40, 0) };
        spinRow.AddChild(_spinLabel);

        _inflowCheck = new CheckBox { Text = "Continuous Disk Inflow" };
        _inflowCheck.Toggled += on => _simManager.Disk.ContinuousInflow = on;
        _diskControlsBox.AddChild(_inflowCheck);

        _radPressureCheck = new CheckBox { Text = "Radiation Pressure" };
        _radPressureCheck.Toggled += on => _simManager.Disk.RadiationPressureEnabled = on;
        _diskControlsBox.AddChild(_radPressureCheck);

        _jetsCheck = new CheckBox { Text = "Relativistic Jets" };
        _jetsCheck.Toggled += on => _simManager.RelativisticJetsEnabled = on;
        _diskControlsBox.AddChild(_jetsCheck);

        var modeRow = new HBoxContainer();
        modeRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(modeRow);
        modeRow.AddChild(new Label { Text = "Disk render:" });
        _renderModeOption = new OptionButton { FocusMode = FocusModeEnum.None };
        _renderModeOption.AddItem("Smoothed (SPH)");
        _renderModeOption.AddItem("Particles");
        _renderModeOption.AddItem("Both");
        _renderModeOption.ItemSelected += idx => _simManager.RenderMode = (SimulationManager.DiskRenderMode)(int)idx;
        modeRow.AddChild(_renderModeOption);

        var igmRow = new HBoxContainer();
        igmRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(igmRow);
        igmRow.AddChild(new Label { Text = "IGM density:" });
        _igmSlider = new HSlider
        {
            MinValue = 0.2, MaxValue = 5.0, Step = 0.1, Value = 1.0,
            CustomMinimumSize = new Vector2(102, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        _igmLabel = new Label { Text = "1.0x", CustomMinimumSize = new Vector2(48, 0) };
        _igmSlider.ValueChanged += val =>
        {
            _simManager.Jet.IgmDensity = val;
            _igmLabel.Text = $"{val:F1}x";
        };
        igmRow.AddChild(_igmSlider);
        igmRow.AddChild(_igmLabel);

        var jetSpeedRow = new HBoxContainer();
        jetSpeedRow.AddThemeConstantOverride("separation", 6);
        _diskControlsBox.AddChild(jetSpeedRow);
        jetSpeedRow.AddChild(new Label { Text = "Jet speed:" });
        var jetSpeed = new HSlider
        {
            MinValue = 1, MaxValue = 150, Step = 1, Value = 40,
            CustomMinimumSize = new Vector2(102, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        jetSpeed.ValueChanged += val => _simManager.Jet.StepsPerFrame = (int)val;
        jetSpeedRow.AddChild(jetSpeed);

        var restartJetBtn = new Button { Text = "Restart Jet", FocusMode = FocusModeEnum.None };
        restartJetBtn.Pressed += () => _simManager.Jet.Restart();
        _diskControlsBox.AddChild(restartJetBtn);

        var dropStarBtn = new Button { Text = "Drop Plunging Star" };
        dropStarBtn.Pressed += () => _simManager.DropPlungingStar();
        _diskControlsBox.AddChild(dropStarBtn);
    }

    private void BuildTopRightPanel()
    {
        // Right-hand column: live stats on top, star spawner underneath.
        var column = new VBoxContainer
        {
            AnchorLeft = 1,
            AnchorRight = 1,
            AnchorTop = 0,
            OffsetLeft = -364,
            OffsetRight = -14,
            OffsetTop = 14,
            MouseFilter = MouseFilterEnum.Ignore
        };
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var panel = CreatePanel();
        column.AddChild(panel);

        _statsLabel = new Label();
        panel.AddChild(_statsLabel);

        BuildSpawnPanel(column);
        BuildSpawnOverlayLabels();
    }

    private void BuildSpawnPanel(Container parent)
    {
        var panel = CreatePanel();
        parent.AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        _spawnToggleButton = new Button { Text = "Spawn Star  \u25B8", Flat = true, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None };
        _spawnToggleButton.Pressed += () =>
        {
            _spawnBody.Visible = !_spawnBody.Visible;
            _spawnToggleButton.Text = _spawnBody.Visible ? "Spawn Star  \u25BE" : "Spawn Star  \u25B8";
            if (!_spawnBody.Visible)
            {
                _spawner.Cancel();
            }
        };
        vbox.AddChild(_spawnToggleButton);

        _spawnBody = new VBoxContainer { Visible = false };
        _spawnBody.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(_spawnBody);

        // Mass (log slider, 0.1 .. 100 M_sun).
        var massRow = new HBoxContainer();
        massRow.AddThemeConstantOverride("separation", 8);
        _spawnBody.AddChild(massRow);
        massRow.AddChild(new Label { Text = "Mass:" });
        _massSlider = new HSlider
        {
            MinValue = -1.0,
            MaxValue = 2.0,
            Step = 0.01,
            Value = 0.0,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(120, 0)
        };
        _massSlider.ValueChanged += OnMassSliderChanged;
        massRow.AddChild(_massSlider);
        _massLabel = new Label { CustomMinimumSize = new Vector2(112, 0), HorizontalAlignment = HorizontalAlignment.Right };
        massRow.AddChild(_massLabel);
        OnMassSliderChanged(_massSlider.Value);

        _placeButton = new Button { Text = "Place Star...", FocusMode = FocusModeEnum.None };
        _placeButton.Pressed += () =>
        {
            if (_spawner.Phase == StarSpawner.SpawnPhase.PlacePosition)
            {
                _spawner.Cancel();
            }
            else
            {
                _spawner.Begin();
            }
        };
        _spawnBody.AddChild(_placeButton);

        _spawnHintLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(320, 0)
        };
        _spawnHintLabel.AddThemeFontSizeOverride("font_size", 14);
        _spawnHintLabel.AddThemeColorOverride("font_color", new Color(0.7f, 0.8f, 0.92f));
        _spawnBody.AddChild(_spawnHintLabel);

        var presetRow = new HBoxContainer();
        presetRow.AddThemeConstantOverride("separation", 6);
        _spawnBody.AddChild(presetRow);
        _circularButton = new Button { Text = "Circular", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _circularButton.Pressed += () => _spawner.ApplyPreset(StarSpawner.VelocityPreset.Prograde);
        presetRow.AddChild(_circularButton);
        _retrogradeButton = new Button { Text = "Retrograde", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _retrogradeButton.Pressed += () => _spawner.ApplyPreset(StarSpawner.VelocityPreset.Retrograde);
        presetRow.AddChild(_retrogradeButton);
        _restButton = new Button { Text = "At rest", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _restButton.Pressed += () => _spawner.ApplyPreset(StarSpawner.VelocityPreset.AtRest);
        presetRow.AddChild(_restButton);

        var tiltRow = new HBoxContainer();
        tiltRow.AddThemeConstantOverride("separation", 8);
        _spawnBody.AddChild(tiltRow);
        tiltRow.AddChild(new Label { Text = "Tilt:" });
        _tiltSlider = new HSlider
        {
            MinValue = -89.0,
            MaxValue = 89.0,
            Step = 1.0,
            Value = 0.0,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(120, 0),
            TooltipText = "Rotates the velocity out of the disk plane (keeps the speed)."
        };
        _tiltSlider.ValueChanged += val =>
        {
            _spawner.TiltDegrees = val;
            _tiltLabel.Text = $"{val:F0}\u00B0";
        };
        tiltRow.AddChild(_tiltSlider);
        _tiltLabel = new Label { Text = "0\u00B0", CustomMinimumSize = new Vector2(48, 0), HorizontalAlignment = HorizontalAlignment.Right };
        tiltRow.AddChild(_tiltLabel);

        _spawnInfoLabel = new Label { CustomMinimumSize = new Vector2(320, 0) };
        _spawnInfoLabel.AddThemeFontSizeOverride("font_size", 15);
        _spawnInfoLabel.AddThemeColorOverride("font_color", new Color(0.78f, 0.9f, 1.0f));
        _spawnBody.AddChild(_spawnInfoLabel);

        var actionRow = new HBoxContainer();
        actionRow.AddThemeConstantOverride("separation", 6);
        _spawnBody.AddChild(actionRow);
        _spawnConfirmButton = new Button { Text = "Spawn Star", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _spawnConfirmButton.Pressed += () => _spawner.Confirm();
        actionRow.AddChild(_spawnConfirmButton);
        _spawnCancelButton = new Button { Text = "Cancel", FocusMode = FocusModeEnum.None };
        _spawnCancelButton.Pressed += () => _spawner.Cancel();
        actionRow.AddChild(_spawnCancelButton);
    }

    private void BuildSpawnOverlayLabels()
    {
        // Text drawn over the 3D view next to the speed rings and the arrow tip while aiming.
        _circLabel = CreateOverlayLabel("circular", new Color(0.5f, 1.0f, 0.7f, 0.9f), 14);
        _escLabel = CreateOverlayLabel("escape", new Color(1.0f, 0.72f, 0.4f, 0.9f), 14);
        _tipLabel = CreateOverlayLabel("", new Color(1.0f, 1.0f, 1.0f, 1.0f), 16);
    }

    private Label CreateOverlayLabel(string text, Color colour, int fontSize)
    {
        var label = new Label { Text = text, Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        AddChild(label);
        return label;
    }

    private void OnMassSliderChanged(double logMass)
    {
        double mass = Math.Pow(10.0, logMass);
        _spawner.MassSolar = mass;
        double radius = StarSpawner.StarRadiusSolar(mass);
        _massLabel.Text = $"{mass:G3} M_sun";
        _massSlider.TooltipText = $"Radius ~ {radius:G3} R_sun";
    }

    private void UpdateSpawnPanel()
    {
        StarSpawner.SpawnPhase phase = _spawner.Phase;
        bool aim = phase == StarSpawner.SpawnPhase.Aim;

        _placeButton.Text = phase switch
        {
            StarSpawner.SpawnPhase.PlacePosition => "Click the disk plane...  (Esc cancels)",
            StarSpawner.SpawnPhase.Aim => "Re-place Star...",
            _ => "Place Star..."
        };

        _spawnHintLabel.Text = phase switch
        {
            StarSpawner.SpawnPhase.PlacePosition =>
                "Click where the star should start. Keep the button down and drag to aim straight away.",
            StarSpawner.SpawnPhase.Aim =>
                "Drag in the scene to aim: the arrow tip follows the cursor, its length is the speed. " +
                "Green ring = circular speed, orange ring = escape speed. Hold Shift to snap to a circular orbit. Enter spawns.",
            _ => "Press Place Star, then click the disk plane."
        };

        _circularButton.Disabled = !aim;
        _retrogradeButton.Disabled = !aim;
        _restButton.Disabled = !aim;
        _tiltSlider.Editable = aim;
        _spawnConfirmButton.Disabled = !aim;
        _spawnCancelButton.Disabled = phase == StarSpawner.SpawnPhase.Off;

        StarSpawner.OrbitInfo? info = aim ? _spawner.Info : null;
        if (info == null)
        {
            _spawnInfoLabel.Text = "";
            return;
        }

        string orbit;
        if (info.Plunges)
        {
            orbit = info.Bound
                ? $"Plunges into the black hole (e = {info.Eccentricity:F2})"
                : "Unbound, but passes inside the horizon";
        }
        else if (info.Bound)
        {
            orbit = $"Bound: e = {info.Eccentricity:F2}, periapsis {info.PeriapsisMeters / PhysicalConstants.AU:F3} AU, " +
                    $"period {FormatDuration(info.PeriodSeconds)}";
        }
        else
        {
            orbit = $"Unbound (hyperbolic), closest approach {info.PeriapsisMeters / PhysicalConstants.AU:F3} AU";
        }

        _spawnInfoLabel.Text =
            $"r = {info.Radius / PhysicalConstants.AU:F3} AU   speed = {info.Speed / 1000.0:N1} km/s\n" +
            $"v_circ {info.CircularSpeed / 1000.0:N1}  v_esc {info.EscapeSpeed / 1000.0:N1} km/s\n" +
            orbit + "\n(preview ignores other bodies)";
    }

    private void UpdateSpawnOverlay()
    {
        StarSpawner.OrbitInfo? info = _spawner.Info;
        bool show = _spawner.Phase == StarSpawner.SpawnPhase.Aim &&
                    info != null &&
                    _spawner.TryGetOverlay(out _, out _, out _);

        if (!show)
        {
            _circLabel.Visible = false;
            _escLabel.Visible = false;
            _tipLabel.Visible = false;
            return;
        }

        _spawner.TryGetOverlay(out Vector3 circ, out Vector3 esc, out Vector3 tip);
        PlaceOverlayLabel(_circLabel, circ, new Vector2(6, -22));
        PlaceOverlayLabel(_escLabel, esc, new Vector2(6, -22));
        double ratio = info!.CircularSpeed > 0.0 ? info.Speed / info.CircularSpeed : 0.0;
        _tipLabel.Text = $"{info.Speed / 1000.0:N1} km/s  ({ratio:F2} v_circ)";
        PlaceOverlayLabel(_tipLabel, tip, new Vector2(14, 8));
    }

    private void PlaceOverlayLabel(Label label, Vector3 worldPos, Vector2 offset)
    {
        OrbitCamera camera = _simManager.Camera;
        if (camera.IsPositionBehind(worldPos))
        {
            label.Visible = false;
            return;
        }
        label.Visible = true;
        label.Position = camera.UnprojectPosition(worldPos) + offset;
    }

    private static string FormatDuration(double seconds)
    {
        if (double.IsInfinity(seconds) || double.IsNaN(seconds))
        {
            return "-";
        }
        if (seconds < 7200.0)
        {
            return $"{seconds / 60.0:F0} min";
        }
        if (seconds < PhysicalConstants.Day * 2.0)
        {
            return $"{seconds / 3600.0:F1} hr";
        }
        if (seconds < PhysicalConstants.Year * 2.0)
        {
            return $"{seconds / PhysicalConstants.Day:F1} d";
        }
        return $"{seconds / PhysicalConstants.Year:F1} yr";
    }

    private void BuildBottomLeftPanel()
    {
        var panel = CreatePanel();
        panel.AnchorLeft = 0;
        panel.AnchorTop = 1;
        panel.AnchorBottom = 1;
        panel.OffsetLeft = 14;
        panel.OffsetTop = -14;
        panel.OffsetBottom = -14;
        panel.GrowVertical = GrowDirection.Begin;
        panel.CustomMinimumSize = new Vector2(390, 0);
        AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        _inspectorLabel = new Label();
        vbox.AddChild(_inspectorLabel);

        var btnRow = new HBoxContainer();
        btnRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(btnRow);

        var focusBtn = new Button { Text = "Follow Selected" };
        focusBtn.Pressed += () => _simManager.FocusSelectedBody();
        btnRow.AddChild(focusBtn);

        var originBtn = new Button { Text = "Follow Origin" };
        originBtn.Pressed += () => _simManager.FocusOrigin();
        btnRow.AddChild(originBtn);
    }

    private void BuildBottomRightHint()
    {
        var hint = new Label
        {
            Text = "Right-Drag: Orbit | Middle / Shift+Right: Pan | Scroll: Zoom | Left-Click: Select / Place | Space: Pause",
            AnchorLeft = 1,
            AnchorRight = 1,
            AnchorTop = 1,
            AnchorBottom = 1,
            OffsetLeft = -760,
            OffsetRight = -14,
            OffsetTop = -34,
            OffsetBottom = -10,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        hint.AddThemeColorOverride("font_color", new Color(0.75f, 0.8f, 0.9f, 0.7f));
        hint.AddThemeFontSizeOverride("font_size", 13);
        AddChild(hint);
    }

    private static PanelContainer CreatePanel()
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.08f, 0.12f, 0.78f),
            BorderColor = new Color(0.25f, 0.35f, 0.5f, 0.5f),
            BorderWidthBottom = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 8,
            ContentMarginBottom = 8
        };

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    private void SyncControlsFromManager()
    {
        _presetOption.Selected = (int)_simManager.CurrentPreset;
        _speedSlider.SetValueNoSignal(Math.Log10(Math.Max(1.0, _simManager.SecondsPerSecond)));
        _speedLabel.Text = FormatTimeScale(_simManager.SecondsPerSecond);
        _mergeCheck.SetPressedNoSignal(_simManager.Simulation.MergeOnCollision);
        _trailsCheck.SetPressedNoSignal(_simManager.TrailsEnabled);
        _exaggerateCheck.SetPressedNoSignal(_simManager.ExaggeratedRadius);

        bool hasDisk = _simManager.Disk.Capacity > 0;
        _diskControlsBox.Visible = hasDisk;
        _viscositySlider.SetValueNoSignal(_simManager.Disk.Viscosity);
        _viscosityLabel.Text = $"{_simManager.Disk.Viscosity:F3}";
        _pressureSlider.SetValueNoSignal(_simManager.Disk.PressureStrength);
        _pressureLabel.Text = $"{_simManager.Disk.PressureStrength:F2}";
        _spinSlider.SetValueNoSignal(_simManager.Disk.BlackHoleSpin);
        _spinLabel.Text = $"{_simManager.Disk.BlackHoleSpin:F2}";
        _inflowCheck.SetPressedNoSignal(_simManager.Disk.ContinuousInflow);
        _radPressureCheck.SetPressedNoSignal(_simManager.Disk.RadiationPressureEnabled);
        _jetsCheck.SetPressedNoSignal(_simManager.RelativisticJetsEnabled);
    }

    private static string FormatTimeScale(double secPerSec)
    {
        if (secPerSec < 120.0)
        {
            return $"{secPerSec:F0} s/s";
        }
        if (secPerSec < 7200.0)
        {
            return $"{secPerSec / 60.0:F1} min/s";
        }
        if (secPerSec < PhysicalConstants.Day * 1.5)
        {
            return $"{secPerSec / 3600.0:F1} hr/s";
        }
        return $"{secPerSec / PhysicalConstants.Day:F1} d/s";
    }

    private void UpdateStats()
    {
        double sec = _simManager.Simulation.SimulationTimeSeconds;
        string timeStr = sec < PhysicalConstants.Day * 2.0
            ? $"{sec / 3600.0:F2} hr"
            : $"{sec / PhysicalConstants.Day:F1} d ({sec / PhysicalConstants.Year:F2} yr)";

        double totalSolarMass = _simManager.Simulation.TotalMassKg() / PhysicalConstants.SolarMass;
        string text =
            $"Time: {timeStr}\n" +
            $"Bodies: {_simManager.Simulation.Bodies.Count}\n" +
            $"Total Mass: {totalSolarMass:G5} M_sun";

        if (_simManager.Disk.Capacity > 0)
        {
            double mDotSolarPerYear = _simManager.Disk.SmoothedAccretionRateKgPerSec *
                                      PhysicalConstants.Year / PhysicalConstants.SolarMass;
            double accretedSolar = _simManager.Disk.TotalAccretedMassKg / PhysicalConstants.SolarMass;
            double lumSolar = _simManager.Disk.LuminosityWatts / PhysicalConstants.SolarLuminosity;
            text +=
                $"\nDisk: {_simManager.Disk.AliveCount} / {_simManager.Disk.Capacity}\n" +
                $"M_dot: {mDotSolarPerYear:G3} M_sun/yr\n" +
                $"Luminosity: {lumSolar:G3} L_sun\n" +
                $"Eddington: {_simManager.Disk.EddingtonRatio:F3} L_Edd\n" +
                $"Accreted: {accretedSolar:G3} M_sun ({_simManager.Disk.TotalAccretedCount})";
            if (_simManager.RelativisticJetsEnabled)
            {
                var jet = _simManager.Jet;
                text += $"\nJet power x{jet.PowerScale:F2}  head {jet.HeadDistanceAu:F1} AU  t {jet.SimTime:F0} AU/c" +
                        (jet.Finished ? " (reached domain edge)" : "");
            }
        }

        _statsLabel.Text = text;
    }

    private void UpdateInspector()
    {
        if (!_simManager.TryGetBody(_simManager.SelectedBodyId, out CelestialBody? body) || body == null)
        {
            _inspectorLabel.Text = "No body selected";
            return;
        }

        string massStr = body.Mass >= 0.01 * PhysicalConstants.SolarMass
            ? $"{body.Mass / PhysicalConstants.SolarMass:F3} M_sun"
            : $"{body.Mass / PhysicalConstants.EarthMass:F2} M_earth";

        double radiusKm = body.Radius / 1000.0;
        double rsMeters = body.SchwarzschildRadius;
        string rsStr = rsMeters >= 1000.0 ? $"{rsMeters / 1000.0:F2} km" : $"{rsMeters:G3} m";
        double speedKmS = body.Velocity.Length / 1000.0;
        double distAu = body.Position.Length / PhysicalConstants.AU;

        _inspectorLabel.Text =
            $"Selected: {body.Name}\n" +
            $"Mass: {massStr}\n" +
            $"Radius: {radiusKm:N0} km  (r_s: {rsStr})\n" +
            $"Speed: {speedKmS:F2} km/s\n" +
            $"Origin Dist: {distAu:F3} AU";
    }
}
