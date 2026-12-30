using ScreenshotBox.Core;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok   " : "FEHL ") + name); if (!ok) failed++; }

var t = new DateTime(2026, 11, 6, 14, 3, 5);
Check("Name de", FileNamer.Name(false, t, true) == "Bildschirmfoto 2026-11-06 um 14.03.05.png");
Check("Name en", FileNamer.Name(false, t, false) == "Screenshot 2026-11-06 at 14.03.05.png");
Check("Video de", FileNamer.Name(true, t, true) == "Bildschirmaufnahme 2026-11-06 um 14.03.05.mp4");
Check("Index", FileNamer.Name(false, t, false, 2) == "Screenshot 2026-11-06 at 14.03.05 (2).png");

var dir = Path.Combine(Path.GetTempPath(), "sbtest-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(dir);
var first = FileNamer.Unique(dir, "a.png"); File.WriteAllText(first, "");
Check("Unique 2", Path.GetFileName(FileNamer.Unique(dir, "a.png")) == "a 2.png");

var cmd = RecordCommand.Build(new RecordRequest("C:\\x y\\o.mp4", 1, 10, 20, 641, 361, true, null));
var fc = cmd[cmd.IndexOf("-filter_complex") + 1];
Check("ddagrab gerade Maße", fc.Contains("video_size=640x360") && fc.Contains("output_idx=1") && fc.Contains("offset_x=10:offset_y=20") && fc.Contains("draw_mouse=1"));
Check("ohne Mikro kein dshow", !cmd.Contains("dshow") && !cmd.Contains("0:a"));
var withMic = RecordCommand.Build(new RecordRequest("o.mp4", 0, 0, 0, 100, 100, false, "Mikrofon (Realtek(R) Audio)"));
Check("Mikro", withMic.Contains("audio=Mikrofon (Realtek(R) Audio)") && withMic.Contains("0:a") && withMic.IndexOf("-i") < withMic.IndexOf("-filter_complex"));
var second = RecordCommand.Build(new RecordRequest("o.mp4", 0, 0, 0, 100, 100, false, null, Adapter: 1));
Check("zweite Grafikkarte", second.Contains("d3d11va=sbx:1") && !cmd.Contains("-init_hw_device"));
Check("Join quotet", RecordCommand.Join(["-i", "a b"]) == "-i \"a b\"");

var newStyle = """
[dshow @ 000001] "Integrated Camera" (video)
[dshow @ 000001]   Alternative name "@device_pnp_\\?\usb"
[dshow @ 000001] "Mikrofonarray (Realtek(R) Audio)" (audio)
[dshow @ 000001]   Alternative name "@device_cm_{33D9A762}\wave_{X}"
[dshow @ 000001] "Headset (Jabra)" (audio)
""";
var mics = DshowParser.AudioDevices(newStyle);
Check("dshow neu", mics.SequenceEqual(["Mikrofonarray (Realtek(R) Audio)", "Headset (Jabra)"]));
var oldStyle = """
[dshow @ 01] DirectShow video devices (some may be both video and audio devices)
[dshow @ 01]  "Cam"
[dshow @ 01] DirectShow audio devices
[dshow @ 01]  "Mic 1"
[dshow @ 01]     Alternative name "@device_cm_x"
""";
Check("dshow alt", DshowParser.AudioDevices(oldStyle).SequenceEqual(["Mic 1"]));

var sp = Path.Combine(dir, "s.json");
var s = new Settings { Timer = 5, Mode = CaptureMode.RecordSelection, ScreenshotTarget = Target.Clipboard, Selection = new() { Monitor = "\\\\.\\DISPLAY2", X = 1, Y = 2, W = 3, H = 4 } };
s.Save(sp);
var l = Settings.Load(sp);
Check("Einstellungen", l.Timer == 5 && l.Mode == CaptureMode.RecordSelection && l.ScreenshotTarget == Target.Clipboard && l.Selection?.Monitor == "\\\\.\\DISPLAY2" && l.Selection.H == 4);
Check("Zwischenablage ohne Ordner", l.FolderFor(false) == null);
Check("Modus Video", CaptureMode.RecordScreen.IsVideo() && !CaptureMode.Window.IsVideo() && CaptureMode.RecordSelection.IsSelection());

const HotkeyMods cs = HotkeyMods.Ctrl | HotkeyMods.Shift;
Check("Kürzel Standard", l.GetHotkey(HotkeyAction.Selection) == new Hotkey(cs, '4') && l.GetHotkey(HotkeyAction.ScreenClipboard) == new Hotkey(cs | HotkeyMods.Alt, '3'));
Check("Kürzel Standard steht nicht in der Datei", l.Hotkeys.Count == 0);
Check("Kürzel Standards sind erlaubt und verschieden", Enum.GetValues<HotkeyAction>().Select(Hotkey.Default).Where(h => h.Allowed).Distinct().Count() == Enum.GetValues<HotkeyAction>().Length);
foreach (var h in new Hotkey[] { new(cs, '4'), new(0, Hotkey.PrintScreen), new(HotkeyMods.Win | HotkeyMods.Alt, 'S'), new(HotkeyMods.Shift, Hotkey.F24), new(HotkeyMods.Ctrl, 0xBA), new(0, Hotkey.Pause), new(HotkeyMods.Alt, Hotkey.ScrollLock), Hotkey.None })
    Check($"Kürzel hin und zurück „{h}“", Hotkey.TryParse(h.ToString(), out var back) && back == h);
foreach (var bad in new[] { "A", "Shift+A", "Ctrl+", "Ctrl", "Ctrl+A+B", "F25", "Ctrl+Quatsch", "Ctrl+VK10", "Ctrl+VKFFFF", "Return", null })
    Check($"Kürzel ungültig „{bad}“", !Hotkey.TryParse(bad, out _));
l.SetHotkey(HotkeyAction.Selection, new(0, Hotkey.PrintScreen));
l.SetHotkey(HotkeyAction.Screen, Hotkey.None);
l.SetHotkey(HotkeyAction.Toolbar, Hotkey.Default(HotkeyAction.Toolbar));
l.Save(sp);
var k = Settings.Load(sp);
Check("Kürzel gesichert", k.GetHotkey(HotkeyAction.Selection) == new Hotkey(0, Hotkey.PrintScreen) && k.GetHotkey(HotkeyAction.Screen).IsNone && k.Hotkeys.Count == 2 && k.Timer == 5);
File.WriteAllText(sp, """{ "Timer": 10, "Hotkeys": { "Selection": "A", "Screen": null, "Unbekannt": "Ctrl+X" } }""");
var broken = Settings.Load(sp);
Check("Kürzel kaputt → Standard, Rest bleibt", broken.Timer == 10 && broken.GetHotkey(HotkeyAction.Selection) == Hotkey.Default(HotkeyAction.Selection) && broken.GetHotkey(HotkeyAction.Screen) == Hotkey.Default(HotkeyAction.Screen));
File.WriteAllText(sp, """{ "Timer": 10, "Hotkeys": null }""");
Check("Kürzel null", Settings.Load(sp).GetHotkey(HotkeyAction.Toolbar) == Hotkey.Default(HotkeyAction.Toolbar));
Loc.German = true;
Check("Kürzel Anzeige de", new Hotkey(cs | HotkeyMods.Alt, '3').Label() == "Strg+Umschalt+Alt+3" && new Hotkey(0, Hotkey.PrintScreen).Label() == "Druck" && Hotkey.ModsLabel(cs) == "Strg+Umschalt+");
Check("Kürzel Tastenname", new Hotkey(HotkeyMods.Ctrl, 0xBA).Label(_ => "Ü") == "Strg+Ü" && new Hotkey(HotkeyMods.Ctrl, 0xBA).Label(_ => "") == "Strg+VKBA");
Loc.German = false;
Check("Kürzel Anzeige en", new Hotkey(cs, '4').Label() == "Ctrl+Shift+4" && Hotkey.None.Label() == "none");

Directory.Delete(dir, true);
Console.WriteLine(failed == 0 ? "Alle Tests bestanden" : $"{failed} Test(s) fehlgeschlagen");
return failed == 0 ? 0 : 1;
