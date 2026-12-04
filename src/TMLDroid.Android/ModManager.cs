using System.Text;
using System.Text.Json;

namespace TMLDroid;

/// <summary>
/// Installed .tmod files in saves/Mods and tModLoader's enabled.json (a JSON array of internal mod
/// names, the same file the in-game "Mods" menu edits). Lets the launcher list, toggle and delete
/// mods without starting the game.
/// </summary>
public static class ModManager
{
    public sealed record ModInfo(string File, string Name, string Version, string TmlVersion, long Size)
    {
        public string FileName => Path.GetFileName(File);
    }

    public enum Compat { Works, Unknown }

    /// <summary>Mods tested on TMLDroid (internal names). Everything else is "not tested yet".</summary>
    static readonly HashSet<string> Tested = new(StringComparer.OrdinalIgnoreCase)
    {
        "CalamityMod", "CalamityModMusic", "RecipeBrowser",
    };

    public static Compat CompatOf(string name) => Tested.Contains(name) ? Compat.Works : Compat.Unknown;

    static string EnabledJson => Path.Combine(Paths.SavesMods, "enabled.json");

    public static List<ModInfo> List()
    {
        var list = new List<ModInfo>();
        if (!Directory.Exists(Paths.SavesMods)) return list;
        foreach (var file in Directory.EnumerateFiles(Paths.SavesMods, "*.tmod"))
        {
            var fallback = Path.GetFileNameWithoutExtension(file);
            long size = new FileInfo(file).Length;
            try
            {
                var (name, version, tml) = ReadHeader(file);
                list.Add(new ModInfo(file, name, version, tml, size));
            }
            catch (Exception e)
            {
                HostLog.Info($"mod header unreadable ({fallback}): {e.Message}");
                list.Add(new ModInfo(file, fallback, "?", "?", size));
            }
        }
        return list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// .tmod layout: "TMOD", string tML version, 20-byte hash, 256-byte signature, int32 data length,
    /// then the data block: string name, string version, ... (strings are BinaryWriter strings).
    /// </summary>
    static (string name, string version, string tml) ReadHeader(string file)
    {
        using var fs = File.OpenRead(file);
        using var r = new BinaryReader(fs, Encoding.UTF8);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "TMOD") throw new InvalidDataException("not a .tmod");
        var tml = r.ReadString();
        r.ReadBytes(20 + 256);
        r.ReadInt32();
        var name = r.ReadString();
        var version = r.ReadString();
        return (name, version, tml);
    }

    public static HashSet<string> Enabled()
    {
        try
        {
            if (File.Exists(EnabledJson))
                return new HashSet<string>(JsonSerializer.Deserialize<string[]>(File.ReadAllText(EnabledJson)) ?? [], StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) { HostLog.Info("enabled.json unreadable: " + e.Message); }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public static void SetEnabled(string name, bool on)
    {
        var set = Enabled();
        if (on) set.Add(name); else set.Remove(name);
        Save(set);
        HostLog.Info($"mod {(on ? "enabled" : "disabled")}: {name}");
    }

    public static void SetAll(bool on)
    {
        Save(on ? List().Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) : []);
        HostLog.Info(on ? "all mods enabled" : "all mods disabled");
    }

    static void Save(IEnumerable<string> names)
    {
        Directory.CreateDirectory(Paths.SavesMods);
        var json = JsonSerializer.Serialize(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(),
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(EnabledJson, json);
    }

    public static void Delete(ModInfo mod)
    {
        File.Delete(mod.File);
        SetEnabled(mod.Name, false);
        HostLog.Info("mod deleted: " + mod.FileName);
    }

    public static string FormatSize(long bytes) =>
        bytes >= 1 << 20 ? $"{bytes / (double)(1 << 20):0.#} МБ" : $"{Math.Max(1, bytes >> 10)} КБ";
}
