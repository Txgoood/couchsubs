// SPDX-License-Identifier: AGPL-3.0-only

using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;
using CouchSubs.Translation;

namespace CouchSubs.App.Services;

/// <summary>
/// Pocket TTS Turkish (wite-tech, CC-BY-4.0) ilk kullanımda %LOCALAPPDATA%\CouchSubs\models\tts-tr\&lt;sürüm&gt;
/// altına indirilir; ses motoru uygulamayla gelen tts\pocket-tts.exe (Kyutai, MIT).
/// </summary>
internal sealed class PocketDubbingModel : IDubbingModel
{
    private readonly ModelStore store = new(Path.Combine(AppPaths.Models, "tts-tr", DubbingModel.Revision),
        [.. DubbingModel.Files.Select(file => new ModelFile(file.Name, file.Url, file.Bytes, file.Sha256))]);

    public static string Executable => Path.Combine(AppContext.BaseDirectory, "tts", "pocket-tts.exe");

    /// <summary>Ses motoru pakette yoksa (geliştirici derlemesi) dublaj gösterilmez.</summary>
    public static bool EngineBundled => File.Exists(Executable);

    public bool IsInstalled => store.IsInstalled;
    public long DownloadBytes => store.TotalBytes;

    public async Task DownloadAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await store.DownloadAsync(progress, cancellationToken).ConfigureAwait(false);
        WriteConfig();
        // Önceki sürümlerin modelleri yer kaplamasın.
        foreach (var old in Directory.EnumerateDirectories(Path.Combine(AppPaths.Models, "tts-tr")))
            if (!string.Equals(Path.GetFileName(old), DubbingModel.Revision, StringComparison.Ordinal))
                try { Directory.Delete(old, recursive: true); } catch (IOException) { }
    }

    public byte[] VoiceFile(DubbingVoice voice) => File.ReadAllBytes(store.PathOf($"voices/{voice.FileName()}.wav"));

    // SentencePiece'in Windows derlemesi Unicode kullanıcı dizinlerindeki dosyayı
    // Win32 dar-karakterli API ile açamayabilir. Windows'un kısa yolunu
    // kullanarak modeli kullanıcının kendi klasöründen aç.
    public ISpeechSynthesizer CreateSynthesizer() => new Synthesizer(() =>
    {
        var directory = store.InstallDirectory;
        if (!DubbingModel.IsAsciiPath(directory))
            directory = ResolveAsciiModelDirectory(directory);

        var config = Path.Combine(directory, "couchsubs.yaml");
        var local = DubbingModel.LocalConfig(File.ReadAllText(Path.Combine(directory, "config.yaml")), directory);
        if (!File.Exists(config) || File.ReadAllText(config) != local)
            File.WriteAllText(config, local);
        return new PocketTtsServer(Executable, config,
            Path.Combine(directory, "voices", "male_1.wav"),
            DubbingComputeBudget.CpuThreads(Environment.ProcessorCount,
                Environment.GetEnvironmentVariable(DubbingComputeBudget.CpuThreadsSetting)));
    });

    private static string ResolveAsciiModelDirectory(string directory)
    {
        var path = new StringBuilder(32768);
        var length = GetShortPathName(directory, path, (uint)path.Capacity);
        if (length == 0 || length >= path.Capacity || !DubbingModel.IsAsciiPath(path.ToString()))
            throw new InvalidOperationException("Pocket TTS model klasörünün ASCII kısa yolu bulunamadı.");

        foreach (var file in DubbingModel.Files)
        {
            using var input = File.OpenRead(Path.Combine(directory, file.Name));
            if (input.Length != file.Bytes ||
                !Convert.ToHexString(SHA256.HashData(input)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Pocket TTS model dosyası doğrulanamadı: " + file.Name);
        }
        return path.ToString();
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint capacity);

    private string WriteConfig()
    {
        var path = store.PathOf("couchsubs.yaml");
        var local = DubbingModel.LocalConfig(File.ReadAllText(store.PathOf("config.yaml")), store.InstallDirectory);
        if (!File.Exists(path) || File.ReadAllText(path) != local) File.WriteAllText(path, local);
        return path;
    }

    private sealed class Synthesizer(Func<PocketTtsServer> createServer) : ISpeechSynthesizer
    {
        private readonly object gate = new();
        private Task<PocketTtsServer>? ready;
        private bool disposed;

        // 438 MB'lık yerel kopyalama arayüz iş parçacığını kilitlemesin.
        private Task<PocketTtsServer> Server()
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(Synthesizer));
                if (ready is null || ready.IsFaulted || ready.IsCanceled)
                    ready = Task.Run(createServer);
                return ready;
            }
        }

        public async Task StartAsync(CancellationToken cancellationToken = default) =>
            await (await Server().WaitAsync(cancellationToken)).StartAsync(cancellationToken);

        public async Task<SpeechAudio> SynthesizeAsync(string text, Uri voice, CancellationToken cancellationToken = default) =>
            await (await Server().WaitAsync(cancellationToken)).SynthesizeAsync(text, voice, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            Task<PocketTtsServer>? existing;
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                existing = ready;
            }
            if (existing is null) return;
            PocketTtsServer server;
            try { server = await existing; }
            catch (Exception) when (existing.IsFaulted || existing.IsCanceled) { return; }
            await server.DisposeAsync();
        }
    }
}
