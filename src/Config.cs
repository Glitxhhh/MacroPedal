using System.Text.Json;

namespace MacroPedal;

public class PedalCfg
{
    public string Name { get; set; } = "Pedal";
    public int Offset { get; set; }            // byte offset of the uint16 value in the HID report
    public string Keys { get; set; } = "";     // e.g. "Ctrl+Shift+F13" or "MouseLeft"; held for as long as the pedal is down. Empty = unbound
    public int PressPct { get; set; } = 40;    // actuation point: the pedal must be past this to press
    public int RapidPct { get; set; } = 10;    // rapid trigger: lifting this far off the deepest point releases, pushing this far back in re-presses; 0 = off

    /// <summary>Mouse buttons usable in a binding, as (name, virtual-key). Native.SendKey turns these VKs into mouse input.</summary>
    public static readonly (string Name, int Vk)[] MouseButtons =
    {
        ("MouseLeft", 0x01), ("MouseRight", 0x02), ("MouseMiddle", 0x04), ("Mouse4", 0x05), ("Mouse5", 0x06),
    };

    /// <summary>Parse "Ctrl+Shift+F13" into virtual-key codes (modifiers first). Empty if unbound/invalid.</summary>
    public static int[] ParseKeys(string spec)
    {
        var vks = new List<int>();
        if (string.IsNullOrWhiteSpace(spec)) return Array.Empty<int>();
        foreach (var part in spec.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": vks.Add(0x11); break;
                case "shift": vks.Add(0x10); break;
                case "alt": vks.Add(0x12); break;
                case var m when MouseButtons.Any(b => b.Name.Equals(m, StringComparison.OrdinalIgnoreCase)):
                    vks.Add(MouseButtons.First(b => b.Name.Equals(m, StringComparison.OrdinalIgnoreCase)).Vk); break;
                default:
                    if (Enum.TryParse<Keys>(part, true, out var k)) vks.Add((int)k); else return Array.Empty<int>();
                    break;
            }
        }
        return vks.ToArray();
    }
}

public class GearCfg
{
    public string Name { get; set; } = "";
    public int X { get; set; } = -1;          // recorded stick position (0..255); -1 = not recorded
    public int Y { get; set; } = -1;
    public string Keys { get; set; } = "";
}

public class ShifterBtnCfg
{
    public string Name { get; set; } = "";
    public int Byte { get; set; } = -1;       // learned report byte; -1 = not learned
    public int Mask { get; set; }
    public int Active { get; set; }           // (byte & Mask) == Active  means pressed
    public string Keys { get; set; } = "";
}

public class ShifterCfg
{
    public string Mode { get; set; } = "Tap"; // Tap = press once on entering a gear; Hold = held while in gear
    public int Radius { get; set; } = 14;     // how close (0..255 units) the stick must be to a recorded gear
    public List<ShifterBtnCfg> Buttons { get; set; } = new() { new() { Name = "Lo/Hi" }, new() { Name = "P" }, new() { Name = "Push (R)" } };
    public List<GearCfg> Gears { get; set; } = new()
    {
        new() { Name = "Neutral" }, new() { Name = "1" }, new() { Name = "2" }, new() { Name = "3" }, new() { Name = "4" },
        new() { Name = "5" }, new() { Name = "6" }, new() { Name = "R" },
    };

    /// <summary>Upgrade older saved configs: add the push-down input, drop the unused 7th gear.</summary>
    public void Fix()
    {
        // Push-down (reverse lock) is report byte 1, bit 0x80 on this shifter; built in, not shown in the UI.
        var push = Buttons.FirstOrDefault(b => b.Name.StartsWith("Push"));
        if (push == null) Buttons.Add(push = new() { Name = "Push (R)" });
        if (push.Byte < 0) { push.Byte = 1; push.Mask = 0x80; push.Active = 0x80; }
        Gears.RemoveAll(g => g.Name == "7" && g.X < 0 && g.Keys == "");
    }
}

public class AppCfg
{
    public ShifterCfg Shifter { get; set; } = new();
    public bool Enabled { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool StartInTray { get; set; } = false;
    public List<PedalCfg> Pedals { get; set; } = new()
    {
        new() { Name = "Clutch", Offset = 2, Keys = "F13" },
        new() { Name = "Brake", Offset = 6, Keys = "F14" },
        new() { Name = "Accelerator", Offset = 4, Keys = "F15" },
    };

    static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static readonly string Dir = Path.Combine(AppData, "Glitxh", "MacroPedal");
    static readonly string FilePath = Path.Combine(Dir, "config.json");
    static readonly string LegacyPath = Path.Combine(AppData, "MacroPedal", "config.json");   // pre-packaging location
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static AppCfg Load()
    {
        AppCfg c = new();
        try
        {
            if (!File.Exists(FilePath) && File.Exists(LegacyPath)) { Directory.CreateDirectory(Dir); File.Copy(LegacyPath, FilePath); }
        }
        catch { }
        try { if (File.Exists(FilePath)) c = JsonSerializer.Deserialize<AppCfg>(File.ReadAllText(FilePath)) ?? new(); }
        catch { /* corrupt config: fall back to defaults */ }
        c.Shifter.Fix();
        return c;
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opt)); }
        catch { }
    }
}
