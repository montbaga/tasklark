using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Tasklark.App;
using Tasklark.Body;
using Tasklark.Models;

namespace Tasklark.Tests;

/// <summary>What is not in the Windows app. None of these needs a desktop.</summary>
public sealed class UbuntuTests : IDisposable
{
    // Below the home folder, because everything outside of it is Ubuntu's own and stays as it is.
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "tasklark-tests", Guid.NewGuid().ToString("n"));
    private readonly string _own = Pages.Own;
    private readonly Func<IEnumerable<string>> _shared = Pages.Shared;

    public UbuntuTests() { Directory.CreateDirectory(_folder); Files.Shows = false; }
    public void Dispose()
    {
        (Pages.Own, Pages.Shared) = (_own, _shared);
        Directory.Delete(_folder, true);
    }

    private string Write(string name, string text)
    {
        var at = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.WriteAllText(at, text);
        return at;
    }

    // Shortcuts ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("ctrl+alt+space", "<Control><Alt>space")]
    [InlineData("ctrl+shift+space", "<Control><Shift>space")]
    [InlineData("ctrl+alt+x", "<Control><Alt>x")]
    [InlineData("alt+f6", "<Alt>F6")]
    [InlineData("ctrl+pagedown", "<Control>Page_Down")]
    [InlineData("win+printscreen", "<Super>Print")]
    public void ShortcutsAreWrittenAsGnomeWantsThem(string keys, string wanted) => Assert.Equal(wanted, HotKeys.Accelerator(KeyCombo.Parse(keys)!));

    [Theory]
    [InlineData("gnome-text-editor", "next_tab", "ctrl+pagedown")]
    [InlineData("notepad", "zoom_in", "ctrl+plus")]
    [InlineData("writer", "save_as", "ctrl+shift+s")]
    [InlineData("evince", "slideshow", "f5")]
    // What Ubuntu has no word of its own for is as it was.
    [InlineData("chrome", "new_tab", "ctrl+t")]
    [InlineData("chrome", "next_tab", "ctrl+tab")]
    public void EachAppHasItsOwnShortcuts(string app, string command, string keys)
    {
        if (app == "gnome-text-editor") app = "notepad";
        Assert.Equal(KeyCombo.Parse(keys), Keymap.Default.Find(app, command));
    }

    // Sound --------------------------------------------------------------------------------------

    /// <summary>With 22050 samples a second a twentieth of it was an odd number of bytes, and nothing was heard.</summary>
    [Theory]
    [InlineData(22050u, 1)]
    [InlineData(22050u, 2)]
    [InlineData(24000u, 1)]
    [InlineData(44100u, 2)]
    [InlineData(11025u, 1)]
    public void SoundGoesOutInWholeSamples(uint rate, byte channels)
    {
        var piece = System.Media.SoundPlayer.Piece(rate, channels);
        Assert.Equal(0, piece % (2 * channels));
        Assert.InRange(piece, (int)(rate * channels * 2 / 21), (int)(rate * channels * 2 / 20));
    }

    /// <summary>The processor part of the package for graphics chips needs AVX-512, and ended the app on most PCs.</summary>
    [Fact]
    public void WhisperRunsOnEveryProcessor()
    {
        var all = Path.Combine(AppContext.BaseDirectory, "runtimes");
        byte[] Print(string folder) => SHA256.HashData(File.ReadAllBytes(Path.Combine(all, folder, "linux-x64", "libggml-cpu-whisper.so")));
        Assert.Equal(Print(""), Print("vulkan"));
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(Path.Combine(all, "linux-x64", "libggml-base-whisper.so"))), SHA256.HashData(File.ReadAllBytes(Path.Combine(all, "vulkan", "linux-x64", "libggml-base-whisper.so"))));
    }

    // Starters for Chrome ------------------------------------------------------------------------

    [Theory]
    [InlineData("Exec=/usr/bin/google-chrome-stable %U", "Exec=/usr/bin/google-chrome-stable --force-renderer-accessibility %U")]
    [InlineData("Exec=/usr/bin/google-chrome-stable --incognito", "Exec=/usr/bin/google-chrome-stable --incognito --force-renderer-accessibility")]
    [InlineData("Exec=/usr/bin/flatpak run --file-forwarding com.google.Chrome @@u %U @@", "Exec=/usr/bin/flatpak run --file-forwarding com.google.Chrome --force-renderer-accessibility @@u %U @@")]
    [InlineData("Exec=slack --force-renderer-accessibility %U", "Exec=slack --force-renderer-accessibility %U")]
    [InlineData("Name=Exec=1", "Name=Exec=1")]
    public void AStarterGetsTheWordForItsPages(string line, string wanted) => Assert.Contains("\n" + wanted + "\n", Pages.With(["[Desktop Entry]", line, "Type=Application"]));

    [Fact]
    public void StartersComeAndGoAndThoseOfThePersonStay()
    {
        var shared = Path.Combine(_folder, "shared");
        Pages.Own = Path.Combine(_folder, "own");
        Pages.Shared = () => [shared];
        Write("shared/google-chrome.desktop", "[Desktop Entry]\nName=Google Chrome\nExec=google-chrome %U\n");
        Write("shared/slack.desktop", "[Desktop Entry]\nName=Slack\nExec=slack %U\n");
        var mine = Write("own/slack.desktop", "[Desktop Entry]\nName=My Slack\nExec=slack --quiet %U\n");

        Pages.Apply(true);
        var chrome = Path.Combine(Pages.Own, "google-chrome.desktop");
        Assert.Contains("--force-renderer-accessibility", File.ReadAllText(chrome));
        Assert.DoesNotContain("--force", File.ReadAllText(mine));

        Write("shared/google-chrome.desktop", "[Desktop Entry]\nName=Chrome\nExec=google-chrome --new %U\n");
        Pages.Apply(true);
        Assert.Contains("--new --force-renderer-accessibility", File.ReadAllText(chrome));

        Pages.Apply(false);
        Assert.False(File.Exists(chrome));
        Assert.Contains("My Slack", File.ReadAllText(mine));
    }

    // Keys of AIs --------------------------------------------------------------------------------

    [Fact]
    public void KeysInAFileAreForThisPersonOnly()
    {
        var file = Path.Combine(_folder, "a", "keys.json");
        var keys = new FileKeys(file);
        Assert.Null(keys.Get("one"));
        keys.Set("one", "sk-1");
        keys.Set("two", "sk-2");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Equal("sk-1", new FileKeys(file).Get("one"));
        keys.Set("one", null);
        Assert.Null(keys.Get("one"));
        keys.Set("two", "");
        Assert.False(File.Exists(file));
    }

    // Safety -------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ptyxis", true)]
    [InlineData("gnome-terminal-server", true)]
    [InlineData("windowsterminal", true)]
    [InlineData("gnome-calculator", false)]
    public void TerminalsAreKnown(string app, bool isOne) => Assert.Equal(isOne, Safety.IsTerminal(new WindowInfo(1, 1, "Window", app, "App")));

    [Theory]
    [InlineData("gcr-prompter")]
    [InlineData("pkexec")]
    public void QuestionsForAPasswordAreKnown(string app) => Assert.True(Safety.IsSystemPrompt(app));

    [Theory]
    [InlineData("sudo rm -rf /", true)]
    [InlineData("shred notes.txt", true)]
    [InlineData("echo x > /dev/sda", true)]
    [InlineData("buy milk > bread", false)]
    [InlineData("ls -la", false)]
    public void TextThatDestroysIsNotTyped(string text, bool isBad) => Assert.Equal(isBad, Safety.IsForbiddenText(text));

    [Theory]
    [InlineData("setup.sh", true)]
    [InlineData("tasklark_0.1.0_amd64.deb", true)]
    [InlineData("Krita.AppImage", true)]
    [InlineData("notes.txt", false)]
    [InlineData("holiday.jpg", false)]
    public void ProgramsAreKnown(string file, bool isOne) => Assert.Equal(isOne, Safety.IsProgram("/home/sam/Downloads/" + file));

    // Files --------------------------------------------------------------------------------------

    [Fact]
    public void AFileThatWasMovedComesBack()
    {
        var at = Write("list.txt", "milk");
        Directory.CreateDirectory(Path.Combine(_folder, "trips"));
        var to = Path.Combine(_folder, "trips", "list.txt");
        Assert.True(Files.Do(new Step.MoveFile(at, to, false), null).Ok);
        Assert.True(File.Exists(to) && !File.Exists(at));
        Assert.True(Files.TakeBack()!.Ok);
        Assert.Equal("milk", File.ReadAllText(at));
        Assert.False(File.Exists(to));
        // Once only.
        Assert.Null(Files.TakeBack());
    }

    [Fact]
    public void NothingIsWrittenOver()
    {
        var (one, two) = (Write("one.txt", "1"), Write("two.txt", "2"));
        Assert.False(Files.Do(new Step.MoveFile(one, two, false), null).Ok);
        Assert.False(Files.Do(new Step.MoveFile(one, two, true), null).Ok);
        Assert.False(Files.Do(new Step.MakeFile(two, false, "3") { Quiet = true }, null).Ok);
        Assert.Equal(("1", "2"), (File.ReadAllText(one), File.ReadAllText(two)));
    }

    [Theory]
    [InlineData("/etc")]
    [InlineData("/usr/bin")]
    [InlineData("/home")]
    [InlineData("/")]
    public void FoldersOfUbuntuStay(string at)
    {
        Assert.NotNull(Files.Stays(at, true));
        Assert.False(Files.Do(new Step.DeleteFile(at), null).Ok);
        Assert.True(Directory.Exists(at));
    }

    [Fact]
    public void TheHomeFolderStays() => Assert.NotNull(Files.Stays(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), false));

    [Theory]
    [InlineData("/home/sam/My list #1.txt", "file:///home/sam/My%20list%20%231.txt")]
    [InlineData("/home/sam/\u00FCber?.txt", "file:///home/sam/%C3%BCber%3F.txt")]
    [InlineData("trash:///", "trash:///")]
    public void AddressesOfFiles(string at, string wanted) => Assert.Equal(wanted, Files.Uri(at));

    // Apps ---------------------------------------------------------------------------------------

    [Fact]
    public void AppsAreReadFromTheirStarters()
    {
        Write("own/org.gnome.Calculator.desktop", "[Desktop Entry]\nType=Application\nName=My calculator\nExec=gnome-calculator\n[Desktop Action New]\nName=New window\n");
        Write("shared/org.gnome.Calculator.desktop", "[Desktop Entry]\nType=Application\nName=Calculator\nExec=gnome-calculator\n");
        Write("shared/hidden.desktop", "[Desktop Entry]\nType=Application\nName=Hidden\nNoDisplay=true\n");
        Write("shared/kde.desktop", "[Desktop Entry]\nType=Application\nName=For KDE\nOnlyShowIn=KDE;\n");
        Write("shared/kde/okular.desktop", "[Desktop Entry]\nType=Application\nName=Okular\nExec=okular %U\n");
        var apps = AppCatalog.Read([Path.Combine(_folder, "own"), Path.Combine(_folder, "shared"), Path.Combine(_folder, "none")]);
        Assert.Equal(["My calculator", "Okular"], apps.Select(a => a.Name).Order());
        Assert.Contains(apps, a => a.Id == "kde-okular.desktop");
    }

    // Windows and text ---------------------------------------------------------------------------

    [Theory]
    [InlineData(WindowPlace.LeftHalf, 66, 32, 607, 768)]
    [InlineData(WindowPlace.RightHalf, 673, 32, 607, 768)]
    [InlineData(WindowPlace.TopRight, 673, 32, 607, 384)]
    [InlineData(WindowPlace.Center, 473, 316, 400, 200)]
    public void WindowsGoWhereTheyShould(WindowPlace where, int x, int y, int width, int height) =>
        Assert.Equal(new Box(x, y, width, height), UbuntuDesktop.BoxFor(where, new Box(100, 100, 400, 200), new Box(66, 32, 1214, 768)));

    [Fact]
    public void PlacesInATextCountEmojiOnce()
    {
        Assert.Equal([(2, 5)], UbuntuDesktop.Places("\U0001F426 one two", "one", false));
        Assert.Empty(UbuntuDesktop.Places("someone", "one", false));
        Assert.Equal([(4, 7)], UbuntuDesktop.Places("someone", "one", true));
    }

    [Fact]
    public void LongTextIsTypedInPiecesAndNothingIsLost()
    {
        var text = string.Concat(Enumerable.Repeat("caf\u00E9 \U0001F426 ", 90)) + "\nend\tof it";
        var pieces = UbuntuDesktop.Pieces(text).ToList();
        Assert.Equal(text, string.Concat(pieces));
        Assert.All(pieces, p => Assert.InRange(p.Length, 1, 200));
        Assert.DoesNotContain(pieces, p => char.IsHighSurrogate(p[^1]) || char.IsLowSurrogate(p[0]));
    }

    [Fact]
    public void WordsInAPictureBecomeLines()
    {
        const string head = "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n";
        var lines = Picture.Parse(head + "5\t1\t1\t1\t1\t1\t20\t40\t60\t20\t96.1\tSave\n5\t1\t1\t1\t1\t2\t90\t40\t40\t20\t93\tas\n5\t1\t1\t1\t1\t3\t400\t40\t80\t20\t95\tCancel\n5\t1\t1\t1\t1\t4\t500\t40\t80\t20\t12\t~~\n", 2, new Box(100, 200, 640, 400));
        Assert.Equal(["Save as", "Cancel"], lines.Select(l => l.Text));
        Assert.Equal(new Box(110, 220, 55, 10), lines[0].Bounds);
    }

    // New versions -------------------------------------------------------------------------------

    private const string Files_ = Updates.Project + "/releases/download/ubuntu-v";

    private static object Release(string tag, byte[] package, string? place = null, string? digest = null, bool draft = false, bool early = false) => new
    {
        tag_name = tag, draft, prerelease = early,
        assets = new object[] { new { name = $"tasklark_{tag.Split('v')[^1]}_amd64.deb", size = package.Length, digest = digest ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(package)), browser_download_url = place ?? $"{Files_}{tag.Split('v')[^1]}/tasklark_{tag.Split('v')[^1]}_amd64.deb" } },
    };

    private sealed class GitHub(byte[] package, params object[] releases) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = request.RequestUri.Host == "api.github.com" ? new StringContent(JsonSerializer.Serialize(releases)) : new ByteArrayContent(package) });
        }
    }

    /// <summary>The releases for Windows are on the same page, with higher numbers. They are none for Ubuntu.</summary>
    [Fact]
    public async Task OnlyReleasesForUbuntuCount()
    {
        byte[] package = [1, 2, 3];
        var windows = new { tag_name = "v9.0.0", draft = false, prerelease = false, assets = new object[] { new { name = "Tasklark-Setup.exe", size = 3, digest = "sha256:" + new string('1', 64), browser_download_url = Updates.Project + "/releases/download/v9.0.0/Tasklark-Setup.exe" } } };
        var updates = new Updates(new(0, 1, 0), _folder, new GitHub(package, windows, Release("ubuntu-v0.2.0", package), Release("ubuntu-v0.10.0", package), Release("ubuntu-v0.11.0", package, draft: true), Release("ubuntu-v0.12.0", package, early: true)));
        await updates.AskAsync();
        Assert.Equal((UpdateState.There, "0.10.0"), (updates.State, updates.New!.Name));
        Assert.EndsWith("/releases/tag/ubuntu-v0.10.0", updates.New.Page);

        updates = new Updates(new(0, 1, 0), _folder, new GitHub(package, windows));
        await updates.AskAsync();
        Assert.Equal(UpdateState.Newest, updates.State);
    }

    [Theory]
    [InlineData("https://example.com/tasklark_0.2.0_amd64.deb", null)]
    [InlineData(null, "sha256:12")]
    [InlineData(null, "md5:0")]
    public async Task APackageFromElsewhereOrWithoutAFingerprintIsNone(string? place, string? digest)
    {
        var updates = new Updates(new(0, 1, 0), _folder, new GitHub([1], Release("ubuntu-v0.2.0", [1], place, digest)));
        await updates.AskAsync();
        Assert.Null(updates.New);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(126, "password")]
    [InlineData(3, "thrown away")]
    [InlineData(1, "This one goes on")]
    public async Task ThePackageIsFetchedCheckedAndPutInPlace(int code, string? problem)
    {
        var package = RandomNumberGenerator.GetBytes(50_000);
        (string, string)? given = null;
        var updates = new Updates(new(0, 1, 0), _folder, new GitHub(package, Release("ubuntu-v0.2.0", package)), place: (file, print) => { given = (file, print); return Task.FromResult(code); });
        var placed = false;
        updates.Placed += () => placed = true;
        await updates.AskAsync();
        var at = await updates.GetAsync();
        Assert.Equal(package, File.ReadAllBytes(at!));
        await updates.PlaceAsync(at!);
        Assert.Equal((at!, Convert.ToHexStringLower(SHA256.HashData(package))), given);
        Assert.Equal(code == 0, placed);
        if (problem is null) Assert.Null(updates.Problem); else Assert.Contains(problem, updates.Problem);
        Assert.Equal(code != 3, File.Exists(at));
    }

    [Fact]
    public async Task AChangedPackageIsNotKept()
    {
        var updates = new Updates(new(0, 1, 0), _folder, new GitHub([9, 9, 9], Release("ubuntu-v0.2.0", [1, 2, 3])));
        await updates.AskAsync();
        Assert.Null(await updates.GetAsync());
        Assert.NotNull(updates.Problem);
        Assert.False(File.Exists(Path.Combine(_folder, "updates", "tasklark_0.2.0_amd64.deb")));
    }

    [Fact]
    public void OldPackagesAreTidiedAway()
    {
        var (old, next) = (Write("updates/tasklark_0.1.0_amd64.deb", "x"), Write("updates/tasklark_0.2.0_amd64.deb", "x"));
        new Updates(new(0, 1, 0), _folder).Tidy();
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(next));
        new Updates(new(0, 2, 0), _folder).Tidy();
        Assert.False(Directory.Exists(Path.Combine(_folder, "updates")));
    }
}
