using System.Text;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace TMLDroid;

/// <summary>Launcher: import TMLDroid.zip, start the game, share logs.</summary>
[Activity(
    Label = "TMLDroid",
    Icon = "@mipmap/ic_launcher",
    Name = "io.github.tmldroid.MainActivity",
    MainLauncher = true,
    Exported = true,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    const int PickZip = 1;
    const int PickMods = 2;

    // ---- look ----
    static readonly Android.Graphics.Color Bg = Android.Graphics.Color.ParseColor("#0E1116");
    static readonly Android.Graphics.Color Card = Android.Graphics.Color.ParseColor("#1A1F27");
    static readonly Android.Graphics.Color Accent = Android.Graphics.Color.ParseColor("#3FA34D");
    static readonly Android.Graphics.Color Text = Android.Graphics.Color.ParseColor("#ECEFF3");
    static readonly Android.Graphics.Color Muted = Android.Graphics.Color.ParseColor("#97A2AE");
    static readonly Android.Graphics.Color Warn = Android.Graphics.Color.ParseColor("#E0B050");

    TextView status = null!; // progress / result of the last action
    TextView infoTerraria = null!, infoImported = null!, infoSize = null!, infoMods = null!, infoNote = null!;
    LinearLayout infoCard = null!;
    LinearLayout modsList = null!;
    EditText serverField = null!, passField = null!;
    Button joinButton = null!;
    Button enableAllButton = null!, disableAllButton = null!, setsButton = null!;
    Button importButton = null!, finishButton = null!, playButton = null!, shareButton = null!, modsButton = null!, scaleButton = null!;

    void UpdateScaleButton()
    {
        var scale = GameConfig.RenderScale;
        var (w, h) = GameConfig.RenderSize(scale);
        scaleButton.Text = $"Разрешение: {scale}% ({w}×{h})";
    }
    bool busy;

    int Dp(float v) => (int)(v * Resources!.DisplayMetrics!.Density + 0.5f);

    Android.Graphics.Drawables.GradientDrawable Rounded(Android.Graphics.Color fill, float radiusDp, Android.Graphics.Color? stroke = null)
    {
        var d = new Android.Graphics.Drawables.GradientDrawable();
        d.SetColor(fill);
        d.SetCornerRadius(Dp(radiusDp));
        if (stroke is { } s) d.SetStroke(Dp(1), s);
        return d;
    }

    TextView Label(string text, float size, Android.Graphics.Color color, bool bold = false)
    {
        var t = new TextView(this) { Text = text, TextSize = size };
        t.SetTextColor(color);
        if (bold) t.SetTypeface(Android.Graphics.Typeface.DefaultBold, Android.Graphics.TypefaceStyle.Bold);
        return t;
    }

    Button MakeButton(string text, bool primary)
    {
        var b = new Button(this) { Text = text, TextSize = primary ? 18f : 15f };
        b.SetAllCaps(false);
        b.SetTextColor(primary ? Android.Graphics.Color.White : Text);
        b.Background = Rounded(primary ? Accent : Card, 14, primary ? null : Android.Graphics.Color.ParseColor("#2C3440"));
        b.StateListAnimator = null;
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(primary ? 60 : 50));
        lp.SetMargins(0, Dp(primary ? 16 : 6), 0, Dp(primary ? 10 : 6));
        b.LayoutParameters = lp;
        return b;
    }

    TextView Section(string text)
    {
        var t = Label(text.ToUpperInvariant(), 12f, Muted, bold: true);
        t.LetterSpacing = 0.08f;
        t.SetPadding(Dp(4), Dp(18), 0, Dp(4));
        return t;
    }

    (LinearLayout row, TextView value) InfoRow(string name)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding(0, Dp(4), 0, Dp(4));
        var n = Label(name, 14f, Muted);
        n.LayoutParameters = new LinearLayout.LayoutParams(Dp(96), ViewGroup.LayoutParams.WrapContent);
        var v = Label("—", 14f, Text);
        v.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        row.AddView(n);
        row.AddView(v);
        return (row, v);
    }

    string AppVersion => PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? "?";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.SetStatusBarColor(Bg);
        Window.SetNavigationBarColor(Bg);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(20), Dp(20), Dp(20), Dp(28));

        // header: name + version chip
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.AddView(Label("TMLDroid", 28f, Text, bold: true));
        var chip = Label("v" + AppVersion, 12f, Accent, bold: true);
        chip.Background = Rounded(Android.Graphics.Color.ParseColor("#1E3323"), 10);
        chip.SetPadding(Dp(8), Dp(2), Dp(8), Dp(2));
        var chipLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        chipLp.SetMargins(Dp(10), Dp(4), 0, 0);
        chip.LayoutParameters = chipLp;
        header.AddView(chip);
        root.AddView(header);
        root.AddView(Label("tModLoader и моды на Android", 14f, Muted));

        // game card
        infoCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        infoCard.Background = Rounded(Card, 16);
        infoCard.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));
        var cardLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.SetMargins(0, Dp(18), 0, 0);
        infoCard.LayoutParameters = cardLp;
        (var r1, infoTerraria) = InfoRow("Terraria");
        (var r2, infoImported) = InfoRow("Импорт");
        (var r3, infoSize) = InfoRow("Файлы");
        (var r4, infoMods) = InfoRow("Моды");
        infoCard.AddView(r1); infoCard.AddView(r2); infoCard.AddView(r3); infoCard.AddView(r4);
        infoNote = Label("", 13f, Warn);
        infoNote.SetPadding(0, Dp(6), 0, 0);
        infoCard.AddView(infoNote);
        root.AddView(infoCard);

        playButton = MakeButton("▶  Играть", primary: true);
        playButton.Click += (_, _) => { pendingArgs = null; Play(); };
        root.AddView(playButton);

        status = Label("", 13f, Muted);
        status.SetPadding(Dp(4), 0, Dp(4), 0);
        root.AddView(status);

        root.AddView(Section("Файлы"));
        importButton = MakeButton("Импортировать TMLDroid.zip", primary: false);
        importButton.Click += (_, _) => PickArchive();
        finishButton = MakeButton("Завершить импорт без повторного копирования", primary: false);
        finishButton.Click += (_, _) => RunBusy("Завершение импорта", () =>
        {
            var summary = Importer.Finish(0, 0, Status);
            return $"Готово: {summary.Files} файлов, Terraria {summary.TerrariaVersion}.";
        });
        root.AddView(importButton);
        root.AddView(finishButton);

        // ---- mod manager ----
        root.AddView(Section("Моды"));
        modsList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(modsList);
        modsButton = MakeButton("+  Добавить моды (.tmod)", primary: false);
        modsButton.Click += (_, _) => PickModFiles();
        root.AddView(modsButton);
        var bulk = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        enableAllButton = MakeButton("Включить все", primary: false);
        disableAllButton = MakeButton("Выключить все", primary: false);
        foreach (var (b, on) in new[] { (enableAllButton, true), (disableAllButton, false) })
        {
            var lp = new LinearLayout.LayoutParams(0, Dp(46), 1f);
            lp.SetMargins(on ? 0 : Dp(4), Dp(4), on ? Dp(4) : 0, Dp(4));
            b.LayoutParameters = lp;
            b.TextSize = 14f;
            b.Click += (_, _) => { ModManager.SetAll(on); RenderMods(); };
            bulk.AddView(b);
        }
        root.AddView(bulk);
        setsButton = MakeButton("Наборы модов", primary: false);
        setsButton.Click += (_, _) => ShowModSets();
        root.AddView(setsButton);
        var modsHint = Label("Нажмите на мод — описание. Выключенные моды не загружаются, так быстрее старт. Это тот же список, что в игре в меню «Моды»; нужные зависимости включаются сами.", 12f, Muted);
        modsHint.SetPadding(Dp(4), 0, Dp(4), 0);
        root.AddView(modsHint);

        // ---- network ----
        root.AddView(Section("Сеть"));
        var prefs = GetSharedPreferences("launcher", FileCreationMode.Private)!;
        serverField = Field("Адрес сервера: IP или IP:порт", prefs.GetString("server", "") ?? "", Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri);
        passField = Field("Пароль (если есть)", prefs.GetString("serverPass", "") ?? "", Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword);
        root.AddView(serverField);
        root.AddView(passField);
        joinButton = MakeButton("Подключиться к серверу", primary: false);
        joinButton.Click += (_, _) => Join();
        root.AddView(joinButton);
        var ip = LocalIp();
        var netHint = Label("Сервер tModLoader на ПК (start-tModLoaderServer) с той же версией tModLoader и теми же модами. "
                            + "Телефон и ПК — в одной Wi-Fi сети; на ПК разрешите порт в брандмауэре (по умолчанию 7777). "
                            + "Можно и из игры: Мультиплеер → Подключиться по IP."
                            + (ip != null ? $"\nIP этого телефона: {ip}" : ""), 12f, Muted);
        netHint.SetPadding(Dp(4), 0, Dp(4), 0);
        root.AddView(netHint);

        root.AddView(Section("Графика"));
        scaleButton = MakeButton("", primary: false);
        scaleButton.Click += (_, _) =>
        {
            var i = Array.IndexOf(GameConfig.Scales, GameConfig.RenderScale);
            GameConfig.RenderScale = GameConfig.Scales[(i + 1) % GameConfig.Scales.Length];
            UpdateScaleButton();
        };
        root.AddView(scaleButton);
        var scaleHint = Label("Меньше — выше FPS: игра рисует меньше пикселей и блоков, картинка растягивается на экран, интерфейс становится крупнее. Применяется при следующем запуске игры.", 12f, Muted);
        scaleHint.SetPadding(Dp(4), 0, Dp(4), 0);
        root.AddView(scaleHint);
        UpdateScaleButton();

        root.AddView(Section("Помощь"));
        shareButton = MakeButton("Поделиться логами", primary: false);
        shareButton.Click += (_, _) => ShareLogs();
        root.AddView(shareButton);

        var footer = Label("Неофициальный проект. Нужны файлы вашей купленной копии Terraria и tModLoader; " +
                           "приложение их не содержит. Terraria® — товарный знак Re-Logic.", 11f, Muted);
        footer.SetPadding(Dp(4), Dp(20), Dp(4), 0);
        root.AddView(footer);

        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(Bg);
        scroll.AddView(root);
        scroll.SetOnApplyWindowInsetsListener(new InsetsPadding(0)); // Android 15+ edge-to-edge
        SetContentView(scroll);

        Refresh();
    }

    void Refresh()
    {
        var summary = Importer.Load();
        if (summary == null)
        {
            infoTerraria.Text = "не импортирована";
            infoImported.Text = "—";
            infoSize.Text = "—";
            infoMods.Text = InstalledMods();
            infoNote.SetTextColor(Muted);
            infoNote.Text = Importer.CanFinish
                ? "Файлы распакованы, но импорт не завершён — нажмите «Завершить импорт»."
                : "Соберите TMLDroid.zip на ПК (tModLoader/, Terraria/Terraria.exe + Content/, Mods/) и нажмите «Импортировать».";
            playButton.Enabled = false;
            playButton.Alpha = 0.4f;
        }
        else
        {
            infoTerraria.Text = summary.TerrariaVersion;
            infoImported.Text = summary.ImportedAt.ToString("dd.MM.yyyy HH:mm");
            infoSize.Text = $"{summary.Files} шт., {summary.Bytes >> 20} МБ";
            infoMods.Text = InstalledMods();
            infoNote.SetTextColor(Warn);
            infoNote.Text = summary.PatchVersion != TmlPatcher.PatchVersion ? "Патчи tModLoader обновятся при запуске (около минуты)." : "";
            infoNote.Visibility = infoNote.Text!.Length == 0 ? ViewStates.Gone : ViewStates.Visible;
            playButton.Enabled = !busy;
            playButton.Alpha = busy ? 0.4f : 1f;
        }
        if (summary == null) infoNote.Visibility = ViewStates.Visible;
        importButton.Enabled = !busy;
        modsButton.Enabled = !busy && summary != null;
        modsButton.Alpha = modsButton.Enabled ? 1f : 0.4f;
        RenderMods();
        joinButton.Enabled = playButton.Enabled;
        joinButton.Alpha = playButton.Alpha;
        finishButton.Visibility = Importer.CanFinish ? ViewStates.Visible : ViewStates.Gone;
        finishButton.Enabled = !busy;
    }

    static string InstalledMods()
    {
        var mods = ModManager.List();
        if (mods.Count == 0) return "нет";
        var on = ModManager.Enabled();
        return $"{mods.Count} шт., включено {mods.Count(m => on.Contains(m.Name))}";
    }

    void RenderMods()
    {
        modsList.RemoveAllViews();
        var mods = ModManager.List();
        var enabled = ModManager.Enabled();
        infoMods.Text = InstalledMods();
        enableAllButton.Visibility = disableAllButton.Visibility = mods.Count > 1 ? ViewStates.Visible : ViewStates.Gone;
        if (mods.Count == 0)
        {
            var empty = Label("Модов пока нет. Добавьте файлы .tmod (из папки Mods на ПК: Документы/My Games/Terraria/tModLoader/Mods).", 13f, Muted);
            empty.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));
            modsList.AddView(empty);
            return;
        }
        foreach (var mod in mods)
        {
            var on = enabled.Contains(mod.Name);
            var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            card.SetGravity(GravityFlags.CenterVertical);
            card.Background = Rounded(Card, 14, Android.Graphics.Color.ParseColor(on ? "#2E5A36" : "#2C3440"));
            card.SetPadding(Dp(14), Dp(10), Dp(8), Dp(10));
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(0, Dp(4), 0, Dp(4));
            card.LayoutParameters = lp;

            var icon = new ImageView(this);
            var iconLp = new LinearLayout.LayoutParams(Dp(48), Dp(48));
            iconLp.SetMargins(0, 0, Dp(12), 0);
            icon.LayoutParameters = iconLp;
            icon.SetScaleType(ImageView.ScaleType.FitCenter);
            if (ModManager.Icon(mod) is { } png && Android.Graphics.BitmapFactory.DecodeByteArray(png, 0, png.Length) is { } bmp)
            {
                icon.SetImageBitmap(bmp);
                if (!on) icon.ImageAlpha = 110;
            }
            else
            {
                icon.Background = Rounded(Android.Graphics.Color.ParseColor("#2C3440"), 10);
            }
            card.AddView(icon);

            var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
            texts.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            texts.AddView(Label(mod.Title, 16f, on ? Text : Muted, bold: true));
            var sub = $"v{mod.Version} · {ModManager.FormatSize(mod.Size)}" + (mod.Author.Length > 0 ? " · " + mod.Author : "");
            var subLabel = Label(sub, 12f, Muted);
            subLabel.SetMaxLines(1);
            subLabel.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            texts.AddView(subLabel);
            var works = ModManager.CompatOf(mod.Name) == ModManager.Compat.Works;
            var badge = Label(works ? "✓ проверен на Android" : "не проверен", 11f, works ? Accent : Warn, bold: works);
            badge.SetPadding(0, Dp(2), 0, 0);
            texts.AddView(badge);
            if (on)
            {
                var (missing, off) = ModManager.DepIssues(mod, mods, enabled);
                var problems = missing.Select(d => d + " — не установлен").Concat(off.Select(d => d + " — выключен")).ToList();
                if (problems.Count > 0)
                {
                    var dep = Label("Нужен: " + string.Join(", ", problems), 12f, Android.Graphics.Color.ParseColor("#E5675F"), bold: true);
                    dep.SetPadding(0, Dp(2), 0, 0);
                    texts.AddView(dep);
                }
            }
            if (mod.Description.Length > 0)
            {
                texts.Clickable = true;
                texts.Click += (_, _) => new AlertDialog.Builder(this)
                    .SetTitle(mod.Title)!
                    .SetMessage($"{mod.Name} v{mod.Version}" + (mod.Author.Length > 0 ? $"\nАвтор: {mod.Author}" : "")
                                + (mod.Deps.Length > 0 ? "\nТребует: " + string.Join(", ", mod.Deps) : "")
                                + "\n\n" + ModManager.StripTags(mod.Description))!
                    .SetPositiveButton("OK", (_, _) => { })!
                    .Show();
            }
            card.AddView(texts);

            var toggle = new Switch(this) { Checked = on };
            toggle.CheckedChange += (_, e) =>
            {
                var also = ModManager.SetEnabled(mod.Name, e.IsChecked);
                if (also.Count > 0) Toast.MakeText(this, "Также включено: " + string.Join(", ", also), ToastLength.Long)!.Show();
                modsList.Post(RenderMods);
            };
            card.AddView(toggle);

            var del = new TextView(this) { Text = "✕", TextSize = 18f, Gravity = GravityFlags.Center };
            del.SetTextColor(Muted);
            del.LayoutParameters = new LinearLayout.LayoutParams(Dp(40), Dp(40));
            del.Click += (_, _) => new AlertDialog.Builder(this)
                .SetTitle("Удалить мод?")!
                .SetMessage($"{mod.Name} ({mod.FileName}) будет удалён с телефона. Миры и персонажи останутся.")!
                .SetPositiveButton("Удалить", (_, _) => { ModManager.Delete(mod); RenderMods(); })!
                .SetNegativeButton("Отмена", (_, _) => { })!
                .Show();
            card.AddView(del);
            modsList.AddView(card);
        }
    }

    void ShowModSets()
    {
        var sets = ModManager.Sets();
        var titles = sets.Keys.OrderBy(k => k).ToList();
        var items = titles.Select(t => $"{t}  ({sets[t].Length} модов)").Append("+ Сохранить текущие включённые как набор…").ToArray();
        new AlertDialog.Builder(this)
            .SetTitle("Наборы модов")!
            .SetItems(items, (_, e) =>
            {
                if (e.Which == titles.Count) { SaveModSetDialog(); return; }
                var title = titles[e.Which];
                new AlertDialog.Builder(this)
                    .SetTitle(title)!
                    .SetMessage(sets[title].Length == 0 ? "Пустой набор: все моды будут выключены." : string.Join("\n", sets[title]))!
                    .SetPositiveButton("Включить этот набор", (_, _) =>
                    {
                        var missing = ModManager.ApplySet(title);
                        status.Text = $"Набор «{title}» включён." + (missing.Count > 0 ? " Не установлены: " + string.Join(", ", missing) : "");
                        RenderMods();
                    })!
                    .SetNeutralButton("Удалить", (_, _) => { ModManager.DeleteSet(title); status.Text = $"Набор «{title}» удалён."; })!
                    .SetNegativeButton("Отмена", (_, _) => { })!
                    .Show();
            })!
            .SetNegativeButton("Закрыть", (_, _) => { })!
            .Show();
    }

    void SaveModSetDialog()
    {
        var input = new EditText(this) { Hint = "Например: Каламити" };
        input.SetSingleLine(true);
        var box = new FrameLayout(this);
        box.SetPadding(Dp(20), Dp(8), Dp(20), 0);
        box.AddView(input);
        new AlertDialog.Builder(this)
            .SetTitle("Название набора")!
            .SetView(box)!
            .SetPositiveButton("Сохранить", (_, _) =>
            {
                var title = input.Text?.Trim() ?? "";
                if (title.Length == 0) return;
                ModManager.SaveSet(title);
                status.Text = $"Набор «{title}» сохранён ({ModManager.Enabled().Count} модов).";
            })!
            .SetNegativeButton("Отмена", (_, _) => { })!
            .Show();
    }

    void PickModFiles()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraAllowMultiple, true);
        StartActivityForResult(intent, PickMods);
    }

    string DisplayName(Android.Net.Uri uri)
    {
        using var cursor = ContentResolver!.Query(uri, [Android.Provider.IOpenableColumns.DisplayName], null, null, null);
        if (cursor != null && cursor.MoveToFirst()) return cursor.GetString(0) ?? "";
        return uri.LastPathSegment ?? "";
    }

    void ImportMods(Intent data)
    {
        var uris = new List<Android.Net.Uri>();
        if (data.ClipData is { } clip)
            for (int i = 0; i < clip.ItemCount; i++) { if (clip.GetItemAt(i)?.Uri is { } u) uris.Add(u); }
        else if (data.Data is { } single) uris.Add(single);
        var names = uris.Select(DisplayName).ToList();
        RunBusy("Добавление модов", () =>
        {
            Directory.CreateDirectory(Paths.SavesMods);
            var added = new List<string>();
            var skipped = new List<string>();
            for (int i = 0; i < uris.Count; i++)
            {
                var name = Path.GetFileName(names[i]);
                if (!name.EndsWith(".tmod", StringComparison.OrdinalIgnoreCase)) { skipped.Add(name); continue; }
                using (var input = ContentResolver!.OpenInputStream(uris[i]) ?? throw new IOException("Не удалось открыть " + name))
                using (var output = File.Create(Path.Combine(Paths.SavesMods, name)))
                    input.CopyTo(output);
                added.Add(Path.GetFileNameWithoutExtension(name));
                HostLog.Info("mod added: " + name);
            }
            return (added.Count > 0 ? "Добавлено: " + string.Join(", ", added) + ". Включите их переключателем ниже." : "Ничего не добавлено.")
                   + (skipped.Count > 0 ? "\nПропущено (не .tmod): " + string.Join(", ", skipped) : "");
        });
    }

    void PickArchive()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraMimeTypes, new[] { "application/zip", "application/x-zip-compressed", "application/octet-stream" });
        StartActivityForResult(intent, PickZip);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == PickMods && resultCode == Result.Ok && data != null) { ImportMods(data); return; }
        if (requestCode != PickZip || resultCode != Result.Ok || data?.Data is not { } uri) return;
        RunBusy("Импорт", () =>
        {
            // ZipArchive needs a seekable stream: copy the content URI to a temp file first.
            var temp = Path.Combine(Paths.Cache, "import.zip");
            Directory.CreateDirectory(Paths.Cache);
            try
            {
                using (var input = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Не удалось открыть файл"))
                using (var output = File.Create(temp))
                {
                    var buffer = new byte[1 << 20];
                    long copied = 0;
                    var last = DateTime.MinValue;
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, n);
                        copied += n;
                        if (DateTime.UtcNow - last > TimeSpan.FromMilliseconds(300))
                        {
                            last = DateTime.UtcNow;
                            Status($"Копирую архив: {copied >> 20} МБ…");
                        }
                    }
                }
                using var zip = File.OpenRead(temp);
                var summary = Importer.Import(zip, Status);
                return $"Готово: {summary.Files} файлов, Terraria {summary.TerrariaVersion}.";
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        });
    }

    EditText Field(string hint, string value, Android.Text.InputTypes type)
    {
        var e = new EditText(this) { Hint = hint, Text = value, InputType = type, TextSize = 15f };
        e.SetSingleLine(true);
        e.SetTextColor(Text);
        e.SetHintTextColor(Muted);
        e.Background = Rounded(Card, 12, Android.Graphics.Color.ParseColor("#2C3440"));
        e.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, Dp(4), 0, Dp(4));
        e.LayoutParameters = lp;
        return e;
    }

    static string? LocalIp()
    {
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (!ni.Name.StartsWith("wlan") && !ni.Name.StartsWith("eth") && !ni.Name.StartsWith("ap") && !ni.Name.StartsWith("swlan")) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) return a.Address.ToString();
            }
        }
        catch (Exception e) { HostLog.Info("local ip: " + e.Message); }
        return null;
    }

    /// <summary>"host", "host:port", "[v6]:port" -> (host, port); default port 7777.</summary>
    static bool ParseServer(string text, out string host, out int port)
    {
        host = text.Trim(); port = 7777;
        if (host.Length == 0) return false;
        int colon = host.LastIndexOf(':');
        bool v6 = host.Count(ch => ch == ':') > 1;
        if (colon > 0 && (!v6 || host.Contains(']')))
        {
            if (!int.TryParse(host[(colon + 1)..], out port) || port is < 1 or > 65535) return false;
            host = host[..colon].Trim('[', ']');
        }
        return host.Length > 0;
    }

    void Join()
    {
        var text = serverField.Text ?? "";
        if (!ParseServer(text, out var host, out var port))
        {
            status.Text = "Введите адрес сервера, например 192.168.1.5 или 192.168.1.5:7777.";
            return;
        }
        var pass = passField.Text ?? "";
        GetSharedPreferences("launcher", FileCreationMode.Private)!.Edit()!
            .PutString("server", text.Trim())!.PutString("serverPass", pass)!.Apply();
        var lines = new List<string> { "-connect", host, "-port", port.ToString() };
        if (pass.Length > 0) { lines.Add("-pass"); lines.Add(pass); }
        pendingArgs = lines.ToArray();
        HostLog.Info($"join requested: {host}:{port}");
        status.Text = $"Подключение к {host}:{port}: выберите персонажа — игра зайдёт на сервер сама.";
        Play();
    }

    string[]? pendingArgs;

    void Play()
    {
        var summary = Importer.Load();
        if (summary == null) return;
        if (summary.PatchVersion != TmlPatcher.PatchVersion)
        {
            RunBusy("Обновление патчей", () =>
            {
                Importer.Repatch(Status);
                return "Патчи обновлены.";
            }, then: StartGame);
            return;
        }
        StartGame();
    }

    void StartGame()
    {
        // One-shot token: Android recreates GameActivity after the process dies; only a launch
        // from this button may start tModLoader.
        File.WriteAllText(Paths.LaunchToken, DateTime.UtcNow.ToString("O"));
        if (pendingArgs != null) File.WriteAllLines(Paths.LaunchArgs, pendingArgs);
        else if (File.Exists(Paths.LaunchArgs)) File.Delete(Paths.LaunchArgs);
        pendingArgs = null;
        var intent = new Intent(this, Java.Lang.Class.ForName("io.github.tmldroid.GameActivity"));
        StartActivity(intent);
    }

    void ShareLogs()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"TMLDroid {PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName} on {Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release}");
        AppendHostLog(sb);
        AppendTail(sb, "tModLoader client.log", Path.Combine(Paths.TmlLogs, "client.log"), 400);
        AppendTail(sb, "tModLoader Natives.log", Path.Combine(Paths.TmlLogs, "Natives.log"), 50);
        AppendExitReasons(sb);
        AppendLogcat(sb);
        // As a file: a long report does not fit into an Intent extra (Binder limit ~1 MB).
        var dir = Path.Combine(CacheDir!.AbsolutePath, "share");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir)) { try { File.Delete(old); } catch { } }
        var name = $"TMLDroid-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        File.WriteAllText(Path.Combine(dir, name), sb.ToString());
        var uri = Android.Net.Uri.Parse($"content://io.github.tmldroid.logs/{name}")!;

        var send = new Intent(Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(Intent.ExtraSubject, "TMLDroid logs");
        send.PutExtra(Intent.ExtraStream, uri);
        send.ClipData = ClipData.NewRawUri(name, uri);
        send.AddFlags(ActivityFlags.GrantReadUriPermission);
        var chooser = Intent.CreateChooser(send, "Поделиться логами")!;
        chooser.AddFlags(ActivityFlags.GrantReadUriPermission);
        StartActivity(chooser);
    }

    /// <summary>Why previous processes of this app died (native crash, ANR, low memory...). API 30+.</summary>
    void AppendExitReasons(StringBuilder sb)
    {
        sb.AppendLine().AppendLine("===== exit reasons =====");
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) { sb.AppendLine("(нужен Android 11+)"); return; }
        try
        {
            var am = (ActivityManager)GetSystemService(ActivityService)!;
            var infos = am.GetHistoricalProcessExitReasons(PackageName, 0, 5);
            foreach (var info in infos)
            {
                sb.AppendLine($"{DateTimeOffset.FromUnixTimeMilliseconds(info.Timestamp).ToLocalTime():dd.MM HH:mm:ss} " +
                              $"pid={info.Pid} reason={info.Reason} status={info.Status} importance={info.Importance} " +
                              $"pss={info.Pss / 1024}MB rss={info.Rss / 1024}MB: {info.Description}");
                // Native crashes carry the tombstone (protobuf); its strings are still readable enough.
                var reason = Convert.ToInt32(info.Reason); // REASON_CRASH = 4, REASON_CRASH_NATIVE = 5
                if (reason is 4 or 5)
                {
                    using var trace = info.TraceInputStream;
                    if (trace != null)
                    {
                        using var ms = new MemoryStream();
                        trace.CopyTo(ms);
                        var readable = new string(Encoding.UTF8.GetString(ms.ToArray())
                            .Select(c => char.IsControl(c) && c != '\n' ? ' ' : c).ToArray());
                        sb.AppendLine("  trace: " + (readable.Length > 20000 ? readable[..20000] : readable));
                    }
                }
            }
            if (infos.Count == 0) sb.AppendLine("(нет записей)");
        }
        catch (Exception e) { sb.AppendLine("(ошибка: " + e.Message + ")"); }
    }

    /// <summary>Recent logcat lines of this app (apps may read their own UID's log).</summary>
    static void AppendLogcat(StringBuilder sb)
    {
        sb.AppendLine().AppendLine("===== logcat (this app) =====");
        try
        {
            var process = Java.Lang.Runtime.GetRuntime()!.Exec(new[] { "logcat", "-d", "-t", "1500", "-v", "time" });
            using var reader = new StreamReader(process!.InputStream!);
            var lines = reader.ReadToEnd().Split('\n')
                .Where(l => !l.Contains("Access denied finding property") && !l.Contains("I/DOTNET")
                            && !l.Contains("vart_") && !l.Contains("copying GC") && !l.Contains("vivo delay")
                            && !l.Contains("monodroid-assembly") && !l.Contains("GC delay"))
                .TakeLast(300);
            foreach (var l in lines) sb.AppendLine(l);
        }
        catch (Exception e) { sb.AppendLine("(ошибка: " + e.Message + ")"); }
    }

    /// <summary>
    /// host.log, compacted so a whole session fits: stack traces are cut to their first frames
    /// (tML prints the same 40-frame MonoMod trace dozens of times), then the last 1200 lines.
    /// </summary>
    static void AppendHostLog(StringBuilder sb)
    {
        sb.AppendLine().AppendLine("===== host.log =====");
        try
        {
            if (!File.Exists(Paths.HostLog)) { sb.AppendLine("(нет файла)"); return; }
            var kept = new List<string>();
            int frames = 0, skipped = 0;
            foreach (var line in File.ReadLines(Paths.HostLog))
            {
                var isFrame = line.TrimStart().StartsWith("at ") || line.Contains("]    at ");
                if (isFrame)
                {
                    if (++frames > 8) { skipped++; continue; }
                }
                else
                {
                    if (skipped > 0) kept.Add($"      … {skipped} frames");
                    frames = 0; skipped = 0;
                }
                kept.Add(line);
            }
            if (skipped > 0) kept.Add($"      … {skipped} frames");
            foreach (var line in kept.Skip(Math.Max(0, kept.Count - 1200))) sb.AppendLine(line);
        }
        catch (Exception e) { sb.AppendLine("(ошибка чтения: " + e.Message + ")"); }
    }

    static void AppendTail(StringBuilder sb, string title, string path, int lines)
    {
        sb.AppendLine().AppendLine($"===== {title} =====");
        try
        {
            if (!File.Exists(path)) { sb.AppendLine("(нет файла)"); return; }
            var all = File.ReadAllLines(path);
            foreach (var line in all.Skip(Math.Max(0, all.Length - lines))) sb.AppendLine(line);
        }
        catch (Exception e) { sb.AppendLine("(ошибка чтения: " + e.Message + ")"); }
    }

    void RunBusy(string what, Func<string> work, Action? then = null)
    {
        busy = true;
        Refresh();
        Status(what + "…");
        Task.Run(() =>
        {
            string message;
            var ok = false;
            try
            {
                message = work();
                ok = true;
            }
            catch (Exception e)
            {
                HostLog.Error(what + " failed", e);
                message = $"Ошибка: {e.Message}\nНажмите «Поделиться логами» и пришлите их.";
            }
            RunOnUiThread(() =>
            {
                busy = false;
                Refresh();
                status.Text = message;
                if (ok) then?.Invoke();
            });
        });
    }

    void Status(string text) => RunOnUiThread(() => status.Text = text);
}

sealed class InsetsPadding(int extra) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
{
    public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var b = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            v.SetPadding(b.Left + extra, b.Top + extra, b.Right + extra, b.Bottom + extra);
        }
        return insets;
    }
}
