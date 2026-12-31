import GLib from 'gi://GLib';
import { Extension } from 'resource:///org/gnome/shell/extensions/extension.js';
import { Face } from './face.js';
import { Hands } from './hands.js';
import { Service } from './service.js';
import { Shortcuts, Watch } from './watch.js';

/** The part of Tasklark in the desktop: its eyes for windows, its hands, and its face. What to do is decided in the app. */
export default class Tasklark extends Extension {
    enable() {
        const tell = (what, value) => this._service?.tell(what, value);
        const hands = this._hands = new Hands(() => this._face?.boxes ?? [], this.metadata['version-name'] ?? '');
        const face = this._face = new Face(this.dir, tell, () => hands.isPersonNow());
        const keys = this._keys = new Shortcuts(tell);
        const watch = this._watch = new Watch(hands, face, tell);
        const service = this._service = new Service({
            Look: () => hands.look(), Activate: id => hands.activate(id), Close: id => hands.close(id), Open: (app, uris) => hands.open(app, uris), Place: (...all) => hands.place(...all),
            Keys: codes => hands.keys(codes), Hold: (code, down) => hands.hold(code, down), Write: codes => hands.write(codes), Say: text => hands.say(text), Mouse: (...all) => hands.mouse(...all), Shot: (id, path) => hands.shot(id, path),
            Copied: () => hands.copied(), Copy: text => hands.copy(text), ScreenOff: () => hands.screenOff(),
            Rings: (json, ms) => face.rings(json, ms), Aside: on => face.aside(on), Show: json => face.show(json), Level: level => face.level(level),
            Grab: names => keys.grab(names), Watch: on => watch.set(on),
        }, this._programs());
        // Without the app there is nothing to show, and nothing to listen for.
        service.onGone = () => { face.show(''); face.rings('[]', 0); face.aside(false); keys.grab([]); watch.set(false); };
    }

    disable() {
        this._service.destroy();
        this._watch.destroy();
        this._keys.destroy();
        this._face.destroy();
        this._hands.destroy();
        this._service = this._watch = this._keys = this._face = this._hands = null;
    }

    /** Whoever may use the hands: the installed app. Beside a copy of one's own there can be a list with others. */
    _programs() {
        try { return new TextDecoder().decode(GLib.file_get_contents(this.dir.get_child('programs').get_path())[1]).split('\n').filter(Boolean); } catch { return ['/usr/lib/tasklark/tasklark']; }
    }
}
