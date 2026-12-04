using System.Reflection;
using Android.Runtime;

namespace TMLDroid;

/// <summary>
/// Bridge between the Java overlay (TouchControls) and Terraria:
///  - tells the overlay whether a world is loaded (Main.gameMenu == false), so the joystick and
///    buttons are shown in game only;
///  - executes overlay commands (in-game menu, zoom) on Terraria's main thread.
/// </summary>
public static class GameState
{
    const int CmdMenu = 1, CmdZoomIn = 2, CmdZoomOut = 3, CmdSave = 4;

    static DateTime lastSave;
    static int lastGen0, lastGen1;
    static double lastPauseMs;

    /// <summary>
    /// Player + world save, as Terraria's own autosave does it: on a background thread while the
    /// game loop goes on (here the loop is usually blocked by SDL while the app is paused).
    /// </summary>
    static void SaveNow(Assembly tml)
    {
        if (DateTime.UtcNow - lastSave < TimeSpan.FromSeconds(20)) { HostLog.Info("autosave: skipped (saved < 20 s ago)"); return; }
        lastSave = DateTime.UtcNow;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var main = tml.GetType("Terraria.Main")!;
            var fileData = main.GetProperty("ActivePlayerFileData", S)?.GetValue(null)
                           ?? main.GetField("ActivePlayerFileData", S)?.GetValue(null);
            var savePlayer = tml.GetType("Terraria.Player")!.GetMethods(S)
                .FirstOrDefault(m => m.Name == "SavePlayer" && m.GetParameters().Length >= 1);
            if (fileData != null && savePlayer != null)
            {
                var ps = savePlayer.GetParameters();
                var args = new object?[ps.Length];
                args[0] = fileData;
                for (int i = 1; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : false;
                savePlayer.Invoke(null, args);
            }
            var player = sw.ElapsedMilliseconds;

            var saveWorld = tml.GetType("Terraria.IO.WorldFile")!.GetMethods(S)
                .Where(m => m.Name == "SaveWorld" && m.GetParameters().All(p => p.ParameterType == typeof(bool)))
                .OrderBy(m => m.GetParameters().Length).FirstOrDefault();
            if (saveWorld != null)
                saveWorld.Invoke(null, saveWorld.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : false).ToArray());
            HostLog.Info($"autosave: player {player} ms, world {sw.ElapsedMilliseconds - player} ms");
        }
        catch (Exception e)
        {
            HostLog.Info("autosave failed: " + (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message);
        }
    }

    static long RssMb()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                    return long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) >> 10;
        }
        catch { }
        return -1;
    }

    public static void StartWatching(Assembly tml)
    {
        // Reading Main.* would run Main's (huge, order-sensitive) static constructor on this thread
        // if the game has not touched Main yet. Program.LoadedEverything (Program's cctor already ran)
        // turns true only after Main.LoadContent, so nothing of Main is read before that.
        var loaded = tml.GetType("Terraria.Program")?.GetField("LoadedEverything", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var main = tml.GetType("Terraria.Main");
        var gameMenu = main?.GetField("gameMenu", BindingFlags.Public | BindingFlags.Static);
        var zoom = main?.GetField("GameZoomTarget", BindingFlags.Public | BindingFlags.Static);
        var queue = main?.GetMethod("QueueMainThreadAction", BindingFlags.Public | BindingFlags.Static, [typeof(Action)]);
        var frameRate = main?.GetField("frameRate", BindingFlags.Public | BindingFlags.Static);
        var inventory = main?.GetField("playerInventory", BindingFlags.Public | BindingFlags.Static);
        var netMode = main?.GetField("netMode", BindingFlags.Public | BindingFlags.Static);
        var openOptions = tml.GetType("Terraria.IngameOptions")?.GetMethod("Open", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        HostLog.Info($"GameState: loaded={loaded != null} gameMenu={gameMenu != null} zoom={zoom != null} queue={queue != null} options={openOptions != null}");

        new Thread(() =>
        {
            bool? last = null, lastInv = null;
            int lastNet = -1;
            int tick = 0;
            while (true)
            {
                Thread.Sleep(50);
                try
                {
                    if (loaded != null && !(bool)loaded.GetValue(null)!) continue;

                    for (int cmd = Poll(); cmd != 0; cmd = Poll())
                    {
                        if (cmd is CmdZoomIn or CmdZoomOut)
                        {
                            // a float store: safe from this thread, no need to wait for the game loop
                            if (zoom == null) { HostLog.Info("zoom: Main.GameZoomTarget not found"); continue; }
                            var before = (float)zoom.GetValue(null)!;
                            var z = Math.Clamp(before + (cmd == CmdZoomIn ? 0.1f : -0.1f), 1f, 2f);
                            zoom.SetValue(null, z);
                            HostLog.Info($"zoom: {before:0.00} -> {z:0.00}");
                        }
                        else if (cmd == CmdSave)
                        {
                            if (gameMenu == null || (bool)gameMenu.GetValue(null)!) continue; // nothing to save in menus
                            SaveNow(tml);
                        }
                        else if (cmd == CmdMenu)
                        {
                            if (gameMenu != null && (bool)gameMenu.GetValue(null)!) continue; // already in the main menu
                            Action open = () => openOptions?.Invoke(null, null);
                            if (queue != null) queue.Invoke(null, [open]); else open();
                            HostLog.Info("menu: IngameOptions.Open" + (queue != null ? " (queued)" : " (direct)"));
                        }
                    }

                    if (inventory != null)
                    {
                        var inv = !(bool)gameMenu!.GetValue(null)! && (bool)inventory.GetValue(null)!;
                        if (inv != lastInv) { NotifyInventory(inv); lastInv = inv; }
                    }

                    if (netMode != null)
                    {
                        var nm = (int)netMode.GetValue(null)!;
                        if (nm != lastNet)
                        {
                            if (lastNet != -1) HostLog.Info("net: " + (nm switch { 0 => "single player", 1 => "client (multiplayer)", 2 => "server", _ => nm.ToString() }));
                            lastNet = nm;
                        }
                    }

                    if (++tick % 5 != 0 || gameMenu == null) continue;
                    var inGame = !(bool)gameMenu.GetValue(null)!;
                    if (inGame && tick % 600 == 0) // every 30 s in a world
                    {
                        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1);
                        double pause = 0;
                        try { pause = GC.GetTotalPauseDuration().TotalMilliseconds; } catch { }
                        HostLog.Info($"perf: {frameRate?.GetValue(null) ?? "?"} fps, RSS {RssMb()} MB, GC heap {GC.GetTotalMemory(false) >> 20} MB, " +
                                     $"GCs in 30 s: minor {g0 - lastGen0}, major {g1 - lastGen1}, pause total {pause - lastPauseMs:0} ms");
                        lastGen0 = g0; lastGen1 = g1; lastPauseMs = pause;
                    }
                    if (inGame == last) continue;
                    Notify(inGame);
                    last = inGame;
                    HostLog.Info("in world: " + inGame);
                }
                catch (Exception e)
                {
                    HostLog.Info("GameState: " + e.Message);
                    Thread.Sleep(5000);
                }
            }
        }) { IsBackground = true, Name = "TMLDroid state" }.Start();
    }

    static IntPtr cls, notifyMethod, pollMethod, inventoryMethod;

    static void EnsureClass()
    {
        if (cls != IntPtr.Zero) return;
        // .NET for Android's JNIEnv.FindClass already returns a *global* reference
        // (deleting it as a local one aborts the process: "Attempt to delete global reference").
        cls = JNIEnv.FindClass("io/github/tmldroid/GameActivity");
        notifyMethod = JNIEnv.GetStaticMethodID(cls, "setInGame", "(Z)V");
        pollMethod = JNIEnv.GetStaticMethodID(cls, "pollCommand", "()I");
        inventoryMethod = JNIEnv.GetStaticMethodID(cls, "setInventory", "(Z)V");
    }

    static void Notify(bool inGame)
    {
        EnsureClass();
        JNIEnv.CallStaticVoidMethod(cls, notifyMethod, new JValue(inGame));
    }

    static void NotifyInventory(bool open)
    {
        EnsureClass();
        JNIEnv.CallStaticVoidMethod(cls, inventoryMethod, new JValue(open));
    }

    static int Poll()
    {
        EnsureClass();
        return JNIEnv.CallStaticIntMethod(cls, pollMethod);
    }
}
