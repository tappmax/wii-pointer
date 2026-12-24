using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace WiiPointer;

[Flags]
public enum Button { Left=1, Right=2, Down=4, Up=8, Plus=16, Two=256, One=512, B=1024, A=2048, Minus=4096, Home=32768 }
public enum Action { None, LeftClick, RightClick, ScrollUp, ScrollDown, Previous, Next, VolumeUp, VolumeDown, PlayPause, Fullscreen, Magnifier }
public enum Activation { Hold, Toggle, Always }
public sealed record Settings
{
    public double Sensitivity { get; set; } = 14;
    public double Smoothing { get; set; } = 25;
    public double DeadZone { get; set; } = 0.7;
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Reconnect { get; set; } = true;
    public Activation Mode { get; set; }
    public Button Clutch { get; set; } = Button.B;
    public int BindingDefaultsVersion { get; set; }
    public Dictionary<Button, Action> Bindings { get; set; } = new()
    {
        [Button.A]=Action.LeftClick, [Button.One]=Action.RightClick,
        [Button.Up]=Action.ScrollUp, [Button.Down]=Action.ScrollDown,
        [Button.Left]=Action.Previous, [Button.Right]=Action.Next,
        [Button.Plus]=Action.VolumeUp, [Button.Minus]=Action.VolumeDown,
        [Button.Home]=Action.PlayPause, [Button.Two]=Action.Magnifier
    };

    public static Settings Load(string path)
    {
        if (!File.Exists(path)) return new();
        var value = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new();
        if (value.Bindings is null || !Enum.IsDefined(value.Mode) || !Enum.IsDefined(value.Clutch))
            throw new JsonException("Invalid settings.");
        if (value.BindingDefaultsVersion == 0 && value.Bindings.GetValueOrDefault(Button.Two) == Action.Fullscreen)
            value.Bindings[Button.Two] = Action.Magnifier;
        value.Sensitivity = Math.Clamp(value.Sensitivity, 1, 60);
        value.Smoothing = Math.Clamp(value.Smoothing, 0, 120);
        value.DeadZone = Math.Clamp(value.DeadZone, 0, 8);
        return value;
    }

    public void Save(string path)
    {
        BindingDefaultsVersion = 1;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, true);
    }
}

public record struct Sample(Button Buttons, double Yaw, double Pitch, double Roll);
public interface IDesktop
{
    void Move(int x, int y);
    void Act(Action action, bool down);
}

public sealed class Pointer(IDesktop desktop)
{
    private Button _previous;
    private bool _ready, _toggled, _active;
    private double _x, _y, _carryX, _carryY;
    private readonly HashSet<Action> _held = new();
    private readonly Dictionary<Action, double> _repeat = new();
    private const double CalibrationTimeLimit = 8.0;
    private const double StableSecondsRequired = 1.0;
    private const double MaxStationarySpread = 6.0;
    private int _stableSamples;
    private double _sumYaw, _sumPitch, _sumRoll, _stableSeconds, _calibrationElapsed;
    private Sample _minimum, _maximum, _bias;
    public Sample Bias => _bias;
    public (double X, double Y) Filtered => (_x, _y);
    public int SuppressedReports { get; private set; }
    public string CalibrationState { get; private set; } = "Not calibrated";
    public bool Calibrating { get; private set; }

    public void StartCalibration()
    {
        Reset();
        Calibrating = true;
        _calibrationElapsed = 0;
        ClearCalibrationWindow();
        CalibrationState = "Set the remote down and keep it still.";
    }

    public void Disconnect()
    {
        Calibrating = false;
        _bias = default;
        CalibrationState = "Not calibrated";
        Reset();
    }

    public void Reset()
    {
        Exception? failure = null;
        foreach (var action in new List<Action>(_held))
        {
            try { desktop.Act(action, false); _held.Remove(action); }
            catch (System.ComponentModel.Win32Exception ex) { failure ??= ex; }
        }
        _repeat.Clear();
        _ready = _active = _toggled = false;
        ClearMotion();
        if (failure is not null) throw failure;
    }

    private void ClearMotion() => _x = _y = _carryX = _carryY = 0;

    private void ClearCalibrationWindow()
    {
        _stableSamples = 0;
        _sumYaw = _sumPitch = _sumRoll = _stableSeconds = 0;
    }

    private void CalibrateSample(Sample sample, double dt)
    {
        _calibrationElapsed += dt;
        if (_calibrationElapsed >= CalibrationTimeLimit)
        {
            Calibrating = false;
            CalibrationState = "Could not find a steady reading. Set the remote down and retry.";
            return;
        }

        if (_stableSamples == 0) _minimum = _maximum = sample;
        _minimum = new(0, Math.Min(_minimum.Yaw, sample.Yaw), Math.Min(_minimum.Pitch, sample.Pitch), Math.Min(_minimum.Roll, sample.Roll));
        _maximum = new(0, Math.Max(_maximum.Yaw, sample.Yaw), Math.Max(_maximum.Pitch, sample.Pitch), Math.Max(_maximum.Roll, sample.Roll));
        if (_maximum.Yaw - _minimum.Yaw > MaxStationarySpread ||
            _maximum.Pitch - _minimum.Pitch > MaxStationarySpread ||
            _maximum.Roll - _minimum.Roll > MaxStationarySpread)
        {
            ClearCalibrationWindow();
            CalibrationState = "Waiting for the remote to settle.";
            return;
        }

        // A slow stationary axis can have a large constant offset from nominal neutral.
        _sumYaw += sample.Yaw;
        _sumPitch += sample.Pitch;
        _sumRoll += sample.Roll;
        _stableSamples++;
        _stableSeconds += dt;
        if (_stableSamples < 30 || _stableSeconds < StableSecondsRequired) return;

        _bias = new(0, _sumYaw / _stableSamples, _sumPitch / _stableSamples, _sumRoll / _stableSamples);
        Calibrating = false;
        CalibrationState = "Calibration complete.";
    }

    public void Update(Sample sample, double dt, Settings settings)
    {
        if (!double.IsFinite(dt) || dt <= 0 || dt > 0.15 ||
            !double.IsFinite(sample.Yaw) || !double.IsFinite(sample.Pitch) || !double.IsFinite(sample.Roll) ||
            Math.Abs(sample.Yaw) > 2000 || Math.Abs(sample.Pitch) > 2000 || Math.Abs(sample.Roll) > 2000)
        {
            SuppressedReports++;
            if (Calibrating) ClearCalibrationWindow();
            Reset();
            return;
        }

        if (Calibrating)
        {
            CalibrateSample(sample, dt);
            return;
        }

        if (!settings.Enabled) { Reset(); return; }
        if (!_ready)
        {
            // Require a neutral report after reconnect, pause, or remapping.
            _ready = sample.Buttons == 0;
            _previous = sample.Buttons;
            return;
        }

        Button pressed = sample.Buttons & ~_previous;
        if ((pressed & settings.Clutch) != 0) _toggled = !_toggled;
        bool active = settings.Mode switch
        {
            Activation.Always => true,
            Activation.Toggle => _toggled,
            _ => (sample.Buttons & settings.Clutch) != 0
        };

        if (!active || !_active) ClearMotion();
        if (active && _active)
        {
            double alpha = settings.Smoothing <= 0 ? 1 : 1 - Math.Exp(-dt * 1000 / settings.Smoothing);
            double x = Trim(sample.Yaw - _bias.Yaw, settings.DeadZone) * (settings.InvertX ? -1 : 1);
            double y = Trim(sample.Pitch - _bias.Pitch, settings.DeadZone) * (settings.InvertY ? -1 : 1);
            _x += (x - _x) * alpha;
            _y += (y - _y) * alpha;
            _carryX += _x * dt * settings.Sensitivity;
            _carryY += _y * dt * settings.Sensitivity;
            int ix = (int)_carryX, iy = (int)_carryY;
            _carryX -= ix;
            _carryY -= iy;
            if (ix != 0 || iy != 0) desktop.Move(Math.Clamp(ix,-250,250), Math.Clamp(iy,-250,250));
        }
        _active = active;

        foreach (Action action in Enum.GetValues<Action>())
        {
            if (action == Action.None) continue;
            bool held = false, edge = false;
            foreach (var (button, mapped) in settings.Bindings)
            {
                if (mapped != action || (settings.Mode != Activation.Always && button == settings.Clutch)) continue;
                held |= (sample.Buttons & button) != 0;
                edge |= (pressed & button) != 0;
            }
            if (action is Action.LeftClick or Action.RightClick)
            {
                if (held != _held.Contains(action))
                {
                    desktop.Act(action, held);
                    if (held) _held.Add(action);
                    else _held.Remove(action);
                }
            }
            else if (edge)
            {
                desktop.Act(action, true);
                _repeat[action] = 0.35;
            }
            else if (held && action is Action.ScrollUp or Action.ScrollDown && _repeat.TryGetValue(action, out double timer))
            {
                timer -= dt;
                if (timer <= 0) { desktop.Act(action, true); timer = 0.085; }
                _repeat[action] = timer;
            }
            else if (!held) _repeat.Remove(action);
        }
        _previous = sample.Buttons;
    }

    private static double Trim(double value, double zone) => Math.Sign(value) * Math.Max(0, Math.Abs(value) - zone);
}
