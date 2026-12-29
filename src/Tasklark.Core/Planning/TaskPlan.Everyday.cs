using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>Pages, chats and mails: what people ask for all day, and what words and the window settle without a model.</summary>
public sealed partial class TaskPlan
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // The whole of it is one button ----------------------------------------------------------------

    private static readonly HashSet<string> Joints = ["and", "then", "to", "the", "it"];

    /// <summary>"Save and close", "accept and continue": a button that is called just that, and no two commands.</summary>
    private Move? AsOne(ScreenState screen)
    {
        if (_jobs.Count < 2 || _jobs.Any(j => j.IsOver || j.Steps.Count > 0) || Bare(Text.Words(_goal)) is not { Count: > 1 and < 5 } said) return null;
        var hits = screen.Controls.Where(c => c is { Enabled: true, Role: "button" or "split button" or "link" or "menu item" } && (c.InPage || !_isBrowser) && Text.Words(c.Label) is { Count: < 7 } label && Bare(label).SequenceEqual(said)).ToList();
        if (hits.Count == 0 || hits.Any(h => h.Label != hits[0].Label)) return null;
        foreach (var job in _jobs) job.IsOver = true;
        _now = _jobs[0];
        return Do(new Step.Click(hits.OrderBy(h => h.Bounds.Y).First())) with { Clause = _goal };

        static List<string> Bare(List<string> words) => [.. words.Where(w => !Joints.Contains(w))];
    }

    // Pages and lines ------------------------------------------------------------------------------

    private static KeyCombo Key(string name, bool ctrl = false, bool shift = false) => new(ctrl, false, shift, false, name);

    /// <summary>"Page 5", "next page": the links of a page that has some, else the keys of the app.</summary>
    private Move? ToPage(Job job, Command.ToPage page, ScreenState screen)
    {
        if (job.Steps.Count > 0) return page.Number > 1 && job.Steps[0] is Step.Press ? Numbered(job, page.Number.Value, isPage: true) : null;
        // "Go back one page" is about where one was before.
        if (!(_isBrowser && Regex.IsMatch(job.Clause, @"\bback\b", Plain)))
        {
            string[] names = page switch
            {
                { Number: > 0 and var n } => [$"page {n}", $"go to page {n}", .. _isBrowser ? new[] { $"{n}" } : []], { Number: not null } => ["last page", .. _isBrowser ? new[] { "last" } : []],
                { By: 1 } => ["next page", "go to next page", .. _isBrowser && !IsVideoPage(screen) ? new[] { "next" } : []], { By: -1 } => ["previous page", "go to previous page", .. _isBrowser && !IsVideoPage(screen) ? new[] { "previous", "prev" } : []], _ => [],
            };
            foreach (var name in names)
                if (screen.Controls.FirstOrDefault(c => c is { Enabled: true, IsField: false } && (c.InPage || !_isBrowser) && Text.Normalized(c.Label) == name) is { } link) return Click(link, job);
        }
        if (page.Number == 1) return _isBrowser ? Do(new Step.Scroll(Direction.Up, 20)) : Do(new Step.Press(Key("home", ctrl: true)));
        if (page.Number == -1) return _isBrowser ? Do(new Step.Scroll(Direction.Down, 20)) : Do(new Step.Press(Key("end", ctrl: true)));
        if (page.Number is { } nth) return _keymap.Find(screen.Window.Exe, "go_to_page") is { } keys ? Do(new Step.Press(keys)) : new Move.Stuck($"I see no page {nth} here.");
        if (_keymap.Find(screen.Window.Exe, page.By < 0 ? "back" : "forward") is { } turns && _isBrowser) return Do(new Step.Press(turns) { Times = Math.Abs(page.By) });
        return Do(new Step.Press(Key(page.By < 0 ? "pageup" : "pagedown")) { Times = Math.Min(50, Math.Abs(page.By)) });
    }

    private Move? ToLine(Job job, int line, ScreenState screen) =>
        job.Steps.Count > 0 ? Numbered(job, line, isPage: false) : _keymap.Find(screen.Window.Exe, "go_to_line") is { } keys ? Do(new Step.Press(keys)) : new Move.Stuck($"{screen.Window.AppName} has no \u201Cgo to line\u201D that I know of.");

    /// <summary>Into the small window that asks where to go. The one for pages stays until it is sent away.</summary>
    private static Move? Numbered(Job job, int number, bool isPage) => job.Steps.Count switch
    {
        1 => Do(new Step.Type($"{number}")), 2 => Do(new Step.Press(Enter)), 3 when isPage => Do(new Step.Press(Key("escape"))), _ => null,
    };

    /// <summary>"Paste it into the search bar": the field first.</summary>
    private Move? PastesInto(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0 || Everyday.FieldToPaste(Phrasing.WithoutEnding(job.Clause)) is not { } name) return null;
        if ((FieldEntry.FieldCalled(name, screen.Controls) ?? (Regex.IsMatch(name, @"\bsearch\b", Plain) ? SearchField(screen) : null)) is not { } field) return null;
        _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Of(new Command.Shortcut("paste"), "paste"));
        job.IsOver = true;
        return Do(new Step.Click(field));
    }

    /// <summary>YouTube has keys for a quarter more or less. To a speed of its own: to the slowest first, and up from there.</summary>
    private Move? AtSpeed(Job job, Command.Media speed, ScreenState screen)
    {
        if (!IsVideoPage(screen) || screen.Focused is { IsField: true }) return new Move.Stuck("I can change the speed only of a video on YouTube.");
        Move.Do Turned(bool isFaster, int times) => Do(new Step.Press(new KeyCombo(false, false, true, false, isFaster ? ">" : "<")) { Times = times });
        if (speed.Act == MediaAct.Faster) return job.Steps.Count > 0 ? null : Turned(speed.Amount > 0, 1);
        var quarters = (int)Math.Round((speed.Amount - 0.25) / 0.25);
        return job.Steps.Count switch { 0 => Turned(false, 8), 1 when quarters > 0 => Turned(true, quarters), _ => null };
    }

    /// <summary>One of the things in "the channel list" or "on the left", for the wheel to turn over.</summary>
    private Element? AtSide(string side, ScreenState screen)
    {
        var window = screen.Window.Bounds;
        var isRight = Regex.IsMatch(side, @"\b(?:right|members?|users?)\b", Plain);
        var there = screen.Controls.Where(c => c is { Enabled: true, IsField: false } && (c.InPage || !_isBrowser) && !c.Bounds.IsEmpty && c.Bounds.Width < window.Width * 0.45 && window.Contains(c.Bounds.CenterX, c.Bounds.CenterY)
            && (isRight ? c.Bounds.CenterX > window.X + window.Width * 0.65 : c.Bounds.CenterX < window.X + window.Width * 0.35)).ToList();
        if (side.Contains("channel", StringComparison.Ordinal) && there.Where(InSight.IsChannel).ToList() is { Count: > 0 } channels) there = channels;
        else if (side.Contains("server", StringComparison.Ordinal) && there.Where(c => c.Role == "tree item").ToList() is { Count: > 0 } servers) there = servers;
        // The column with the most in it is the list.
        else there = there.Where(c => c.Role is "list item" or "tree item" or "link" or "data item" or "tab" or "button").GroupBy(c => c.Bounds.X / 60).OrderByDescending(g => g.Count()).FirstOrDefault()?.ToList() ?? [];
        return there.OrderBy(c => c.Bounds.Y).ElementAtOrDefault(there.Count / 2);
    }

    /// <summary>"Open Downloads and Documents in two tabs": the first in the window that is there, or in a new one, and each other in a tab of its own.</summary>
    private IEnumerable<Command> InTabs(Command.FolderTabs folders)
    {
        var isThere = _desktop.FrontWindow() is { } front && IsApp(front, "explorer") && front.AppName != "Desktop";
        foreach (var (n, folder) in folders.Folders.Index())
        {
            if (n == 0 && !isThere) { yield return new Command.Open([folder]); continue; }
            yield return new Command.FolderTabs([folder]);
        }
    }

    // Chats --------------------------------------------------------------------------------------------

    private static readonly Regex SendsIt = new("^(?:send|post|submit)(?: (?:it|this|that|them|now|off|away|(?:the|my|this) (?:message|text|comment|reply)))*$", Plain);
    private static readonly Regex IntoRoom = new(@"^(?<act>send|post|say|write|type|put) (?!(?:an?|it|this|that|them|the|my|some|something)\b)(?<what>.+) (?<way>in|into|to|on) (?:the |my |our )?(?<room>[^,]+?)(?: (?:text )?(?:channel|chat|group))?$", Plain);
    private static readonly Regex StartsChat = new("^(?<verb>(?:send|write|draft|type)|(?:start|open|create|make|begin|compose|new)) ?(?:me )?(?:(?:an?|another|one more|the) )?(?:(?:new|blank|empty|direct|private) )*(?:message|chat|dm|conversation|text(?: message)?)$", Plain);
    private static readonly Regex AboutFriends = new("^(?:open|show|go to|see|view|bring up)(?: me)?(?: to)? (?:(?:the|my|a|list of|(?<kind>all|online|pending|blocked)) )*friends?(?: list)?$", Plain);
    /// <summary>"Mute" by itself is one's own microphone.</summary>
    private static readonly Regex MutesRoom = new("^(?:un)?mute (?:the |this |that |my )?(?:.+ )?(?<what>channel|server|chat|group|conversation|thread)$", Plain);

    private bool HasChat(ScreenState screen) => IsChatApp(screen.Window) || _isBrowser && Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "messages" && IsInFront(t, screen));

    /// <summary>The keys for searching were pressed, and the keyboard is still in the field for messages: what is typed there would be sent.</summary>
    private async Task<bool> IsStillInChatAsync(ScreenState screen, CancellationToken ct)
    {
        for (var i = 0; HasChat(screen) && screen.Focused is { IsField: true } field && !Safety.IsSearch(field); i++)
        {
            if (i == 6) return true;
            await Task.Delay(200, ct);
            if (_desktop.FrontWindow() is { } window) screen = _desktop.Read(window);
        }
        return false;
    }

    /// <summary>What is said to a chat app. `job.IsOver` without a move leaves the rest to the jobs that come after it.</summary>
    private Move? InChat(Job job, ScreenState screen)
    {
        if (job.Steps.Count > job.Aside || !HasChat(screen)) return null;
        var said = Phrasing.WithoutEnding(job.Clause);
        var usable = screen.Controls.Where(c => c.Enabled && (c.InPage || !_isBrowser)).ToList();
        if (SendsIt.IsMatch(said))
        {
            if (usable.Where(c => c.Role is "button" or "split button" && Text.Normalized(c.Label) is "send" or "send message" or "send now" or "send a message").ToList() is [var sends, ..]) return Last(Click(sends, job));
            // Many send with Enter alone.
            return screen.Focused is { IsField: true, Role: not "combo box" } || _jobs.TakeWhile(j => j != job).LastOrDefault()?.Steps.LastOrDefault() is Step.Type ? Last(Do(new Step.Press(Enter))) : null;
        }
        if (AboutFriends.Match(said) is { Success: true } friends && IsChatApp(screen.Window))
        {
            // The page of friends has them by kinds, and its own entry beside the chats.
            var kind = friends.Groups["kind"].Success ? friends.Groups["kind"].Value.ToLowerInvariant() : "";
            if (kind.Length > 0 && usable.Where(c => c.Role == "tab" && Text.Normalized(c.Label) == kind).ToList() is [var tab]) return tab.Selected ? Last(null) : Last(Click(tab, job));
            if (usable.FirstOrDefault(c => c.Role is not "text" && Text.Normalized(c.Label) == "friends") is { } list) return kind.Length > 0 && !job.HasOpenedAbout ? Aside(list) : Last(Click(list, job));
            return !job.HasOpenedAbout && ChatsEntry(usable) is { } entry ? Aside(entry) : new Move.Stuck($"I see no list of friends in {screen.Window.AppName}.");
        }
        if (MutesRoom.Match(said) is { Success: true } mutes && !usable.Any(c => Text.Words(c.Label) is var label && label.Contains("mute") && label.Contains(mutes.Groups["what"].Value.ToLowerInvariant()))) return new Move.Stuck($"I see no \u201C{Text.OneLine(said, 60)}\u201D in {screen.Window.AppName}.");
        if (StartsChat.Match(said) is { Success: true } starts)
        {
            // Where a chat is open, "write a message" is for its field. The words come next.
            if (Regex.IsMatch(starts.Groups["verb"].Value, "^(?:send|write|draft|type)$", Plain) && !Regex.IsMatch(said, @"\bnew\b", Plain) && MainField(screen, job) is { } field) { _note = "Say \u201Ctype\u201D and your message."; return Last(Do(new Step.Click(field))); }
            if (usable.Where(c => c.Role is "button" or "link" or "menu item" or "split button" && NewChats.Contains(Text.Normalized(c.Label))).MinBy(c => (c.Bounds.Y, c.Bounds.X)) is { } button) return Last(Click(button, job));
            return _keymap.Find(screen.Window.Exe, "new_message") is { } keys ? Last(Do(new Step.Press(keys))) : null;
        }
        if (job.Command is null or Command.Type && IntoRoom.Match(Phrasing.WithoutAsking(job.Clause)) is { Success: true } into)
        {
            var (room, act) = (into.Groups["room"].Value, into.Groups["act"].Value.ToLowerInvariant());
            var place = InSight.Room(usable, room) ?? InSight.ChannelIn(usable, $"open the {room} channel");
            // "Send hello to Maria", with one Maria in sight and nobody else who may be meant.
            if (place is null && act is "send" && into.Groups["way"].Value.Equals("to", StringComparison.OrdinalIgnoreCase) && InSight.People(usable.Where(c => c.Role is not ("edit" or "document" or "text" or "menu item")), room) is [var one] && InSight.IsChat(one)) place = one;
            if (place is null) return null;
            var at = _jobs.IndexOf(job);
            if (act is "send" or "post" or "say") _jobs.Insert(at + 1, Job.Of(new Command.Press(Enter), "press enter"));
            _jobs.Insert(at + 1, Job.Of(new Command.Type(Text.Unquoted(into.Groups["what"].Value)), "type it"));
            return Last(Click(place, job));
        }
        return null;

        Move? Last(Move? move) { job.IsOver = true; return move; }
        Move Aside(Element way) { (job.HasOpenedAbout, _) = (true, job.Aside++); return Do(new Step.Click(way)); }
    }

    private static readonly HashSet<string> NewChats = ["new message", "new chat", "start new chat", "compose", "create dm", "new conversation", "write a message", "start a new chat", "new direct message"];

    // Mails ------------------------------------------------------------------------------------------------

    private const string GmailHome = "https://mail.google.com";
    private bool IsAtGmail(ScreenState screen) => _isBrowser && (AddressOf(screen) is { } at ? at.Host == "mail.google.com" : Text.HasPhrase(screen.Window.Title, "gmail"));
    /// <summary>For somebody who reads mails there, "my inbox" is no app of this PC.</summary>
    private bool UsesGmail => _recall.WasAt(GmailHome) || _desktop.Windows().Any(w => _keymap.IsBrowser(w.Exe) && Text.HasPhrase(w.Title, "gmail"));

    private static readonly Regex Unread = new("^(?:show|open|find|list|filter|see|read|check|get)(?: me)?(?: only)? (?:(?:the|my|all|only|all my|all the) )*unread(?: (?:ones|only|(?:e-?)?mails?|messages?))?$", Plain);
    private static readonly Regex ClosesDraft = new("^(?:close|shut|exit)(?: (?:the|this|my|that))? (?:draft|(?:new |open )*(?:e-?mail|mail|message)|compose(?: window)?)$", Plain);
    /// <summary>Nothing of a mail but that it is one: where they are is all that was asked for.</summary>
    private static readonly HashSet<string> MailWords = ["mail", "mails", "email", "emails", "e", "inbox", "account", "app", "check", "new", "latest", "calendar", "agenda", "schedule", "today", "today's", "messages"];

    /// <summary>What a mail page is asked for, before any button is looked for.</summary>
    private Move? InMail(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0) return null;
        // "Open my mail" names an app of this PC only for those who read them there.
        if (job.Command is Command.Open { Names: [var opened] } && Text.Words(opened) is { Count: > 0 } called && called.Any(w => w is "mail" or "mails" or "email" or "emails" or "inbox") && called.All(w => Lexicon.IsSmall(w) || MailWords.Contains(w)) && UsesGmail)
        {
            job.IsOver = true;
            return IsAtGmail(screen) && screen.Controls.FirstOrDefault(c => c is { InPage: true, Enabled: true, Role: "link" } && Text.Words(c.Label) is ["inbox", ..]) is { } inbox ? Click(inbox, job) : ToGoogle(isMail: true, screen);
        }
        if (!_isBrowser) return null;
        var said = Phrasing.WithoutEnding(job.Clause);
        if (Unread.IsMatch(said) && IsAtGmail(screen))
        {
            job.IsOver = true;
            // Of several accounts the one in front has its number in the address.
            var own = AddressOf(screen) is { } at && Regex.Match(at.AbsolutePath, "^/mail/u/\\d+/") is { Success: true } path ? GmailHome + path.Value : $"{GmailHome}/mail/";
            return Page(own + "#search/is%3Aunread", null, screen, true);
        }
        // "Save and close": the second half is about the same draft, and never about the browser.
        var isAfterSave = _jobs.TakeWhile(j => j != job).LastOrDefault()?.Command is Command.Shortcut { Name: "save" };
        var closes = job.Command is Command.CloseWindow { AppName: null } window && (window.IsThis || isAfterSave) || ClosesDraft.IsMatch(said);
        if (!closes && job.Command is not Command.Shortcut { Name: "save" } || !IsAtGmail(screen)) return null;
        if (screen.Controls.FirstOrDefault(c => c is { InPage: true, Enabled: true } && Text.Normalized(c.Label) is "save close" or "save and close") is { } button) { job.IsOver = true; return Click(button, job); }
        if (!closes) { job.IsOver = true; _note = "Gmail keeps the draft by itself."; return null; }
        // The browser with all its tabs is not what "close the draft" means.
        return job.Command is null || isAfterSave ? Plainly("I see no draft that is open.") : null;
    }

    /// <summary>The app or the page that a clause needs and that is not in front: "check my mail", "add a meeting to my calendar".</summary>
    private Move? ToItsPlace(Job job, ScreenState screen)
    {
        if (Implied(job, screen) is not { } app) return null;
        var topics = Lexicon.All.SelectMany(l => l.Topics).Where(t => t.Words.Matches(job.Clause)).Select(t => t.Name).ToList();
        if (!UsesGmail || !topics.Any(t => t is "mail" or "calendar") || Text.Words(job.Clause).Any(w => w is "outlook" or "thunderbird")) return Do(new Step.OpenApp(app));
        var isMail = topics.Contains("mail");
        if (Text.Words(job.Clause).All(w => Lexicon.IsSmall(w) || Lexicon.IsReaching(w) || MailWords.Contains(w))) job.IsOver = true;
        if (job.Kind == JobKind.Search && isMail) { job.IsOver = true; return Page(Urls.SearchAt(GmailHome, job.Words!)!, null, screen); }
        if (isMail && Unread.IsMatch(Phrasing.WithoutEnding(job.Clause))) { job.IsOver = true; return Page($"{GmailHome}/mail/#search/is%3Aunread", null, screen); }
        // An empty mail at once: its fields take the name and the words.
        if (job.Kind == JobKind.Write && isMail && job.Maker == "new") { job.HasMade = true; return Page(new NewMail("gmail", null, true).AtGmail, null, screen); }
        return ToGoogle(isMail, screen);
    }

    /// <summary>The tab that has it already, or a new one.</summary>
    private Move? ToGoogle(bool isMail, ScreenState screen)
    {
        if (TabCalled(isMail ? "gmail" : "google calendar", screen) is { } known)
        {
            if (known.Window.Handle == screen.Window.Handle) return Do(new Step.Click(known.Tab));
            if (known.Tab.Selected) return ToWindow(known.Window);
        }
        return Page(isMail ? GmailHome : "https://calendar.google.com", null, screen);
    }
}
