import Gio from 'gi://Gio';
import GLib from 'gi://GLib';

const Name = 'io.github.montbaga.Tasklark.Shell', Path = '/io/github/montbaga/Tasklark/Shell';
const arg = (type, out) => `<arg type="${type}" direction="${out ? 'out' : 'in'}"/>`;
const method = (name, takes, gives = '') => `<method name="${name}">${takes.map(t => arg(t)).join('')}${gives && arg(gives, true)}</method>`;
const Face = `<node><interface name="${Name}">${[
    method('Look', [], 's'), method('Activate', ['t'], 'b'), method('Open', ['s', 'as'], 'b'), method('Close', ['t'], 'b'), method('Place', ['t', 's', 'i', 'i', 'i', 'i'], 'b'),
    method('Keys', ['au']), method('Hold', ['u', 'b']), method('Write', ['au']), method('Say', ['s'], 'b'), method('Mouse', ['s', 'd', 'd']), method('Shot', ['t', 's'], 'b'),
    method('Copied', [], 's'), method('Copy', ['s']), method('Rings', ['s', 'u']), method('Aside', ['b']), method('Show', ['s']), method('Grab', ['as'], 'as'), method('Watch', ['b']), method('Level', ['d']), method('ScreenOff', [], 'b'),
].join('')}<signal name="Happened"><arg type="s"/><arg type="s"/></signal></interface></node>`;

/** The door through which the app reaches its hands. Nobody else gets in: these could press any key and see any window. */
export class Service {
    /** `does`: what each method does, by its name. `programs`: the files that the app may be. */
    constructor(does, programs) {
        this._does = does;
        this._programs = programs;
        this._known = new Map();
        this._app = null;
        const info = Gio.DBusNodeInfo.new_for_xml(Face).interfaces[0];
        this._id = Gio.DBus.session.register_object(Path, info, (_, sender, _path, _face, name, values, call) => this._answer(sender, name, values, call).catch(e => logError(e, 'Tasklark')), null, null);
        this._name = Gio.bus_own_name_on_connection(Gio.DBus.session, Name, Gio.BusNameOwnerFlags.NONE, null, null);
        this._left = Gio.DBus.session.signal_subscribe('org.freedesktop.DBus', 'org.freedesktop.DBus', 'NameOwnerChanged', '/org/freedesktop/DBus', null, Gio.DBusSignalFlags.NONE,
            (..._all) => { const [who, , now] = _all[5].deepUnpack(); if (now === '' && this._known.delete(who) && who === this._app) { this._app = null; this.onGone?.(); } });
    }

    destroy() {
        Gio.DBus.session.signal_unsubscribe(this._left);
        Gio.DBus.session.unregister_object(this._id);
        Gio.bus_unown_name(this._name);
    }

    async _isOurs(sender) {
        if (!this._known.has(sender)) {
            const pid = await new Promise((done, failed) => Gio.DBus.session.call('org.freedesktop.DBus', '/org/freedesktop/DBus', 'org.freedesktop.DBus', 'GetConnectionUnixProcessID',
                new GLib.Variant('(s)', [sender]), null, Gio.DBusCallFlags.NONE, 1000, null, (bus, result) => { try { done(bus.call_finish(result).deepUnpack()[0]); } catch (e) { failed(e); } }));
            let program = '';
            try { program = GLib.file_read_link(`/proc/${pid}/exe`).replace(/ \(deleted\)$/, ''); } catch { }
            if (!this._programs.includes(program)) return false;
            this._known.set(sender, pid);
        }
        return true;
    }

    async _answer(sender, name, values, call) {
        try {
            if (!await this._isOurs(sender)) { call.return_dbus_error('org.freedesktop.DBus.Error.AccessDenied', 'This is only for Tasklark.'); return; }
            // A second start of the app only looks around; the one that shows itself is the one that runs.
            if (['Show', 'Grab', 'Watch'].includes(name)) this._app = sender;
            const result = await this._does[name](...values.deepUnpack());
            call.return_value(result === undefined ? null : new GLib.Variant(typeof result === 'boolean' ? '(b)' : Array.isArray(result) ? '(as)' : '(s)', [result]));
        } catch (e) {
            logError(e, `Tasklark ${name}`);
            call.return_dbus_error('org.freedesktop.DBus.Error.Failed', `${e.message ?? e}`);
        }
    }

    /** Only to the app, not to everybody who listens. */
    tell(what, value = '') {
        for (const who of this._known.keys()) Gio.DBus.session.emit_signal(who, Path, Name, 'Happened', new GLib.Variant('(ss)', [what, `${value}`]));
    }
}
