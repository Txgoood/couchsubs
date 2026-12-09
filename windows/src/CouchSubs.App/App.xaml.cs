// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.IO;
using System.Text.Json;
using System.Windows;
using CouchSubs.App.Services;
using CouchSubs.App.Theme;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App;

public partial class App : Application
{
    private ITranslationMemory? translationMemory;
    private System.Threading.Mutex? instance;
    private System.Threading.EventWaitHandle? activation;
    private System.Threading.RegisteredWaitHandle? activationWait;
    private bool ownsInstance;
    private readonly CancellationTokenSource learning = new();

    protected override void OnExit(ExitEventArgs e)
    {
        learning.Cancel();
        try { translationMemory?.FlushAsync().GetAwaiter().GetResult(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        activationWait?.Unregister(null);
        activation?.Dispose();
        if (ownsInstance) instance?.ReleaseMutex();
        instance?.Dispose();
        base.OnExit(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var renderFolder = e.Args is ["--render-screens", var folder] ? folder : null;
        if (renderFolder is null)
        {
            instance = new System.Threading.Mutex(true, @"Local\CouchSubs.Desktop.Singleton", out ownsInstance);
            activation = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, @"Local\CouchSubs.Desktop.Activate");
            if (!ownsInstance) { activation.Set(); Shutdown(); return; }
            activationWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (MainWindow is not { } w) return;
                    w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                    w.Activate();
                })), null, -1, false);
        }
        // Eksik bir DLL, onu kullanan yöntem derlenirken hata verir. Bu yüzden denetim ve yakalama burada, uygulamanın
        // kendi türlerine dokunan kod ise ayrı yöntemde (Start) durur.
        var missing = StartupGuard.MissingFiles(AppContext.BaseDirectory);
        if (missing.Count > 0)
        {
            StartupGuard.Fail(this, StartupGuard.MissingMessage(missing), null, renderFolder);
            return;
        }
        if (renderFolder is null) StartupGuard.Watch(this);
        try
        {
            Start(renderFolder);
        }
        catch (Exception error)
        {
            StartupGuard.Fail(this, StartupGuard.ErrorMessage(error), error, renderFolder);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Start(string? renderFolder)
    {
        if (renderFolder is not null)
        {
            ScreenRenderer.Run(this, renderFolder);
            return;
        }
        RemotePlayDiagnostics.Start();
        ThemeManager.Apply(Resources);
        ThemeManager.Follow(Resources);
        var services = new LiveServices();
        translationMemory = services.TranslationMemory;
        var controller = new AppController(services, new DpapiAppStore(), new FileSettingsStore(), new WindowsSleepGuard(),
            Localizer.Current, action => Dispatcher.BeginInvoke(action))
        {
            // Samsung'un sertifika için giriş sayfası varsayılan tarayıcıda açılır.
            OpenInBrowser = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }),
        };
        var window = new ShellWindow(controller);
        MainWindow = window;
        window.Show();
        _ = Task.Run(() => ReferenceLearning.RunAsync(learning.Token));
    }
}
