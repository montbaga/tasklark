import Atk from 'gi://Atk';
import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Graphene from 'gi://Graphene';
import Pango from 'gi://Pango';
import Shell from 'gi://Shell';
import St from 'gi://St';
import * as Config from 'resource:///org/gnome/shell/misc/config.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PanelMenu from 'resource:///org/gnome/shell/ui/panelMenu.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';

const Quint = Clutter.AnimationMode.EASE_OUT_QUINT, Sine = Clutter.AnimationMode.EASE_IN_OUT_SINE;
const moves = () => St.Settings.get().enable_animations;
const after = (ms, act) => GLib.timeout_add(GLib.PRIORITY_DEFAULT, ms, () => { act(); return GLib.SOURCE_REMOVE; });
const label = (style, more = {}) => {
    const made = new St.Label({ style_class: style, ...more });
    made.clutter_text.ellipsize = Pango.EllipsizeMode.END;
    return made;
};
const wraps = (style, more = {}) => {
    const made = new St.Label({ style_class: style, x_expand: true, ...more });
    made.clutter_text.set({ line_wrap: true, line_wrap_mode: Pango.WrapMode.WORD_CHAR, ellipsize: Pango.EllipsizeMode.NONE });
    return made;
};
const write = (its, text) => { if (its.text !== text) its.text = text; its.visible = text.length > 0; };

/** The lark, in parts, so that its wings can beat while it works. */
class Lark {
    constructor(dir, size) {
        this.actor = new St.Widget({ layout_manager: new Clutter.BinLayout(), x_align: Clutter.ActorAlign.CENTER, y_align: Clutter.ActorAlign.CENTER });
        const part = (name, x, y) => {
            const its = new St.Icon({ gicon: new Gio.FileIcon({ file: dir.get_child('bird').get_child(`${name}.svg`) }), pivot_point: new Graphene.Point({ x: (x - 3) / 58, y: (y - 3) / 58 }) });
            this.actor.add_child(its);
            return its;
        };
        [this._far, this._body, this._near] = [part('far', 31, 52), part('body', 30, 30), part('near', 30, 48)];
        this._flies = false;
        this.size = size;
    }

    set size(size) {
        for (const part of [this._far, this._body, this._near]) part.icon_size = size;
    }

    set flies(on) {
        on = !!on && moves();
        if (this._flies === on) return;
        this._flies = on;
        for (const [wing, down, up] of [[this._near, 11, -13], [this._far, 7, -9]]) {
            wing.remove_all_transitions();
            wing.rotation_angle_z = on ? up : 0;
            if (on) wing.ease({ rotation_angle_z: down, duration: 260, mode: Sine, repeatCount: -1, autoReverse: true });
        }
    }

    /** One beat: it was called. */
    flutter() {
        if (this._flies || !moves()) return;
        for (const [wing, down] of [[this._near, 14], [this._far, 9]])
            wing.ease({ rotation_angle_z: down, duration: 110, mode: Sine, repeatCount: 3, autoReverse: true, onStopped: () => { if (!this._flies) wing.rotation_angle_z = 0; } });
    }
}

/** A few bars that move with the voice while it listens, and like a breath while it works. */
class Wave {
    constructor() {
        this._share = [0.32, 0.5, 0.72, 0.9, 1, 0.86, 0.68, 0.46, 0.3];
        this._now = this._share.map(() => 0);
        this._wobble = this._share.map(() => 0);
        [this._level, this._time, this._mode, this._timer] = [0, 0, '', 0];
        this.actor = new St.DrawingArea({ width: 9 * 3 + 8 * 3.2 + 14, height: 26, y_align: Clutter.ActorAlign.CENTER });
        this.actor.connect('repaint', area => this._draw(area));
        this.actor.connect('destroy', () => this._rest());
    }

    set mode(mode) {
        if (this._mode === mode) return;
        this._mode = mode;
        this.actor.visible = mode !== '';
        if (mode) this._wake(); else this._rest();
    }

    /** Quiet speech should be seen too. */
    hear(level) {
        this._level = Math.max(this._level, Math.min(1, Math.sqrt(Math.max(0, level - 0.01)) * 1.25));
        if (this._level > 0.04 && this._mode) this._wake();
    }

    _wake() { this._timer ||= GLib.timeout_add(GLib.PRIORITY_DEFAULT, 33, () => { if (this._move()) return GLib.SOURCE_CONTINUE; this._timer = 0; return GLib.SOURCE_REMOVE; }); }
    _rest() { if (this._timer) GLib.source_remove(this._timer); this._timer = 0; }

    _move() {
        this._time += 0.033;
        const breathes = this._mode === 'works' && moves();
        let rests = true;
        this._share.forEach((share, i) => {
            if (Math.random() < 0.35) this._wobble[i] = 0.55 + 0.45 * Math.random();
            const goal = this._mode === 'hears' ? this._level * share * this._wobble[i] : breathes ? 0.16 + 0.34 * Math.max(0, Math.sin(this._time * 5.2 - i * 0.62)) : this._mode === 'works' ? 0.3 * share : 0;
            this._now[i] += (goal - this._now[i]) * (goal > this._now[i] ? 0.6 : 0.24);
            if (Math.abs(goal - this._now[i]) > 0.01) rests = false;
        });
        this._level *= 0.82;
        this.actor.queue_repaint();
        // Nobody speaks: nothing to draw, and no work for the PC.
        return !rests || this._level >= 0.02 || breathes;
    }

    _draw(area) {
        const cr = area.get_context(), [, height] = area.get_surface_size(), scale = height / 26;
        cr.scale(scale, scale);
        if (this._mode === 'works') cr.setSourceRGB(0x8C / 255, 0xE6 / 255, 0xD1 / 255); else cr.setSourceRGB(1, 0xCB / 255, 0x66 / 255);
        cr.setLineWidth(3);
        cr.setLineCap(1);
        this._now.forEach((now, i) => {
            const half = 23 * Math.min(1, Math.max(0, now)) / 2, x = 5 + 1.5 + i * 6.2;
            cr.moveTo(x, 13 - half - 0.01);
            cr.lineTo(x, 13 + half + 0.01);
            cr.stroke();
        });
        cr.$dispose();
    }
}

/** Moved with the mouse, or only clicked. */
function handle(actor, { click, menu, moved, drag = actor }) {
    let from = null, grab = null, isMoved = false;
    const end = () => { grab?.dismiss(); [from, grab] = [null, null]; };
    actor.connect('button-press-event', (_, event) => {
        if (event.get_button() === Clutter.BUTTON_SECONDARY) { menu?.(); return Clutter.EVENT_STOP; }
        if (event.get_button() !== Clutter.BUTTON_PRIMARY) return Clutter.EVENT_PROPAGATE;
        const [x, y] = event.get_coords(), [left, top] = drag.get_position();
        [from, isMoved, grab] = [{ x, y, left, top }, false, global.stage.grab(actor)];
        return Clutter.EVENT_STOP;
    });
    actor.connect('motion-event', (_, event) => {
        if (!from) return Clutter.EVENT_PROPAGATE;
        const [x, y] = event.get_coords(), [right, down] = [x - from.x, y - from.y];
        if (!isMoved && Math.hypot(right, down) < 5) return Clutter.EVENT_STOP;
        isMoved = true;
        drag.set_position(Math.round(from.left + right), Math.round(from.top + down));
        return Clutter.EVENT_STOP;
    });
    actor.connect('button-release-event', (_, event) => {
        if (!from || event.get_button() !== Clutter.BUTTON_PRIMARY) return Clutter.EVENT_PROPAGATE;
        end();
        if (isMoved) moved?.(); else click?.();
        return Clutter.EVENT_STOP;
    });
    actor.connect('touch-event', (_, event) => {
        if (event.type() === Clutter.EventType.TOUCH_END) click?.();
        return Clutter.EVENT_STOP;
    });
    actor.connect('destroy', end);
}

/** The bird, the panel, the rings and the small bird in the bar at the top. All that they show comes from the app. */
export class Face {
    /** `tell`: says to the app what the person did. `byHand`: whether that was the person, and no program. */
    constructor(dir, tell, byHand) {
        [this._dir, this._tell, this._byHand, this._state, this._marks] = [dir, tell, byHand, null, []];
        [this._grab, this._typing, this._at, this._tip, this._sleeps] = [null, 0, 0, null, []];
        this._makeBird();
        this._makePanel();
        this._makeTray();
        this._changed = Main.layoutManager.connect('monitors-changed', () => this._settle());
        this._areas = global.display.connect('workareas-changed', () => this._settle());
        this._hide();
        // Gone with the whole desktop, when the person signs out.
        this._bird.connect('destroy', () => { this._isGone = true; });
    }

    destroy() {
        Main.layoutManager.disconnect(this._changed);
        global.display.disconnect(this._areas);
        this._letGo();
        this._hideTip();
        if (this._typing) GLib.source_remove(this._typing);
        this.rings('[]', 0);
        this._menu.destroy();
        this._tray?.destroy();
        this._wave._rest();
        this._bird.destroy();
        this._place.destroy();
    }

    /** What lies over the windows and belongs to Tasklark. */
    get boxes() {
        return [this._bird, this._panel].filter(a => a.visible && a.mapped).map(a => {
            const [x, y] = a.get_transformed_position(), [width, height] = a.get_transformed_size();
            return [Math.round(x), Math.round(y), Math.round(width), Math.round(height)];
        }).filter(box => box.every(Number.isFinite));
    }

    // The bird ------------------------------------------------------------------------------

    _makeBird() {
        this._bird = new St.Widget({ style_class: 'tasklark-bird', layout_manager: new Clutter.BinLayout(), reactive: true, track_hover: true, can_focus: true, accessible_role: Atk.Role.PUSH_BUTTON, accessible_name: 'Tasklark', pivot_point: new Graphene.Point({ x: 0.5, y: 0.5 }) });
        this._ring = new St.Widget({ x_expand: true, y_expand: true, visible: false });
        this._lark = new Lark(this._dir, 29);
        this._lark.actor.set({ x_expand: true, y_expand: true });
        this._news = new St.Widget({ style_class: 'tasklark-news', visible: false, x_expand: true, y_expand: true, x_align: Clutter.ActorAlign.END, y_align: Clutter.ActorAlign.START });
        for (const part of [this._ring, this._lark.actor, this._news]) this._bird.add_child(part);
        Main.layoutManager.addTopChrome(this._bird, { affectsStruts: false, trackFullscreen: false });
        this._menu = new PopupMenu.PopupMenu(this._bird, 0.5, St.Side.BOTTOM);
        Main.uiGroup.add_child(this._menu.actor);
        this._menu.actor.hide();
        this._menus = new PopupMenu.PopupMenuManager(this._bird);
        this._menus.addMenu(this._menu);
        handle(this._bird, {
            click: () => this._press('bird'), menu: () => { this._hideTip(); this._fill(this._menu); this._menu.open(true); },
            moved: () => { const [x, y] = this._bird.get_position(); this._tell('birdat', `${x + this._bird.width / 2} ${y + this._bird.height / 2}`); },
        });
        this._bird.connect('key-press-event', (_, event) => {
            if (![Clutter.KEY_Return, Clutter.KEY_KP_Enter, Clutter.KEY_space].includes(event.get_key_symbol())) return Clutter.EVENT_PROPAGATE;
            this._press('bird');
            return Clutter.EVENT_STOP;
        });
        this._bird.connect('notify::hover', () => {
            this._bird.ease({ scale_x: this._bird.hover ? 1.08 : 1, scale_y: this._bird.hover ? 1.08 : 1, duration: 160, mode: Clutter.AnimationMode.EASE_OUT_CUBIC });
            if (this._bird.hover) { this._bird.opacity = 255; this._showTip(); } else { this._hideTip(); this._giveWay(); }
        });
    }

    _showTip() {
        this._hideTip();
        this._sleeps.push(after(600, () => {
            this._sleeps = [];
            if (!this._bird.hover || this._menu.isOpen || !this._state?.bird?.tip) return;
            this._tip = wraps('tasklark-tip', { text: this._state.bird.tip });
            Main.uiGroup.add_child(this._tip);
            const [x, y] = this._bird.get_position(), [, width] = this._tip.get_preferred_width(-1), [, height] = this._tip.get_preferred_height(width);
            const area = this._areaAt(x, y);
            this._tip.set_position(Math.round(Math.min(area.x + area.width - width - 8, Math.max(area.x + 8, x + this._bird.width / 2 - width / 2))), Math.round(y - height - 10 > area.y ? y - height - 10 : y + this._bird.height + 10));
        }));
    }

    _hideTip() {
        for (const sleep of this._sleeps) GLib.source_remove(sleep);
        this._sleeps = [];
        this._tip?.destroy();
        this._tip = null;
    }

    _areaAt(x, y) {
        const i = Main.layoutManager.monitors.findIndex(m => x >= m.x && x < m.x + m.width && y >= m.y && y < m.y + m.height);
        return Main.layoutManager.getWorkAreaForMonitor(i < 0 ? Main.layoutManager.primaryIndex : i);
    }

    /** Where they belong. A screen they were on may be gone. */
    _settle() {
        const area = Main.layoutManager.getWorkAreaForMonitor(Main.layoutManager.primaryIndex);
        if (!area) return;
        const { bird = {}, panel = null } = this._state ?? {};
        const inset = 34, all = Main.layoutManager.monitors;
        const holds = (x, y) => x !== undefined && all.some(m => x >= m.x && x < m.x + m.width && y >= m.y && y < m.y + m.height);
        let [x, y] = holds(bird.x, bird.y) ? [bird.x, bird.y] : [area.x + area.width - inset, area.y + area.height - inset];
        const at = this._areaAt(x, y);
        x = Math.min(at.x + at.width - inset + 10, Math.max(at.x + inset - 10, x));
        y = Math.min(at.y + at.height - inset + 10, Math.max(at.y + inset - 10, y));
        this._bird.set_position(Math.round(x - 24), Math.round(y - 24));
        const [middle, top] = holds(panel?.x, panel?.y) ? [panel.x, panel.y] : [area.x + area.width / 2, area.y + 8];
        // The bird was put there: then right under it.
        const under = this._bird.visible && Math.abs(x - middle) < 230 && y + 24 > top && y - 24 < top + 60;
        this._place.set_position(Math.round(middle - this._place.width / 2), Math.round(under ? y + 32 : top));
    }

    // The bar at the top ----------------------------------------------------------------------

    _makeTray() {
        this._tray = new PanelMenu.Button(0.5, 'Tasklark');
        this._tray.add_child(new St.Icon({ gicon: new Gio.FileIcon({ file: this._dir.get_child('bird').get_child('tasklark-symbolic.svg') }), style_class: 'system-status-icon' }));
        this._tray.menu.connect('open-state-changed', (menu, isOpen) => { if (isOpen) this._fill(menu); });
        Main.panel.addToStatusArea('tasklark', this._tray);
        this._fill(this._tray.menu);
    }

    _fill(menu) {
        menu.removeAll();
        for (const item of this._state?.menu ?? []) {
            if (!item) { menu.addMenuItem(new PopupMenu.PopupSeparatorMenuItem()); continue; }
            const made = new PopupMenu.PopupMenuItem(item.label);
            if (item.on) made.setOrnament(PopupMenu.Ornament.CHECK);
            made.connect('activate', () => this._press('menu', item.id));
            menu.addMenuItem(made);
        }
    }

    // The panel -------------------------------------------------------------------------------

    _button(style, name, what, icon = null) {
        const made = new St.Button({ style_class: `tasklark-button ${style}`, can_focus: true, y_align: Clutter.ActorAlign.CENTER, accessible_name: name, visible: false });
        if (icon) made.child = new St.Icon({ icon_name: icon }); else made.label = name;
        made.connect('clicked', () => this._press(what));
        return made;
    }

    _makePanel() {
        // Wide enough for the largest, so that the panel grows to both sides. It takes no clicks itself.
        this._place = new St.Widget({ layout_manager: new Clutter.BinLayout(), width: 520, visible: false });
        this._panel = new St.Widget({ style_class: 'tasklark-panel', layout_manager: new Clutter.BinLayout(), x_align: Clutter.ActorAlign.CENTER, y_align: Clutter.ActorAlign.START, x_expand: true, reactive: true, track_hover: true, pivot_point: new Graphene.Point({ x: 0.5, y: 0 }) });
        this._glow = new St.Widget({ style_class: 'tasklark-glow', x_expand: true, y_expand: true, opacity: 0 });
        const body = new St.BoxLayout({ orientation: Clutter.Orientation.VERTICAL, x_expand: true });

        this._line = new St.BoxLayout({ style_class: 'tasklark-line', reactive: true });
        this._perch = new St.Bin({ width: 52 });
        this._flyer = new Lark(this._dir, 28);
        this._perch.child = this._flyer.actor;
        this._words = new St.BoxLayout({ style_class: 'tasklark-words', orientation: Clutter.Orientation.VERTICAL, y_align: Clutter.ActorAlign.CENTER, x_expand: true });
        this._entry = new St.Entry({ style_class: 'tasklark-entry', can_focus: true, visible: false, accessible_name: 'What should Tasklark do?' });
        this._entry.clutter_text.max_length = 1000;
        this._hint = label('tasklark-hint');
        this._request = label('tasklark-request');
        for (const part of [this._entry, this._hint, this._request]) this._words.add_child(part);
        this._wave = new Wave();
        this._tick = new St.Icon({ style_class: 'tasklark-tick', icon_name: 'object-select-symbolic', y_align: Clutter.ActorAlign.CENTER, visible: false });
        this._resume = this._button('plain', 'Go on', 'resume');
        this._mic = this._button('round', 'Speak', 'mic', 'audio-input-microphone-symbolic');
        this._stop = this._button('round', 'Stop', 'stop', 'media-playback-stop-symbolic');
        this._close = this._button('round bare', 'Close', 'close', 'window-close-symbolic');
        for (const part of [this._perch, this._words, this._wave.actor, this._tick, this._resume, this._mic, this._stop, this._close]) this._line.add_child(part);

        this._card = new St.BoxLayout({ style_class: 'tasklark-card', orientation: Clutter.Orientation.VERTICAL, visible: false });
        this._steps = new St.BoxLayout({ style_class: 'tasklark-steps', orientation: Clutter.Orientation.VERTICAL });
        this._reply = wraps('tasklark-reply');
        this._scroll = new St.ScrollView({ style_class: 'tasklark-scroll', hscrollbar_policy: St.PolicyType.NEVER, vscrollbar_policy: St.PolicyType.AUTOMATIC, x_expand: true });
        const page = new St.BoxLayout({ orientation: Clutter.Orientation.VERTICAL, x_expand: true });
        page.add_child(this._reply);
        this._scroll.child = page;
        this._question = new St.BoxLayout({ style_class: 'tasklark-question', orientation: Clutter.Orientation.VERTICAL });
        this._asks = wraps('tasklark-question-text');
        this._detail = wraps('tasklark-detail');
        this._choices = new St.BoxLayout({ style_class: 'tasklark-choices' });
        this._says = wraps('tasklark-choice-hint');
        this._note = wraps('tasklark-note');
        for (const part of [this._asks, this._detail, this._choices, this._says, this._note]) this._question.add_child(part);
        this._foot = new St.BoxLayout({ style_class: 'tasklark-foot' });
        this._offers = new St.BoxLayout({ x_expand: true });
        this._where = label('tasklark-where', { y_align: Clutter.ActorAlign.CENTER });
        this._foot.add_child(this._offers);
        this._foot.add_child(this._where);
        for (const part of [new St.Widget({ style_class: 'tasklark-rule' }), this._steps, this._scroll, this._question, this._foot]) this._card.add_child(part);

        body.add_child(this._line);
        body.add_child(this._card);
        const glass = new St.Widget({ style_class: 'tasklark-glass', x_expand: true, y_expand: true });
        this._dawn = new St.Widget({ style_class: 'tasklark-dawn', x_align: Clutter.ActorAlign.START, y_align: Clutter.ActorAlign.START, x_expand: true, y_expand: true });
        this._panel.add_child(new St.Widget({ style_class: 'tasklark-shade', x_expand: true, y_expand: true }));
        this._panel.add_child(glass);
        this._panel.add_child(this._dawn);
        this._panel.add_child(body);
        this._panel.add_child(this._glow);
        this._place.add_child(this._panel);
        // Before GNOME 50 there is X11 too, where clicks beside the panel would not reach the window below.
        if (parseInt(Config.PACKAGE_VERSION) < 50) {
            Main.layoutManager.addTopChrome(this._place, { affectsStruts: false, affectsInputRegion: false, trackFullscreen: false });
            Main.layoutManager.trackChrome(this._panel, { affectsStruts: false, affectsInputRegion: true, trackFullscreen: false });
        }
        else Main.layoutManager.addTopChrome(this._place, { affectsStruts: false, trackFullscreen: false });

        this._panel.connect('notify::hover', () => { this._tell('over', this._panel.hover ? '1' : '0'); if (this._panel.hover) this._panel.opacity = 255; });
        handle(this._line, {
            drag: this._place, menu: () => { this._fill(this._menu); this._menu.open(true); },
            click: () => { if (this._entry.visible) this._entry.grab_key_focus(); },
            moved: () => { const [x, y] = this._place.get_position(); this._tell('panelat', `${x + this._place.width / 2} ${y}`); },
        });
        this._panel.connect('captured-event', (_, event) => {
            if (!this._grab || event.type() !== Clutter.EventType.BUTTON_PRESS) return Clutter.EVENT_PROPAGATE;
            const at = global.stage.get_event_actor(event);
            if (at && this._panel.contains(at)) return Clutter.EVENT_PROPAGATE;
            this._letGo();
            this._tell('left');
            return Clutter.EVENT_STOP;
        });
        this._entry.clutter_text.connect('text-changed', () => this._typed());
        this._panel.connect('key-press-event', (_, event) => this._key(event));
        this._entry.clutter_text.connect('key-press-event', (_, event) => this._key(event));
    }

    _typed() {
        if (this._typing) GLib.source_remove(this._typing);
        this._typing = 0;
        if (this._entry.text.length > 2) this._typing = after(200, () => { this._typing = 0; this._tell('typing'); });
    }

    _key(event) {
        const key = event.get_key_symbol(), text = this._entry.text, earlier = this._state?.panel?.earlier ?? [];
        if (key === Clutter.KEY_Escape) {
            if (this._entry.visible && text) this._entry.text = ''; else this._tell('leave');
            return Clutter.EVENT_STOP;
        }
        if (!this._entry.visible) return Clutter.EVENT_PROPAGATE;
        if (key === Clutter.KEY_Return || key === Clutter.KEY_KP_Enter) {
            if (!text.trim()) return Clutter.EVENT_STOP;
            this._entry.text = '';
            this._at = earlier.length + 1;
            this._press('text', text);
            return Clutter.EVENT_STOP;
        }
        if ((key === Clutter.KEY_Up || key === Clutter.KEY_Down) && earlier.length) {
            this._at = Math.min(earlier.length, Math.max(0, this._at + (key === Clutter.KEY_Up ? -1 : 1)));
            this._entry.text = earlier[this._at] ?? '';
            this._entry.clutter_text.set_cursor_position(-1);
            return Clutter.EVENT_STOP;
        }
        return Clutter.EVENT_PROPAGATE;
    }

    /** What the person did. Only a real click or key says "hand" first, and only that answers a question about a risky step. */
    _press(what, value = '') {
        if (this._byHand()) this._tell('hand');
        this._tell(what, value);
    }

    /** The keyboard goes to the panel only while somebody types or answers there. */
    _take(focus) {
        if (!this._grab) {
            const grab = Main.pushModal(this._panel, { actionMode: Shell.ActionMode.NORMAL });
            if (Clutter.GrabState && grab.get_seat_state?.() === Clutter.GrabState.NONE) { Main.popModal(grab); this._tell('left'); return; }
            this._grab = grab;
        }
        focus.grab_key_focus();
    }

    _letGo() {
        const grab = this._grab;
        this._grab = null;
        if (grab) Main.popModal(grab);
    }

    // What shows ------------------------------------------------------------------------------

    show(json) {
        if (this._isGone) return;
        const state = json ? JSON.parse(json) : null;
        this._state = state;
        if (!state) { this._hide(); return; }
        this._tray.visible = true;
        const { bird, panel } = state;
        this._bird.visible = !!bird.shown;
        this._bird.accessible_name = bird.news ? 'Tasklark, a new version is here' : 'Tasklark';
        this._ring.visible = !!bird.ring;
        this._ring.style_class = `tasklark-ring-${bird.ring ?? 1}`;
        this._lark.flies = bird.flies;
        this._news.visible = !!bird.news;
        this._marks = state.marks ?? [];
        if (panel) this._fillPanel(panel);
        this._open(!!panel);
        this._settle();
        this._giveWay();
    }

    _hide() {
        this._letGo();
        this._bird.hide();
        this._place.hide();
        this._isOpen = false;
        if (this._tray) this._tray.visible = false;
        this._wave.mode = '';
    }

    _fillPanel(p) {
        const small = !!p.small, types = !!p.types;
        this._line.style_class = small ? 'tasklark-line-small' : 'tasklark-line';
        this._perch.width = small ? 40 : 52;
        this._flyer.size = small ? 21 : 28;
        this._flyer.flies = p.flies;
        this._words.visible = this._dawn.visible = !small;
        this._entry.hint_text = p.hint ?? '';
        if (this._entry.visible !== types) { this._entry.visible = types; this._at = (p.earlier ?? []).length; }
        const before = this._hint.text;
        write(this._hint, p.line ?? '');
        if (this._isOpen && p.line && p.line !== before && moves()) {
            [this._hint.translation_y, this._hint.opacity] = [7, 0];
            this._hint.ease({ translation_y: 0, opacity: 255, duration: 200, mode: Quint });
        }
        write(this._request, p.request ?? '');
        this._mic.visible = !!p.mic;
        this._mic.accessible_name = p.micTip ?? 'Speak';
        this._stop.visible = !!p.stop;
        this._resume.visible = !!p.resume;
        this._close.visible = !!p.close;
        this._tick.visible = !!p.tick;
        this._wave.mode = p.wave ?? '';
        if (p.wave !== 'hears') this._glow.opacity = 0;
        this._card.visible = !!p.card;
        if (p.card) this._fillCard(p.card);
        if (p.focus) this._take(types ? this._entry : this._choices.get_last_child() ?? this._panel);
        else this._letGo();
    }

    _fillCard(card) {
        this._steps.visible = !!card.steps;
        this._steps.destroy_all_children();
        for (const step of card.steps ?? []) {
            const row = new St.BoxLayout({ style_class: `tasklark-step ${step.state}` });
            row.add_child(new St.Icon({ icon_name: { Done: 'object-select-symbolic', Failed: 'window-close-symbolic', Shown: 'view-reveal-symbolic' }[step.state] ?? 'go-next-symbolic', accessible_name: step.state, y_align: Clutter.ActorAlign.CENTER }));
            row.add_child(label('', { text: step.title, x_expand: true }));
            this._steps.add_child(row);
        }
        write(this._reply, card.reply ?? '');
        this._scroll.visible = !!card.reply;
        // As high as its text, up to a limit; then it scrolls.
        if (card.reply) this._scroll.height = Math.min(210, this._reply.get_preferred_height(436)[1]);
        const q = card.question;
        this._question.visible = !!q;
        if (q) {
            write(this._asks, q.text ?? '');
            write(this._detail, q.detail ?? '');
            write(this._says, q.hint ?? '');
            write(this._note, q.note ?? '');
            // The edge of the panel takes a little of the width, and a text that just fits without it needs a line more.
            for (const text of [this._asks, this._detail, this._says, this._note]) { text.height = -1; text.height = text.get_preferred_height(396)[1]; }
            const choices = JSON.stringify(q.choices);
            if (this._choices._made !== choices) {
                this._choices._made = choices;
                this._choices.destroy_all_children();
                q.choices.forEach((c, i) => {
                    const made = new St.Button({ style_class: `tasklark-button ${i ? '' : 'main'}`, label: c.label, can_focus: true });
                    made.connect('clicked', () => this._press('choice', c.value));
                    this._choices.add_child(made);
                });
            }
        }
        else this._choices._made = null;
        this._foot.visible = !!card.buttons;
        this._offers.destroy_all_children();
        for (const b of card.buttons ?? []) {
            const made = new St.Button({ style_class: 'tasklark-button plain', label: b.label, can_focus: true });
            made.connect('clicked', () => this._press(b.id));
            this._offers.add_child(made);
        }
        write(this._where, card.where ?? '');
    }

    /** It opens to both sides from the bird in it, and closes a little smaller. */
    _open(on) {
        if (on === !!this._isOpen) return;
        this._isOpen = on;
        this._panel.remove_all_transitions();
        if (on) {
            // The overview keeps every click for itself.
            if (Main.overview.visible) Main.overview.hide();
            this._place.show();
            [this._panel.opacity, this._panel.translation_y, this._panel.scale_x, this._panel.scale_y] = [0, -14, 0.86, 0.86];
            this._panel.ease({ opacity: 255, translation_y: 0, scale_x: 1, scale_y: 1, duration: 260, mode: Quint, onStopped: () => this._giveWay() });
            this._flyer.flutter();
            this._lark.flutter();
            return;
        }
        this._letGo();
        this._wave.mode = '';
        this._flyer.flies = false;
        this._panel.ease({ opacity: 0, translation_y: -10, scale_x: 0.9, scale_y: 0.9, duration: 170, mode: Quint, onStopped: () => { if (!this._isOpen) this._place.hide(); } });
    }

    level(level) {
        if (this._isGone || this._state?.panel?.wave !== 'hears') return;
        this._wave.hear(level);
        this._glow.opacity = Math.round(this._glow.opacity + (Math.min(0.85, level * 2.4) * 255 - this._glow.opacity) * 0.3);
    }

    /** They lie over a thing that Tasklark points at: they let it show through. */
    _giveWay() {
        const boxes = [this._bird, this._panel];
        for (const its of boxes) {
            if (!its.visible || its === this._panel && !this._isOpen) continue;
            const [x, y] = its.get_transformed_position(), [width, height] = its.get_transformed_size();
            const isOver = this._marks.some(([a, b, w, h]) => a < x + width && a + w > x && b < y + height && b + h > y);
            if (isOver && !its.hover) its.opacity = 30; else if (its.opacity === 30) its.opacity = 255;
        }
    }

    // Rings, and out of the way ------------------------------------------------------------------

    rings(json, ms) {
        for (const ring of this._rings ?? []) ring.destroy();
        this._rings = [];
        if (this._ringed) GLib.source_remove(this._ringed);
        this._ringed = 0;
        for (const { box: [x, y, width, height], name } of JSON.parse(json)) {
            const gap = 5, ring = new St.Widget({ style_class: 'tasklark-mark', x: x - gap, y: y - gap, width: Math.max(20, width) + 2 * gap, height: Math.max(20, height) + 2 * gap });
            const tag = label('tasklark-tag', { text: name, visible: !!name });
            Main.uiGroup.add_child(ring);
            Main.uiGroup.add_child(tag);
            const [, high] = tag.get_preferred_height(-1);
            tag.set_position(x - gap, y - gap - high >= 0 ? y - gap - high : y + height + gap);
            this._rings.push(ring, tag);
        }
        if (this._rings.length) this._ringed = after(ms, () => { this._ringed = 0; for (const ring of this._rings) ring.destroy(); this._rings = []; });
    }

    /** Clicks go through to the window below. */
    aside(on) {
        if (on === !!this._aside) return;
        if (!on) { for (const actor of this._aside) actor.reactive = true; this._aside = null; return; }
        const all = [];
        const walk = actor => { if (actor.reactive) all.push(actor); actor.get_children().forEach(walk); };
        walk(this._bird);
        walk(this._place);
        for (const actor of all) actor.reactive = false;
        this._aside = all;
    }
}
