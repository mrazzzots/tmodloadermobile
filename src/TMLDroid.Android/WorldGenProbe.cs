using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;

namespace TMLDroid.Compat;

/// <summary>
/// Diagnostics for world generation: TmlPatcher makes GenPass.Apply call Before/After, and we log
/// per pass how long it took and how many empty cells there are just under the surface (sampled).
/// A pass that suddenly adds many of them is the one punching holes into the terrain.
/// </summary>
public static class WorldGenProbe
{
    static Func<int, int, int>? cell; // 0 = air, 1 = solid tile, 2 = liquid without tile
    static Func<int>? maxX, maxY;
    static bool broken;
    static readonly Stopwatch sw = new();
    static long before;

    public static void Before(object pass)
    {
        if (broken) return;
        try
        {
            Init(pass.GetType().Assembly);
            before = Count();
            sw.Restart();
        }
        catch (Exception e) { broken = true; HostLog.Info("worldgen probe off: " + e.Message); }
    }

    public static void After(object pass)
    {
        if (broken || cell == null) return;
        try
        {
            var ms = sw.ElapsedMilliseconds;
            var after = Count();
            var name = pass.GetType().GetField("Name")?.GetValue(pass) as string ?? pass.GetType().Name;
            var owner = pass.GetType().Assembly.GetName().Name;
            HostLog.Info($"gen: {name} [{owner}] {ms} ms, holes {before} -> {after} ({after - before:+#;-#;0})");
        }
        catch (Exception e) { broken = true; HostLog.Info("worldgen probe off: " + e.Message); }
    }

    static void Init(Assembly tml)
    {
        if (cell != null) return;
        var main = tml.GetType("Terraria.Main")!;
        var tileField = main.GetField("tile", BindingFlags.Public | BindingFlags.Static)!;
        var tileType = tml.GetType("Terraria.Tile")!;
        var indexer = tileField.FieldType.GetProperty("Item", [typeof(int), typeof(int)])!.GetMethod!;
        var x = Expression.Parameter(typeof(int)); var y = Expression.Parameter(typeof(int));
        var t = Expression.Variable(tileType);
        var hasTile = Expression.Property(t, "HasTile");
        var liquid = Expression.Property(t, "LiquidAmount");
        var body = Expression.Block(typeof(int), [t],
            Expression.Assign(t, Expression.Call(Expression.Field(null, tileField), indexer, x, y)),
            Expression.Condition(hasTile, Expression.Constant(1),
                Expression.Condition(Expression.GreaterThan(Expression.Convert(liquid, typeof(int)), Expression.Constant(0)),
                    Expression.Constant(2), Expression.Constant(0))));
        cell = Expression.Lambda<Func<int, int, int>>(body, x, y).Compile();
        maxX = Expression.Lambda<Func<int>>(Expression.Field(null, main.GetField("maxTilesX")!)).Compile();
        maxY = Expression.Lambda<Func<int>>(Expression.Field(null, main.GetField("maxTilesY")!)).Compile();
    }

    /// <summary>Dry air cells within 12 tiles under the first solid tile, every 4th column.</summary>
    static long Count()
    {
        int w = maxX!(), h = maxY!();
        long n = 0;
        for (int x = 50; x < w - 50; x += 4)
        {
            int y = 40, limit = h / 2;
            while (y < limit && cell!(x, y) != 1) y++;
            if (y >= limit) continue;
            for (int d = 1; d <= 12 && y + d < h; d++)
                if (cell!(x, y + d) == 0) n++;
        }
        return n;
    }
}
