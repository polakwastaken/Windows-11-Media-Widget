using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace MediaWidget
{
    public partial class App : Application
    {
        public const string AppName = "Polaks Media Widget";
        public const string GitHubUrl = "https://github.com/polakwastaken/Windows-11-Media-Widget";
        public static bool DebugLog { get; private set; }
        public static string TestMonitor { get; private set; }
        public static bool TestMode => TestMonitor != null;
        public static bool DryRun { get; private set; }

        public static void Log(string text)
        {
            if (!DebugLog) return;
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PolaksMediaWidget.log"), $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}"); } catch { }
        }

        public static AppSettings Settings { get; private set; }
        public static MediaService Media { get; private set; }
        public static MainWindow Widget { get; private set; }
        public static Hotkeys HotkeyService { get; private set; }

        private const string ShowSettingsEvent = "PolaksMediaWidget_ShowSettings";
        private static Mutex _mutex;
        private static EventWaitHandle _showSettingsSignal;
        private static SettingsWindow _settingsWindow;

        protected override async void OnStartup(StartupEventArgs e)
        {
            bool autostart = Array.IndexOf(e.Args, "--autostart") >= 0;
            bool silentArgs = autostart || e.Args.Length > 0;

            _mutex = new Mutex(true, "PolaksMediaWidget_SingleInstance", out bool isNew);
            if (!isNew)
            {
                if (!autostart)
                {
                    try
                    {
                        var me = Process.GetCurrentProcess();
                        foreach (var other in Process.GetProcessesByName(me.ProcessName))
                        {
                            if (other.Id != me.Id) AllowSetForegroundWindow(other.Id);
                            other.Dispose();
                        }
                        using var signal = EventWaitHandle.OpenExisting(ShowSettingsEvent);
                        signal.Set();
                    }
                    catch { }
                }
                Shutdown();
                return;
            }

            _showSettingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEvent);
            var listener = new Thread(() =>
            {
                while (_showSettingsSignal.WaitOne())
                    Dispatcher.BeginInvoke(OpenSettings);
            }) { IsBackground = true, Name = "ShowSettingsListener" };
            listener.Start();

            base.OnStartup(e);
            DebugLog = Array.IndexOf(e.Args, "--debug") >= 0 || Array.IndexOf(e.Args, "--selftest") >= 0;
            if (Array.IndexOf(e.Args, "--hotkeytest") >= 0)
            {
                DebugLog = true;
                DryRun = true;
            }
            if (Array.IndexOf(e.Args, "--selftest-screen2") >= 0 || Array.IndexOf(e.Args, "--spamtest-screen2") >= 0 || Array.IndexOf(e.Args, "--menutest-screen2") >= 0)
            {
                DebugLog = true;
                TestMonitor = Native.GetScreens().Find(s => !s.Primary)?.DeviceName ?? "";
            }

            DispatcherUnhandledException += (_, a) =>
            {
                Log("Fehler: " + a.Exception);
                a.Handled = true;
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, a) =>
            {
                Log("Task-Fehler: " + a.Exception);
                a.SetObserved();
            };

            SystemEvents.PowerModeChanged += (_, a) =>
            {
                if (a.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(async () => await RecoverAsync());
            };
            SystemEvents.SessionSwitch += (_, a) =>
            {
                if (a.Reason == SessionSwitchReason.SessionUnlock) Dispatcher.BeginInvoke(async () => await RecoverAsync());
            };

            Settings = AppSettings.Load();
            AppSettings.RefreshAutostartPath();
            Theme.Apply();
            SystemEvents.UserPreferenceChanged += (_, a) =>
            {
                Log($"Einstellungsänderung: {a.Category}");
                if (a.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                    Dispatcher.BeginInvoke(Theme.Apply);
            };

            Media = new MediaService(Dispatcher);
            CreateWidget();
            if (Settings.Hotkeys.Count > 0) ApplyHotkeys();
            await Media.InitAsync();
            if (Settings.CheckUpdates) _ = Updater.CheckAsync();

            if (Array.IndexOf(e.Args, "--settings") >= 0 || !silentArgs) OpenSettings();
            if (DryRun)
            {
                OpenSettings();
                await _settingsWindow.RunHotkeyTestAsync();
            }
            if (Array.IndexOf(e.Args, "--flyout") >= 0) await Widget.OpenFlyoutWhenReadyAsync();
            if (Array.IndexOf(e.Args, "--menutest-screen2") >= 0) _ = Widget.RunMenuTestAsync();
            else if (Array.IndexOf(e.Args, "--spamtest-screen2") >= 0) _ = Widget.RunSpamTestAsync();
            else if (Array.IndexOf(e.Args, "--selftest") >= 0 || TestMode) _ = Widget.RunSelfTestAsync();

            await System.Threading.Tasks.Task.Delay(5000);
            Native.TrimMemory();
        }

        public static void SettingsChanged()
        {
            Settings.Save();
            Widget?.ApplySettings();
        }

        public static async System.Threading.Tasks.Task RecoverAsync()
        {
            await System.Threading.Tasks.Task.Delay(1500);
            if (Media != null) await Media.ReconnectAsync();
            if (Widget != null) await Widget.RecoverTaskbarAsync();
            ApplyHotkeys();
        }

        public static void ApplyHotkeys()
        {
            if (Settings.Hotkeys.Count == 0 && HotkeyService == null) return;
            HotkeyService ??= new Hotkeys();
            HotkeyService.Apply(Settings.Hotkeys);
        }

        public static void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow();
                _settingsWindow.Closed += (_, _) =>
                {
                    _settingsWindow = null;
                    Current.Dispatcher.BeginInvoke(Native.TrimMemory, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                };
                _settingsWindow.Show();
            }
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(_settingsWindow).Handle;
            if (hwnd != IntPtr.Zero && InputSim.Foreground() != hwnd) InputSim.BringToFront(hwnd);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

        public static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private static bool _quitting;

        private static void CreateWidget()
        {
            var widget = new MainWindow();
            Widget = widget;
            widget.Closed += (_, _) => ReplaceWidget(widget, "Widget wurde geschlossen");
        }

        private static bool _replacing;

        public static async void ReplaceWidget(MainWindow old, string reason)
        {
            if (_quitting || Current.Dispatcher.HasShutdownStarted || Widget != old || _replacing) return;
            _replacing = true;
            Log($"{reason} – Widget wird neu erzeugt");
            try { old.Hide(); old.Close(); } catch (Exception ex) { Log("Altes Widget ließ sich nicht schließen: " + ex.Message); }
            await System.Threading.Tasks.Task.Delay(2500);
            _replacing = false;
            if (_quitting || Current.Dispatcher.HasShutdownStarted || Widget != old) return;
            CreateWidget();
        }

        public static void Quit()
        {
            _quitting = true;
            Current.Shutdown();
        }
    }
}
