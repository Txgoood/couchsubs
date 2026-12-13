// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CouchSubs.Shell;

namespace CouchSubs.App.Services;

/// <summary>
/// Windows Güvenlik Duvarı'nda CouchSubs.exe'ye gelen bağlantı izni. Kurallar COM ile (HNetCfg.FwPolicy2) yönetici
/// gerekmeden okunur; kural yönetici izniyle (UAC) netsh ile eklenir.
/// </summary>
/// <remarks>
/// Velopack uygulamayı %LOCALAPPDATA%\CouchSubsTxgoood\current\CouchSubs.exe yoluna kurar ve güncellemede aynı klasörü
/// yeniler; yol sürümle değişmediği için kural güncellemelerden sonra da geçerli kalır.
/// </remarks>
internal sealed class WindowsFirewall : IFirewall
{
    private const string RuleName = "CouchSubs";
    private const int PrivateProfile = 2;
    private const int Tcp = 6;
    private const int Udp = 17;
    private const int AnyProtocol = 256;
    private const int Inbound = 1;
    private const int Allow = 1;

    private static string Rule(int protocol) => protocol == Tcp ? "CouchSubs Private TCP" : "CouchSubs Private UDP";

    public bool HasRule()
    {
        if (Environment.ProcessPath is not { } exe) return false;
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
        if (type is null) return false;
        dynamic policy = Activator.CreateInstance(type)!;
        var tcp = false;
        var udp = false;
        var blocked = false;
        foreach (dynamic rule in (IEnumerable)policy.Rules)
        {
            if (!(bool)rule.Enabled || (int)rule.Direction != Inbound ||
                !SamePath((string?)rule.ApplicationName, exe)) continue;
            var protocol = (int)rule.Protocol;
            var profile = (int)rule.Profiles;
            var name = (string)rule.Name;
            var allow = (int)rule.Action == Allow;
            // A previously generated broad rule needs replacement when the user next grants network access.
            if (allow && name.Equals(RuleName, StringComparison.OrdinalIgnoreCase)) return false;
            if (!allow && (profile & PrivateProfile) != 0 && protocol is Tcp or Udp or AnyProtocol)
                blocked = true;
            if (!allow || profile != PrivateProfile || !string.Equals((string?)rule.RemoteAddresses, "LocalSubnet", StringComparison.OrdinalIgnoreCase)) continue;
            tcp |= protocol == Tcp && name == Rule(Tcp);
            udp |= protocol == Udp && name == Rule(Udp);
        }
        return !FirewallEnabled(policy, PrivateProfile) || !blocked && tcp && udp;
    }

    public async Task<bool> AddRuleAsync()
    {
        if (Environment.ProcessPath is not { } exe) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, "--configure-private-firewall")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0 && await Task.Run(HasRule);
        }
        catch (Win32Exception) { return false; }
    }

    /// <summary>Elevated entry point. Changes only the rules managed by this exact executable.</summary>
    internal static int ConfigurePrivateRules()
    {
        if (Environment.ProcessPath is not { } exe) return 1;
        foreach (var protocol in new[] { Tcp, Udp })
        {
            var name = Rule(protocol);
            var common = new[] { $"name={name}", "dir=in", $"program={exe}" };
            string[] settings = ["action=allow", "enable=yes", "profile=private",
                $"protocol={(protocol == Tcp ? "TCP" : "UDP")}", "remoteip=localsubnet"];
            if (!RunNetsh(["set", "rule", .. common, "new", .. settings]) &&
                !RunNetsh(["add", "rule", .. common, .. settings])) return 1;
        }
        // Missing legacy rule is harmless. The normal process verifies the final policy.
        RunNetsh("delete", "rule", $"name={RuleName}", "dir=in", $"program={exe}", "protocol=any");
        return 0;
    }

    private static bool RunNetsh(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "advfirewall", "firewall" }.Concat(args)) info.ArgumentList.Add(arg);
        using var process = Process.Start(info);
        if (process is null) return false;
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    private static bool FirewallEnabled(dynamic policy, int profile)
    {
        try { return (bool)policy.FirewallEnabled[profile]; }
        catch (Exception) { return true; }
    }

    private static bool SamePath(string? ruleApp, string exe)
    {
        if (string.IsNullOrEmpty(ruleApp)) return false;
        try
        {
            var expanded = Path.GetFullPath(Environment.ExpandEnvironmentVariables(ruleApp));
            return string.Equals(expanded, Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }
}
