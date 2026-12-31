import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as Keyboard from 'resource:///org/gnome/shell/ui/status/keyboard.js';

const Kinds = new Map([
    [Meta.WindowType.NORMAL, 'normal'], [Meta.WindowType.DIALOG, 'dialog'], [Meta.WindowType.MODAL_DIALOG, 'dialog'],
    [Meta.WindowType.UTILITY, 'utility'], [Meta.WindowType.DESKTOP, 'desktop'], [Meta.WindowType.DOCK, 'dock'],
]);
const wait = ms => new Promise(done => GLib.timeout_add(GLib.PRIORITY_HIGH, ms, () => { done(); return GLib.SOURCE_REMOVE; }));
const box = r => [r.x, r.y, r.width, r.height];

/** The browser of the person. When none was ever chosen, a text editor may offer itself for pages too. */
function browser() {
    const isOne = app => /(^|;)WebBrowser(;|$)/.test(app?.get_categories?.() ?? '');
    const own = Gio.AppInfo.get_default_for_uri_scheme('https');
    const all = Gio.AppInfo.get_all_for_type('x-scheme-handler/https');
    return isOne(own) ? own : all.find(a => isOne(a) && a.should_show()) ?? all.find(isOne) ?? own;
}

/** Sees the windows, and works mouse and keyboard as a person would. It decides nothing: the app says what to do. */
export class Hands {
    constructor(own, version) {
        // The boxes of Tasklark's own bird and panel.
        [this._own, this._version, this.aroundEscape, this._dark, this.answered] = [own, version, null, 0, 0];
        const seat = Clutter.get_default_backend().get_default_seat();
        this._keys = seat.create_virtual_device(Clutter.InputDeviceType.KEYBOARD_DEVICE);
        this._mouse = seat.create_virtual_device(Clutter.InputDeviceType.POINTER_DEVICE);
        this._last = 0;
        this._drawn = new Map();
        this._made = global.display.connect('window-created', (_, window) => this._follow(window));
        for (const actor of global.get_window_actors()) this._follow(actor.meta_window);
        // What was opened from here comes to the front, also from another workspace, and not as a notice that it is ready.
        this._opened = 0;
        this._asks = ['window-demands-attention', 'window-marked-urgent'].map(name => global.display.connect(name, (_, window) => {
            if (GLib.get_monotonic_time() - this._opened < 8_000_000 && !window.has_focus()) Main.activateWindow(window);
        }));
    }

    destroy() {
        for (const id of [this._made, ...this._asks]) global.display.disconnect(id);
        this._light();
        for (const [actor, ids] of this._drawn.values()) for (const id of ids) actor.disconnect(id);
        this._drawn.clear();
        this._keys = this._mouse = null;
    }

    /** When a window was last drawn on: one that has come to rest is not. */
    _follow(window) {
        const actor = window.get_compositor_private();
        if (!actor || this._drawn.has(window)) return;
        window._tasklarkDrawn = GLib.get_monotonic_time();
        const drawn = actor.connect('damaged', () => { window._tasklarkDrawn = GLib.get_monotonic_time(); });
        const gone = actor.connect('destroy', () => this._drawn.delete(window));
        this._drawn.set(window, [actor, [drawn, gone]]);
    }

    /** When Tasklark itself last pressed something, in the time of the idle monitor. */
    get lastOwn() { return this._last; }

    /** A click or a key right now, and not one of Tasklark's own or of a program that only says it pressed something. */
    isPersonNow() {
        const event = Clutter.get_current_event();
        const kinds = [Clutter.EventType.BUTTON_PRESS, Clutter.EventType.BUTTON_RELEASE, Clutter.EventType.KEY_PRESS, Clutter.EventType.KEY_RELEASE, Clutter.EventType.TOUCH_BEGIN, Clutter.EventType.TOUCH_END];
        const isPerson = !!event && kinds.includes(event.type()) && GLib.get_monotonic_time() - this._last > 250_000;
        // A click on the bird or its panel is no taking over, also when they are gone right after it.
        if (isPerson) this.answered = GLib.get_monotonic_time();
        return isPerson;
    }

    _touch() { this._last = GLib.get_monotonic_time(); return this._last; }

    _find(id) { return global.get_window_actors().map(a => a.meta_window).find(w => w.get_id() === id); }

    look() {
        const now = GLib.get_monotonic_time();
        const tracker = Shell.WindowTracker.get_default();
        // The one on top first. One without a size is only being made.
        const windows = global.get_window_actors().map(a => a.meta_window).reverse().filter(w => w.get_frame_rect().width > 0).map(w => ({
            id: w.get_id(), pid: w.get_pid(), app: tracker.get_window_app(w)?.get_id() ?? '', cls: w.get_wm_class() ?? '', title: w.get_title() ?? '',
            box: box(w.get_frame_rect()), full: box(w.get_buffer_rect()), kind: Kinds.get(w.get_window_type()) ?? 'other', x11: w.get_client_type() === Meta.WindowClientType.X11,
            min: w.minimized, max: w.maximized_horizontally && w.maximized_vertically, front: w.has_focus(), hidden: w.is_skip_taskbar(), above: w.is_above(),
            here: w.located_on_workspace(global.workspace_manager.get_active_workspace()), parent: w.get_transient_for()?.get_id() ?? 0,
            path: w.get_gtk_window_object_path() ?? '', rest: Math.round((now - (w._tasklarkDrawn ?? 0)) / 1000),
        }));
        const [x, y, held] = global.get_pointer();
        const layout = Keyboard.getInputSourceManager().currentSource;
        return JSON.stringify({
            windows, mouse: [x, y, held & (Clutter.ModifierType.BUTTON1_MASK | Clutter.ModifierType.BUTTON2_MASK | Clutter.ModifierType.BUTTON3_MASK) ? 1 : 0],
            screens: Main.layoutManager.monitors.map((m, i) => ({ all: box(m), free: box(Main.layoutManager.getWorkAreaForMonitor(i)), scale: m.geometry_scale })),
            layout: layout ? `${layout.type}:${layout.id}` : '', takesText: !!Main.inputMethod?.currentFocus,
            overview: Main.overview.visible, locked: Main.sessionMode.isLocked, menu: !!Main.panel.menuManager?.activeMenu,
            asks: Main.layoutManager.modalDialogGroup.get_children().some(c => c.visible), own: this._own(), v: this._version,
        });
    }

    activate(id) {
        const window = this._find(id);
        if (!window) return false;
        this._clear();
        Main.activateWindow(window);
        return true;
    }

    /** Started from here, its window may come to the front, as after a click in the app grid. */
    /** The overview, the calendar and the quick settings keep every key and click for themselves. */
    _clear() {
        if (Main.overview.visible) Main.overview.hide();
        Main.panel.closeCalendar?.();
        Main.panel.menuManager?.activeMenu?.close();
    }

    open(id, uris) {
        this._clear();
        this._opened = GLib.get_monotonic_time();
        const context = global.create_app_launch_context(0, -1);
        if (!id) return uris.every(uri => /^https?:/.test(uri) ? !!browser()?.launch_uris([uri], context) : Gio.AppInfo.launch_default_for_uri(uri, context));
        const app = Shell.AppSystem.get_default().lookup_app(id);
        if (!app) return false;
        if (uris.length) return app.get_app_info().launch_uris(uris, context);
        app.open_new_window(-1);
        return true;
    }

    close(id) {
        const window = this._find(id);
        window?.delete(global.get_current_time());
        return !!window;
    }

    async place(id, how, x, y, width, height) {
        const window = this._find(id);
        if (!window) return false;
        // GNOME 49 took the directions away from these.
        const [grow, shrink] = window.maximize.length ? [() => window.maximize(Meta.MaximizeFlags.BOTH), () => window.unmaximize(Meta.MaximizeFlags.BOTH)] : [() => window.maximize(), () => window.unmaximize()];
        if (how === 'minimize') { window.minimize(); return true; }
        if (window.minimized) window.unminimize();
        if (how === 'maximize') { if (!window.can_maximize()) return false; grow(); return true; }
        const isLarge = window.maximized_horizontally || window.maximized_vertically;
        const smaller = isLarge && how === 'move' ? this._changesSize(window) : null;
        if (isLarge) shrink();
        if (how === 'move') {
            if (!window.allows_move()) return false;
            if (window.allows_resize()) window.move_resize_frame(true, x, y, width, height);
            else window.move_frame(true, x, y);
            // An app that opened maximized never had a place: GNOME puts it in the middle as soon as it is smaller.
            await smaller;
            // One that is taller than the screen changes its size and stays where it was.
            const now = this._find(id)?.get_frame_rect();
            if (now && (smaller || now.x !== x && now.height > height)) window.move_frame(true, x, y);
        }
        return true;
    }

    /** Until the app has drawn itself in another size, but no longer than half a second. */
    async _changesSize(window) {
        let id = 0;
        await Promise.race([new Promise(done => { id = window.connect('size-changed', () => done()); }), wait(500)]);
        window.disconnect(id);
    }

    /** Pressed together, by their place on the keyboard, a moment apart, as fingers would. */
    async keys(codes) {
        if (codes.includes(1) && this.aroundEscape) await this.aroundEscape(() => this._keysNow(codes)); else await this._keysNow(codes);
    }

    async _keysNow(codes) {
        for (const code of codes) { this._keys.notify_key(this._touch(), code, Clutter.KeyState.PRESSED); await wait(6); }
        for (const code of codes.toReversed()) { this._keys.notify_key(this._touch(), code, Clutter.KeyState.RELEASED); await wait(4); }
    }

    hold(code, down) { this._keys.notify_key(this._touch(), code, down ? Clutter.KeyState.PRESSED : Clutter.KeyState.RELEASED); }

    /** Many keys after each other: [code, shift, code, shift, …], where 1 is Shift and 2 is AltGr. */
    async write(keys) {
        for (let i = 0; i + 1 < keys.length; i += 2) {
            const held = [keys[i + 1] & 1 ? 42 : 0, keys[i + 1] & 2 ? 100 : 0].filter(Boolean);
            for (const code of held) this._keys.notify_key(this._touch(), code, Clutter.KeyState.PRESSED);
            this._keys.notify_key(this._touch(), keys[i], Clutter.KeyState.PRESSED);
            this._keys.notify_key(this._touch(), keys[i], Clutter.KeyState.RELEASED);
            for (const code of held.reverse()) this._keys.notify_key(this._touch(), code, Clutter.KeyState.RELEASED);
            await wait(5);
        }
    }

    /** As the keyboard on the screen does it: any letter of any language, all at once. False when the field takes nothing that way. */
    say(text) {
        if (!Main.inputMethod?.currentFocus) return false;
        this._touch();
        Main.inputMethod.commit(text);
        return true;
    }

    mouse(what, x, y) {
        const at = this._touch();
        const button = what.startsWith('right') ? Clutter.BUTTON_SECONDARY : Clutter.BUTTON_PRIMARY;
        if (what === 'up' || what === 'down') { this._mouse.notify_button(at, button, what === 'down' ? Clutter.ButtonState.PRESSED : Clutter.ButtonState.RELEASED); return; }
        if (what === 'wheel') { this._mouse.notify_discrete_scroll(at, y < 0 ? Clutter.ScrollDirection.UP : Clutter.ScrollDirection.DOWN, Clutter.ScrollSource.WHEEL); return; }
        this._mouse.notify_absolute_motion(at, x, y);
    }

    /** What a window shows, also when others lie over it. */
    async shot(id, path) {
        const window = this._find(id), actor = window?.get_compositor_private();
        const texture = actor?.paint_to_content(null)?.get_texture();
        if (!texture) return false;
        const [frame, full] = [window.get_frame_rect(), window.get_buffer_rect()];
        const scale = texture.get_width() / Math.max(1, full.width);
        const file = Gio.File.new_for_path(path);
        const out = file.replace(null, false, Gio.FileCreateFlags.PRIVATE | Gio.FileCreateFlags.REPLACE_DESTINATION, null);
        const at = v => Math.max(0, Math.round(v * scale));
        await new Promise((done, failed) => Shell.Screenshot.composite_to_stream(texture, at(frame.x - full.x), at(frame.y - full.y),
            Math.min(texture.get_width(), at(frame.width)), Math.min(texture.get_height(), at(frame.height)), scale, null, 0, 0, 1, out,
            (_, result) => { try { Shell.Screenshot.composite_to_stream_finish(result); done(); } catch (e) { failed(e); } }));
        out.close(null);
        return true;
    }

    copied() { return new Promise(done => St.Clipboard.get_default().get_text(St.ClipboardType.CLIPBOARD, (_, text) => done(text ?? ''))); }
    copy(text) { St.Clipboard.get_default().set_text(St.ClipboardType.CLIPBOARD, text); }

    /** Off until somebody touches something. */
    screenOff() {
        const idle = global.backend.get_core_idle_monitor();
        this._light();
        // The keys that asked for it go up only now, and would turn it on again.
        GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1200, () => {
            if (!this._keys) return GLib.SOURCE_REMOVE;
            this._power(3);
            this._dark = idle.add_user_active_watch(() => { this._dark = 0; this._power(0); });
            return GLib.SOURCE_REMOVE;
        });
        return true;
    }

    _light() {
        if (!this._dark) return;
        global.backend.get_core_idle_monitor().remove_watch(this._dark);
        this._dark = 0;
        this._power(0);
    }

    /** 0 is on, 3 is off. */
    _power(mode) {
        Gio.DBus.session.call('org.gnome.Mutter.DisplayConfig', '/org/gnome/Mutter/DisplayConfig', 'org.freedesktop.DBus.Properties', 'Set',
            new GLib.Variant('(ssv)', ['org.gnome.Mutter.DisplayConfig', 'PowerSaveMode', new GLib.Variant('i', mode)]), null, Gio.DBusCallFlags.NONE, 2000, null, null);
    }
}
