// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core;

/// <summary>Track the current clip only. Legacy players do not send progress.</summary>
public sealed class TvSpeechReceipt
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    private readonly object gate = new();
    private readonly long sent = Environment.TickCount64;
    private long? started;
    private bool loading;
    private string? terminal;
    public string? Outcome { get { lock (gate) return terminal; } }

    internal bool Report(string status)
    {
        lock (gate)
        {
            if (terminal is not null) return false;
            switch (status)
            {
                case "loading" when !loading && started is null: loading = true; break;
                case "playing" when started is null: started = Environment.TickCount64 - sent; break;
                case "ended" or "blocked" or "error" or "timeout" or "stopped": terminal = status; break;
                default: return false;
            }
            LiveDiagnostics.Record("dubbing.tv." + status, Environment.TickCount64 - sent);
            return true;
        }
    }

    public bool Waiting(long elapsed, int duration)
    {
        lock (gate)
        {
            if (terminal is not null) return false;
            var limit = started is long delay ? delay + duration + 500L :
                loading ? duration + 2000L : duration + 250L;
            if (elapsed < Math.Min(limit, duration + 3000L)) return true;
            terminal = loading || started is not null ? "timeout" : "legacy";
            LiveDiagnostics.Record("dubbing.tv." + terminal, elapsed);
            return false;
        }
    }
}
