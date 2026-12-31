using System.Diagnostics;
using System.Runtime.InteropServices;

// Under the names of Windows that the shared voice control plays and speaks with.
namespace System.Media
{
    /// <summary>Plays a short sound through PipeWire or PulseAudio.</summary>
    public sealed class SoundPlayer(Stream sound) : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Sample { public int Format; public uint Rate; public byte Channels; }
        [StructLayout(LayoutKind.Sequential)] private struct Buffering { public uint Most, Target, Before, Least, Piece; }
        private const string Library = "libpulse-simple.so.0";
        [DllImport(Library)] private static extern nint pa_simple_new([MarshalAs(UnmanagedType.LPUTF8Str)] string? server, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int direction, [MarshalAs(UnmanagedType.LPUTF8Str)] string? device, [MarshalAs(UnmanagedType.LPUTF8Str)] string stream, ref Sample sample, nint map, ref Buffering buffering, out int error);
        [DllImport(Library)] private static extern int pa_simple_write(nint to, byte[] data, nuint bytes, out int error);
        [DllImport(Library)] private static extern int pa_simple_drain(nint to, out int error);
        [DllImport(Library)] private static extern int pa_simple_flush(nint to, out int error);
        [DllImport(Library)] private static extern void pa_simple_free(nint to);

        private byte[] _data = [];
        private uint _rate = 22050;
        private byte _channels = 1;
        private CancellationTokenSource? _stop;

        /// <summary>Reads the parts of a WAV. Some programs write a length that is far too long: then the rest of it is the sound.</summary>
        public void Load()
        {
            var all = new MemoryStream();
            sound.CopyTo(all);
            var file = all.ToArray();
            for (var at = 12; at + 8 <= file.Length;)
            {
                var (name, size) = (Text.Encoding.ASCII.GetString(file, at, 4), BitConverter.ToUInt32(file, at + 4));
                var from = at + 8;
                var length = (int)Math.Min(size, (uint)(file.Length - from));
                if (name == "fmt " && length >= 16) (_channels, _rate) = ((byte)BitConverter.ToUInt16(file, from + 2), BitConverter.ToUInt32(file, from + 4));
                if (name == "data") { _data = file[from..(from + length / 2 * 2)]; return; }
                at = from + length + (length & 1);
            }
        }

        public void Play() => Start(false);
        public void PlayLooping() => Start(true);

        /// <summary>A twentieth of a second in bytes, in whole samples: half of one is refused.</summary>
        internal static int Piece(uint rate, byte channels) => (int)(rate / 20) * channels * 2;

        private void Start(bool again)
        {
            Stop();
            if (_data.Length == 0) return;
            var stop = _stop = new CancellationTokenSource();
            new Thread(() =>
            {
                var sample = new Sample { Format = 3, Rate = _rate, Channels = _channels };
                var piece = Piece(_rate, _channels);
                var any = uint.MaxValue;
                // Little is given ahead, so that "stop" is heard at once.
                var buffering = new Buffering { Most = any, Target = (uint)piece * 3, Before = any, Least = any, Piece = any };
                nint to;
                try { to = pa_simple_new(null, "Tasklark", 1, null, "Reply", ref sample, 0, ref buffering, out _); }
                catch (DllNotFoundException) { return; }
                if (to == 0) return;
                try
                {
                    do
                    {
                        for (var at = 0; at < _data.Length && !stop.IsCancellationRequested; at += piece)
                        {
                            var part = _data[at..Math.Min(_data.Length, at + piece)];
                            if (pa_simple_write(to, part, (nuint)part.Length, out _) < 0) return;
                        }
                    }
                    while (again && !stop.IsCancellationRequested);
                    if (stop.IsCancellationRequested) pa_simple_flush(to, out _); else pa_simple_drain(to, out _);
                }
                finally { pa_simple_free(to); }
            }) { IsBackground = true, Name = "Reply" }.Start();
        }

        public void Stop() { _stop?.Cancel(); _stop = null; }
        public void Dispose() => Stop();
    }
}

namespace Windows.Media.SpeechSynthesis
{
    public sealed record VoiceInformation(string Language);

    public sealed class SpeechSynthesisStream(byte[] sound) : IDisposable
    {
        public Stream AsStreamForRead() => new MemoryStream(sound);
        public void Dispose() { }
    }

    /// <summary>Reads aloud with eSpeak NG, on this PC: the voice that Ubuntu has for screen readers.</summary>
    public sealed class SpeechSynthesizer : IDisposable
    {
        public static IReadOnlyList<VoiceInformation> AllVoices { get; } = [new("en-US"), new("hi-IN")];
        public static VoiceInformation DefaultVoice => AllVoices[0];
        public VoiceInformation Voice { get; set; } = AllVoices[0];

        public async Task<SpeechSynthesisStream> SynthesizeTextToStreamAsync(string text)
        {
            using var speaks = Process.Start(new ProcessStartInfo("espeak-ng", ["--stdout", "--stdin", "-v", Voice.Language.StartsWith("hi", StringComparison.Ordinal) ? "hi" : "en-us", "-s", "165"]) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
            await speaks.StandardInput.WriteAsync(text);
            speaks.StandardInput.Close();
            var sound = new MemoryStream();
            await speaks.StandardOutput.BaseStream.CopyToAsync(sound);
            await speaks.WaitForExitAsync();
            return new(sound.ToArray());
        }

        public void Dispose() { }
    }
}
