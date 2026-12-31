import Clutter from 'gi://Clutter';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';

const Modifiers = Clutter.ModifierType.SHIFT_MASK | Clutter.ModifierType.CONTROL_MASK | Clutter.ModifierType.MOD1_MASK | Clutter.ModifierType.MOD4_MASK | Clutter.ModifierType.SUPER_MASK;
const Buttons = Clutter.ModifierType.BUTTON1_MASK | Clutter.ModifierType.BUTTON2_MASK | Clutter.ModifierType.BUTTON3_MASK;
const Modes = Shell.ActionMode.NORMAL | Shell.ActionMode.OVERVIEW | Shell.ActionMode.POPUP;

function grab(name, flags) {
    const action = global.display.grab_accelerator(name, flags);
    if (action !== Meta.KeyBindingAction.NONE) Main.wm.allowKeybinding(Meta.external_binding_name_for_action(action), Modes);
    return action;
}

/** Tasklark's own shortcuts. The desktop lets nobody else see keys, so it tells when one of these is pressed, and when it is let go. */
export class Shortcuts {
    constructor(tell) {
        [this._tell, this._grabbed, this._held] = [tell, new Map(), 0];
        this._pressed = global.display.connect('accelerator-activated', (_, action) => this._on(action, true));
        this._let = Meta.KeyBindingFlags.TRIGGER_RELEASE ? global.display.connect('accelerator-deactivated', (_, action) => this._on(action, false)) : 0;
    }

    destroy() {
        this.grab([]);
        global.display.disconnect(this._pressed);
        if (this._let) global.display.disconnect(this._let);
        if (this._held) GLib.source_remove(this._held);
    }

    /** Which of them somebody else has already. */
    grab(names) {
        for (const action of this._grabbed.keys()) global.display.ungrab_accelerator(action);
        this._grabbed.clear();
        return names.filter(name => {
            const action = grab(name, Meta.KeyBindingFlags.IGNORE_AUTOREPEAT | (Meta.KeyBindingFlags.TRIGGER_RELEASE ?? 0));
            if (action !== Meta.KeyBindingAction.NONE) this._grabbed.set(action, name);
            return action === Meta.KeyBindingAction.NONE;
        });
    }

    _on(action, isDown) {
        const name = this._grabbed.get(action);
        if (!name) return;
        this._tell(isDown ? 'key' : 'release', name);
        // Before GNOME 48 nobody tells when it is let go: then it counts as held for as long as Ctrl or Alt is.
        if (this._let || !isDown || this._held) return;
        this._held = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 30, () => {
            if (global.get_pointer()[2] & Modifiers) return GLib.SOURCE_CONTINUE;
            this._held = 0;
            this._tell('release', name);
            return GLib.SOURCE_REMOVE;
        });
    }
}

/**
 * Notices, while Tasklark works, that the person takes the mouse or the keyboard: then it waits. Which key it was is
 * not known here, only that there was something; Esc alone is taken as "stop".
 */
export class Watch {
    constructor(hands, face, tell) {
        [this._hands, this._face, this._tell, this._timer, this._escape] = [hands, face, tell, 0, Meta.KeyBindingAction.NONE];
        this._pressed = global.display.connect('accelerator-activated', (_, action) => { if (action === this._escape && action !== Meta.KeyBindingAction.NONE) this._tell('escape'); });
        // Tasklark presses Esc too, to close a menu: that one has to reach the window.
        hands.aroundEscape = async press => {
            const held = this._escape !== Meta.KeyBindingAction.NONE;
            this._free();
            await press();
            if (held && this._timer) this._hold();
        };
    }

    destroy() {
        this.set(false);
        global.display.disconnect(this._pressed);
        this._hands.aroundEscape = null;
    }

    _hold() { if (this._escape === Meta.KeyBindingAction.NONE) this._escape = grab('Escape', Meta.KeyBindingFlags.IGNORE_AUTOREPEAT); }
    _free() {
        if (this._escape !== Meta.KeyBindingAction.NONE) global.display.ungrab_accelerator(this._escape);
        this._escape = Meta.KeyBindingAction.NONE;
    }

    set(on) {
        if (on === !!this._timer) return;
        if (!on) { GLib.source_remove(this._timer); this._timer = 0; this._free(); return; }
        this._hold();
        const monitor = global.backend.get_core_idle_monitor();
        // What was before counts for nothing: it was how the person asked for this.
        let [seen, pointer, held] = [GLib.get_monotonic_time() + 250_000, global.get_pointer(), false];
        this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 40, () => {
            const last = GLib.get_monotonic_time() - monitor.get_idletime() * 1000, now = global.get_pointer();
            const isNew = last > seen + 20_000 && last > this._hands.lastOwn + 60_000 && last > this._hands.answered + 400_000;
            const isMoved = now[0] !== pointer[0] || now[1] !== pointer[1];
            const isHeld = !!(now[2] & Modifiers);
            if (isNew) {
                seen = last;
                const isOwn = this._face.boxes.some(([x, y, width, height]) => now[0] >= x && now[0] < x + width && now[1] >= y && now[1] < y + height);
                // Moving the mouse is no taking over, nor is Ctrl alone: a shortcut of Tasklark may begin with it.
                const isClick = !!(now[2] & Buttons);
                if (!isOwn && (isClick || !isMoved && !isHeld && !held)) this._tell('took');
            }
            [pointer, held] = [now, isHeld];
            return GLib.SOURCE_CONTINUE;
        });
    }
}
