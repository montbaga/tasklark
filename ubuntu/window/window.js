// The window with Tasklark's settings. It only draws the pages that the app sends, one line of JSON each, and says
// what was pressed or typed. What the pages say, and what a button does, is all in the app.
import GLib from 'gi://GLib';
import Gdk from 'gi://Gdk?version=4.0';
import Gio from 'gi://Gio';
import GioUnix from 'gi://GioUnix';
import Gtk from 'gi://Gtk?version=4.0';
import Pango from 'gi://Pango';
import Adw from 'gi://Adw?version=1';

const Style = `
@define-color accent_bg_color #0F6B5C; @define-color accent_fg_color #FFFFFF; @define-color accent_color #0F6B5C;
.tl-title { font-size: 20pt; font-weight: 800; }
.tl-card { padding: 14px; min-width: 150px; }
.tl-card.chosen { box-shadow: inset 0 0 0 2px @accent_bg_color; }
.tl-copy { padding: 10px 12px; }
.tl-copy label { font-family: monospace; font-size: 0.92em; }
row.tl-quiet .title { font-weight: normal; }
`;
const Dark = `@define-color accent_bg_color #1E8473; @define-color accent_color #69D2BB;
.tl-card.chosen { box-shadow: inset 0 0 0 2px #69D2BB; }`;
const Icons = { Welcome: 'emoji-nature-symbolic', General: 'preferences-system-symbolic', Actions: 'input-mouse-symbolic', AI: 'applications-science-symbolic', Voice: 'audio-input-microphone-symbolic', Models: 'drive-harddisk-symbolic', Agents: 'network-transmit-receive-symbolic', History: 'document-open-recent-symbolic' };

const out = new Gio.DataOutputStream({ base_stream: new GioUnix.OutputStream({ fd: 1, close_fd: false }) });
const send = what => { try { out.put_string(`${JSON.stringify(what)}\n`, null); } catch { app.quit(); } };
const did = (id, what, value = '') => { if (!drawing && id) send({ id, what, value: `${value}` }); };

let drawing = false, page = '', bars = new Map(), named = new Map(), window, side, content, scroll, title, split, grabs = null;

// Pieces ---------------------------------------------------------------------------------------

const label = (text, ...styles) => new Gtk.Label({ label: text ?? '', xalign: 0, wrap: true, wrap_mode: Pango.WrapMode.WORD_CHAR, natural_wrap_mode: Gtk.NaturalWrapMode.NONE, css_classes: styles });
const keep = (id, widget) => { if (id) { named.set(id, widget); widget._id = id; } return widget; };
const plain = text => GLib.markup_escape_text(text ?? '', -1);

function wraps(children) {
    if (Adw.WrapBox) {
        const box = new Adw.WrapBox({ child_spacing: 8, line_spacing: 8 });
        for (const child of children) box.append(child);
        return box;
    }
    const box = new Gtk.Box({ spacing: 8 });
    for (const child of children) box.append(child);
    return box;
}

function button(part) {
    const made = keep(part.id, new Gtk.Button({ label: part.text ?? '', valign: Gtk.Align.CENTER, sensitive: !part.off, css_classes: part.style === 'main' ? ['suggested-action'] : [] }));
    if (part.about) { made.tooltip_text = part.about; made.update_property([Gtk.AccessibleProperty.LABEL], [part.about]); }
    made.connect('clicked', () => {
        if (!part.sure) { did(part.id, 'press'); return; }
        const ask = new Adw.AlertDialog({ heading: part.text, body: part.sure, close_response: 'no', default_response: 'no' });
        ask.add_response('no', 'Cancel');
        ask.add_response('yes', part.text);
        ask.set_response_appearance('yes', Adw.ResponseAppearance.DESTRUCTIVE);
        ask.connect('response', (_, answer) => { if (answer === 'yes') did(part.id, 'press'); });
        ask.present(window);
    });
    return made;
}

const row = (part, type = Adw.ActionRow, more = {}) => {
    const made = new type({ title: plain(part.text), sensitive: !part.off, ...more });
    if (part.about && made.set_subtitle) made.set_subtitle(plain(part.about));
    if ('title_lines' in made) { made.title_lines = 0; made.subtitle_lines = 0; }
    return made;
};

function toggle(part) {
    const made = keep(part.id, row(part, Adw.SwitchRow, { active: !!part.on }));
    made.connect('notify::active', () => did(part.id, 'change', made.active ? 1 : 0));
    return made;
}

function choice(part, groups) {
    const mark = new Gtk.CheckButton({ active: !!part.on, valign: Gtk.Align.CENTER, sensitive: !part.off });
    if (groups.has(part.value)) mark.group = groups.get(part.value); else groups.set(part.value, mark);
    const made = row(part, Adw.ActionRow, { activatable_widget: mark });
    made.add_prefix(mark);
    keep(part.id, mark);
    mark.connect('toggled', () => { if (mark.active) did(part.id, 'change', 1); });
    return made;
}

function list(part) {
    const made = keep(part.id, row(part, Adw.ComboRow, { model: Gtk.StringList.new(part.items ?? []), selected: part.index ?? 0 }));
    if ((part.items?.length ?? 0) > 12) { made.enable_search = true; made.expression = Gtk.PropertyExpression.new(Gtk.StringObject, null, 'string'); }
    made.connect('notify::selected', () => did(part.id, 'change', made.selected));
    return made;
}

/** A shortcut: click, and press the keys that it should be. */
function keys(part) {
    const made = row(part), its = keep(part.id, new Gtk.Button({ label: part.value ?? '', valign: Gtk.Align.CENTER, tooltip_text: 'Click, then press the new keys' }));
    its.update_property([Gtk.AccessibleProperty.LABEL], [`${part.text}: ${part.value}. Press to change it`]);
    its.connect('clicked', () => {
        grabs?.(null);
        its.label = 'Press the keys…';
        // Its own shortcuts rest meanwhile. Those of Ubuntu do not: GNOME would ask whether that is allowed, and they are taken anyway.
        did(part.id, 'listen', '');
        grabs = said => { grabs = null; its.label = part.value; did(part.id, said ? 'change' : 'leave', said ?? ''); };
    });
    made.add_suffix(its);
    return made;
}

function onKey(_, value, code, state) {
    if (!grabs) return false;
    const name = Gdk.keyval_name(value) ?? '';
    if (/^(Control|Alt|Shift|Super|Meta|Hyper|ISO_Level)/.test(name)) return true;
    if (name === 'Escape' && !(state & (Gdk.ModifierType.CONTROL_MASK | Gdk.ModifierType.ALT_MASK))) { grabs(null); return true; }
    // The key as it is without Shift: "1", not "!".
    const [, under] = Gdk.Display.get_default().translate_key(code, 0, 0);
    const key = { Return: 'enter', KP_Enter: 'enter', Page_Up: 'pageup', Page_Down: 'pagedown', BackSpace: 'backspace', space: 'space', Print: 'printscreen' }[name] ?? (Gdk.keyval_name(under || value) ?? name).toLowerCase();
    const held = [[Gdk.ModifierType.CONTROL_MASK, 'ctrl'], [Gdk.ModifierType.ALT_MASK, 'alt'], [Gdk.ModifierType.SHIFT_MASK, 'shift'], [Gdk.ModifierType.SUPER_MASK, 'win']].filter(([mask]) => state & mask).map(([, word]) => word);
    grabs([...held, key].join('+'));
    return true;
}

function field(part) {
    const secret = part.style === 'secret', pick = part.style === 'pick';
    const entry = keep(part.id, secret ? new Gtk.PasswordEntry({ show_peek_icon: true, hexpand: true, placeholder_text: part.about ?? '' }) : new Gtk.Entry({ hexpand: true, placeholder_text: part.about ?? '' }));
    entry.text = part.value ?? '';
    if (part.text) entry.update_property([Gtk.AccessibleProperty.LABEL], [part.text]);
    entry.connect('changed', () => did(part.id, 'change', entry.text));
    entry.connect('activate', () => did(part.id, 'enter', entry.text));
    const focus = new Gtk.EventControllerFocus();
    let before = entry.text;
    focus.connect('enter', () => { before = entry.text; });
    focus.connect('leave', () => { if (entry.text !== before) did(part.id, 'leave', entry.text); });
    entry.add_controller(focus);
    entry._types = true;
    const line = new Gtk.Box({ spacing: 8 });
    line.append(entry);
    if (pick && part.items?.length) {
        const menu = new Gtk.ListBox({ selection_mode: Gtk.SelectionMode.NONE, css_classes: ['navigation-sidebar'] });
        for (const item of part.items) menu.append(new Gtk.ListBoxRow({ child: new Gtk.Label({ label: item, xalign: 0 }) }));
        const all = new Gtk.Popover({ child: new Gtk.ScrolledWindow({ child: menu, hscrollbar_policy: Gtk.PolicyType.NEVER, propagate_natural_height: true, max_content_height: 320, min_content_width: 260 }) });
        menu.connect('row-activated', (_, chosen) => { all.popdown(); entry.text = part.items[chosen.get_index()]; did(part.id, 'enter', entry.text); });
        line.append(new Gtk.MenuButton({ icon_name: 'pan-down-symbolic', popover: all, tooltip_text: 'All models' }));
    }
    else for (const text of part.items ?? []) {
        const go = new Gtk.Button({ label: text, css_classes: ['suggested-action'] });
        go.connect('clicked', () => did(part.id, 'enter', entry.text));
        line.append(go);
    }
    if (!part.text) return line;
    const box = new Gtk.Box({ orientation: Gtk.Orientation.VERTICAL, spacing: 5 });
    box.append(label(part.text, 'caption-heading'));
    box.append(line);
    return box;
}

function line(part) {
    const made = row(part);
    made.add_css_class('tl-quiet');
    if (part.style === 'goodabout') made.add_css_class('success');
    if (part.value) made.add_suffix(new Gtk.Label({ label: part.value, css_classes: part.style === 'badvalue' ? ['error'] : part.style === 'good' ? ['success'] : ['dim-label'], ellipsize: Pango.EllipsizeMode.END, max_width_chars: 34 }));
    for (const one of part.parts ?? []) made.add_suffix(button(one));
    return made;
}

function bar(part) {
    const box = new Gtk.Box({ orientation: Gtk.Orientation.VERTICAL, spacing: 6 }), its = new Gtk.ProgressBar({ hexpand: true });
    const [text, about] = [label(part.text), label(part.about, 'dim-label', 'caption')];
    for (const one of [text, its, about]) box.append(one);
    const entry = { its, text, about, pulse: 0 };
    bars.set(part.id, entry);
    move(entry, part);
    return box;
}

function move(entry, { share, text, about }) {
    if (text !== undefined && text !== null) entry.text.label = text;
    if (about !== undefined) entry.about.label = about ?? '';
    entry.text.visible = !!entry.text.label;
    entry.about.visible = !!entry.about.label;
    if (share === undefined || share === null) {
        entry.pulse ||= GLib.timeout_add(GLib.PRIORITY_DEFAULT, 90, () => { if (!entry.its.get_root()) { entry.pulse = 0; return GLib.SOURCE_REMOVE; } entry.its.pulse(); return GLib.SOURCE_CONTINUE; });
        return;
    }
    if (entry.pulse) GLib.source_remove(entry.pulse);
    entry.pulse = 0;
    entry.its.fraction = Math.min(1, Math.max(0, share));
}

function cards(part) {
    const box = new Gtk.FlowBox({ selection_mode: Gtk.SelectionMode.NONE, homogeneous: true, column_spacing: 10, row_spacing: 10, min_children_per_line: 2, max_children_per_line: 4 });
    for (const card of part.parts ?? []) {
        const inside = new Gtk.Box({ orientation: Gtk.Orientation.VERTICAL, spacing: 3, valign: Gtk.Align.CENTER });
        inside.append(label(card.text, 'heading'));
        if (card.about) inside.append(label(card.about, 'caption', card.style === 'good' ? 'success' : 'dim-label'));
        const made = keep(card.id, new Gtk.Button({ child: inside, css_classes: ['card', 'activatable', 'tl-card', ...card.on ? ['chosen'] : []] }));
        made.connect('clicked', () => did(card.id, 'press'));
        box.append(new Gtk.FlowBoxChild({ child: made, focusable: false }));
    }
    return box;
}

function copy(part) {
    const box = new Gtk.Box({ spacing: 8, css_classes: ['card', 'tl-copy'] }), text = label(part.text);
    text.set({ selectable: true, hexpand: true, valign: Gtk.Align.CENTER });
    const its = new Gtk.Button({ icon_name: 'edit-copy-symbolic', tooltip_text: 'Copy', valign: Gtk.Align.START, css_classes: ['flat'] });
    its.connect('clicked', () => { window.get_clipboard().set_content(Gdk.ContentProvider.new_for_value(part.text)); its.icon_name = 'object-select-symbolic'; });
    box.append(text);
    box.append(its);
    return box;
}

function search(part) {
    const made = keep(part.id, new Gtk.SearchEntry({ placeholder_text: part.text ?? '', text: part.value ?? '', search_delay: 200 }));
    made._types = true;
    made.connect('search-changed', () => did(part.id, 'change', made.text));
    return made;
}

const InRows = { toggle, choice, list, keys, line };
const Alone = {
    title: p => { const box = new Gtk.Box({ orientation: Gtk.Orientation.VERTICAL, spacing: 6, margin_bottom: 4 }); box.append(label(p.text, 'tl-title')); if (p.about) box.append(label(p.about, 'dim-label')); return box; },
    head: p => { const made = label(p.text, 'title-4'); made.margin_top = 12; return made; },
    sub: p => { const made = label(p.text, 'heading'); made.margin_top = 4; return made; },
    note: p => label(p.text, ...{ bad: ['error'], good: ['success'], strong: ['heading'] }[p.style] ?? ['dim-label']),
    row: p => wraps((p.parts ?? []).map(one => (one.kind === 'field' ? field : one.kind === 'note' ? Alone.note : button)(one))),
    button: p => wraps([button(p)]), field, bar, cards, copy, search,
};

// The page --------------------------------------------------------------------------------------

/** Where the person is: the part with the keyboard, and how far the page is scrolled. */
function where() {
    for (let at = window.get_focus(); at; at = at.get_parent())
        if (at._id) return { id: at._id, types: !!at._types, caret: at._types ? at.get_position() : -1, text: at._types ? at.text : null };
    return null;
}

function draw(said) {
    const same = said.page === page, had = where();
    // Somebody types there: the page waits, and comes with the next change.
    if (same && had?.types && !said.force) return;
    const top = same ? scroll.vadjustment.value : 0;
    drawing = true;
    page = said.page;
    fill(said.pages);
    title.title = said.pages.find(([id]) => id === page)?.[1] ?? 'Tasklark';
    named = new Map();
    bars = new Map();
    const box = new Gtk.Box({ orientation: Gtk.Orientation.VERTICAL, spacing: 12, margin_top: 18, margin_bottom: 36, margin_start: 18, margin_end: 18 });
    const groups = new Map();
    let rows = null;
    for (const part of said.parts ?? []) {
        if (InRows[part.kind]) {
            if (!rows) box.append(rows = new Gtk.ListBox({ selection_mode: Gtk.SelectionMode.NONE, css_classes: ['boxed-list'] }));
            rows.append(InRows[part.kind](part, groups));
            continue;
        }
        rows = null;
        if (Alone[part.kind]) box.append(Alone[part.kind](part)); else printerr(`Tasklark: no such part: ${part.kind}`);
    }
    content.child = box;
    const again = same && had && named.get(had.id);
    if (again) {
        again.grab_focus();
        if (had.types) { if (had.text === again.text) again.set_position(had.caret); else again.set_position(-1); }
    }
    drawing = false;
    const back = () => { scroll.vadjustment.value = top; return GLib.SOURCE_REMOVE; };
    back();
    GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, back);
}

function fill(pages) {
    if (!side.get_first_child())
        for (const [id, name] of pages) {
            const inside = new Gtk.Box({ spacing: 12 });
            inside.append(new Gtk.Image({ icon_name: Icons[id] ?? 'emblem-system-symbolic' }));
            inside.append(new Gtk.Label({ label: name, xalign: 0 }));
            const made = new Gtk.ListBoxRow({ child: inside });
            made._page = id;
            side.append(made);
        }
    for (let one = side.get_first_child(); one; one = one.get_next_sibling()) if (one._page === page) side.select_row(one);
}

function build() {
    const style = new Gtk.CssProvider(), dark = new Gtk.CssProvider(), manager = Adw.StyleManager.get_default();
    style.load_from_string(Style);
    Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), style, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION);
    Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), dark, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION + 1);
    const suit = () => dark.load_from_string(manager.dark ? Dark : '');
    manager.connect('notify::dark', suit);
    suit();

    side = new Gtk.ListBox({ css_classes: ['navigation-sidebar'] });
    side.connect('row-activated', (_, row) => { split.show_content = true; if (row._page !== page) send({ page: row._page }); });
    const left = new Adw.ToolbarView({ content: new Gtk.ScrolledWindow({ child: side, hscrollbar_policy: Gtk.PolicyType.NEVER }) });
    left.add_top_bar(new Adw.HeaderBar());
    content = new Adw.Clamp({ maximum_size: 680, tightening_threshold: 560 });
    scroll = new Gtk.ScrolledWindow({ child: content, hscrollbar_policy: Gtk.PolicyType.NEVER });
    const right = new Adw.ToolbarView({ content: scroll });
    right.add_top_bar(new Adw.HeaderBar());
    title = new Adw.NavigationPage({ title: 'Tasklark', child: right });
    split = new Adw.NavigationSplitView({ sidebar: new Adw.NavigationPage({ title: 'Tasklark', child: left }), content: title, min_sidebar_width: 190, max_sidebar_width: 230 });
    window = new Adw.ApplicationWindow({ application: app, title: 'Tasklark', default_width: 900, default_height: 660, width_request: 360, height_request: 320, content: split, icon_name: 'io.github.montbaga.Tasklark' });
    const narrow = new Adw.Breakpoint({ condition: Adw.BreakpointCondition.parse('max-width: 620sp') });
    narrow.add_setter(split, 'collapsed', true);
    window.add_breakpoint(narrow);
    const typed = new Gtk.EventControllerKey({ propagation_phase: Gtk.PropagationPhase.CAPTURE });
    typed.connect('key-pressed', onKey);
    window.add_controller(typed);
    const close = new Gtk.ShortcutController();
    close.add_shortcut(new Gtk.Shortcut({ trigger: Gtk.ShortcutTrigger.parse_string('<Control>w|Escape'), action: Gtk.CallbackAction.new(() => { window.close(); return true; }) }));
    window.add_controller(close);
    window.connect('close-request', () => { app.quit(); return false; });
    window.connect('notify::is-active', () => { if (!window.is_active) grabs?.(null); });
}

function listen() {
    const lines = new Gio.DataInputStream({ base_stream: new GioUnix.InputStream({ fd: 0, close_fd: false }) });
    const next = () => lines.read_line_async(GLib.PRIORITY_DEFAULT, null, (_, result) => {
        let line = null;
        try { [line] = lines.read_line_finish_utf8(result); } catch (e) { printerr(`Tasklark: ${e.message}`); }
        // The app is gone, and without it nothing here does anything.
        if (line === null) { app.quit(); return; }
        try {
            const said = JSON.parse(line);
            if (said.parts) draw(said);
            if (said.move && bars.has(said.move)) move(bars.get(said.move), said);
            if (said.show) window.present();
            if (said.hide) window.visible = false;
            if (said.quit) { app.quit(); return; }
        } catch (e) { printerr(`Tasklark: ${e.message}\n${e.stack}`); drawing = false; }
        next();
    });
    next();
}

GLib.set_prgname('io.github.montbaga.Tasklark');
GLib.set_application_name('Tasklark');
const app = new Adw.Application({ application_id: 'io.github.montbaga.Tasklark', flags: Gio.ApplicationFlags.NON_UNIQUE });
app.connect('activate', () => { if (window) return; build(); app.hold(); listen(); });
app.run([]);
