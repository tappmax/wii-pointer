using System;
using System.Collections.Generic;
using System.IO;
using WiiPointer;
using Action = WiiPointer.Action;

int count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    count++;
}

var fake = new Desktop();
var pointer = new Pointer(fake);
var settings = new Settings { Smoothing = 0, DeadZone = 0, Sensitivity = 10 };
void Report(Button buttons = 0, double yaw = 0, double pitch = 0, double dt = 0.01) =>
    pointer.Update(new(buttons, yaw, pitch, 0), dt, settings);

Report();
Report(Button.B, 50);
Check(fake.X == 0, "activation discards prior motion");
for (int i = 0; i < 10; i++) Report(Button.B, 2);
Check(fake.X == 2, "fractional movement survives across reports");
Report(0, 100);
Check(fake.X == 2, "release freezes immediately");
settings.InvertX = settings.InvertY = true;
Report(Button.B);
Report(Button.B, 10, 10);
Check(fake.X == 1 && fake.Y == -1, "both axes invert");
settings.InvertX = settings.InvertY = false;
settings.DeadZone = 2;
Report(Button.B, 1);
Check(pointer.Filtered.X == 0, "dead zone");
settings.Smoothing = 50;
Report(Button.B, 12);
Check(pointer.Filtered.X is > 0 and < 10, "time-based smoothing");
Report(Button.A);
pointer.Disconnect();
Check(fake.Events.Contains((Action.LeftClick,true)) && fake.Events[^1] == (Action.LeftClick,false), "disconnect releases drag");
Report(Button.A);
Check(fake.Events[^1] == (Action.LeftClick,false), "held button suppressed after reconnect");
Report();
Report(Button.Home);
Report(Button.Home);
Check(fake.Events.FindAll(e => e.Item1 == Action.PlayPause).Count == 1, "media fires on edges");
Report(Button.Two);
Report(Button.Two);
Report();
Report(Button.Two);
Check(fake.Events.FindAll(e => e.Item1 == Action.Magnifier).Count == 2, "2 toggles magnifier once per press");
Report(Button.Up);
for (int i = 0; i < 60; i++) Report(Button.Up);
Check(fake.Events.FindAll(e => e.Item1 == Action.ScrollUp).Count >= 3, "held scroll repeats");
Report(Button.A);
Report(Button.A, double.NaN);
Check(pointer.SuppressedReports == 1 && fake.Events[^1] == (Action.LeftClick,false), "invalid sample releases input");

pointer.StartCalibration();
for (int i = 0; i < 110; i++) Report(Button.A, 3, 1);
Check(!pointer.Calibrating && Math.Abs(pointer.Bias.Yaw-3) < 0.001, "stationary bias calibration");
int before = fake.Events.Count;
pointer.StartCalibration();
for (int i = 0; i < 810; i++) Report(Button.A, i % 2 * 12);
Check(!pointer.Calibrating && pointer.CalibrationState.StartsWith("Could not") &&
    fake.Events.Count == before, "continuous movement times out without input");
pointer.StartCalibration();
for (int i = 0; i < 20; i++) Report(Button.A, i % 2 * 40);
for (int i = 0; i < 110; i++) Report(Button.A, 35 + (i % 2 == 0 ? 2 : -2), -29);
Check(!pointer.Calibrating && Math.Abs(pointer.Bias.Yaw - 35) < 0.1 &&
    pointer.Bias.Pitch == -29 && fake.Events.Count == before, "calibration recovers after placement and accepts a stable offset");

settings = new Settings { Mode = Activation.Toggle, Smoothing = 0, DeadZone = 0, Sensitivity = 10 };
pointer.Disconnect();
Report(); Report(Button.B); Report(0, 10);
int toggled = fake.X;
Report(Button.B, 10); Report(0, 10);
Check(fake.X == toggled && toggled > 1, "toggle resumes and freezes");
settings.Mode = Activation.Always;
pointer.Reset();
Report(); Report(); Report(0, 20);
Check(fake.X == toggled + 2, "always-active motion");
settings.Mode = Activation.Hold;
settings.Sensitivity = 20;
pointer.Reset();
Report(); Report(Button.B); Report(Button.B, 10, dt:0.02);
Check(fake.X == toggled + 6, "elapsed time and sensitivity scale movement");

var fixture = new byte[] { 0x32, 0x08, 0x0C, 20, 0, 20, 0x83, 0x82, 0x82 };
Check(Protocol.TrySample(fixture, out var sample) && sample.Buttons == (Button.Up|Button.A|Button.B) &&
    sample.Yaw == -1 && sample.Pitch == 1, "MotionPlus report fixture with corrected pointer directions");
fixture[8] = 0x80;
Check(!Protocol.TrySample(fixture, out _) && !Protocol.TrySample(new byte[] { 0x32 }, out _), "invalid report rejected");
var command = Protocol.Write(0xfe, 4);
Check(command.AsSpan(0,7).SequenceEqual(new byte[] {0x16,4,0xa6,0,0xfe,1,4}), "MotionPlus register command");
string path = Path.Combine(Path.GetTempPath(), "WiiPointer.Tests", Guid.NewGuid().ToString("N") + ".json");
try
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, """{"Bindings":{"256":10,"2048":1}}""");
    var upgraded = Settings.Load(path);
    Check(upgraded.Bindings[Button.Two] == Action.Magnifier && upgraded.Bindings[Button.A] == Action.LeftClick,
        "legacy 2 binding upgrades without changing other bindings");
    upgraded.Bindings[Button.Two] = Action.Fullscreen;
    upgraded.Save(path);
    Check(Settings.Load(path).Bindings[Button.Two] == Action.Fullscreen, "explicit F11 mapping survives reload");
    settings.Bindings[Button.B] = Action.Fullscreen;
    settings.Enabled = false;
    settings.Save(path);
    var restored = Settings.Load(path);
    Check(!restored.Enabled && restored.Bindings[Button.B] == Action.Fullscreen && restored.Sensitivity == 20, "settings round trip");
}
finally { File.Delete(path); }
Console.WriteLine($"{count} checks passed. No desktop input injected.");

sealed class Desktop : IDesktop
{
    public int X, Y;
    public List<(Action,bool)> Events { get; } = new();
    public void Move(int x,int y) { X += x; Y += y; }
    public void Act(Action action,bool down) => Events.Add((action,down));
}
