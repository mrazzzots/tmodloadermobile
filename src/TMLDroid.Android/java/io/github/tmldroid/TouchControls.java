package io.github.tmldroid;

import android.annotation.SuppressLint;
import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.drawable.GradientDrawable;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import org.libsdl.app.SDLActivity;

import java.util.ArrayList;
import java.util.List;
import java.util.function.IntConsumer;

/**
 * On-screen controls for Terraria. Everything is sent to SDL as ordinary key / mouse events,
 * so the game sees a keyboard and mouse with its default bindings (WASD, Space, Esc, E, R, H, J, B, M...).
 * Taps on the game itself stay touches (SDL turns them into left-mouse: use item / aim).
 *
 * Each control has a position (centre, as a fraction of the screen) and a scale; both can be
 * changed in the editor (pencil button) and are stored in SharedPreferences.
 */
@SuppressLint({"ViewConstructor", "ClickableViewAccessibility"})
public class TouchControls extends FrameLayout {
    // Render scale: the game surface has a fixed, smaller buffer that Android stretches to the
    // screen, so SDL's window is that size. Touch positions are in screen pixels -> scale them.
    private static float surfaceScaleX = 1f, surfaceScaleY = 1f;
    public static void setSurfaceScale(float sx, float sy) { surfaceScaleX = sx; surfaceScaleY = sy; }

    private static void mouse(int state, int action, float x, float y) {
        SDLActivity.onNativeMouse(state, action, x * surfaceScaleX, y * surfaceScaleY, false);
    }

    // Android MotionEvent constants understood by SDLActivity.onNativeMouse
    private static final int MOUSE_ACTION_DOWN = 0, MOUSE_ACTION_UP = 1, MOUSE_ACTION_MOVE = 2, MOUSE_ACTION_SCROLL = 8;
    private static final int MOUSE_BUTTON_LEFT = 1, MOUSE_BUTTON_RIGHT = 2;
    /** SDL derives which button changed from the full button state, so keep it for both sticks/buttons. */
    private static int mouseState;

    private static void mouseButton(int button, boolean down, float x, float y) {
        if (down) mouseState |= button; else mouseState &= ~button;
        mouse(mouseState, down ? MOUSE_ACTION_DOWN : MOUSE_ACTION_UP, x, y);
    }

    /** Commands for managed code (polled by TMLDroid.GameState). */
    public static final int CMD_MENU = 1, CMD_ZOOM_IN = 2, CMD_ZOOM_OUT = 3, CMD_SAVE = 4;

    private final class Ctl {
        final String id, name;
        final View view;
        final int baseDp;
        final float defX, defY;
        final boolean editorButton;
        float x, y, scale;

        Ctl(String id, String name, View view, int baseDp, float defX, float defY, boolean editorButton) {
            this.id = id; this.name = name; this.view = view; this.baseDp = baseDp;
            this.defX = defX; this.defY = defY; this.editorButton = editorButton;
            x = prefs.getFloat(id + ".x", defX);
            y = prefs.getFloat(id + ".y", defY);
            scale = prefs.getFloat(id + ".s", 1f);
        }
    }

    private static final int LAYOUT_VERSION = 3;
    // mobile-HUD-like palette: navy discs with a light blue rim
    private static final int NAVY = 0xD0263470, RING = 0xFF6F8FD8, NAVY_DARK = 0x9018204A, KNOB = 0xFF2F4DA3;
    private Joystick joystick;
    private final SharedPreferences prefs;
    private int moveDir = 1; // last horizontal direction of the movement stick (for dash)
    private final List<Ctl> game = new ArrayList<>();   // shown only in a world
    private final List<Ctl> meta = new ArrayList<>();   // always shown (menu, zoom, keyboard, editor)
    private final LinearLayout editorBar;
    private final TextView editorInfo;
    private boolean inGame, hidden, editing;
    private float opacity;
    private Ctl selected;
    private float lastTouchX = -1, lastTouchY = -1;
    private float dragDx, dragDy;

    public TouchControls(Context ctx, Runnable toggleKeyboard, IntConsumer command) {
        super(ctx);
        prefs = ctx.getSharedPreferences("controls", Context.MODE_PRIVATE);
        hidden = prefs.getBoolean("hidden", false);
        opacity = prefs.getFloat("opacity", 0.85f);

        // Layout v2 follows Terraria mobile's default HUD; drop positions saved for the old one
        // (own buttons and opacity are kept).
        if (prefs.getInt("layoutVersion", 1) < LAYOUT_VERSION) {
            SharedPreferences.Editor ed = prefs.edit();
            for (String k : prefs.getAll().keySet())
                if (!k.startsWith("c_") && (k.endsWith(".x") || k.endsWith(".y") || k.endsWith(".s"))) ed.remove(k);
            ed.putInt("layoutVersion", LAYOUT_VERSION).putFloat("opacity", 0.85f).apply();
            opacity = 0.85f;
        }

        // ---- game controls: id, name, view, size dp, default centre (fraction of width, height) ----
        // left: movement stick, settings / interact / torch / smart cursor column, potions
        joystick = new Joystick(ctx);
        add(game, "stick", "Джойстик", joystick, 112, 0.19f, 0.75f);
        add(game, "settings", "Настройки", iconAction(I_SETTINGS, () -> command.accept(CMD_MENU)), 40, 0.06f, 0.40f);
        add(game, "rmb", "Взаимодействие (ПКМ)", mouseRightButton(), 42, 0.078f, 0.655f);
        add(game, "torch", "Факел", iconAction(I_TORCH, this::quickTorch), 32, 0.07f, 0.80f);
        add(game, "smart", "Умный курсор", iconKey(I_SMART, KeyEvent.KEYCODE_CTRL_LEFT), 38, 0.085f, 0.91f);
        add(game, "heal", "Лечение", iconKey(I_HEAL, KeyEvent.KEYCODE_H), 42, 0.26f, 0.57f);
        add(game, "mana", "Мана", iconKey(I_MANA, KeyEvent.KEYCODE_J), 36, 0.283f, 0.73f);
        add(game, "buff", "Баффы", iconKey(I_BUFF, KeyEvent.KEYCODE_B), 40, 0.277f, 0.893f);
        add(game, "zoomout", "Отдалить", iconAction(I_ZOOM_OUT, () -> command.accept(CMD_ZOOM_OUT)), 28, 0.315f, 0.912f);
        // right: attack stick with jump, hook, dash, use, mount around it
        add(game, "aim", "Атака (ЛКМ)", new AimStick(ctx), 112, 0.796f, 0.77f);
        add(game, "jump", "Прыжок", iconKey(I_JUMP, KeyEvent.KEYCODE_SPACE), 54, 0.904f, 0.62f);
        add(game, "hook", "Джойстик крюка", new HookStick(ctx), 66, 0.712f, 0.565f);
        add(game, "dash", "Рывок", iconAction(I_DASH, this::dash), 40, 0.81f, 0.525f);
        add(game, "use", "Использовать", useButton(), 36, 0.68f, 0.765f);
        add(game, "mount", "Маунт", iconKey(I_MOUNT, KeyEvent.KEYCODE_R), 36, 0.917f, 0.835f);
        add(game, "zoomin", "Приблизить", iconAction(I_ZOOM_IN, () -> command.accept(CMD_ZOOM_IN)), 28, 0.688f, 0.945f);
        add(game, "autosel", "Автовыбор", iconKey(I_AUTO, KeyEvent.KEYCODE_SHIFT_LEFT), 34, 0.742f, 0.945f);
        add(game, "throw", "Выбросить", iconKey(I_THROW, KeyEvent.KEYCODE_T), 34, 0.90f, 0.945f);
        // top: inventory under the hotbar, chat and map on the right edge
        add(game, "inv", "Инвентарь", iconKey(I_INV, KeyEvent.KEYCODE_ESCAPE), 40, 0.035f, 0.17f);
        add(game, "chat", "Чат", iconKey(I_CHAT, KeyEvent.KEYCODE_ENTER), 32, 0.972f, 0.42f);
        add(game, "map", "Карта", iconKey(I_MAP, KeyEvent.KEYCODE_M), 32, 0.972f, 0.52f);
        // hotbar slot switching (mouse wheel), next to the inventory button
        add(game, "prev", "Слот назад", iconAction(I_PREV, () -> wheel(1)), 34, 0.088f, 0.17f);
        add(game, "next", "Слот вперёд", iconAction(I_NEXT, () -> wheel(-1)), 34, 0.131f, 0.17f);

        // user-made buttons (editor "+ Кнопка"): any key, e.g. a mod's hotkey
        loadCustom();

        // ---- always visible, top centre: small tools ----
        add(meta, "kb", "Клавиатура", actionButton("⌨", toggleKeyboard, 13, false), 30, 0.47f, 0.045f);
        add(meta, "edit", "Редактор", actionButton("✎", () -> setEditing(!editing), 13, true), 30, 0.50f, 0.045f);
        add(meta, "hide", "Скрыть", actionButton("👁", () -> {
            hidden = !hidden;
            prefs.edit().putBoolean("hidden", hidden).apply();
            update();
        }, 12, false), 30, 0.53f, 0.045f);

        // ---- editor bar ----
        editorBar = new LinearLayout(ctx);
        editorBar.setOrientation(LinearLayout.HORIZONTAL);
        editorBar.setGravity(Gravity.CENTER_VERTICAL);
        editorBar.setPadding(dp(8), dp(4), dp(8), dp(4));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(0xCC202020);
        bg.setCornerRadius(dp(10));
        editorBar.setBackground(bg);
        editorInfo = text("", 12);
        editorBar.addView(editorInfo, new LinearLayout.LayoutParams(dp(140), LayoutParams.WRAP_CONTENT));
        editorBar.addView(barButton("+ Кнопка", this::addCustomDialog));
        editorBar.addView(barButton("Удалить", this::deleteSelected));
        editorBar.addView(barButton("Размер −", () -> resizeSelected(0.9f)));
        editorBar.addView(barButton("Размер +", () -> resizeSelected(1.1f)));
        editorBar.addView(barButton("Прозр. −", () -> setOpacity(opacity - 0.1f)));
        editorBar.addView(barButton("Прозр. +", () -> setOpacity(opacity + 0.1f)));
        editorBar.addView(barButton("Сброс", this::resetLayout));
        editorBar.addView(barButton("Готово", () -> setEditing(false)));
        LayoutParams barLp = new LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT, Gravity.TOP | Gravity.CENTER_HORIZONTAL);
        barLp.topMargin = dp(60);
        addView(editorBar, barLp);
        editorBar.setVisibility(GONE);

        update();
    }

    // ------------------------------------------------------------------ state

    /** Called from managed code (via GameActivity) when Terraria enters / leaves a world. */
    public void setInGame(boolean value) {
        inGame = value;
        update();
    }

    /** Called from managed code (via GameActivity) when the inventory opens or closes. */
    public void setInventory(boolean open) {
        inventory = open;
    }

    // ---- taps on the game: one finger = mouse at the finger --------------------------------
    // Terraria polls the mouse once per frame, so a press must last at least a couple of frames
    // to be seen, and the cursor has to arrive before the button goes down. Done here instead
    // of SDL's touch->mouse emulation so it shares one button state with sticks and buttons.
    //
    // In the world the left button goes down with the finger (mine/attack while holding).
    // With the inventory open a finger only points (the item under it is highlighted) and the
    // left click happens when it is lifted; so you can rest a finger on a bag and press ПКМ to
    // open it, like a real mouse - lifting that finger then does not click.
    private static final long MIN_PRESS_MS = 60, MOVE_FIRST_MS = 25;
    private final android.os.Handler ui = new android.os.Handler(android.os.Looper.getMainLooper());
    private boolean inventory, rightUsedDuringTap;
    private int tapPointer = -1;
    private boolean tapDown, tapReleasePending, tapPointing;
    private long tapDownAt;

    public void onGameTouch(MotionEvent e) {
        int i = e.getActionIndex();
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
            case MotionEvent.ACTION_POINTER_DOWN: {
                if (tapPointer != -1) return; // one finger drives the mouse
                tapPointer = e.getPointerId(i);
                lastTouchX = e.getX(i); lastTouchY = e.getY(i);
                tapDown = false; tapReleasePending = false; rightUsedDuringTap = false;
                tapPointing = inventory;
                mouse(mouseState, MOUSE_ACTION_MOVE, lastTouchX, lastTouchY);
                if (!tapPointing) ui.postDelayed(this::pressTap, MOVE_FIRST_MS);
                break;
            }
            case MotionEvent.ACTION_MOVE: {
                if (tapPointer == -1) return;
                int idx = e.findPointerIndex(tapPointer);
                if (idx < 0) return;
                lastTouchX = e.getX(idx); lastTouchY = e.getY(idx);
                mouse(mouseState, MOUSE_ACTION_MOVE, lastTouchX, lastTouchY);
                break;
            }
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_POINTER_UP:
            case MotionEvent.ACTION_CANCEL:
                if (tapPointer == -1) return;
                boolean cancel = e.getActionMasked() == MotionEvent.ACTION_CANCEL;
                if (!cancel && e.getPointerId(i) != tapPointer) return;
                tapPointer = -1;
                if (tapPointing) {
                    // inventory: click on lift, unless ПКМ was used on this spot
                    if (!cancel && !rightUsedDuringTap) {
                        tapReleasePending = true;
                        pressTap();
                    }
                } else {
                    tapReleasePending = true;
                    if (tapDown) releaseTapLater();
                }
                break;
        }
    }

    private void pressTap() {
        if (tapPointer == -1 && !tapReleasePending) return; // lifted and already handled
        tapDown = true; tapDownAt = android.os.SystemClock.uptimeMillis();
        mouseButton(MOUSE_BUTTON_LEFT, true, lastTouchX, lastTouchY);
        if (tapReleasePending) releaseTapLater();
    }

    private void releaseTapLater() {
        long held = android.os.SystemClock.uptimeMillis() - tapDownAt;
        ui.postDelayed(() -> {
            mouseButton(MOUSE_BUTTON_LEFT, false, lastTouchX, lastTouchY);
            tapDown = false; tapReleasePending = false;
        }, Math.max(0, MIN_PRESS_MS - held));
    }

    private void update() {
        boolean showGame = editing || (inGame && !hidden);
        for (Ctl c : game) {
            c.view.setVisibility(showGame ? VISIBLE : GONE);
            c.view.setAlpha(c == selected ? 1f : opacity);
        }
        for (Ctl c : meta) c.view.setAlpha(c == selected ? 1f : Math.max(opacity, 0.5f));
        editorBar.setVisibility(editing ? VISIBLE : GONE);
    }

    private void setEditing(boolean value) {
        editing = value;
        selected = null;
        editorInfo.setText("Нажмите кнопку и тащите");
        if (!value) save();
        update();
    }

    private void setOpacity(float value) {
        opacity = Math.max(0.15f, Math.min(1f, value));
        prefs.edit().putFloat("opacity", opacity).apply();
        update();
    }

    private void resizeSelected(float factor) {
        if (selected == null) { editorInfo.setText("Сначала выберите кнопку"); return; }
        selected.scale = Math.max(0.5f, Math.min(2.5f, selected.scale * factor));
        showSelected();
        layoutControls();
    }

    private void showSelected() {
        editorInfo.setText(selected.name + ": " + Math.round(selected.scale * 100) + "%");
    }

    private void resetLayout() {
        for (Ctl c : all()) { c.x = c.defX; c.y = c.defY; c.scale = 1f; }
        selected = null;
        setOpacity(0.7f);
        layoutControls();
        save();
        editorInfo.setText("Раскладка сброшена");
    }

    private void save() {
        SharedPreferences.Editor ed = prefs.edit();
        for (Ctl c : all()) ed.putFloat(c.id + ".x", c.x).putFloat(c.id + ".y", c.y).putFloat(c.id + ".s", c.scale);
        ed.apply();
    }

    private List<Ctl> all() {
        List<Ctl> l = new ArrayList<>(game);
        l.addAll(meta);
        return l;
    }

    // ------------------------------------------------------------------ custom buttons

    /** Keys a custom button can press: name shown in the picker -> Android keycode. */
    private static final String[] KEY_NAMES;
    private static final int[] KEY_CODES;
    static {
        List<String> n = new ArrayList<>();
        List<Integer> k = new ArrayList<>();
        for (char ch = 'A'; ch <= 'Z'; ch++) { n.add(String.valueOf(ch)); k.add(KeyEvent.KEYCODE_A + (ch - 'A')); }
        for (int d = 0; d <= 9; d++) { n.add(String.valueOf(d)); k.add(KeyEvent.KEYCODE_0 + d); }
        for (int f = 1; f <= 12; f++) { n.add("F" + f); k.add(KeyEvent.KEYCODE_F1 + f - 1); }
        Object[][] more = {
            {"Пробел", KeyEvent.KEYCODE_SPACE}, {"Enter", KeyEvent.KEYCODE_ENTER}, {"Tab", KeyEvent.KEYCODE_TAB},
            {"Esc", KeyEvent.KEYCODE_ESCAPE}, {"Shift", KeyEvent.KEYCODE_SHIFT_LEFT}, {"Ctrl", KeyEvent.KEYCODE_CTRL_LEFT},
            {"Alt", KeyEvent.KEYCODE_ALT_LEFT}, {"Insert", KeyEvent.KEYCODE_INSERT}, {"Delete", KeyEvent.KEYCODE_FORWARD_DEL},
            {"Home", KeyEvent.KEYCODE_MOVE_HOME}, {"End", KeyEvent.KEYCODE_MOVE_END}, {"Page Up", KeyEvent.KEYCODE_PAGE_UP},
            {"Page Down", KeyEvent.KEYCODE_PAGE_DOWN}, {"↑", KeyEvent.KEYCODE_DPAD_UP}, {"↓", KeyEvent.KEYCODE_DPAD_DOWN},
            {"←", KeyEvent.KEYCODE_DPAD_LEFT}, {"→", KeyEvent.KEYCODE_DPAD_RIGHT}, {"`", KeyEvent.KEYCODE_GRAVE},
            {"-", KeyEvent.KEYCODE_MINUS}, {"=", KeyEvent.KEYCODE_EQUALS}, {"[", KeyEvent.KEYCODE_LEFT_BRACKET},
            {"]", KeyEvent.KEYCODE_RIGHT_BRACKET}, {"\\", KeyEvent.KEYCODE_BACKSLASH}, {";", KeyEvent.KEYCODE_SEMICOLON},
            {"'", KeyEvent.KEYCODE_APOSTROPHE}, {",", KeyEvent.KEYCODE_COMMA}, {".", KeyEvent.KEYCODE_PERIOD},
            {"/", KeyEvent.KEYCODE_SLASH},
        };
        for (int d = 0; d <= 9; d++) { n.add("Num " + d); k.add(KeyEvent.KEYCODE_NUMPAD_0 + d); }
        for (Object[] m : more) { n.add((String) m[0]); k.add((Integer) m[1]); }
        KEY_NAMES = n.toArray(new String[0]);
        KEY_CODES = new int[k.size()];
        for (int i = 0; i < KEY_CODES.length; i++) KEY_CODES[i] = k.get(i);
    }

    private static String keyName(int code) {
        for (int i = 0; i < KEY_CODES.length; i++) if (KEY_CODES[i] == code) return KEY_NAMES[i];
        return "?";
    }

    /** prefs "custom": one button per line, "id\tlabel\tkeycode". */
    private void loadCustom() {
        String all = prefs.getString("custom", "");
        for (String line : all.split("\n")) {
            String[] f = line.split("\t");
            if (f.length != 3) continue;
            try { addCustom(f[0], f[1], Integer.parseInt(f[2])); } catch (NumberFormatException ignored) { }
        }
    }

    private void saveCustom() {
        StringBuilder sb = new StringBuilder();
        for (Ctl c : game) {
            if (!c.id.startsWith("c_")) continue;
            String[] meta = (String[]) c.view.getTag(R_TAG_CUSTOM);
            sb.append(c.id).append('\t').append(meta[0]).append('\t').append(meta[1]).append('\n');
        }
        prefs.edit().putString("custom", sb.toString()).apply();
    }

    private static final int R_TAG_CUSTOM = 0x7f0f00c1; // any id: view tag key for (label, keycode)

    private Ctl addCustom(String id, String label, int keycode) {
        int sp = label.length() <= 3 ? 14 : label.length() <= 6 ? 11 : 9;
        View v = keyButton(label, keycode, sp);
        v.setTag(R_TAG_CUSTOM, new String[] { label, String.valueOf(keycode) });
        add(game, id, label + " (" + keyName(keycode) + ")", v, 48, 0.5f, 0.45f);
        return game.get(game.size() - 1);
    }

    private void addCustomDialog() {
        Context ctx = getContext();
        LinearLayout box = new LinearLayout(ctx);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(20), dp(8), dp(20), 0);
        final android.widget.EditText name = new android.widget.EditText(ctx);
        name.setHint("Надпись (например, Рецепты)");
        name.setSingleLine(true);
        box.addView(name);
        TextView hint = new TextView(ctx);
        hint.setText("Клавиша, которую нажимает кнопка. Для мода посмотрите или назначьте её в игре: Настройки → Управление → клавиши модов.");
        hint.setPadding(0, dp(12), 0, dp(4));
        box.addView(hint);
        final android.widget.Spinner keys = new android.widget.Spinner(ctx);
        keys.setAdapter(new android.widget.ArrayAdapter<>(ctx, android.R.layout.simple_spinner_dropdown_item, KEY_NAMES));
        box.addView(keys);
        new android.app.AlertDialog.Builder(ctx)
            .setTitle("Новая кнопка")
            .setView(box)
            .setPositiveButton("Добавить", (d, w) -> {
                int code = KEY_CODES[keys.getSelectedItemPosition()];
                String label = name.getText().toString().replace('\t', ' ').replace('\n', ' ').trim();
                if (label.isEmpty()) label = keyName(code);
                if (label.length() > 12) label = label.substring(0, 12);
                Ctl c = addCustom("c_" + System.currentTimeMillis(), label, code);
                saveCustom();
                selected = c;
                showSelected();
                layoutControls();
                update();
            })
            .setNegativeButton("Отмена", null)
            .show();
    }

    private void deleteSelected() {
        if (selected == null || !selected.id.startsWith("c_")) {
            editorInfo.setText("Удалять можно только свои кнопки");
            return;
        }
        Ctl c = selected;
        selected = null;
        game.remove(c);
        removeView(c.view);
        prefs.edit().remove(c.id + ".x").remove(c.id + ".y").remove(c.id + ".s").apply();
        saveCustom();
        editorInfo.setText("Кнопка удалена");
        update();
    }

    // ------------------------------------------------------------------ layout

    private void add(List<Ctl> list, String id, String name, View v, int baseDp, float x, float y) {
        Ctl c = new Ctl(id, name, v, baseDp, x, y, "edit".equals(id));
        list.add(c);
        v.setTag(c);
        addView(v, new LayoutParams(dp(baseDp), dp(baseDp), Gravity.TOP | Gravity.START));
    }

    @Override
    protected void onSizeChanged(int w, int h, int ow, int oh) {
        super.onSizeChanged(w, h, ow, oh);
        post(this::layoutControls);
    }

    private void layoutControls() {
        int w = getWidth(), h = getHeight();
        if (w == 0 || h == 0) return;
        for (Ctl c : all()) {
            int size = dp(c.baseDp * c.scale);
            LayoutParams lp = (LayoutParams) c.view.getLayoutParams();
            lp.width = size;
            lp.height = size;
            lp.gravity = Gravity.TOP | Gravity.START;
            lp.leftMargin = clamp(Math.round(c.x * w - size / 2f), 0, w - size);
            lp.topMargin = clamp(Math.round(c.y * h - size / 2f), 0, h - size);
            c.view.setLayoutParams(lp);
        }
    }

    private static int clamp(int v, int lo, int hi) { return Math.max(lo, Math.min(hi, v)); }

    /** Editor: touching a control selects it, dragging moves it. True = consumed by the editor. */
    private boolean editTouch(View v, MotionEvent e) {
        if (!editing) return false;
        Ctl c = (Ctl) v.getTag();
        if (c.editorButton) return false;
        int w = getWidth(), h = getHeight();
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                selected = c;
                dragDx = c.x * w - e.getRawX();
                dragDy = c.y * h - e.getRawY();
                showSelected();
                update();
                break;
            case MotionEvent.ACTION_MOVE:
                c.x = Math.max(0f, Math.min(1f, (e.getRawX() + dragDx) / w));
                c.y = Math.max(0f, Math.min(1f, (e.getRawY() + dragDy) / h));
                layoutControls();
                break;
        }
        return true;
    }

    // ------------------------------------------------------------------ input

    private static void keyDown(int keycode) { SDLActivity.onNativeKeyDown(keycode); }
    private static void keyUp(int keycode) { SDLActivity.onNativeKeyUp(keycode); }

    /** Pressed look: brighter disc + full opacity while held. */
    private void press(View v, boolean down) {
        v.setPressed(down);
        v.setAlpha(down ? 1f : opacity);
        // squash a little while held, spring back on release
        v.animate().cancel();
        v.animate().scaleX(down ? 0.9f : 1f).scaleY(down ? 0.9f : 1f).setDuration(down ? 50 : 120)
                .setInterpolator(down ? null : new android.view.animation.OvershootInterpolator(3f)).start();
    }

    private static void wheel(int direction) {
        SDLActivity.onNativeMouse(0, MOUSE_ACTION_SCROLL, 0, direction, false);
    }

    private View keyButton(String label, int keycode, int textSp) {
        return keyView(new Btn(getContext(), 0, label, textSp), keycode);
    }

    private View iconKey(int icon, int keycode) {
        return keyView(new Btn(getContext(), icon, null, 0), keycode);
    }

    private View keyView(View b, int keycode) {
        b.setOnTouchListener((v, e) -> {
            if (editTouch(v, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN: keyDown(keycode); press(v, true); break;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL: keyUp(keycode); press(v, false); break;
            }
            return true;
        });
        return b;
    }

    private View actionButton(String label, Runnable action, int textSp, boolean editorButton) {
        Btn b = new Btn(getContext(), 0, label, textSp);
        b.setOnTouchListener((v, e) -> {
            if (editTouch(v, e)) return true;
            if (e.getActionMasked() == MotionEvent.ACTION_UP) action.run();
            return true;
        });
        return b;
    }

    private View iconAction(int icon, Runnable action) {
        Btn b = new Btn(getContext(), icon, null, 0);
        b.setOnTouchListener((v, e) -> {
            if (editTouch(v, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN: press(v, true); action.run(); break;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL: press(v, false); break;
            }
            return true;
        });
        return b;
    }

    private View useButton() {
        Btn b = new Btn(getContext(), I_USE, null, 0);
        b.setOnTouchListener((v, e) -> {
            if (editTouch(v, e)) return true;
            float x = lastTouchX >= 0 ? lastTouchX : getWidth() / 2f + dp(60) * moveDir;
            float y = lastTouchY >= 0 ? lastTouchY : getHeight() / 2f;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN: mouseButton(MOUSE_BUTTON_LEFT, true, x, y); press(v, true); break;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL:
                    ui.postDelayed(() -> mouseButton(MOUSE_BUTTON_LEFT, false, x, y), 40);
                    press(v, false);
                    break;
            }
            return true;
        });
        return b;
    }

    /** Dash = double tap of the direction key (what Terraria listens for), in the walking direction. */
    private void dash() {
        final int key = moveDir < 0 ? KeyEvent.KEYCODE_A : KeyEvent.KEYCODE_D;
        final boolean held = joystick != null && (moveDir < 0 ? joystick.left : joystick.right);
        long t = 0;
        if (held) { ui.postDelayed(() -> keyUp(key), t); t += 45; }
        ui.postDelayed(() -> keyDown(key), t); t += 45;
        ui.postDelayed(() -> keyUp(key), t); t += 45;
        ui.postDelayed(() -> keyDown(key), t); t += 45;
        if (!held) ui.postDelayed(() -> keyUp(key), t);
    }

    /**
     * Quick torch, like mobile: auto select (Shift) picks a torch when nothing else applies,
     * and a click at the player's feet places it.
     */
    private void quickTorch() {
        final float x = getWidth() / 2f + dp(14) * moveDir, y = getHeight() / 2f + dp(6);
        keyDown(KeyEvent.KEYCODE_SHIFT_LEFT);
        mouse(mouseState, MOUSE_ACTION_MOVE, x, y);
        ui.postDelayed(() -> mouseButton(MOUSE_BUTTON_LEFT, true, x, y), 60);
        ui.postDelayed(() -> mouseButton(MOUSE_BUTTON_LEFT, false, x, y), 130);
        ui.postDelayed(() -> keyUp(KeyEvent.KEYCODE_SHIFT_LEFT), 200);
    }

    private View mouseRightButton() {
        Btn b = new Btn(getContext(), I_INTERACT, null, 0);
        b.setOnTouchListener((v, e) -> {
            if (editTouch(v, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN: {
                    // a real button: right press where the cursor is (the finger resting on the
                    // game, else the last touch / aim position); held as long as ПКМ is held
                    if (tapPointer != -1) rightUsedDuringTap = true;
                    float x = lastTouchX >= 0 ? lastTouchX : getWidth() / 2f;
                    float y = lastTouchY >= 0 ? lastTouchY : getHeight() / 2f;
                    mouseButton(MOUSE_BUTTON_RIGHT, true, x, y);
                    press(v, true);
                    break;
                }
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL: {
                    final float x = lastTouchX >= 0 ? lastTouchX : getWidth() / 2f;
                    final float y = lastTouchY >= 0 ? lastTouchY : getHeight() / 2f;
                    ui.postDelayed(() -> mouseButton(MOUSE_BUTTON_RIGHT, false, x, y), 40);
                    press(v, false);
                    break;
                }
            }
            return true;
        });
        return b;
    }

    // ------------------------------------------------------------------ views

    private TextView text(String s, int sp) {
        TextView t = new TextView(getContext());
        t.setText(s);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        t.setTextColor(Color.WHITE);
        t.setGravity(Gravity.CENTER);
        t.setIncludeFontPadding(false);
        return t;
    }

    private void styleButton(TextView t) {
        GradientDrawable bg = new GradientDrawable();
        bg.setShape(GradientDrawable.OVAL);
        bg.setColor(NAVY);
        bg.setStroke(dp(2), RING);
        t.setBackground(bg);
    }

    private TextView barButton(String s, Runnable action) {
        TextView t = text(s, 12);
        t.setPadding(dp(10), dp(8), dp(10), dp(8));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(0x60FFFFFF);
        bg.setCornerRadius(dp(8));
        t.setBackground(bg);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT);
        lp.setMargins(dp(4), 0, dp(4), 0);
        t.setLayoutParams(lp);
        t.setOnClickListener(v -> action.run());
        return t;
    }


    // ---- stick drawing (mobile-like: dark disc, light rim, blue knob) ----
    private void drawBase(Canvas c, Paint p, float cx, float cy, float r, boolean active) {
        p.setStyle(Paint.Style.FILL);
        p.setColor(active ? 0xA0263470 : NAVY_DARK);
        c.drawCircle(cx, cy, r, p);
        p.setStyle(Paint.Style.STROKE);
        p.setStrokeWidth(dp(2));
        p.setColor(0x806F8FD8);
        c.drawCircle(cx, cy, r - dp(1), p);
    }

    private void drawKnob(Canvas c, Paint p, float x, float y, float r) {
        p.setShader(null);
        p.setStyle(Paint.Style.FILL);
        p.setColor(0x60000000);
        c.drawCircle(x, y + dp(2), r, p);
        p.setShader(new android.graphics.RadialGradient(x - r * 0.3f, y - r * 0.35f, r * 1.4f,
                0xFF5277D6, KNOB, android.graphics.Shader.TileMode.CLAMP));
        c.drawCircle(x, y, r, p);
        p.setShader(null);
        p.setStyle(Paint.Style.STROKE);
        p.setStrokeWidth(dp(3));
        p.setColor(RING);
        c.drawCircle(x, y, r - dp(1.5f), p);
    }

    private void drawTriangle(Canvas c, Paint p, float x, float y, float size, float angleDeg) {
        android.graphics.Path path = new android.graphics.Path();
        double a = Math.toRadians(angleDeg);
        float cos = (float) Math.cos(a), sin = (float) Math.sin(a);
        float[][] pts = { { size, 0 }, { -size * 0.6f, -size * 0.8f }, { -size * 0.6f, size * 0.8f } };
        for (int i = 0; i < 3; i++) {
            float px = x + pts[i][0] * cos - pts[i][1] * sin, py = y + pts[i][0] * sin + pts[i][1] * cos;
            if (i == 0) path.moveTo(px, py); else path.lineTo(px, py);
        }
        path.close();
        p.setStyle(Paint.Style.FILL);
        c.drawPath(path, p);
    }


    // ------------------------------------------------------------------ mobile-style buttons and icons

    private static final int I_JUMP = 1, I_HOOK = 2, I_DASH = 3, I_USE = 4, I_MOUNT = 5, I_ZOOM_IN = 6,
            I_ZOOM_OUT = 7, I_AUTO = 8, I_THROW = 9, I_INV = 10, I_CHAT = 11, I_MAP = 12, I_SETTINGS = 13,
            I_INTERACT = 14, I_TORCH = 15, I_SMART = 16, I_HEAL = 17, I_MANA = 18, I_BUFF = 19,
            I_PREV = 20, I_NEXT = 21;

    /** Round HUD button: translucent navy disc, light blue rim, white vector icon (or a text label). */
    private final class Btn extends View {
        final int icon;
        final String label;
        final float sp;
        final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);

        Btn(Context ctx, int icon, String label, float sp) {
            super(ctx);
            this.icon = icon; this.label = label; this.sp = sp;
            setClickable(true);
        }

        @Override
        protected void drawableStateChanged() {
            super.drawableStateChanged();
            invalidate();
        }

        @Override
        protected void onDraw(Canvas c) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f - dp(1), r = Math.min(getWidth(), getHeight()) / 2f - dp(2.5f);
            boolean down = isPressed();
            p.setShader(null);
            p.setStyle(Paint.Style.FILL);
            // drop shadow so buttons stay readable over bright backgrounds (sky, snow)
            p.setColor(0x50000000);
            c.drawCircle(cx, cy + dp(2), r, p);
            // vertical gradient disc: lighter top, deeper bottom
            p.setShader(new android.graphics.LinearGradient(0, cy - r, 0, cy + r,
                    down ? 0xF06A88DC : 0xE0405AA8, down ? 0xF0354D9C : 0xD8182250, android.graphics.Shader.TileMode.CLAMP));
            c.drawCircle(cx, cy, r, p);
            p.setShader(null);
            // glossy cap on the upper half
            p.setColor(down ? 0x28FFFFFF : 0x18FFFFFF);
            c.drawOval(cx - r * 0.72f, cy - r * 0.9f, cx + r * 0.72f, cy - r * 0.05f, p);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(dp(2));
            p.setColor(down ? 0xFFFFFFFF : RING);
            c.drawCircle(cx, cy, r, p);
            if (label != null) {
                p.setStyle(Paint.Style.FILL);
                p.setColor(Color.WHITE);
                p.setFakeBoldText(true);
                p.setTextAlign(Paint.Align.CENTER);
                p.setTextSize(TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, sp, getResources().getDisplayMetrics()));
                Paint.FontMetrics fm = p.getFontMetrics();
                c.drawText(label, cx, cy - (fm.ascent + fm.descent) / 2f, p);
            } else {
                // icon with a soft dark drop shadow for contrast
                iconShadow = true;
                c.save();
                c.translate(0, dp(1.5f));
                drawIcon(c, p, icon, cx, cy, r * 0.56f);
                c.restore();
                iconShadow = false;
                drawIcon(c, p, icon, cx, cy, r * 0.56f);
            }
        }
    }

    private boolean iconShadow; // drawIcon paints everything dark (shadow pass)

    private void stroke(Paint p, float s, int color) {
        p.setShader(null);
        p.setStyle(Paint.Style.STROKE);
        p.setStrokeWidth(Math.max(dp(1.5f), s * 0.2f));
        p.setStrokeCap(Paint.Cap.ROUND);
        p.setStrokeJoin(Paint.Join.ROUND);
        p.setColor(iconShadow ? 0x70000000 : color);
    }

    private void fill(Paint p, int color) {
        p.setShader(null);
        p.setStyle(Paint.Style.FILL);
        p.setColor(iconShadow ? 0x70000000 : color);
    }

    /** Polyline in icon units (-1..1), optionally closed. */
    private android.graphics.Path poly(float cx, float cy, float s, boolean close, float... xy) {
        android.graphics.Path q = new android.graphics.Path();
        for (int i = 0; i < xy.length; i += 2) {
            float x = cx + xy[i] * s, y = cy + xy[i + 1] * s;
            if (i == 0) q.moveTo(x, y); else q.lineTo(x, y);
        }
        if (close) q.close();
        return q;
    }

    private void chevron(Canvas c, Paint p, float cx, float cy, float s, float ox, float oy, int dir) {
        // dir: 0 up, 1 right, 2 down, 3 left
        float a = 0.55f, b = 0.32f;
        float[] pts;
        switch (dir) {
            case 0: pts = new float[] { ox - a, oy + b, ox, oy - b, ox + a, oy + b }; break;
            case 1: pts = new float[] { ox - b, oy - a, ox + b, oy, ox - b, oy + a }; break;
            case 2: pts = new float[] { ox - a, oy - b, ox, oy + b, ox + a, oy - b }; break;
            default: pts = new float[] { ox + b, oy - a, ox - b, oy, ox + b, oy + a }; break;
        }
        c.drawPath(poly(cx, cy, s, false, pts), p);
    }

    private void drawIcon(Canvas c, Paint p, int id, float cx, float cy, float s) {
        final int W = 0xFFFFFFFF;
        android.graphics.RectF rf = new android.graphics.RectF();
        switch (id) {
            case I_JUMP:
                stroke(p, s * 1.1f, W);
                chevron(c, p, cx, cy, s, 0, -0.3f, 0);
                chevron(c, p, cx, cy, s, 0, 0.35f, 0);
                break;
            case I_DASH:
                stroke(p, s * 1.1f, W);
                chevron(c, p, cx, cy, s, -0.3f, 0, 1);
                chevron(c, p, cx, cy, s, 0.35f, 0, 1);
                break;
            case I_PREV:
                stroke(p, s * 1.2f, W);
                chevron(c, p, cx, cy, s, -0.05f, 0, 3);
                break;
            case I_NEXT:
                stroke(p, s * 1.2f, W);
                chevron(c, p, cx, cy, s, 0.05f, 0, 1);
                break;
            case I_HOOK: {
                stroke(p, s, 0xFFA6E58A);
                c.drawLine(cx + 0.3f * s, cy - 0.7f * s, cx + 0.3f * s, cy + 0.25f * s, p);
                rf.set(cx - 0.6f * s, cy - 0.2f * s, cx + 0.3f * s, cy + 0.7f * s);
                c.drawArc(rf, 0, 180, false, p);
                c.drawLine(cx - 0.6f * s, cy + 0.25f * s, cx - 0.35f * s, cy - 0.05f * s, p);
                c.drawCircle(cx + 0.3f * s, cy - 0.82f * s, s * 0.14f, p);
                break;
            }
            case I_USE: // sword
                stroke(p, s * 1.1f, W);
                c.drawLine(cx - 0.45f * s, cy + 0.45f * s, cx + 0.75f * s, cy - 0.75f * s, p);
                c.drawLine(cx - 0.7f * s, cy + 0.15f * s, cx - 0.15f * s, cy + 0.7f * s, p);
                c.drawLine(cx - 0.45f * s, cy + 0.45f * s, cx - 0.8f * s, cy + 0.8f * s, p);
                break;
            case I_MOUNT: // horseshoe
                stroke(p, s * 1.3f, 0xFFE9C46A);
                rf.set(cx - 0.62f * s, cy - 0.7f * s, cx + 0.62f * s, cy + 0.55f * s);
                c.drawArc(rf, 125, 290, false, p);
                break;
            case I_ZOOM_IN:
            case I_ZOOM_OUT:
                stroke(p, s, W);
                c.drawCircle(cx - 0.15f * s, cy - 0.15f * s, 0.52f * s, p);
                c.drawLine(cx + 0.25f * s, cy + 0.25f * s, cx + 0.75f * s, cy + 0.75f * s, p);
                p.setStrokeWidth(Math.max(dp(1.2f), s * 0.15f));
                c.drawLine(cx - 0.42f * s, cy - 0.15f * s, cx + 0.12f * s, cy - 0.15f * s, p);
                if (id == I_ZOOM_IN) c.drawLine(cx - 0.15f * s, cy - 0.42f * s, cx - 0.15f * s, cy + 0.12f * s, p);
                break;
            case I_AUTO: // pickaxe
                stroke(p, s * 1.1f, 0xFFC9D1E0);
                c.drawLine(cx - 0.6f * s, cy + 0.7f * s, cx + 0.3f * s, cy - 0.2f * s, p);
                stroke(p, s * 1.2f, 0xFFF2C14E);
                rf.set(cx - 0.55f * s, cy - 0.95f * s, cx + 0.95f * s, cy + 0.55f * s);
                c.drawArc(rf, 200, 140, false, p);
                break;
            case I_THROW:
                stroke(p, s * 1.1f, W);
                c.drawLine(cx, cy - 0.75f * s, cx, cy + 0.3f * s, p);
                chevron(c, p, cx, cy, s, 0, 0.1f, 2);
                c.drawLine(cx - 0.65f * s, cy + 0.75f * s, cx + 0.65f * s, cy + 0.75f * s, p);
                break;
            case I_INV: // chest
                fill(p, 0xFF9A6233);
                rf.set(cx - 0.8f * s, cy - 0.55f * s, cx + 0.8f * s, cy + 0.65f * s);
                c.drawRoundRect(rf, s * 0.18f, s * 0.18f, p);
                stroke(p, s * 0.8f, 0xFFF2C14E);
                c.drawRoundRect(rf, s * 0.18f, s * 0.18f, p);
                c.drawLine(cx - 0.8f * s, cy - 0.05f * s, cx + 0.8f * s, cy - 0.05f * s, p);
                fill(p, 0xFFF2C14E);
                rf.set(cx - 0.15f * s, cy - 0.2f * s, cx + 0.15f * s, cy + 0.2f * s);
                c.drawRect(rf, p);
                break;
            case I_CHAT:
                stroke(p, s * 0.9f, W);
                rf.set(cx - 0.85f * s, cy - 0.65f * s, cx + 0.85f * s, cy + 0.4f * s);
                c.drawRoundRect(rf, s * 0.3f, s * 0.3f, p);
                c.drawPath(poly(cx, cy, s, false, -0.35f, 0.4f, -0.55f, 0.8f, 0.05f, 0.4f), p);
                fill(p, W);
                for (int i = -1; i <= 1; i++) c.drawCircle(cx + i * 0.38f * s, cy - 0.12f * s, s * 0.1f, p);
                break;
            case I_MAP:
                fill(p, 0xFFE6D3A3);
                c.drawPath(poly(cx, cy, s, true, -0.85f, -0.55f, -0.28f, -0.75f, 0.28f, -0.55f, 0.85f, -0.75f,
                        0.85f, 0.6f, 0.28f, 0.8f, -0.28f, 0.6f, -0.85f, 0.8f), p);
                stroke(p, s * 0.6f, 0xFF7A5A2E);
                c.drawLine(cx - 0.28f * s, cy - 0.75f * s, cx - 0.28f * s, cy + 0.6f * s, p);
                c.drawLine(cx + 0.28f * s, cy - 0.55f * s, cx + 0.28f * s, cy + 0.8f * s, p);
                fill(p, 0xFFD9443B);
                c.drawCircle(cx + 0.55f * s, cy - 0.1f * s, s * 0.14f, p);
                break;
            case I_SETTINGS: { // hammer, like the mobile crafting/settings key
                stroke(p, s * 1.1f, 0xFFB58654);
                c.drawLine(cx - 0.6f * s, cy + 0.7f * s, cx + 0.2f * s, cy - 0.1f * s, p);
                fill(p, 0xFFC9D1E0);
                c.save();
                c.rotate(45, cx + 0.3f * s, cy - 0.3f * s);
                rf.set(cx - 0.2f * s, cy - 0.55f * s, cx + 0.8f * s, cy - 0.05f * s);
                c.drawRoundRect(rf, s * 0.08f, s * 0.08f, p);
                c.restore();
                break;
            }
            case I_INTERACT: // door
                fill(p, 0xFF8B5A2B);
                rf.set(cx - 0.5f * s, cy - 0.85f * s, cx + 0.5f * s, cy + 0.85f * s);
                c.drawRect(rf, p);
                stroke(p, s * 0.7f, 0xFFD9A066);
                c.drawRect(rf, p);
                c.drawLine(cx, cy - 0.85f * s, cx, cy + 0.85f * s, p);
                fill(p, 0xFFF2C14E);
                c.drawCircle(cx + 0.28f * s, cy + 0.05f * s, s * 0.1f, p);
                break;
            case I_TORCH: {
                stroke(p, s, 0xFF9A6233);
                c.drawLine(cx, cy + 0.85f * s, cx, cy - 0.05f * s, p);
                android.graphics.Path f = new android.graphics.Path();
                f.moveTo(cx, cy - 0.95f * s);
                f.quadTo(cx + 0.55f * s, cy - 0.3f * s, cx, cy + 0.05f * s);
                f.quadTo(cx - 0.55f * s, cy - 0.3f * s, cx, cy - 0.95f * s);
                fill(p, 0xFFFF8A2A);
                c.drawPath(f, p);
                fill(p, 0xFFFFE066);
                c.drawCircle(cx, cy - 0.25f * s, s * 0.17f, p);
                break;
            }
            case I_SMART:
                stroke(p, s * 0.9f, W);
                c.drawPath(poly(cx, cy, s, true, 0, -0.85f, 0.85f, 0, 0, 0.85f, -0.85f, 0), p);
                fill(p, 0xFFFFD84A);
                c.drawPath(poly(cx, cy, s, true, 0, -0.35f, 0.35f, 0, 0, 0.35f, -0.35f, 0), p);
                break;
            case I_HEAL: {
                android.graphics.Path h = new android.graphics.Path();
                h.moveTo(cx, cy + 0.8f * s);
                h.cubicTo(cx - 1.15f * s, cy + 0.0f * s, cx - 0.6f * s, cy - 0.95f * s, cx, cy - 0.35f * s);
                h.cubicTo(cx + 0.6f * s, cy - 0.95f * s, cx + 1.15f * s, cy + 0.0f * s, cx, cy + 0.8f * s);
                fill(p, 0xFFE5323B);
                c.drawPath(h, p);
                fill(p, 0x80FFFFFF);
                c.drawCircle(cx - 0.4f * s, cy - 0.3f * s, s * 0.13f, p);
                break;
            }
            case I_MANA: {
                float[] st = new float[20];
                for (int i = 0; i < 10; i++) {
                    double a = Math.toRadians(-90 + i * 36);
                    float rr = (i % 2 == 0) ? 0.95f : 0.42f;
                    st[i * 2] = (float) Math.cos(a) * rr; st[i * 2 + 1] = (float) Math.sin(a) * rr + 0.05f;
                }
                fill(p, 0xFF3D7CF2);
                c.drawPath(poly(cx, cy, s, true, st), p);
                stroke(p, s * 0.5f, 0xFFB9D3FF);
                c.drawPath(poly(cx, cy, s, true, st), p);
                break;
            }
            case I_BUFF: { // flask
                android.graphics.Path fl = poly(cx, cy, s, true, -0.2f, -0.85f, 0.2f, -0.85f, 0.2f, -0.3f,
                        0.7f, 0.65f, 0.6f, 0.85f, -0.6f, 0.85f, -0.7f, 0.65f, -0.2f, -0.3f);
                fill(p, 0xFF4CC46A);
                c.save();
                c.clipRect(cx - s, cy + 0.1f * s, cx + s, cy + s);
                c.drawPath(fl, p);
                c.restore();
                stroke(p, s * 0.7f, W);
                c.drawPath(fl, p);
                break;
            }
        }
    }

    /** Grapple stick (mobile): drag to aim the hook, release to throw it that way; a tap throws at the cursor. */
    private final class HookStick extends View {
        private final Paint base = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint knob = new Paint(Paint.ANTI_ALIAS_FLAG);
        private float kx, ky, mx, my;
        private int pointer = -1;
        private boolean aimed;

        HookStick(Context ctx) { super(ctx); }

        @Override
        protected void onDraw(Canvas c) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            boolean active = pointer != -1;
            if (active) drawBase(c, base, cx, cy, r, true);
            float kr = active ? r * 0.5f : r * 0.62f, x = cx + kx, y = cy + ky;
            drawKnob(c, knob, x, y, kr);
            drawIcon(c, knob, I_HOOK, x, y, kr * 0.55f);
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            if (editTouch(this, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_POINTER_DOWN:
                    if (pointer == -1) {
                        pointer = e.getPointerId(e.getActionIndex());
                        aimed = false;
                        invalidate();
                    }
                    return true;
                case MotionEvent.ACTION_MOVE: {
                    int i = e.findPointerIndex(pointer);
                    if (i >= 0) move(e.getX(i), e.getY(i));
                    return true;
                }
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_POINTER_UP:
                case MotionEvent.ACTION_CANCEL:
                    if (e.getActionMasked() == MotionEvent.ACTION_CANCEL || e.getPointerId(e.getActionIndex()) == pointer) {
                        pointer = -1;
                        if (e.getActionMasked() != MotionEvent.ACTION_CANCEL) fire();
                        kx = ky = 0;
                        invalidate();
                    }
                    return true;
            }
            return true;
        }

        private void move(float x, float y) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            float dx = x - cx, dy = y - cy, len = (float) Math.hypot(dx, dy);
            if (len > r) { dx = dx / len * r; dy = dy / len * r; len = r; }
            kx = dx; ky = dy;
            invalidate();
            if (len < r * 0.3f) return;
            aimed = true;
            float sw = TouchControls.this.getWidth(), sh = TouchControls.this.getHeight();
            mx = sw / 2f + dx / len * sh * 0.4f;
            my = sh / 2f + dy / len * sh * 0.4f;
            mouse(mouseState, MOUSE_ACTION_MOVE, mx, my); // the hook flies toward the cursor
        }

        private void fire() {
            if (aimed) mouse(mouseState, MOUSE_ACTION_MOVE, mx, my);
            ui.postDelayed(() -> keyDown(KeyEvent.KEYCODE_E), 20);
            ui.postDelayed(() -> keyUp(KeyEvent.KEYCODE_E), 100);
        }
    }

    private int dp(float v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }

    /**
     * Attack stick, like Terraria mobile: the direction puts the cursor around the player (screen
     * centre, the camera follows the player) and holding it past the dead zone holds the left mouse
     * button, so the selected item is used / swung / fired in that direction.
     */
    private final class AimStick extends View {
        private final Paint base = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint knob = new Paint(Paint.ANTI_ALIAS_FLAG);
        private float kx, ky;
        private int pointer = -1;
        private boolean pressed;
        private float dirX = 1, dirY = 0; // last aim direction (kept while the knob is in the centre)

        AimStick(Context ctx) {
            super(ctx);
            base.setStrokeWidth(dp(1));
            knob.setColor(0xB0FF7060);
        }

        @Override
        protected void onDraw(Canvas c) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            drawBase(c, base, cx, cy, r, pressed);
            float kr = r * 0.42f, x = cx + kx, y = cy + ky;
            drawKnob(c, knob, x, y, kr);
            // crosshair ticks
            knob.setStyle(Paint.Style.STROKE);
            knob.setStrokeWidth(dp(3));
            knob.setColor(0xFFFFFFFF);
            float in = kr * 0.55f, out = kr * 1.05f;
            c.drawLine(x - out, y, x - in, y, knob); c.drawLine(x + in, y, x + out, y, knob);
            c.drawLine(x, y - out, x, y - in, knob); c.drawLine(x, y + in, x, y + out, knob);
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            if (editTouch(this, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_POINTER_DOWN:
                    if (pointer == -1) {
                        pointer = e.getPointerId(e.getActionIndex());
                        move(e.getX(e.getActionIndex()), e.getY(e.getActionIndex()));
                    }
                    return true;
                case MotionEvent.ACTION_MOVE: {
                    int i = e.findPointerIndex(pointer);
                    if (i >= 0) move(e.getX(i), e.getY(i));
                    return true;
                }
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_POINTER_UP:
                case MotionEvent.ACTION_CANCEL:
                    if (e.getActionMasked() == MotionEvent.ACTION_CANCEL || e.getPointerId(e.getActionIndex()) == pointer) {
                        pointer = -1;
                        release();
                        kx = ky = 0;
                        invalidate();
                    }
                    return true;
            }
            return true;
        }

        private void move(float x, float y) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            float dx = x - cx, dy = y - cy;
            float len = (float) Math.hypot(dx, dy);
            if (len > r) { dx = dx / len * r; dy = dy / len * r; len = r; }
            kx = dx; ky = dy;
            invalidate();
            // Holding the stick always attacks. Near the centre the last direction is kept
            // (a tiny wobble of the thumb must not flip the aim); farther out the cursor follows.
            if (len >= r * 0.15f) { dirX = dx / len; dirY = dy / len; }
            float sw = TouchControls.this.getWidth(), sh = TouchControls.this.getHeight();
            // cursor: from the screen centre (player) out to 40% of the screen height, never
            // closer than ~6% so the item is used in front of the player, not on top of him
            float reach = sh * Math.max(0.06f, 0.40f * Math.min(1f, len / r * 1.2f));
            float mx = sw / 2f + dirX * reach, my = sh / 2f + dirY * reach;
            lastTouchX = mx; lastTouchY = my; // right-click button follows the aim too
            if (!pressed) {
                pressed = true;
                mouseButton(MOUSE_BUTTON_LEFT, true, mx, my);
            } else {
                mouse(mouseState, MOUSE_ACTION_MOVE, mx, my);
            }
        }

        private void release() {
            if (!pressed) return;
            pressed = false;
            mouseButton(MOUSE_BUTTON_LEFT, false, lastTouchX, lastTouchY);
        }
    }

    /** Virtual stick: holds A/D for left/right, W/S for up/down (ropes, platforms). */
    private final class Joystick extends View {
        private final Paint base = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint knob = new Paint(Paint.ANTI_ALIAS_FLAG);
        private float kx, ky;
        private int pointer = -1;
        boolean left, right, up, down, jump;

        Joystick(Context ctx) {
            super(ctx);
            base.setStrokeWidth(dp(1));
            knob.setColor(0xB0FFFFFF);
        }

        @Override
        protected void onDraw(Canvas c) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            drawBase(c, base, cx, cy, r, pointer != -1);
            // "push up to jump" chevrons at the top of the disc
            knob.setColor(jump ? 0xFFFFFFFF : 0xB0FFFFFF);
            drawTriangle(c, knob, cx, cy - r * 0.80f, r * 0.10f, -90);
            drawTriangle(c, knob, cx, cy - r * 0.66f, r * 0.10f, -90);
            float kr = r * 0.42f, x = cx + kx, y = cy + ky;
            drawKnob(c, knob, x, y, kr);
            knob.setColor(0xFFFFFFFF);
            float d = kr * 0.52f, t = kr * 0.17f;
            drawTriangle(c, knob, x + d, y, t, 0);
            drawTriangle(c, knob, x - d, y, t, 180);
            drawTriangle(c, knob, x, y - d, t, -90);
            drawTriangle(c, knob, x, y + d, t, 90);
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            if (editTouch(this, e)) return true;
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_POINTER_DOWN:
                    if (pointer == -1) {
                        pointer = e.getPointerId(e.getActionIndex());
                        move(e.getX(e.getActionIndex()), e.getY(e.getActionIndex()));
                    }
                    return true;
                case MotionEvent.ACTION_MOVE: {
                    int i = e.findPointerIndex(pointer);
                    if (i >= 0) move(e.getX(i), e.getY(i));
                    return true;
                }
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_POINTER_UP:
                case MotionEvent.ACTION_CANCEL:
                    if (e.getActionMasked() == MotionEvent.ACTION_CANCEL || e.getPointerId(e.getActionIndex()) == pointer) {
                        pointer = -1;
                        kx = ky = 0;
                        apply(false, false, false, false);
                        jump = set(jump, false, KeyEvent.KEYCODE_SPACE);
                        invalidate();
                    }
                    return true;
            }
            return true;
        }

        private void move(float x, float y) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f, r = Math.min(cx, cy);
            float dx = x - cx, dy = y - cy;
            float len = (float) Math.hypot(dx, dy);
            if (len > r) { dx = dx / len * r; dy = dy / len * r; }
            kx = dx; ky = dy;
            float nx = dx / r, ny = dy / r, dead = 0.3f;
            // vertical needs a firmer push, so walking never drops through platforms by accident
            apply(nx < -dead, nx > dead, ny < -0.6f, ny > 0.6f);
            // like mobile: pushing the stick far up also jumps
            jump = set(jump, ny < -0.78f, KeyEvent.KEYCODE_SPACE);
            invalidate();
        }

        private void apply(boolean l, boolean r, boolean u, boolean d) {
            if (l && !r) moveDir = -1;
            if (r && !l) moveDir = 1;
            left = set(left, l, KeyEvent.KEYCODE_A);
            right = set(right, r, KeyEvent.KEYCODE_D);
            up = set(up, u, KeyEvent.KEYCODE_W);
            down = set(down, d, KeyEvent.KEYCODE_S);
        }

        private boolean set(boolean was, boolean now, int keycode) {
            if (now && !was) keyDown(keycode);
            if (!now && was) keyUp(keycode);
            return now;
        }
    }
}
