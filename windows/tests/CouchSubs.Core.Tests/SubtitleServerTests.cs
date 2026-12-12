// SPDX-License-Identifier: AGPL-3.0-only

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using CouchSubs.Core;

namespace CouchSubs.Core.Tests;

public class SubtitleServerTests
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Koşul zamanında sağlanmadı");
            await Task.Delay(20);
        }
    }

    private static async Task<List<string>> ReadLines(StreamReader reader, string until)
    {
        var lines = new List<string>();
        while (await reader.ReadLineAsync() is { } line)
        {
            lines.Add(line);
            if (line == until) break;
        }
        return lines;
    }

    private static IPAddress? LocalLanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
        .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses).Select(item => item.Address)
        .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork &&
            !IPAddress.IsLoopback(address));

    [Fact]
    public async Task ActiveClipUsesPlaybackFeedbackAndRejectsObsoleteReports()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        async Task<HttpStatusCode> Report(TvSpeechReceipt clip, string status)
        {
            using var reply = await Http.PostAsync($"http://127.0.0.1:{port}/speech-status/{clip.Id}/{status}", null)
                .WaitAsync(TimeSpan.FromSeconds(5));
            return reply.StatusCode;
        }

        var wav = new byte[] { 1, 2, 3 };
        var path = server.PrepareSpeech(wav);
        Assert.Equal(wav, await Http.GetByteArrayAsync($"http://127.0.0.1:{port}{path}"));
        var first = server.SendSpeech(wav, 2000, path);
        Assert.Equal(HttpStatusCode.NoContent, await Report(first, "loading"));
        Assert.True(first.Waiting(2250, 2000));
        Assert.Equal(HttpStatusCode.NoContent, await Report(first, "playing"));
        Assert.Equal(HttpStatusCode.Conflict, await Report(first, "loading"));
        Assert.Equal(HttpStatusCode.NoContent, await Report(first, "ended"));
        Assert.False(first.Waiting(2350, 2000));
        var next = server.SendSpeech(wav, 2000);
        Assert.Equal(HttpStatusCode.Conflict, await Report(first, "error"));
        Assert.Null(next.Outcome);
        Assert.Equal(HttpStatusCode.NoContent, await Report(next, "blocked"));
        Assert.Equal("blocked", next.Outcome);
        var last = server.SendSpeech(wav, 2000);
        server.StopSpeech();
        Assert.Equal(HttpStatusCode.Conflict, await Report(last, "playing"));
        Assert.Equal("stopped", last.Outcome);
    }

    [Fact]
    public void LegacyPlaybackHasBoundedFallback()
    {
        using var server = new SubtitleServer(0);
        var clip = server.SendSpeech([1], 2000);
        Assert.True(clip.Waiting(2249, 2000));
        Assert.False(clip.Waiting(2250, 2000));
        Assert.Equal("legacy", clip.Outcome);
    }

    [Fact]
    public async Task PcServerAcceptsLocalRequestsAndDoesNotListenOnTheLanAddress()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        Assert.Contains("couchsubs", await Http.GetStringAsync($"http://127.0.0.1:{port}/hello"));
        if (LocalLanAddress() is not { } lan) return;
        using var client = new TcpClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await Assert.ThrowsAsync<SocketException>(() => client.ConnectAsync(lan, port, deadline.Token).AsTask());
    }

    [Fact]
    public async Task PcAndTvListenersCannotShareASubtitlePort()
    {
        using var pc = new SubtitleServer(0);
        var port = await pc.StartAsync();
        using var tv = new SubtitleServer(port, listenOnLan: true);

        await Assert.ThrowsAsync<SocketException>(() => tv.StartAsync());
        Assert.Contains("couchsubs", await Http.GetStringAsync($"http://127.0.0.1:{port}/hello"));
    }

    [Fact]
    public async Task ALoopbackServerTreatsAnExistingNonExclusiveWildcardPortAsOccupied()
    {
        var legacy = new TcpListener(IPAddress.Any, 0) { ExclusiveAddressUse = false };
        legacy.Start();
        try
        {
            var port = ((IPEndPoint)legacy.LocalEndpoint).Port;
            using var pc = new SubtitleServer(port);
            await Assert.ThrowsAsync<SocketException>(() => pc.StartAsync());
        }
        finally { legacy.Stop(); }
    }

    [Fact]
    public async Task TvServerRestrictsSubtitlesAndAudioToTheConfiguredPeer()
    {
        if (LocalLanAddress() is not { } lan) return;
        using var server = new SubtitleServer(0, listenOnLan: true);
        var port = await server.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };
        var address = $"http://{lan}:{port}";

        using var deniedEvents = await client.GetAsync(address + "/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Forbidden, deniedEvents.StatusCode);
        using var deniedAudio = await client.GetAsync(address + "/speech/test.wav");
        Assert.Equal(HttpStatusCode.Forbidden, deniedAudio.StatusCode);
        Assert.Contains("couchsubs", await client.GetStringAsync(address + "/hello"));

        server.SetAllowedTv(lan);
        using var events = await client.GetAsync(address + "/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, events.StatusCode);
        server.SetAllowedTv(null);
        Assert.Equal(0, server.ConnectedClients);
    }

    [Fact]
    public async Task AnIncompleteRequestHeadIsClosedAfterTheReadDeadline()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes("GET /events HTTP/1.1\r\n"));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        Assert.Equal(0, await stream.ReadAsync(new byte[32], deadline.Token));
    }

    [Fact]
    public async Task StreamsSubtitleAndClearEventsWithCors()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();

        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.StartsWith("text/event-stream", response.Content.Headers.ContentType?.ToString());

        await WaitUntil(() => server.ConnectedClients == 1);
        server.SendSubtitle("Merhaba", 4000, new TextBox(0.25, 0.8, 0.75, 0.87499));
        server.Clear();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var lines = await ReadLines(reader, "event: clear");
        Assert.Contains("event: subtitle", lines);
        Assert.Contains(lines, l => l.StartsWith("data:") && l.Contains("\"text\":\"Merhaba\"") && l.Contains("\"duration\":4000")
            && l.Contains("\"box\":{\"bottom\":0.875,\"left\":0.25,\"right\":0.75,\"top\":0.8}"));
    }

    [Fact]
    public async Task StreamsScreenTranslationsAndTheirClear()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/events", HttpCompletionOption.ResponseHeadersRead);
        await WaitUntil(() => server.ConnectedClients == 1);
        server.SendScreen([
            new("Map\nSettings", "Harita\nAyarlar", new TextBox(0.05, 0.3, 0.2, 0.4), 0.03),
            new("Open the door.", "Kapıyı aç.", new TextBox(0.4, 0.8, 0.6, 0.84), 0.04),
        ], 12000);
        server.ClearScreen();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var lines = await ReadLines(reader, "event: screen-clear");
        Assert.Contains("event: screen", lines);
        Assert.Contains(lines, l => l.StartsWith("data:") && l.Contains("\"duration\":12000") &&
            l.Contains("{\"box\":{\"bottom\":0.4,\"left\":0.05,\"right\":0.2,\"top\":0.3},\"line\":0.03,\"paragraphs\":true,\"text\":\"Harita\\nAyarlar\"}") &&
            l.Contains("{\"box\":{\"bottom\":0.84,\"left\":0.4,\"right\":0.6,\"top\":0.8},\"line\":0.04,\"text\":\"Kapıyı aç.\"}"));
    }

    [Fact]
    public async Task ObsOverlayIsServedAndNotCountedAsTv()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();

        using var page = await Http.GetAsync($"http://127.0.0.1:{port}/obs");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.StartsWith("text/html", page.Content.Headers.ContentType?.ToString());
        Assert.Contains("/events?viewer=obs", await page.Content.ReadAsStringAsync());

        // OBS katmanı olayları alır ama "TV bağlı" sayısına katılmaz.
        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/events?viewer=obs", HttpCompletionOption.ResponseHeadersRead);
        await Task.Delay(200);
        Assert.Equal(0, server.ConnectedClients);
        server.SendSubtitle("Merhaba", 4000);
        server.Clear();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.Contains("event: subtitle", await ReadLines(reader, "event: clear"));
    }

    [Fact]
    public async Task TurkishTextIsSentAsUtf8()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/events", HttpCompletionOption.ResponseHeadersRead);
        await WaitUntil(() => server.ConnectedClients == 1);
        server.SendSubtitle("Kapıyı tut, evlat!", 4000);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var lines = await ReadLines(reader, "");
        lines = await ReadLines(reader, "");
        Assert.Contains(lines, l => l.Contains("Kapıyı tut, evlat!"));
    }

    [Fact]
    public async Task NewClientReceivesLastStyle()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        server.SendStyle(new SubtitleStyle(58, 10, SubtitlePlacement.Above, 40, true));

        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/events", HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        string? data = null;
        while (await reader.ReadLineAsync() is { } line)
            if (line.StartsWith("data:")) { data = line; break; }
        Assert.Contains("\"fontSize\":58", data);
        Assert.Contains("\"bottomPercent\":10", data);
        Assert.Contains("\"placement\":\"above\"", data);
        Assert.Contains("\"background\":40", data);
        Assert.Contains("\"bold\":true", data);
    }

    [Fact]
    public void OldSavedStyleGetsNewDefaults()
    {
        var style = System.Text.Json.JsonSerializer.Deserialize<SubtitleStyle>("{\"FontSize\":58,\"BottomPercent\":12}");
        Assert.Equal(new SubtitleStyle(58, 12, SubtitlePlacement.Cover, 85, false,
            SubtitleTimingMode.Adaptive, SubtitleTextColor.Yellow), style);
        var again = System.Text.Json.JsonSerializer.Deserialize<SubtitleStyle>(System.Text.Json.JsonSerializer.Serialize(style! with { Placement = SubtitlePlacement.Below }));
        Assert.Equal(SubtitlePlacement.Below, again!.Placement);
    }

    [Fact]
    public async Task ClientCountDropsWhenClientDisconnects()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        var response = await Http.GetAsync($"http://127.0.0.1:{port}/events", HttpCompletionOption.ResponseHeadersRead);
        await WaitUntil(() => server.ConnectedClients == 1);
        response.Dispose();
        await WaitUntil(() => server.ConnectedClients == 0);
    }

    [Fact]
    public async Task HelloIdentifiesTheApp()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        using var http = new HttpClient();
        Assert.Equal("{\"app\":\"couchsubs\"}", await http.GetStringAsync($"http://127.0.0.1:{port}/hello"));
    }

    [Fact]
    public async Task UnknownPathIs404()
    {
        using var server = new SubtitleServer(0);
        var port = await server.StartAsync();
        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/nope");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
