using System.Text.Json;
using System.Text.Json.Nodes;

namespace TMLDroid;

/// <summary>
/// Terraria's config.json (in the save directory). Every launch: fullscreen at the panel's
/// landscape resolution times the launcher's render scale (a smaller backbuffer means fewer tiles
/// and pixels per frame; FNA scales it up to the screen). Once per config version: the language
/// choice is reset (the very first run had broken touch mapping and picked a random language).
/// </summary>
public static class GameConfig
{
    const int Version = 1;
    public static readonly int[] Scales = [100, 85, 75, 60]; // 60%: height stays >= Terraria's 600 px minimum

    public static int RenderScale
    {
        get
        {
            var v = Android.App.Application.Context.GetSharedPreferences("launcher", Android.Content.FileCreationMode.Private)!.GetInt("renderScale", 100);
            return Scales.Contains(v) ? v : 100;
        }
        set => Android.App.Application.Context.GetSharedPreferences("launcher", Android.Content.FileCreationMode.Private)!
            .Edit()!.PutInt("renderScale", value)!.Apply();
    }

    public static (int w, int h) PanelSize()
    {
        var dm = Android.App.Application.Context.Resources!.DisplayMetrics!;
        int w = Math.Max(dm.WidthPixels, dm.HeightPixels), h = Math.Min(dm.WidthPixels, dm.HeightPixels);
        var wm = Android.App.Application.Context.GetSystemService(Android.Content.Context.WindowService) as Android.Views.IWindowManager;
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && wm != null)
        {
            var b = wm.MaximumWindowMetrics.Bounds;
            w = Math.Max(b.Width(), b.Height()); h = Math.Min(b.Width(), b.Height());
        }
        return (w, h);
    }

    public static (int w, int h) RenderSize(int scale)
    {
        var (w, h) = PanelSize();
        return ((int)(w * scale / 100.0) & ~1, Math.Max(600, (int)(h * scale / 100.0) & ~1));
    }

    public static void Apply(string savesDir)
    {
        var path = Path.Combine(savesDir, "config.json");
        var marker = Path.Combine(Paths.InternalRoot, $"config-v{Version}.done");
        bool first = !File.Exists(marker);

        JsonObject cfg;
        try { cfg = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new() : new(); }
        catch (Exception e) { HostLog.Info("config.json unreadable, recreating: " + e.Message); cfg = new(); }

        var scale = RenderScale;
        var (w, h) = RenderSize(scale);
        cfg["Fullscreen"] = true;
        cfg["WindowMaximized"] = false;
        cfg["WindowBorderless"] = false;
        cfg["DisplayWidth"] = w;
        cfg["DisplayHeight"] = h;
        string? oldLang = null;
        if (first) { oldLang = cfg["Language"]?.ToString(); cfg.Remove("Language"); }

        File.WriteAllText(path, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (first) File.WriteAllText(marker, DateTime.Now.ToString("O"));
        HostLog.Info($"config.json: fullscreen {w}x{h} (render scale {scale}%)" + (first ? $", language reset (was {oldLang ?? "unset"})" : ""));
    }
}
