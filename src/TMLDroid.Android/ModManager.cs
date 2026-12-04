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
        public string DisplayName { get; init; } = "";
        public string Author { get; init; } = "";
        public string Description { get; init; } = "";
        /// <summary>Required mods (modReferences), names without "@version".</summary>
        public string[] Deps { get; init; } = [];
        public string Title => DisplayName.Length > 0 ? DisplayName : Name;
    }

    // parsed .tmod info, keyed by path + size + mtime (parsing on every redraw would be wasteful)
    static readonly Dictionary<string, ModInfo> cache = new();
    static readonly Dictionary<string, byte[]?> iconCache = new();
    static string Key(string file) { var f = new FileInfo(file); return $"{file}|{f.Length}|{f.LastWriteTimeUtc.Ticks}"; }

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
            var key = Key(file);
            if (cache.TryGetValue(key, out var cached)) { list.Add(cached); continue; }
            try
            {
                var info = Read(file, size);
                cache[key] = info;
                list.Add(info);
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
    /// then the data block: string name, string version, int file count, per file (string path,
    /// int length, int compressed length), then the file bodies in the same order (raw deflate
    /// when compressed). Strings are BinaryWriter strings.
    /// </summary>
    sealed class TmodReader : IDisposable
    {
        readonly FileStream fs;
        readonly BinaryReader r;
        public readonly string Name, Version, Tml;
        readonly List<(string path, int len, int clen, long offset)> files = new();

        public TmodReader(string file)
        {
            fs = File.OpenRead(file);
            r = new BinaryReader(fs, Encoding.UTF8);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "TMOD") throw new InvalidDataException("not a .tmod");
            Tml = r.ReadString();
            r.ReadBytes(20 + 256);
            r.ReadInt32();
            Name = r.ReadString();
            Version = r.ReadString();
            int count = r.ReadInt32();
            if (count < 0 || count > 1_000_000) throw new InvalidDataException("bad file table");
            var table = new List<(string, int, int)>(count);
            for (int i = 0; i < count; i++) table.Add((r.ReadString(), r.ReadInt32(), r.ReadInt32()));
            long offset = fs.Position;
            foreach (var (path, len, clen) in table) { files.Add((path, len, clen, offset)); offset += clen; }
        }

        public byte[]? Get(string path)
        {
            foreach (var f in files)
            {
                if (!string.Equals(f.path, path, StringComparison.OrdinalIgnoreCase)) continue;
                fs.Position = f.offset;
                var raw = r.ReadBytes(f.clen);
                if (f.clen == f.len) return raw;
                using var ds = new System.IO.Compression.DeflateStream(new MemoryStream(raw), System.IO.Compression.CompressionMode.Decompress);
                var outp = new MemoryStream(f.len);
                ds.CopyTo(outp);
                return outp.ToArray();
            }
            return null;
        }

        public void Dispose() { r.Dispose(); fs.Dispose(); }
    }

    static ModInfo Read(string file, long size)
    {
        using var t = new TmodReader(file);
        var info = new ModInfo(file, t.Name, t.Version, t.Tml, size);
        try
        {
            if (t.Get("Info") is { } bytes) info = ParseInfo(bytes, info);
        }
        catch (Exception e) { HostLog.Info($"mod info unreadable ({t.Name}): {e.Message}"); }
        return info;
    }

    /// <summary>tModLoader BuildProperties: tag strings, each followed by its value; "" ends.</summary>
    static ModInfo ParseInfo(byte[] bytes, ModInfo info)
    {
        using var r = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        string[] ReadList() { var l = new List<string>(); for (string s; (s = r.ReadString()).Length > 0;) l.Add(s); return l.ToArray(); }
        string display = "", author = "", desc = "";
        string[] deps = [];
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            var tag = r.ReadString();
            switch (tag)
            {
                case "": return Done();
                case "dllReferences": case "weakReferences": case "sortAfter": case "sortBefore": ReadList(); break;
                case "modReferences": deps = ReadList().Select(d => d.Split('@')[0].Trim()).Where(d => d.Length > 0).ToArray(); break;
                case "author": author = r.ReadString(); break;
                case "displayName": display = r.ReadString(); break;
                case "description": desc = r.ReadString(); break;
                case "version": case "homepage": case "eacPath": case "buildVersion": case "languageVersion": r.ReadString(); break;
                case "side": r.ReadByte(); break;
                case "noCompile": case "!hideCode": case "!hideResources": case "includeSource": case "playableOnPreview":
                case "translationMod": case "!playableOnPreview": break;
                default: return Done(); // unknown tag: keep what we have
            }
        }
        return Done();
        ModInfo Done() => info with { DisplayName = StripTags(display), Author = StripTags(author), Description = desc, Deps = deps };
    }

    /// <summary>Chat tags in names: "[c/FF0000:Calamity]" -> "Calamity", "[i:123]" -> "".</summary>
    public static string StripTags(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[c/[0-9A-Fa-f]{6}:([^\]]*)\]", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[[a-z]+(/[^:\]]*)?:[^\]]*\]", "");
        return s.Trim();
    }

    /// <summary>The mod's icon.png (shown in the in-game mod list), or null.</summary>
    public static byte[]? Icon(ModInfo mod)
    {
        var key = Key(mod.File);
        if (iconCache.TryGetValue(key, out var b)) return b;
        try { using var t = new TmodReader(mod.File); b = t.Get("icon.png"); }
        catch (Exception e) { HostLog.Info($"mod icon unreadable ({mod.Name}): {e.Message}"); b = null; }
        return iconCache[key] = b;
    }

    /// <summary>Required mods of <paramref name="mod"/> that are missing or switched off.</summary>
    public static (List<string> missing, List<string> off) DepIssues(ModInfo mod, List<ModInfo> all, HashSet<string> enabled)
    {
        var missing = new List<string>(); var off = new List<string>();
        foreach (var d in mod.Deps)
        {
            if (!all.Any(m => m.Name.Equals(d, StringComparison.OrdinalIgnoreCase))) missing.Add(d);
            else if (!enabled.Contains(d)) off.Add(d);
        }
        return (missing, off);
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

    /// <summary>Enabling also switches on installed dependencies (like tModLoader's menu); returns them.</summary>
    public static List<string> SetEnabled(string name, bool on)
    {
        var set = Enabled();
        var also = new List<string>();
        if (on)
        {
            var all = List();
            var queue = new Queue<string>([name]);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                if (!set.Add(n) && n != name) continue;
                if (n != name) also.Add(n);
                var m = all.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
                if (m == null) continue;
                foreach (var d in m.Deps)
                    if (all.Any(x => x.Name.Equals(d, StringComparison.OrdinalIgnoreCase)) && !set.Contains(d)) queue.Enqueue(d);
            }
        }
        else set.Remove(name);
        Save(set);
        HostLog.Info($"mod {(on ? "enabled" : "disabled")}: {name}" + (also.Count > 0 ? " (+ " + string.Join(", ", also) + ")" : ""));
        return also;
    }

    // ---- mod sets: named lists of enabled mods, switched with one tap ----
    static string SetsJson => Path.Combine(Paths.Saves, "tmldroid-modsets.json");

    public static Dictionary<string, string[]> Sets()
    {
        try
        {
            if (File.Exists(SetsJson))
                return JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(SetsJson)) ?? new();
        }
        catch (Exception e) { HostLog.Info("modsets unreadable: " + e.Message); }
        return new();
    }

    static void SaveSets(Dictionary<string, string[]> sets)
    {
        Directory.CreateDirectory(Paths.Saves);
        File.WriteAllText(SetsJson, JsonSerializer.Serialize(sets, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void SaveSet(string title)
    {
        var sets = Sets();
        sets[title] = Enabled().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        SaveSets(sets);
        HostLog.Info($"mod set saved: {title} ({sets[title].Length})");
    }

    public static void DeleteSet(string title) { var sets = Sets(); sets.Remove(title); SaveSets(sets); }

    /// <summary>Enables exactly the set's mods that are installed; returns the ones that are missing.</summary>
    public static List<string> ApplySet(string title)
    {
        if (!Sets().TryGetValue(title, out var names)) return [];
        var installed = List();
        var on = names.Where(n => installed.Any(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
        Save(on);
        HostLog.Info($"mod set applied: {title}");
        return names.Except(on, StringComparer.OrdinalIgnoreCase).ToList();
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
