using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Win32;
using Ordexa.Core;

namespace Ordexa.App;

public partial class App : Application
{
    // One Ordexa per user session: two would overwrite each other's settings and history.
    // The installer also checks this name (installer\Ordexa.iss, AppMutex). Kept alive for the app's lifetime.
    private static Mutex? _running;
    private const string ShowEvent = "Ordexa.Show", ShownEvent = "Ordexa.Shown";

    /// <summary>Started by Windows at sign-in ("Start with Windows"): stay in the notification area.</summary>
    public const string TrayArgument = "--tray";
    /// <summary>The language picked in the installer, given when it opens Ordexa ("--language=pt-BR", installer\Ordexa.iss).</summary>
    private const string LanguageArgument = "--language=";

    private ResourceDictionary? _theme;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Owned for the app's lifetime: Windows releases it when the process ends, even after a crash.
        _running = new Mutex(true, "Ordexa.Running", out var first);
        if (!first && !WaitForPreviousToClose())
        {
            Shutdown();
            return;
        }
        var settings = JsonStore.Load<AppSettings>(AppPaths.Settings);
        ApplyTheme(); // before the language question, which is dark already
        if (settings.Language is null && !e.Args.Contains(TrayArgument) && ChooseLanguage(e.Args) is { } language)
        {
            settings.Language = language;
            try
            {
                JsonStore.Save(AppPaths.Settings, settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log(ex); // settings file locked or read-only: this session uses the choice, the next start asks again
            }
        }
        ApplyLanguage(settings.Language);

        // Keep the app alive on unexpected UI errors instead of closing with unsaved state; keep a note for support.
        DispatcherUnhandledException += (_, args) =>
        {
            // WPF bug: turning high contrast on or off makes Fluent restyle every list while WPF is still walking the
            // window, and that walk stops halfway. Reload the brand colors so every part picks up the new ones; nothing to tell.
            if (args.Exception is ArgumentOutOfRangeException && args.Exception.StackTrace?.Contains("SystemResources.InvalidateTreeResources") == true)
            {
                args.Handled = true;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ApplyTheme(force: true));
                return;
            }
            Log(args.Exception);
            // Windows' own box on purpose (not the dark MessageDialog): it still shows when Ordexa's windows are what broke
            MessageBox.Show(L.Format("Error_Unexpected", args.Exception.Message), L.Get("AppTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => Log(args.Exception);
        // High contrast turned on or off: follow it after Fluent is done.
        SystemEvents.UserPreferenceChanged += (_, args) =>
        {
            if (args.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ApplyTheme());
        };
        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        if (!(e.Args.Contains(TrayArgument) && (settings.CloseToTray ?? true)))
            window.Show();
        ListenForSecondStart(window);
    }

    // First start: the language picked in the installer, otherwise asked ("en" or "pt-BR"; null when the question was closed).
    private string? ChooseLanguage(string[] args)
    {
        var fromInstaller = args.FirstOrDefault(a => a.StartsWith(LanguageArgument, StringComparison.OrdinalIgnoreCase))?[LanguageArgument.Length..];
        if (fromInstaller is "en" or "pt-BR")
            return fromInstaller;
        ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing this first window must not end the app
        var choice = LanguageDialog.Ask();
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        return choice;
    }

    // The saved language ("en" or "pt-BR"); with none saved, Portuguese when Windows is in Portuguese, English otherwise.
    // The Portuguese strings are loaded over the English ones, so a key missing from the translation still shows in English.
    private void ApplyLanguage(string? setting)
    {
        CultureInfo culture;
        try
        {
            culture = string.IsNullOrWhiteSpace(setting) ? CultureInfo.CurrentUICulture : new CultureInfo(setting);
        }
        catch (CultureNotFoundException)
        {
            culture = CultureInfo.CurrentUICulture;
        }
        var portuguese = culture.TwoLetterISOLanguageName == "pt";
        if (portuguese)
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Resources/Strings.pt-BR.xaml") });
        // Core's messages follow the UI language, also on worker threads.
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(portuguese ? "pt-BR" : "en-US");
        // Numbers and dates in the window ({0:N0}) follow the Windows regional format, not WPF's default en-US.
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
    }

    /// <summary>Appends an error to %LocalAppData%\Ordexa\log.txt (the previous log is kept as log.old.txt past 1 MB).</summary>
    internal static void Log(Exception? ex)
    {
        if (ex is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.Log)!);
            if (File.Exists(AppPaths.Log) && new FileInfo(AppPaths.Log).Length > 1024 * 1024)
                File.Move(AppPaths.Log, Path.ChangeExtension(AppPaths.Log, ".old.txt"), overwrite: true);
            var version = typeof(App).Assembly.GetName().Version?.ToString(3);
            File.AppendAllText(AppPaths.Log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Ordexa {version}, Windows {Environment.OSVersion.Version}\r\n{ex}\r\n\r\n");
        }
        catch (Exception logging) when (logging is IOException or UnauthorizedAccessException)
        {
            // nowhere to write: the error box is still shown
        }
    }

    // Another Ordexa holds the mutex. It may be hidden in the notification area: ask it to show itself (and let it come to
    // the front). If it is closing instead, wait for it, so "close, reopen" never silently does nothing.
    // True when this instance should start after all.
    private static bool WaitForPreviousToClose()
    {
        const int AnyProcess = -1;
        AllowSetForegroundWindow(AnyProcess);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        using var shown = new EventWaitHandle(false, EventResetMode.AutoReset, ShownEvent);
        show.Set();
        try
        {
            return WaitHandle.WaitAny([_running!, shown], TimeSpan.FromSeconds(10)) == 0; // 0: it ended meanwhile, the mutex is ours
        }
        catch (AbandonedMutexException)
        {
            return true; // the other one ended without releasing it (killed or crashed): ours now
        }
    }

    // A second start (Start menu, desktop icon, sign-in) signals this one: show the window.
    private void ListenForSecondStart(MainWindow window)
    {
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        var shown = new EventWaitHandle(false, EventResetMode.AutoReset, ShownEvent);
        new Thread(() =>
        {
            while (show.WaitOne())
            {
                try
                {
                    Dispatcher.Invoke(window.ShowFromTray);
                }
                catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException)
                {
                    return; // closing
                }
                shown.Set();
            }
        }) { IsBackground = true, Name = "Ordexa second start" }.Start();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Loads the brand colors (dark, or high contrast when Windows has it on), last in line so they win over Fluent's defaults.</summary>
    private void ApplyTheme(bool force = false)
    {
        var name = SystemParameters.HighContrast ? "HighContrast" : "Dark";
        var source = new Uri($"pack://application:,,,/Resources/Theme.{name}.xaml");
        if (!force && _theme?.Source == source && Resources.MergedDictionaries[^1] == _theme)
            return;
        if (_theme is not null)
            Resources.MergedDictionaries.Remove(_theme);
        _theme = new ResourceDictionary { Source = source };
        Resources.MergedDictionaries.Add(_theme);
    }
}
