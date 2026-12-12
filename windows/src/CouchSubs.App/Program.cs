// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using Velopack;

namespace CouchSubs.App;

public static class Program
{
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    private static void SuppressWorkerCrashDialogs()
    {
        const uint failCriticalErrors = 0x0001;
        const uint noGpFaultErrorBox = 0x0002;
        const uint noOpenFileErrorBox = 0x8000;
        SetErrorMode(failCriticalErrors | noGpFaultErrorBox | noOpenFileErrorBox);
    }
    /// <summary>
    /// Velopack kurulum, güncelleme ve kaldırma sırasında uygulamayı kısa süreli çağırır; bu kancalar WPF başlamadan
    /// işlenip çıkılır. Normal açılışta hiçbir şey yapmadan döner.
    /// </summary>
    [STAThread]
    public static void Main()
    {
        var args = Environment.GetCommandLineArgs()[1..];
        if (args is ["--configure-private-firewall"])
        {
            Environment.ExitCode = Services.WindowsFirewall.ConfigurePrivateRules();
            return;
        }
        if (args is ["--speaker-worker"])
        {
            SuppressWorkerCrashDialogs();
            Environment.ExitCode = Services.IsolatedSpeakerWorker.Run();
            return;
        }
        if (args is ["--gta-speaker-reference", var action, var bank, var character, .. var waves])
        {
            SuppressWorkerCrashDialogs();
            Environment.ExitCode = Services.GtaSpeakerReferenceImport.Run(action, character, waves, bank);
            return;
        }
        VelopackApp.Build().Run();
        using var liveDiagnostics = Services.LocalLiveDiagnostics.Start(Services.AppPaths.Data);
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
