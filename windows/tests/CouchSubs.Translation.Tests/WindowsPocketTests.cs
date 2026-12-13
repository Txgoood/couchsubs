// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Translation.Tests;

public sealed class WindowsPocketTests
{
    private const string EngineSetting = "COUCHSUBS_TEST_POCKET_EXE";

    public sealed class PocketFactAttribute : FactAttribute
    {
        public PocketFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EngineSetting)))
                Skip = "Run after the Windows Pocket TTS executable is staged.";
        }
    }

    [PocketFact]
    public async Task PackagedEngineVoicesSixTurkishLines()
    {
        var executable = Environment.GetEnvironmentVariable(EngineSetting)!;
        Assert.True(File.Exists(executable), executable);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var directory = Directory.CreateTempSubdirectory("couchsubs-tts-");
        try
        {
            var model = new ModelStore(directory.FullName,
                [.. DubbingModel.Files.Select(f => new ModelFile(f.Name, f.Url, f.Bytes, f.Sha256))]);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await model.DownloadAsync(null, timeout.Token);
                    break;
                }
                catch (HttpRequestException) when (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 3), timeout.Token);
                }
            }
            Assert.True(model.IsInstalled);
            var config = model.PathOf("couchsubs.yaml");
            File.WriteAllText(config, DubbingModel.LocalConfig(File.ReadAllText(model.PathOf("config.yaml")), directory.FullName));
            using var voices = new SubtitleServer(0);
            var port = await voices.StartAsync();
            await using var engine = new PocketTtsServer(executable, config, model.PathOf("voices/male_1.wav"));
            string[] lines = ["Başardık! Eve dönüyoruz.", "Çok üzgünüm.", "Yeter! Kes sesini!",
                "Sakin ol, derin nefes al.", "İnanamıyorum!", "Üç günümüz kaldı."];
            var index = 0;
            foreach (var file in model.Files.Where(f => f.Name.StartsWith("voices/", StringComparison.Ordinal)))
            {
                voices.Publish(File.ReadAllBytes(model.PathOf(file.Name)), "/" + file.Name);
                var text = lines[index++];
                var line = new SpokenLine(text, text) { DirectTurkish = true };
                var prepared = SpeechText.Prepare(text, SpeechEmotions.GuessFor(line));
                var raw = await engine.SynthesizeAsync(prepared, new Uri($"http://127.0.0.1:{port}/{file.Name}"), timeout.Token);
                Assert.Equal(24000, raw.SampleRate);
                Assert.InRange(raw.Duration, 0.25, 30);
                var audio = raw.Tightened().SoftEdges();
                Assert.Contains(audio.Samples, sample => Math.Abs(sample) > 0.001f);
                Assert.Equal(audio.Samples.Length, SpeechAudio.FromWav(audio.ToWav()).Samples.Length);
            }
            Assert.Equal(6, index);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
