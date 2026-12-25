using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("MicMute 2")]
[assembly: AssemblyDescription("Windows Core Audio Microphone Controller with Fluent Control Center")]
[assembly: AssemblyCompany("reaperhammer")]
[assembly: AssemblyProduct("MicMute 2")]
[assembly: AssemblyCopyright("Copyright © 2026 reaperhammer")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]
[assembly: AssemblyInformationalVersion("v2.2.0")]

namespace MicMute
{
    public enum Language
    {
        English = 0,
        German = 1
    }

    public enum AppTheme
    {
        System = 0,
        Dark = 1,
        Light = 2
    }

    public enum MicTargetMode
    {
        Default = 0,
        AllActive = 1,
        Specific = 2
    }

    public sealed class AudioDeviceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsDefaultConsole { get; set; }
        public bool IsDefaultComms { get; set; }
    }

    internal static class Program
    {
        private const string Version = "v2.2.0";
        private const string GitHubUrl = "https://github.com/reaperhammer/micmute";
        private const string SupportUrl = "https://ko-fi.com/avicilabs";

        private const string MutexName = @"Local\MicMute2_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\MicMute2_ShowControlCenter_Event";

        private const int WM_HOTKEY = 0x0312;
        private const int WM_APP_SHOW_UI = 0x8001;
        private const int WM_APP_AUDIO_NOTIFY = 0x8002;
        private const int WM_APP_DEVICE_NOTIFY = 0x8003;
        private const int HOTKEY_ID = 9000;

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;

        private static readonly string exePath = Application.ExecutablePath;
        private static readonly string exeDir = Path.GetDirectoryName(exePath);
        private static readonly string iconOnPath = Path.Combine(exeDir, "mic_on.ico");
        private static readonly string iconOffPath = Path.Combine(exeDir, "mic_off.ico");
        private static readonly string wavOnPath = Path.Combine(exeDir, "mic_on.wav");
        private static readonly string wavOffPath = Path.Combine(exeDir, "mic_off.wav");

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static Mutex instanceMutex;
        private static EventWaitHandle showUiEvent;
        private static RegisteredWaitHandle registeredShowWait;

        private static Config config;
        private static CoreAudioController audioController;
        private static MessageReceiverWindow messageWindow;
        private static System.Windows.Forms.Timer audioDebounceTimer;

        private static NotifyIcon trayIcon;
        private static ContextMenuStrip trayMenu;
        private static FluentMenuRenderer trayMenuRenderer;
        private static ToolStripMenuItem statusHeaderItem;
        private static ToolStripMenuItem toggleMenuItem;
        private static ToolStripMenuItem openCenterItem;
        private static ToolStripMenuItem exitMenuItem;

        private static Icon cachedIconOn;
        private static Icon cachedIconOff;
        private static SoundPlayer soundPlayer;
        private static ControlCenterForm controlCenterForm;

        private static bool isMuted;
        private static bool hasAudioDevice;
        private static string activeDeviceSummary = "";
        private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;
        private static bool hotkeyRegistered;
        private static bool hotkeyConflict;
        private static int hotkeyLastError;
        private static bool isElevated;
        private static bool isExiting;

        internal static string AppVersion { get { return Version; } }
        internal static string RepoUrl { get { return GitHubUrl; } }
        internal static string TipUrl { get { return SupportUrl; } }
        internal static Config CurrentConfig { get { return config; } }
        internal static bool IsMuted { get { return isMuted; } }
        internal static bool HasAudioDevice { get { return hasAudioDevice; } }
        internal static string ActiveDeviceSummary { get { return activeDeviceSummary; } }
        internal static bool HotkeyConflict { get { return hotkeyConflict; } }
        internal static int HotkeyError { get { return hotkeyLastError; } }
        internal static bool IsElevated { get { return isElevated; } }
        internal static bool SoundFilesPresent { get { return File.Exists(wavOnPath) || File.Exists(wavOffPath); } }

        internal static event EventHandler StateChanged;

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool openOnLaunch = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--settings", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "--open", StringComparison.OrdinalIgnoreCase))
                    {
                        openOnLaunch = true;
                    }
                }
            }

            bool createdNew = true;
            try
            {
                instanceMutex = new Mutex(true, MutexName, out createdNew);
            }
            catch
            {
                createdNew = true;
            }

            if (!createdNew)
            {
                SignalExistingInstance();
                return;
            }

            isElevated = CheckIsElevated();
            ThemeManager.Initialize();

            config = Config.Load();
            ThemeManager.ApplyConfigTheme(config.Theme);

            LoadTrayIcons();

            messageWindow = new MessageReceiverWindow();

            audioDebounceTimer = new System.Windows.Forms.Timer();
            audioDebounceTimer.Interval = 75;
            audioDebounceTimer.Tick += OnAudioDebounceTick;

            SetupSingleInstanceWait();

            audioController = new CoreAudioController(messageWindow.Handle, WM_APP_AUDIO_NOTIFY, WM_APP_DEVICE_NOTIFY);
            audioController.ConfigureTarget(config.TargetMode, config.TargetDeviceId);

            SyncFromAudioHardware();

            if (config.UseDefaultState)
            {
                isMuted = config.DefaultMutedState;
                audioController.SetMute(isMuted);
                config.LastMuted = isMuted;
                config.Save();
                SyncFromAudioHardware();
            }

            BuildTrayInterface();
            ApplyClickBehavior();
            UpdateTrayVisuals();
            RegisterGlobalHotkey();

            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            Application.ApplicationExit += OnApplicationExit;

            if (openOnLaunch)
            {
                ShowControlCenter();
            }

            Application.Run();
        }

        private static bool CheckIsElevated()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static void SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle evt = EventWaitHandle.OpenExisting(ShowEventName))
                {
                    evt.Set();
                }
            }
            catch
            {
            }
        }

        private static void SetupSingleInstanceWait()
        {
            try
            {
                showUiEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                registeredShowWait = ThreadPool.RegisterWaitForSingleObject(
                    showUiEvent,
                    delegate(object state, bool timedOut)
                    {
                        if (!timedOut && messageWindow != null && messageWindow.Handle != IntPtr.Zero)
                        {
                            PostMessage(messageWindow.Handle, WM_APP_SHOW_UI, IntPtr.Zero, IntPtr.Zero);
                        }
                    },
                    null,
                    -1,
                    false);
            }
            catch
            {
            }
        }

        private static void LoadTrayIcons()
        {
            cachedIconOn = TryLoadIcon(iconOnPath, false);
            cachedIconOff = TryLoadIcon(iconOffPath, true);
        }

        private static Icon TryLoadIcon(string path, bool mutedFallback)
        {
            try
            {
                if (File.Exists(path))
                {
                    return new Icon(path, SystemInformation.SmallIconSize);
                }
            }
            catch
            {
            }

            return CreateFallbackMicIcon(mutedFallback);
        }

        private static Icon CreateFallbackMicIcon(bool muted)
        {
            int sz = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (Bitmap bmp = new Bitmap(sz, sz))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    Color fill = muted ? Color.FromArgb(239, 68, 68) : Color.FromArgb(16, 185, 129);
                    using (SolidBrush b = new SolidBrush(fill))
                    {
                        g.FillEllipse(b, 1, 1, sz - 2, sz - 2);
                    }
                    using (Pen p = new Pen(Color.White, Math.Max(1.5f, sz / 10f)))
                    {
                        p.StartCap = LineCap.Round;
                        p.EndCap = LineCap.Round;
                        float cx = sz / 2f;
                        g.DrawLine(p, cx, sz * 0.28f, cx, sz * 0.56f);
                        if (muted)
                        {
                            g.DrawLine(p, sz * 0.28f, sz * 0.28f, sz * 0.72f, sz * 0.72f);
                        }
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static void BuildTrayInterface()
        {
            trayMenuRenderer = new FluentMenuRenderer();
            trayMenu = new ContextMenuStrip
            {
                Renderer = trayMenuRenderer,
                ShowImageMargin = false,
                Font = new Font("Segoe UI", 9.25f, FontStyle.Regular, GraphicsUnit.Point)
            };
            trayMenu.Opening += delegate { RefreshTrayMenuTexts(); };

            statusHeaderItem = new ToolStripMenuItem();
            statusHeaderItem.Enabled = false;
            trayMenu.Items.Add(statusHeaderItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            toggleMenuItem = new ToolStripMenuItem();
            toggleMenuItem.Click += delegate { ToggleMic(); };
            trayMenu.Items.Add(toggleMenuItem);

            openCenterItem = new ToolStripMenuItem();
            openCenterItem.Font = new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold, GraphicsUnit.Point);
            openCenterItem.Click += delegate { ShowControlCenter(); };
            trayMenu.Items.Add(openCenterItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            exitMenuItem = new ToolStripMenuItem();
            exitMenuItem.Click += delegate { ExitApplication(); };
            trayMenu.Items.Add(exitMenuItem);

            trayIcon = new NotifyIcon
            {
                Icon = isMuted ? cachedIconOff : cachedIconOn,
                ContextMenuStrip = trayMenu,
                Visible = true
            };

            RefreshTrayMenuTexts();
        }

        private static void ApplyClickBehavior()
        {
            if (trayIcon == null)
                return;

            trayIcon.MouseUp -= OnTrayMouseUpSingle;
            trayIcon.MouseUp -= OnTrayMouseUpMiddleOnly;
            trayIcon.MouseDoubleClick -= OnTrayMouseDoubleClick;

            if (config.UseDoubleClick)
            {
                trayIcon.MouseDoubleClick += OnTrayMouseDoubleClick;
                trayIcon.MouseUp += OnTrayMouseUpMiddleOnly;
            }
            else
            {
                trayIcon.MouseUp += OnTrayMouseUpSingle;
            }
        }

        private static void OnTrayMouseUpSingle(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleMic();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                ShowControlCenter();
            }
        }

        private static void OnTrayMouseUpMiddleOnly(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Middle)
            {
                ShowControlCenter();
            }
        }

        private static void OnTrayMouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleMic();
            }
        }

        internal static void ShowControlCenter()
        {
            if (controlCenterForm == null || controlCenterForm.IsDisposed)
            {
                controlCenterForm = new ControlCenterForm();
            }

            if (!controlCenterForm.Visible)
            {
                controlCenterForm.Show();
            }

            if (controlCenterForm.WindowState == FormWindowState.Minimized)
            {
                controlCenterForm.WindowState = FormWindowState.Normal;
            }

            controlCenterForm.BringToFront();
            controlCenterForm.Activate();
        }

        internal static List<AudioDeviceInfo> GetCaptureDevices()
        {
            if (audioController == null)
                return new List<AudioDeviceInfo>();
            return audioController.GetActiveCaptureDevices();
        }

        internal static float GetCurrentPeakLevel()
        {
            if (audioController == null || isMuted || !hasAudioDevice)
                return 0f;
            return audioController.GetPeakValue();
        }

        internal static void ToggleMic()
        {
            bool? liveState = audioController != null ? audioController.GetMute() : null;
            bool nextMuted = liveState.HasValue ? !liveState.Value : !isMuted;
            SetMicMuted(nextMuted, true);
        }

        internal static void SetMicMuted(bool muted, bool playFeedback)
        {
            isMuted = muted;
            if (audioController != null)
            {
                audioController.SetMute(muted);
            }

            config.LastMuted = isMuted;
            config.Save();

            SyncFromAudioHardware();
            if (!hasAudioDevice)
            {
                isMuted = muted;
            }

            UpdateTrayVisuals();
            if (playFeedback && config.SoundEnabled)
            {
                PlaySoundCue(isMuted);
            }

            RaiseStateChanged();
        }

        internal static void PlayPreviewSound()
        {
            PlaySoundCue(isMuted);
        }

        private static void PlaySoundCue(bool mutedCue)
        {
            SoundPlayer nextPlayer = null;
            try
            {
                string wavPath = mutedCue ? wavOffPath : wavOnPath;
                if (!File.Exists(wavPath))
                {
                    wavPath = File.Exists(wavOnPath) ? wavOnPath : wavOffPath;
                }
                if (!File.Exists(wavPath))
                    return;

                nextPlayer = new SoundPlayer(wavPath);
                SoundPlayer prev = soundPlayer;
                soundPlayer = nextPlayer;
                nextPlayer = null;

                if (prev != null)
                {
                    try { prev.Stop(); prev.Dispose(); } catch { }
                }

                soundPlayer.Play();
            }
            catch
            {
            }
            finally
            {
                if (nextPlayer != null)
                {
                    try { nextPlayer.Dispose(); } catch { }
                }
            }
        }

        private static void SyncFromAudioHardware()
        {
            if (audioController == null)
                return;

            string summary;
            bool hasDev;
            bool? hwMute = audioController.QueryStatus(config.AppLanguage, out hasDev, out summary);
            hasAudioDevice = hasDev;
            activeDeviceSummary = summary;

            if (hwMute.HasValue)
            {
                isMuted = hwMute.Value;
                if (config.LastMuted != isMuted)
                {
                    config.LastMuted = isMuted;
                    config.Save();
                }
            }
            else
            {
                isMuted = config.LastMuted;
            }
        }

        private static void OnAudioDebounceTick(object sender, EventArgs e)
        {
            audioDebounceTimer.Stop();
            if (isExiting || audioController == null)
                return;

            audioController.ConfigureTarget(config.TargetMode, config.TargetDeviceId);
            SyncFromAudioHardware();
            UpdateTrayVisuals();
            RaiseStateChanged();
        }

        private static void ScheduleHardwareRefresh(bool rebindEndpoints)
        {
            if (isExiting || audioDebounceTimer == null)
                return;

            if (!rebindEndpoints)
            {
                SyncFromAudioHardware();
                UpdateTrayVisuals();
                RaiseStateChanged();
                return;
            }

            audioDebounceTimer.Stop();
            audioDebounceTimer.Start();
        }

        internal static void ApplyUpdatedConfig(bool hotkeyChanged, bool targetChanged, bool clickChanged, bool themeChanged, bool langChanged)
        {
            config.Save();

            if (targetChanged && audioController != null)
            {
                audioController.ConfigureTarget(config.TargetMode, config.TargetDeviceId);
                SyncFromAudioHardware();
            }

            if (hotkeyChanged)
            {
                UnregisterGlobalHotkey();
                RegisterGlobalHotkey();
            }

            if (clickChanged)
            {
                ApplyClickBehavior();
            }

            if (themeChanged)
            {
                ThemeManager.ApplyConfigTheme(config.Theme);
                if (trayMenu != null)
                {
                    trayMenu.BackColor = ThemeManager.Palette.CardBg;
                    trayMenu.ForeColor = ThemeManager.Palette.TextPrimary;
                    trayMenu.Invalidate();
                }
            }

            if (langChanged)
            {
                SyncFromAudioHardware();
            }

            UpdateTrayVisuals();
            RaiseStateChanged();
        }

        private static void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (config != null && config.Theme == AppTheme.System)
            {
                bool changed = ThemeManager.RefreshSystemTheme();
                if (changed)
                {
                    if (trayMenu != null)
                    {
                        trayMenu.BackColor = ThemeManager.Palette.CardBg;
                        trayMenu.ForeColor = ThemeManager.Palette.TextPrimary;
                        trayMenu.Invalidate();
                    }
                    RaiseStateChanged();
                }
            }
        }

        private static void RegisterGlobalHotkey()
        {
            hotkeyRegistered = false;
            hotkeyConflict = false;
            hotkeyLastError = 0;

            if (!config.HotkeyEnabled || config.HotkeyKey == Keys.None || messageWindow == null)
                return;

            uint modifiers = 0;
            if ((config.HotkeyModifiers & Keys.Control) == Keys.Control)
                modifiers |= MOD_CONTROL;
            if ((config.HotkeyModifiers & Keys.Shift) == Keys.Shift)
                modifiers |= MOD_SHIFT;
            if ((config.HotkeyModifiers & Keys.Alt) == Keys.Alt)
                modifiers |= MOD_ALT;

            bool ok = RegisterHotKey(messageWindow.Handle, HOTKEY_ID, modifiers | MOD_NOREPEAT, (uint)config.HotkeyKey);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            if (!ok && err != ERROR_HOTKEY_ALREADY_REGISTERED)
            {
                ok = RegisterHotKey(messageWindow.Handle, HOTKEY_ID, modifiers, (uint)config.HotkeyKey);
                err = ok ? 0 : Marshal.GetLastWin32Error();
            }

            hotkeyRegistered = ok;
            hotkeyLastError = err;
            hotkeyConflict = !ok && err == ERROR_HOTKEY_ALREADY_REGISTERED;
        }

        private static void UnregisterGlobalHotkey()
        {
            if (hotkeyRegistered && messageWindow != null && messageWindow.Handle != IntPtr.Zero)
            {
                try { UnregisterHotKey(messageWindow.Handle, HOTKEY_ID); } catch { }
            }
            hotkeyRegistered = false;
        }

        private static void UpdateTrayVisuals()
        {
            if (trayIcon == null)
                return;

            try
            {
                trayIcon.Icon = isMuted ? cachedIconOff : cachedIconOn;

                string tip = Translations.TrayTooltip(config.AppLanguage, isMuted, hasAudioDevice, activeDeviceSummary);
                if (tip.Length > 63)
                {
                    tip = tip.Substring(0, 60) + "...";
                }
                trayIcon.Text = tip;

                RefreshTrayMenuTexts();
            }
            catch
            {
            }
        }

        private static void RefreshTrayMenuTexts()
        {
            if (trayMenu == null)
                return;

            Language lang = config.AppLanguage;
            trayMenu.BackColor = ThemeManager.Palette.CardBg;
            trayMenu.ForeColor = ThemeManager.Palette.TextPrimary;

            string stateLabel = !hasAudioDevice
                ? Translations.NoMicDetected(lang)
                : (isMuted ? Translations.StatusMutedText(lang) : Translations.StatusLiveText(lang));
            statusHeaderItem.Text = "●  " + stateLabel;
            toggleMenuItem.Text = isMuted ? Translations.UnmuteMicrophone(lang) : Translations.MuteMicrophone(lang);
            toggleMenuItem.Enabled = hasAudioDevice;
            openCenterItem.Text = Translations.OpenControlCenter(lang);
            exitMenuItem.Text = Translations.Exit(lang);
        }

        private static void RaiseStateChanged()
        {
            EventHandler handler = StateChanged;
            if (handler != null)
            {
                handler(null, EventArgs.Empty);
            }
        }

        internal static void ExitApplication()
        {
            if (isExiting)
                return;
            isExiting = true;

            CleanupResources();
            Application.Exit();
        }

        private static void OnApplicationExit(object sender, EventArgs e)
        {
            isExiting = true;
            CleanupResources();
        }

        private static void CleanupResources()
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;

            if (audioDebounceTimer != null)
            {
                try { audioDebounceTimer.Stop(); audioDebounceTimer.Dispose(); } catch { }
                audioDebounceTimer = null;
            }

            UnregisterGlobalHotkey();

            if (controlCenterForm != null)
            {
                try
                {
                    if (!controlCenterForm.IsDisposed)
                        controlCenterForm.ForceClose();
                }
                catch { }
                controlCenterForm = null;
            }

            if (audioController != null)
            {
                try { audioController.Dispose(); } catch { }
                audioController = null;
            }

            if (soundPlayer != null)
            {
                try { soundPlayer.Stop(); soundPlayer.Dispose(); } catch { }
                soundPlayer = null;
            }

            if (trayIcon != null)
            {
                try
                {
                    trayIcon.Visible = false;
                    trayIcon.Dispose();
                }
                catch { }
                trayIcon = null;
            }

            if (trayMenu != null)
            {
                try { trayMenu.Dispose(); } catch { }
                trayMenu = null;
            }

            if (cachedIconOn != null)
            {
                try { cachedIconOn.Dispose(); } catch { }
                cachedIconOn = null;
            }

            if (cachedIconOff != null)
            {
                try { cachedIconOff.Dispose(); } catch { }
                cachedIconOff = null;
            }

            if (messageWindow != null)
            {
                try { messageWindow.DestroyHandle(); } catch { }
                messageWindow = null;
            }

            if (registeredShowWait != null && showUiEvent != null)
            {
                try { registeredShowWait.Unregister(null); } catch { }
                registeredShowWait = null;
            }

            if (showUiEvent != null)
            {
                try { showUiEvent.Close(); } catch { }
                showUiEvent = null;
            }

            if (instanceMutex != null)
            {
                try { instanceMutex.ReleaseMutex(); } catch { }
                try { instanceMutex.Close(); } catch { }
                instanceMutex = null;
            }
        }

        private sealed class MessageReceiverWindow : NativeWindow
        {
            public MessageReceiverWindow()
            {
                CreateParams cp = new CreateParams();
                cp.Caption = "MicMute2MessageReceiver";
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY)
                {
                    ToggleMic();
                    return;
                }
                if (m.Msg == WM_APP_SHOW_UI)
                {
                    ShowControlCenter();
                    return;
                }
                if (m.Msg == WM_APP_AUDIO_NOTIFY)
                {
                    ScheduleHardwareRefresh(false);
                    return;
                }
                if (m.Msg == WM_APP_DEVICE_NOTIFY)
                {
                    ScheduleHardwareRefresh(true);
                    return;
                }

                base.WndProc(ref m);
            }
        }
    }

    // =========================================================================
    // Core Audio (WASAPI) Engine with 2-Way Windows Mute & Device Sync
    // =========================================================================
    internal sealed class CoreAudioController : IMMNotificationClient, IAudioEndpointVolumeCallback, IDisposable
    {
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int eCommunications = 2;
        private const int DEVICE_STATE_ACTIVE = 0x00000001;
        private const int CLSCTX_ALL = 23;
        private const int STGM_READ = 0;

        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid IID_IAudioMeterInformation = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
        private static readonly PropertyKey PKEY_Device_FriendlyName = new PropertyKey
        {
            fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
            pid = 14
        };

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private readonly IntPtr notifyHwnd;
        private readonly int msgAudioChanged;
        private readonly int msgDeviceChanged;
        private Guid appEventContext = Guid.NewGuid();

        private IMMDeviceEnumerator enumerator;
        private bool enumeratorCallbackRegistered;
        private readonly List<IAudioEndpointVolume> subscribedVolumes = new List<IAudioEndpointVolume>();
        private IAudioMeterInformation activeMeter;

        private MicTargetMode targetMode = MicTargetMode.Default;
        private string targetDeviceId = "";
        private bool disposed;

        public CoreAudioController(IntPtr hwnd, int audioMsg, int deviceMsg)
        {
            notifyHwnd = hwnd;
            msgAudioChanged = audioMsg;
            msgDeviceChanged = deviceMsg;

            EnsureEnumerator();
        }

        private void EnsureEnumerator()
        {
            if (enumerator != null || disposed)
                return;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = enumerator.RegisterEndpointNotificationCallback(this);
                enumeratorCallbackRegistered = (hr == 0);
            }
            catch
            {
                enumerator = null;
            }
        }

        public void ConfigureTarget(MicTargetMode mode, string specificId)
        {
            targetMode = mode;
            targetDeviceId = specificId ?? "";
            RebindSubscriptions();
        }

        private void RebindSubscriptions()
        {
            UnsubscribeVolumes();
            EnsureEnumerator();
            if (enumerator == null)
                return;

            List<IMMDevice> targets = ResolveTargetDevices();
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    IMMDevice dev = targets[i];
                    try
                    {
                        object volObj;
                        Guid iidVol = IID_IAudioEndpointVolume;
                        if (dev.Activate(ref iidVol, CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
                        {
                            IAudioEndpointVolume vol = (IAudioEndpointVolume)volObj;
                            vol.RegisterControlChangeNotify(this);
                            subscribedVolumes.Add(vol);
                        }

                        if (activeMeter == null)
                        {
                            object meterObj;
                            Guid iidMeter = IID_IAudioMeterInformation;
                            if (dev.Activate(ref iidMeter, CLSCTX_ALL, IntPtr.Zero, out meterObj) == 0 && meterObj != null)
                            {
                                activeMeter = (IAudioMeterInformation)meterObj;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            finally
            {
                ReleaseDevices(targets);
            }
        }

        private void UnsubscribeVolumes()
        {
            for (int i = 0; i < subscribedVolumes.Count; i++)
            {
                IAudioEndpointVolume vol = subscribedVolumes[i];
                if (vol != null)
                {
                    try { vol.UnregisterControlChangeNotify(this); } catch { }
                    try { Marshal.ReleaseComObject(vol); } catch { }
                }
            }
            subscribedVolumes.Clear();

            if (activeMeter != null)
            {
                try { Marshal.ReleaseComObject(activeMeter); } catch { }
                activeMeter = null;
            }
        }

        public List<AudioDeviceInfo> GetActiveCaptureDevices()
        {
            List<AudioDeviceInfo> list = new List<AudioDeviceInfo>();
            EnsureEnumerator();
            if (enumerator == null)
                return list;

            string defaultConsoleId = GetDefaultDeviceId(eConsole);
            string defaultCommsId = GetDefaultDeviceId(eCommunications);

            IMMDeviceCollection collection = null;
            try
            {
                if (enumerator.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out collection) != 0 || collection == null)
                    return list;

                uint count;
                if (collection.GetCount(out count) != 0)
                    return list;

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (collection.Item(i, out dev) == 0 && dev != null)
                        {
                            string id;
                            if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id))
                                continue;

                            string name = ReadFriendlyName(dev);
                            list.Add(new AudioDeviceInfo
                            {
                                Id = id,
                                Name = string.IsNullOrEmpty(name) ? "Microphone" : name,
                                IsDefaultConsole = string.Equals(id, defaultConsoleId, StringComparison.OrdinalIgnoreCase),
                                IsDefaultComms = string.Equals(id, defaultCommsId, StringComparison.OrdinalIgnoreCase)
                            });
                        }
                    }
                    finally
                    {
                        if (dev != null)
                            try { Marshal.ReleaseComObject(dev); } catch { }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (collection != null)
                    try { Marshal.ReleaseComObject(collection); } catch { }
            }

            return list;
        }

        private string GetDefaultDeviceId(int role)
        {
            if (enumerator == null)
                return "";

            IMMDevice dev = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(eCapture, role, out dev) == 0 && dev != null)
                {
                    string id;
                    if (dev.GetId(out id) == 0 && id != null)
                        return id;
                }
            }
            catch
            {
            }
            finally
            {
                if (dev != null)
                    try { Marshal.ReleaseComObject(dev); } catch { }
            }

            return "";
        }

        private List<IMMDevice> ResolveTargetDevices()
        {
            List<IMMDevice> result = new List<IMMDevice>();
            if (enumerator == null)
                return result;

            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (targetMode == MicTargetMode.Specific && !string.IsNullOrEmpty(targetDeviceId))
            {
                IMMDevice specific = null;
                try
                {
                    if (enumerator.GetDevice(targetDeviceId, out specific) == 0 && specific != null)
                    {
                        int state;
                        if (specific.GetState(out state) == 0 && (state & DEVICE_STATE_ACTIVE) != 0)
                        {
                            result.Add(specific);
                            return result;
                        }
                        Marshal.ReleaseComObject(specific);
                    }
                }
                catch
                {
                    if (specific != null)
                        try { Marshal.ReleaseComObject(specific); } catch { }
                }
            }

            if (targetMode == MicTargetMode.AllActive)
            {
                IMMDeviceCollection collection = null;
                try
                {
                    if (enumerator.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out collection) == 0 && collection != null)
                    {
                        uint count;
                        if (collection.GetCount(out count) == 0)
                        {
                            for (uint i = 0; i < count; i++)
                            {
                                IMMDevice dev;
                                if (collection.Item(i, out dev) == 0 && dev != null)
                                {
                                    string id;
                                    if (dev.GetId(out id) == 0 && !string.IsNullOrEmpty(id) && seenIds.Add(id))
                                    {
                                        result.Add(dev);
                                    }
                                    else
                                    {
                                        Marshal.ReleaseComObject(dev);
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    if (collection != null)
                        try { Marshal.ReleaseComObject(collection); } catch { }
                }

                return result;
            }

            // Default mode (or fallback when a pinned specific device is unplugged): Console + Communications
            int[] roles = new int[] { eConsole, eCommunications };
            for (int i = 0; i < roles.Length; i++)
            {
                IMMDevice dev = null;
                try
                {
                    if (enumerator.GetDefaultAudioEndpoint(eCapture, roles[i], out dev) == 0 && dev != null)
                    {
                        string id;
                        if (dev.GetId(out id) == 0 && !string.IsNullOrEmpty(id) && seenIds.Add(id))
                        {
                            result.Add(dev);
                        }
                        else
                        {
                            Marshal.ReleaseComObject(dev);
                        }
                    }
                }
                catch
                {
                    if (dev != null)
                        try { Marshal.ReleaseComObject(dev); } catch { }
                }
            }

            return result;
        }

        private static void ReleaseDevices(List<IMMDevice> devices)
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] != null)
                {
                    try { Marshal.ReleaseComObject(devices[i]); } catch { }
                }
            }
        }

        private static string ReadFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null)
                    return "";

                PropertyKey key = PKEY_Device_FriendlyName;
                PropVariant pv;
                if (store.GetValue(ref key, out pv) == 0)
                {
                    try
                    {
                        if (pv.vt == 31 && pv.p != IntPtr.Zero)
                        {
                            return Marshal.PtrToStringUni(pv.p) ?? "";
                        }
                    }
                    finally
                    {
                        PropVariantClear(ref pv);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (store != null)
                    try { Marshal.ReleaseComObject(store); } catch { }
            }

            return "";
        }

        public bool? GetMute()
        {
            bool hasDev;
            string summary;
            return QueryStatus(Language.English, out hasDev, out summary);
        }

        public bool? QueryStatus(Language lang, out bool hasDevice, out string summary)
        {
            hasDevice = false;
            summary = Translations.NoMicDetected(lang);

            EnsureEnumerator();
            if (enumerator == null)
                return null;

            List<IMMDevice> targets = ResolveTargetDevices();
            if (targets.Count == 0)
                return null;

            try
            {
                hasDevice = true;
                string primaryName = ReadFriendlyName(targets[0]);
                if (string.IsNullOrEmpty(primaryName))
                    primaryName = "Microphone";

                if (targetMode == MicTargetMode.AllActive && targets.Count > 1)
                {
                    summary = Translations.AllMicsActiveSummary(lang, targets.Count);
                }
                else if (targets.Count > 1)
                {
                    summary = primaryName + " (+Comms)";
                }
                else
                {
                    summary = primaryName;
                }

                bool allMuted = true;
                bool anyRead = false;

                for (int i = 0; i < targets.Count; i++)
                {
                    object volObj = null;
                    try
                    {
                        Guid iidVol = IID_IAudioEndpointVolume;
                        if (targets[i].Activate(ref iidVol, CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
                        {
                            IAudioEndpointVolume vol = (IAudioEndpointVolume)volObj;
                            bool muted;
                            if (vol.GetMute(out muted) == 0)
                            {
                                anyRead = true;
                                if (!muted)
                                    allMuted = false;
                            }
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        if (volObj != null)
                            try { Marshal.ReleaseComObject(volObj); } catch { }
                    }
                }

                return anyRead ? (bool?)allMuted : null;
            }
            finally
            {
                ReleaseDevices(targets);
            }
        }

        public bool SetMute(bool mute)
        {
            EnsureEnumerator();
            if (enumerator == null)
                return false;

            List<IMMDevice> targets = ResolveTargetDevices();
            if (targets.Count == 0)
                return false;

            bool anySuccess = false;
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    object volObj = null;
                    try
                    {
                        Guid iidVol = IID_IAudioEndpointVolume;
                        if (targets[i].Activate(ref iidVol, CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
                        {
                            IAudioEndpointVolume vol = (IAudioEndpointVolume)volObj;
                            Guid ctx = appEventContext;
                            if (vol.SetMute(mute, ref ctx) == 0)
                            {
                                anySuccess = true;
                            }
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        if (volObj != null)
                            try { Marshal.ReleaseComObject(volObj); } catch { }
                    }
                }
            }
            finally
            {
                ReleaseDevices(targets);
            }

            return anySuccess;
        }

        public float GetPeakValue()
        {
            if (activeMeter == null)
                return 0f;

            try
            {
                float peak;
                if (activeMeter.GetPeakValue(out peak) == 0)
                {
                    if (peak < 0f) return 0f;
                    if (peak > 1f) return 1f;
                    return peak;
                }
            }
            catch
            {
            }

            return 0f;
        }

        // IAudioEndpointVolumeCallback (fires on Core Audio worker thread)
        public int OnNotify(IntPtr pNotifyData)
        {
            if (!disposed && pNotifyData != IntPtr.Zero && notifyHwnd != IntPtr.Zero)
            {
                try
                {
                    Guid ctx = (Guid)Marshal.PtrToStructure(pNotifyData, typeof(Guid));
                    if (ctx != appEventContext)
                    {
                        PostMessage(notifyHwnd, msgAudioChanged, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                catch
                {
                }
            }
            return 0;
        }

        // IMMNotificationClient (fires on Core Audio worker thread)
        public int OnDeviceStateChanged(string pwstrDeviceId, int dwNewState)
        {
            PostDeviceChanged();
            return 0;
        }

        public int OnDeviceAdded(string pwstrDeviceId)
        {
            PostDeviceChanged();
            return 0;
        }

        public int OnDeviceRemoved(string pwstrDeviceId)
        {
            PostDeviceChanged();
            return 0;
        }

        public int OnDefaultDeviceChanged(int flow, int role, string pwstrDefaultDeviceId)
        {
            if (flow == eCapture)
            {
                PostDeviceChanged();
            }
            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
            if (key.pid == PKEY_Device_FriendlyName.pid && key.fmtid == PKEY_Device_FriendlyName.fmtid)
            {
                PostDeviceChanged();
            }
            return 0;
        }

        private void PostDeviceChanged()
        {
            if (!disposed && notifyHwnd != IntPtr.Zero)
            {
                PostMessage(notifyHwnd, msgDeviceChanged, IntPtr.Zero, IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            UnsubscribeVolumes();

            if (enumerator != null)
            {
                if (enumeratorCallbackRegistered)
                {
                    try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                    enumeratorCallbackRegistered = false;
                }
                try { Marshal.ReleaseComObject(enumerator); } catch { }
                enumerator = null;
            }
        }
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr p;
        public int p2;
    }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig]
        int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, int dwNewState);
        [PreserveSig]
        int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig]
        int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig]
        int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string pwstrDefaultDeviceId);
        [PreserveSig]
        int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PropertyKey key);
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig]
        int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint pcDevices);
        [PreserveSig]
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig]
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig]
        int GetState(out int pdwState);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);
        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant propvar);
        [PreserveSig]
        int Commit();
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(IntPtr pNotifyData);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig]
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig]
        int GetChannelCount(out uint pnChannelCount);
        [PreserveSig]
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig]
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig]
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        [PreserveSig]
        int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
        [PreserveSig]
        int VolumeStepUp(ref Guid pguidEventContext);
        [PreserveSig]
        int VolumeStepDown(ref Guid pguidEventContext);
        [PreserveSig]
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        [PreserveSig]
        int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float pfPeak);
        [PreserveSig]
        int GetMeteringChannelCount(out uint pnChannelCount);
        [PreserveSig]
        int GetChannelsPeakValues(uint u32ChannelCount, [Out] float[] afPeakValues);
        [PreserveSig]
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
    }

    // =========================================================================
    // Configuration & Autostart Management
    // =========================================================================
    public sealed class Config
    {
        public bool HotkeyEnabled { get; set; }
        public Keys HotkeyKey { get; set; }
        public Keys HotkeyModifiers { get; set; }
        public bool UseDefaultState { get; set; }
        public bool DefaultMutedState { get; set; }
        public bool UseDoubleClick { get; set; }
        public Language AppLanguage { get; set; }
        public bool SoundEnabled { get; set; }
        public AppTheme Theme { get; set; }
        public MicTargetMode TargetMode { get; set; }
        public string TargetDeviceId { get; set; }
        public bool LastMuted { get; set; }

        private static readonly string configFile = Path.Combine(
            Path.GetDirectoryName(Application.ExecutablePath),
            "MicMuteConfig.txt");

        public Config()
        {
            HotkeyEnabled = true;
            HotkeyKey = Keys.F13;
            HotkeyModifiers = Keys.None;
            UseDefaultState = false;
            DefaultMutedState = true;
            UseDoubleClick = false;
            AppLanguage = Language.English;
            SoundEnabled = true;
            Theme = AppTheme.System;
            TargetMode = MicTargetMode.Default;
            TargetDeviceId = "";
            LastMuted = false;
        }

        public static Config Load()
        {
            Config cfg = new Config();
            if (!File.Exists(configFile))
                return cfg;

            try
            {
                string[] lines = File.ReadAllLines(configFile);
                for (int i = 0; i < lines.Length; i++)
                {
                    string raw = lines[i].Trim();
                    if (raw.Length == 0 || raw.StartsWith("#"))
                        continue;

                    int eq = raw.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string key = raw.Substring(0, eq).Trim().ToUpperInvariant();
                    string val = raw.Substring(eq + 1).Trim();

                    bool b;
                    if (key == "HOTKEY_ENABLED" && bool.TryParse(val, out b))
                        cfg.HotkeyEnabled = b;
                    else if (key == "HOTKEY_KEY")
                    {
                        Keys k;
                        if (Enum.TryParse(val, true, out k))
                            cfg.HotkeyKey = k;
                    }
                    else if (key == "HOTKEY_MODIFIERS")
                    {
                        Keys m;
                        if (Enum.TryParse(val, true, out m))
                            cfg.HotkeyModifiers = m;
                    }
                    else if (key == "USE_DEFAULT_STATE" && bool.TryParse(val, out b))
                        cfg.UseDefaultState = b;
                    else if (key == "DEFAULT_MUTED_STATE" && bool.TryParse(val, out b))
                        cfg.DefaultMutedState = b;
                    else if (key == "USE_DOUBLE_CLICK" && bool.TryParse(val, out b))
                        cfg.UseDoubleClick = b;
                    else if (key == "LANGUAGE")
                    {
                        Language lang;
                        if (Enum.TryParse(val, true, out lang))
                            cfg.AppLanguage = lang;
                    }
                    else if (key == "SOUND_ENABLED" && bool.TryParse(val, out b))
                        cfg.SoundEnabled = b;
                    else if (key == "THEME")
                    {
                        AppTheme th;
                        if (Enum.TryParse(val, true, out th))
                            cfg.Theme = th;
                    }
                    else if (key == "TARGET_MODE")
                    {
                        MicTargetMode tm;
                        if (Enum.TryParse(val, true, out tm))
                            cfg.TargetMode = tm;
                    }
                    else if (key == "TARGET_DEVICE_ID")
                        cfg.TargetDeviceId = val;
                    else if (key == "MUTED" && bool.TryParse(val, out b))
                        cfg.LastMuted = b;
                }
            }
            catch
            {
            }

            return cfg;
        }

        public void Save()
        {
            try
            {
                string[] lines = new string[]
                {
                    "HOTKEY_ENABLED=" + HotkeyEnabled,
                    "HOTKEY_KEY=" + HotkeyKey,
                    "HOTKEY_MODIFIERS=" + HotkeyModifiers,
                    "USE_DEFAULT_STATE=" + UseDefaultState,
                    "DEFAULT_MUTED_STATE=" + DefaultMutedState,
                    "USE_DOUBLE_CLICK=" + UseDoubleClick,
                    "LANGUAGE=" + AppLanguage,
                    "SOUND_ENABLED=" + SoundEnabled,
                    "THEME=" + Theme,
                    "TARGET_MODE=" + TargetMode,
                    "TARGET_DEVICE_ID=" + (TargetDeviceId ?? ""),
                    "MUTED=" + LastMuted.ToString().ToUpperInvariant()
                };

                File.WriteAllLines(configFile, lines);
            }
            catch
            {
            }
        }
    }

    internal static class AutostartManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "MicMute2";
        private const string TaskName = "MicMute2_Autostart";

        public static bool IsEnabled(bool isElevated)
        {
            if (IsRegistryEnabled())
                return true;
            if (isElevated && IsScheduledTaskEnabled())
                return true;
            return false;
        }

        private static bool IsRegistryEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                        return false;
                    string val = key.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsScheduledTaskEnabled()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", "/Query /TN \"" + TaskName + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(2500);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enable, bool isElevated)
        {
            string exe = Application.ExecutablePath;
            try
            {
                if (!enable)
                {
                    try
                    {
                        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                        {
                            if (key != null)
                                key.DeleteValue(ValueName, false);
                        }
                    }
                    catch { }

                    if (isElevated)
                    {
                        RunSchtasks("/Delete /TN \"" + TaskName + "\" /F");
                    }
                    return true;
                }

                if (isElevated)
                {
                    // Remove plain HKCU Run entry if present and register elevated logon task
                    try
                    {
                        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                        {
                            if (key != null)
                                key.DeleteValue(ValueName, false);
                        }
                    }
                    catch { }

                    string escapedExe = "\\\"" + exe + "\\\"";
                    if (RunSchtasks("/Create /TN \"" + TaskName + "\" /TR \"" + escapedExe + "\" /SC ONLOGON /RL HIGHEST /F"))
                        return true;
                }

                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null)
                        return false;
                    key.SetValue(ValueName, "\"" + exe + "\"");
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool RunSchtasks(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", arguments)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(3500);
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    // =========================================================================
    // Localization (English & German)
    // =========================================================================
    internal static class Translations
    {
        public static string TrayTooltip(Language lang, bool muted, bool hasDevice, string deviceName)
        {
            if (!hasDevice)
                return "MicMute: " + NoMicDetected(lang);

            string state = muted
                ? (lang == Language.German ? "Stumm" : "Muted")
                : (lang == Language.German ? "Aktiv" : "Live");

            if (!string.IsNullOrEmpty(deviceName))
                return string.Format("MicMute: {0} ({1})", state, deviceName);

            return string.Format("MicMute: {0}", state);
        }

        public static string NoMicDetected(Language lang)
        {
            return lang == Language.German ? "Kein Mikrofon erkannt" : "No microphone detected";
        }

        public static string AllMicsActiveSummary(Language lang, int count)
        {
            return lang == Language.German
                ? string.Format("Alle aktiven Mikrofone ({0})", count)
                : string.Format("All active microphones ({0})", count);
        }

        public static string StatusLiveBadge(Language lang)
        {
            return lang == Language.German ? "AKTIV" : "LIVE";
        }

        public static string StatusMutedBadge(Language lang)
        {
            return lang == Language.German ? "STUMM" : "MUTED";
        }

        public static string StatusOfflineBadge(Language lang)
        {
            return lang == Language.German ? "KEIN GERÄT" : "NO DEVICE";
        }

        public static string StatusLiveText(Language lang)
        {
            return lang == Language.German ? "Mikrofon ist aktiv" : "Microphone is live";
        }

        public static string StatusMutedText(Language lang)
        {
            return lang == Language.German ? "Mikrofon ist stumm" : "Microphone is muted";
        }

        public static string MuteMicrophone(Language lang)
        {
            return lang == Language.German ? "Mikrofon stummschalten" : "Mute Microphone";
        }

        public static string UnmuteMicrophone(Language lang)
        {
            return lang == Language.German ? "Mikrofon aktivieren" : "Unmute Microphone";
        }

        public static string MuteButtonShort(Language lang)
        {
            return lang == Language.German ? "Stummschalten" : "Mute Mic";
        }

        public static string UnmuteButtonShort(Language lang)
        {
            return lang == Language.German ? "Aktivieren" : "Unmute Mic";
        }

        public static string OpenControlCenter(Language lang)
        {
            return lang == Language.German ? "Control Center öffnen..." : "Open Control Center...";
        }

        public static string Exit(Language lang)
        {
            return lang == Language.German ? "Beenden" : "Exit";
        }

        public static string WindowTitle(Language lang)
        {
            return lang == Language.German ? "MicMute 2 — Control Center" : "MicMute 2 — Control Center";
        }

        public static string AdminBadge(Language lang)
        {
            return lang == Language.German ? "ADMIN" : "ADMIN";
        }

        public static string AdminTooltip(Language lang)
        {
            return lang == Language.German
                ? "Läuft mit Administratorrechten (Hotkeys funktionieren auch in Anti-Cheat-Spielen)"
                : "Running as Administrator (global hotkeys work across elevated anti-cheat games)";
        }

        public static string TargetLabel(Language lang)
        {
            return lang == Language.German ? "Zielgerät" : "Target";
        }

        public static string InputLevelLabel(Language lang)
        {
            return lang == Language.German ? "Pegel" : "Input";
        }

        public static string TargetDefaultOption(Language lang)
        {
            return lang == Language.German
                ? "Standardmikrofon (System + Kommunikation)"
                : "Default Microphone (System + Comms)";
        }

        public static string TargetAllOption(Language lang)
        {
            return lang == Language.German
                ? "Alle aktiven Mikrofone"
                : "All Active Microphones";
        }

        public static string SectionGlobalHotkey(Language lang)
        {
            return lang == Language.German ? "Globaler Hotkey" : "Global Hotkey";
        }

        public static string ClearButton(Language lang)
        {
            return lang == Language.German ? "Löschen" : "Clear";
        }

        public static string HotkeyDisabled(Language lang)
        {
            return lang == Language.German ? "Hotkey deaktiviert" : "Hotkey disabled";
        }

        public static string ClickHerePress(Language lang)
        {
            return lang == Language.German
                ? "Hier klicken & Taste drücken (z. B. F13)..."
                : "Click here & press a key (e.g. F13)...";
        }

        public static string HotkeyHint(Language lang)
        {
            return lang == Language.German
                ? "Ins Feld klicken und Taste/Kombination drücken (Entf zum Löschen)"
                : "Click the shortcut box and press any key or combo (Backspace/Del to clear)";
        }

        public static string HotkeyConflictWarning(Language lang)
        {
            return lang == Language.German
                ? "⚠ Tastenkombination wird bereits von einer anderen App verwendet"
                : "⚠ Shortcut is already registered by another application";
        }

        public static string SectionAudioStartup(Language lang)
        {
            return lang == Language.German ? "Audio & Programmstart" : "Audio & Startup";
        }

        public static string SoundFeedbackLabel(Language lang)
        {
            return lang == Language.German ? "Sound-Feedback (WAV-Töne)" : "Sound feedback (WAV cues)";
        }

        public static string SoundMissingNote(Language lang)
        {
            return lang == Language.German ? "Sound-Feedback (WAV fehlt)" : "Sound feedback (WAV missing)";
        }

        public static string TestSoundButton(Language lang)
        {
            return lang == Language.German ? "▶ Test" : "▶ Test";
        }

        public static string StartupStateLabel(Language lang)
        {
            return lang == Language.German ? "Status beim Start setzen" : "Set mic state on startup";
        }

        public static string SegMuted(Language lang)
        {
            return lang == Language.German ? "Stumm" : "Muted";
        }

        public static string SegLive(Language lang)
        {
            return lang == Language.German ? "Aktiv" : "Live";
        }

        public static string AutostartLabel(Language lang, bool isElevated)
        {
            if (isElevated)
                return lang == Language.German ? "Mit Windows starten (Admin-Aufgabe)" : "Start with Windows (Admin task)";
            return lang == Language.German ? "Mit Windows starten" : "Start with Windows";
        }

        public static string SectionAppearanceTray(Language lang)
        {
            return lang == Language.German ? "Darstellung & Tray" : "Appearance & Tray";
        }

        public static string TrayClickLabel(Language lang)
        {
            return lang == Language.German ? "Tray-Icon Klick" : "Tray icon click";
        }

        public static string SegSingleClick(Language lang)
        {
            return lang == Language.German ? "Einfach" : "Single";
        }

        public static string SegDoubleClick(Language lang)
        {
            return lang == Language.German ? "Doppelt" : "Double";
        }

        public static string ThemeLabel(Language lang)
        {
            return lang == Language.German ? "Design" : "Theme";
        }

        public static string SegSystem(Language lang)
        {
            return lang == Language.German ? "System" : "System";
        }

        public static string SegDark(Language lang)
        {
            return lang == Language.German ? "Dunkel" : "Dark";
        }

        public static string SegLight(Language lang)
        {
            return lang == Language.German ? "Hell" : "Light";
        }

        public static string LanguageLabel(Language lang)
        {
            return lang == Language.German ? "Sprache" : "Language";
        }

        public static string SupportLink(Language lang)
        {
            return lang == Language.German ? "♥ Unterstützen" : "♥ Support";
        }

        public static string SupportTooltip(Language lang)
        {
            return lang == Language.German
                ? "Einen Kaffee für Avici Labs NZ ausgeben (ko-fi.com/avicilabs)"
                : "Buy a Coffee for Avici Labs NZ (ko-fi.com/avicilabs)";
        }
    }

    // =========================================================================
    // Fluent Theme & Windows 11 DWM Integration
    // =========================================================================
    internal sealed class ThemePalette
    {
        public bool IsDark;
        public Color WindowBg;
        public Color CardBg;
        public Color CardHoverBg;
        public Color CardBorder;
        public Color InputBg;
        public Color SegmentTrackBg;
        public Color SegmentSelectedBg;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color TextMuted;
        public Color Accent;
        public Color AccentHover;
        public Color LivePrimary;
        public Color LiveSoftBg;
        public Color LiveBorder;
        public Color MutedPrimary;
        public Color MutedSoftBg;
        public Color MutedBorder;
        public Color Warning;
        public Color SwitchOffBg;
        public Color SwitchOffKnob;
    }

    internal static class ThemeManager
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static readonly ThemePalette DarkPalette = new ThemePalette
        {
            IsDark = true,
            WindowBg = Color.FromArgb(24, 26, 32),
            CardBg = Color.FromArgb(34, 37, 46),
            CardHoverBg = Color.FromArgb(42, 46, 58),
            CardBorder = Color.FromArgb(50, 56, 70),
            InputBg = Color.FromArgb(20, 22, 28),
            SegmentTrackBg = Color.FromArgb(21, 23, 29),
            SegmentSelectedBg = Color.FromArgb(52, 58, 74),
            TextPrimary = Color.FromArgb(243, 244, 246),
            TextSecondary = Color.FromArgb(162, 170, 184),
            TextMuted = Color.FromArgb(110, 118, 133),
            Accent = Color.FromArgb(59, 130, 246),
            AccentHover = Color.FromArgb(96, 165, 250),
            LivePrimary = Color.FromArgb(16, 185, 129),
            LiveSoftBg = Color.FromArgb(21, 49, 41),
            LiveBorder = Color.FromArgb(28, 92, 71),
            MutedPrimary = Color.FromArgb(239, 68, 68),
            MutedSoftBg = Color.FromArgb(56, 27, 33),
            MutedBorder = Color.FromArgb(112, 42, 52),
            Warning = Color.FromArgb(245, 158, 11),
            SwitchOffBg = Color.FromArgb(55, 61, 75),
            SwitchOffKnob = Color.FromArgb(198, 204, 216)
        };

        public static readonly ThemePalette LightPalette = new ThemePalette
        {
            IsDark = false,
            WindowBg = Color.FromArgb(243, 245, 249),
            CardBg = Color.FromArgb(255, 255, 255),
            CardHoverBg = Color.FromArgb(247, 249, 252),
            CardBorder = Color.FromArgb(223, 229, 238),
            InputBg = Color.FromArgb(241, 245, 249),
            SegmentTrackBg = Color.FromArgb(231, 236, 243),
            SegmentSelectedBg = Color.FromArgb(255, 255, 255),
            TextPrimary = Color.FromArgb(17, 24, 39),
            TextSecondary = Color.FromArgb(75, 85, 99),
            TextMuted = Color.FromArgb(132, 142, 158),
            Accent = Color.FromArgb(37, 99, 235),
            AccentHover = Color.FromArgb(29, 78, 216),
            LivePrimary = Color.FromArgb(5, 150, 105),
            LiveSoftBg = Color.FromArgb(234, 251, 244),
            LiveBorder = Color.FromArgb(156, 238, 205),
            MutedPrimary = Color.FromArgb(220, 38, 38),
            MutedSoftBg = Color.FromArgb(254, 240, 240),
            MutedBorder = Color.FromArgb(250, 192, 192),
            Warning = Color.FromArgb(217, 119, 6),
            SwitchOffBg = Color.FromArgb(203, 213, 225),
            SwitchOffKnob = Color.FromArgb(255, 255, 255)
        };

        public static ThemePalette Palette { get; private set; }
        private static AppTheme activeMode = AppTheme.System;

        public static void Initialize()
        {
            Palette = IsWindowsInDarkMode() ? DarkPalette : LightPalette;
        }

        public static void ApplyConfigTheme(AppTheme mode)
        {
            activeMode = mode;
            if (mode == AppTheme.Dark)
                Palette = DarkPalette;
            else if (mode == AppTheme.Light)
                Palette = LightPalette;
            else
                Palette = IsWindowsInDarkMode() ? DarkPalette : LightPalette;
        }

        public static bool RefreshSystemTheme()
        {
            if (activeMode != AppTheme.System)
                return false;

            bool shouldBeDark = IsWindowsInDarkMode();
            if (Palette.IsDark != shouldBeDark)
            {
                Palette = shouldBeDark ? DarkPalette : LightPalette;
                return true;
            }
            return false;
        }

        private static bool IsWindowsInDarkMode()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            return ((int)val) == 0;
                        }
                    }
                }
            }
            catch
            {
            }
            return true;
        }

        public static void ApplyWindowChrome(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return;

            try
            {
                int useDark = Palette.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref useDark, sizeof(int));
                }

                int cornerPref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
            }
            catch
            {
            }
        }
    }

    internal static class GdiHelpers
    {
        public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0.5f || bounds.Width <= 1f || bounds.Height <= 1f)
            {
                path.AddRectangle(bounds);
                return path;
            }

            float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
            RectangleF arc = new RectangleF(bounds.X, bounds.Y, d, d);

            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - d;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - d;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, Brush brush, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRounded(Graphics g, Pen pen, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            {
                g.DrawPath(pen, path);
            }
        }
    }

    // =========================================================================
    // Custom Fluent Tray Menu Renderer
    // =========================================================================
    internal sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
    {
        public FluentMenuRenderer() : base(new FluentColorTable())
        {
            RoundedEdges = true;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            ThemePalette p = ThemeManager.Palette;
            using (SolidBrush b = new SolidBrush(p.CardBg))
            {
                e.Graphics.FillRectangle(b, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            ThemePalette p = ThemeManager.Palette;
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (Pen pen = new Pen(p.CardBorder))
            {
                e.Graphics.DrawRectangle(pen, r);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            if (e.Item.Selected && e.Item.Enabled)
            {
                RectangleF rf = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                using (SolidBrush b = new SolidBrush(p.CardHoverBg))
                {
                    GdiHelpers.FillRounded(e.Graphics, b, rf, 5f);
                }
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            ThemePalette p = ThemeManager.Palette;
            if (!e.Item.Enabled)
            {
                if (e.Item.Text != null && e.Item.Text.StartsWith("●"))
                {
                    e.TextColor = Program.HasAudioDevice
                        ? (Program.IsMuted ? p.MutedPrimary : p.LivePrimary)
                        : p.TextMuted;
                }
                else
                {
                    e.TextColor = p.TextMuted;
                }
            }
            else
            {
                e.TextColor = p.TextPrimary;
            }

            TextRenderer.DrawText(
                e.Graphics,
                e.Text,
                e.TextFont,
                e.TextRectangle,
                e.TextColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            ThemePalette p = ThemeManager.Palette;
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(p.CardBorder))
            {
                e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
            }
        }

        private sealed class FluentColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return ThemeManager.Palette.CardBg; } }
            public override Color MenuBorder { get { return ThemeManager.Palette.CardBorder; } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color ImageMarginGradientBegin { get { return ThemeManager.Palette.CardBg; } }
            public override Color ImageMarginGradientMiddle { get { return ThemeManager.Palette.CardBg; } }
            public override Color ImageMarginGradientEnd { get { return ThemeManager.Palette.CardBg; } }
        }
    }

    // =========================================================================
    // Custom Fluent UI Controls
    // =========================================================================
    internal class FluentCardPanel : Panel
    {
        public float CornerRadius { get; set; }
        public Color? CustomBg { get; set; }
        public Color? CustomBorder { get; set; }

        public FluentCardPanel()
        {
            CornerRadius = 10f;
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Palette;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : p.WindowBg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            Color bg = CustomBg.HasValue ? CustomBg.Value : p.CardBg;
            Color border = CustomBorder.HasValue ? CustomBorder.Value : p.CardBorder;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            using (SolidBrush b = new SolidBrush(bg))
            {
                GdiHelpers.FillRounded(e.Graphics, b, rect, CornerRadius);
            }
            using (Pen pen = new Pen(border, 1f))
            {
                GdiHelpers.DrawRounded(e.Graphics, pen, rect, CornerRadius);
            }

            base.OnPaint(e);
        }
    }

    internal sealed class FluentToggleSwitch : Control
    {
        private bool isChecked;
        private bool isHovered;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked != value)
                {
                    isChecked = value;
                    Invalidate();
                }
            }
        }

        public FluentToggleSwitch()
        {
            Cursor = Cursors.Hand;
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Selectable,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            isHovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            isHovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled)
                return;
            isChecked = !isChecked;
            Invalidate();
            if (CheckedChanged != null)
                CheckedChanged(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            float trackH = Height - 2f;
            float trackW = Width - 2f;
            RectangleF track = new RectangleF(1f, 1f, trackW, trackH);

            Color trackColor;
            if (!Enabled)
                trackColor = p.InputBg;
            else if (isChecked)
                trackColor = isHovered ? p.AccentHover : p.Accent;
            else
                trackColor = isHovered ? p.CardBorder : p.SwitchOffBg;

            using (SolidBrush b = new SolidBrush(trackColor))
            {
                GdiHelpers.FillRounded(e.Graphics, b, track, trackH / 2f);
            }

            if (!isChecked)
            {
                using (Pen borderPen = new Pen(p.CardBorder, 1f))
                {
                    GdiHelpers.DrawRounded(e.Graphics, borderPen, track, trackH / 2f);
                }
            }

            float pad = Math.Max(3f, trackH * 0.18f);
            float knobSize = trackH - pad * 2f;
            float knobX = isChecked ? (track.Right - pad - knobSize) : (track.Left + pad);
            float knobY = track.Top + pad;

            Color knobColor = isChecked ? Color.White : p.SwitchOffKnob;
            using (SolidBrush kb = new SolidBrush(knobColor))
            {
                e.Graphics.FillEllipse(kb, knobX, knobY, knobSize, knobSize);
            }
        }
    }

    internal sealed class FluentSegmentedControl : Control
    {
        private string[] items = new string[0];
        private int selectedIndex;
        private int hoverIndex = -1;

        public event EventHandler SelectedIndexChanged;

        public string[] Items
        {
            get { return items; }
            set
            {
                items = value ?? new string[0];
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (selectedIndex != value)
                {
                    selectedIndex = value;
                    Invalidate();
                }
            }
        }

        public FluentSegmentedControl()
        {
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitIndex(e.X);
            if (idx != hoverIndex)
            {
                hoverIndex = idx;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverIndex != -1)
            {
                hoverIndex = -1;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Enabled || e.Button != MouseButtons.Left)
                return;

            int idx = HitIndex(e.X);
            if (idx >= 0 && idx < items.Length && idx != selectedIndex)
            {
                selectedIndex = idx;
                Invalidate();
                if (SelectedIndexChanged != null)
                    SelectedIndexChanged(this, EventArgs.Empty);
            }
            base.OnMouseDown(e);
        }

        private int HitIndex(int x)
        {
            if (items == null || items.Length == 0 || Width <= 0)
                return -1;
            int idx = (x * items.Length) / Width;
            if (idx < 0) return 0;
            if (idx >= items.Length) return items.Length - 1;
            return idx;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            ThemePalette p = ThemeManager.Palette;

            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            using (SolidBrush trackBrush = new SolidBrush(p.SegmentTrackBg))
            {
                GdiHelpers.FillRounded(e.Graphics, trackBrush, outer, 6f);
            }
            using (Pen borderPen = new Pen(p.CardBorder, 1f))
            {
                GdiHelpers.DrawRounded(e.Graphics, borderPen, outer, 6f);
            }

            if (items == null || items.Length == 0)
                return;

            float segW = (Width - 6f) / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                RectangleF segRect = new RectangleF(3f + i * segW, 3f, segW, Height - 6f);
                bool sel = (i == selectedIndex);

                if (sel)
                {
                    Color pillBg = Enabled ? p.SegmentSelectedBg : p.InputBg;
                    using (SolidBrush sb = new SolidBrush(pillBg))
                    {
                        GdiHelpers.FillRounded(e.Graphics, sb, segRect, 4.5f);
                    }
                    using (Pen sp = new Pen(Enabled ? p.Accent : p.CardBorder, 1f))
                    {
                        GdiHelpers.DrawRounded(e.Graphics, sp, segRect, 4.5f);
                    }
                }
                else if (Enabled && i == hoverIndex)
                {
                    using (SolidBrush hb = new SolidBrush(p.CardHoverBg))
                    {
                        GdiHelpers.FillRounded(e.Graphics, hb, segRect, 4.5f);
                    }
                }

                Color textCol = !Enabled
                    ? p.TextMuted
                    : (sel ? p.TextPrimary : p.TextSecondary);

                Rectangle tr = Rectangle.Round(segRect);
                TextRenderer.DrawText(
                    e.Graphics,
                    items[i],
                    Font,
                    tr,
                    textCol,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal sealed class FluentButton : Control
    {
        private bool hovered;
        private bool pressed;

        public Color? CustomFill { get; set; }
        public Color? CustomHoverFill { get; set; }
        public Color? CustomTextColor { get; set; }
        public float CornerRadius { get; set; }

        public FluentButton()
        {
            CornerRadius = 7f;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold, GraphicsUnit.Point);
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Selectable,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (pressed) { pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            Color bg;
            Color fg;
            bool drawBorder = !CustomFill.HasValue;

            if (!Enabled)
            {
                bg = p.InputBg;
                fg = p.TextMuted;
                drawBorder = true;
            }
            else if (CustomFill.HasValue)
            {
                bg = hovered && CustomHoverFill.HasValue ? CustomHoverFill.Value : CustomFill.Value;
                fg = CustomTextColor.HasValue ? CustomTextColor.Value : Color.White;
            }
            else
            {
                bg = pressed ? p.SegmentTrackBg : (hovered ? p.CardHoverBg : p.InputBg);
                fg = CustomTextColor.HasValue ? CustomTextColor.Value : p.TextPrimary;
            }

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            using (SolidBrush b = new SolidBrush(bg))
            {
                GdiHelpers.FillRounded(e.Graphics, b, rect, CornerRadius);
            }

            if (drawBorder)
            {
                using (Pen pen = new Pen(p.CardBorder, 1f))
                {
                    GdiHelpers.DrawRounded(e.Graphics, pen, rect, CornerRadius);
                }
            }

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class FluentDropdown : Control
    {
        private bool hovered;
        private readonly ContextMenuStrip popupMenu;

        public sealed class OptionItem
        {
            public string Label;
            public MicTargetMode Mode;
            public string DeviceId;
        }

        private readonly List<OptionItem> options = new List<OptionItem>();
        private int selectedIndex;

        public event EventHandler SelectionChanged;

        public List<OptionItem> Options { get { return options; } }

        public OptionItem SelectedOption
        {
            get
            {
                if (selectedIndex >= 0 && selectedIndex < options.Count)
                    return options[selectedIndex];
                return null;
            }
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                selectedIndex = value;
                Invalidate();
            }
        }

        public FluentDropdown()
        {
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            popupMenu = new ContextMenuStrip
            {
                Renderer = new FluentMenuRenderer(),
                ShowImageMargin = false,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point)
            };

            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Selectable,
                true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && popupMenu != null)
            {
                popupMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Enabled || e.Button != MouseButtons.Left || options.Count == 0)
                return;

            ThemePalette p = ThemeManager.Palette;
            popupMenu.Items.Clear();
            popupMenu.BackColor = p.CardBg;
            popupMenu.ForeColor = p.TextPrimary;
            popupMenu.MinimumSize = new Size(Width, 0);

            for (int i = 0; i < options.Count; i++)
            {
                int captured = i;
                string prefix = (i == selectedIndex) ? "✓  " : "     ";
                ToolStripMenuItem item = new ToolStripMenuItem(prefix + options[i].Label);
                if (i == selectedIndex)
                {
                    item.Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold, GraphicsUnit.Point);
                }
                item.Click += delegate
                {
                    if (selectedIndex != captured)
                    {
                        selectedIndex = captured;
                        Invalidate();
                        if (SelectionChanged != null)
                            SelectionChanged(this, EventArgs.Empty);
                    }
                };
                popupMenu.Items.Add(item);

                if (i == 1 && options.Count > 2)
                {
                    popupMenu.Items.Add(new ToolStripSeparator());
                }
            }

            popupMenu.Show(this, new Point(0, Height + 2));
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            Color bg = hovered ? p.CardHoverBg : p.InputBg;

            using (SolidBrush b = new SolidBrush(bg))
            {
                GdiHelpers.FillRounded(e.Graphics, b, rect, 6f);
            }
            using (Pen pen = new Pen(hovered ? p.Accent : p.CardBorder, 1f))
            {
                GdiHelpers.DrawRounded(e.Graphics, pen, rect, 6f);
            }

            string text = (selectedIndex >= 0 && selectedIndex < options.Count)
                ? options[selectedIndex].Label
                : "";

            Rectangle textRect = new Rectangle(10, 0, Width - 32, Height);
            TextRenderer.DrawText(
                e.Graphics,
                text,
                Font,
                textRect,
                p.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Chevron arrow
            float cx = Width - 16f;
            float cy = Height / 2f - 1.5f;
            using (Pen chevronPen = new Pen(p.TextSecondary, 1.6f))
            {
                chevronPen.StartCap = LineCap.Round;
                chevronPen.EndCap = LineCap.Round;
                e.Graphics.DrawLines(chevronPen, new PointF[]
                {
                    new PointF(cx - 4f, cy),
                    new PointF(cx, cy + 4f),
                    new PointF(cx + 4f, cy)
                });
            }
        }
    }

    internal sealed class HotkeyCaptureBox : Control
    {
        private Keys key = Keys.None;
        private Keys modifiers = Keys.None;
        private bool hovered;

        public event EventHandler HotkeyChanged;

        public Keys HotkeyKey
        {
            get { return key; }
            set { key = value; Invalidate(); }
        }

        public Keys HotkeyModifiers
        {
            get { return modifiers; }
            set { modifiers = value; Invalidate(); }
        }

        public Language DisplayLanguage { get; set; }

        public HotkeyCaptureBox()
        {
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold, GraphicsUnit.Point);
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Selectable,
                true);
        }

        public void ClearHotkey()
        {
            if (key != Keys.None || modifiers != Keys.None)
            {
                key = Keys.None;
                modifiers = Keys.None;
                Invalidate();
                if (HotkeyChanged != null)
                    HotkeyChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Enabled)
                Focus();
            base.OnMouseDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Tab)
                return false;
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled)
                return;

            e.SuppressKeyPress = true;
            e.Handled = true;

            Keys code = e.KeyCode;
            if (code == Keys.Back || code == Keys.Delete || code == Keys.Escape)
            {
                ClearHotkey();
                return;
            }

            if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu ||
                code == Keys.LWin || code == Keys.RWin)
            {
                return;
            }

            Keys mods = Keys.None;
            if (e.Control) mods |= Keys.Control;
            if (e.Shift) mods |= Keys.Shift;
            if (e.Alt) mods |= Keys.Alt;

            key = code;
            modifiers = mods;
            Invalidate();

            if (HotkeyChanged != null)
                HotkeyChanged(this, EventArgs.Empty);
        }

        private string FormatShortcut()
        {
            if (!Enabled)
                return Translations.HotkeyDisabled(DisplayLanguage);

            if (key == Keys.None)
                return Translations.ClickHerePress(DisplayLanguage);

            string text = "";
            if ((modifiers & Keys.Control) == Keys.Control)
                text += "Ctrl + ";
            if ((modifiers & Keys.Shift) == Keys.Shift)
                text += "Shift + ";
            if ((modifiers & Keys.Alt) == Keys.Alt)
                text += "Alt + ";
            text += key.ToString();
            return text;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            Color borderCol = !Enabled
                ? p.CardBorder
                : (Focused ? p.Accent : (hovered ? p.TextMuted : p.CardBorder));

            using (SolidBrush b = new SolidBrush(p.InputBg))
            {
                GdiHelpers.FillRounded(e.Graphics, b, rect, 6f);
            }
            using (Pen pen = new Pen(borderCol, Focused ? 1.6f : 1f))
            {
                GdiHelpers.DrawRounded(e.Graphics, pen, rect, 6f);
            }

            Color textCol = (!Enabled || key == Keys.None) ? p.TextMuted : p.TextPrimary;
            Rectangle tr = new Rectangle(12, 0, Width - 24, Height);
            TextRenderer.DrawText(
                e.Graphics,
                FormatShortcut(),
                Font,
                tr,
                textCol,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class AudioLevelBar : Control
    {
        private float smoothedLevel;
        private bool muted;

        public bool IsMuted
        {
            get { return muted; }
            set
            {
                if (muted != value)
                {
                    muted = value;
                    if (muted) smoothedLevel = 0f;
                    Invalidate();
                }
            }
        }

        public void PushSample(float rawPeak)
        {
            if (muted)
            {
                if (smoothedLevel > 0.005f)
                {
                    smoothedLevel = 0f;
                    Invalidate();
                }
                return;
            }

            // Gentle perceptual curve so quiet speech is clearly visible
            float boosted = (float)Math.Pow(Math.Max(0f, Math.Min(1f, rawPeak)), 0.65);
            float next = boosted > smoothedLevel
                ? (smoothedLevel * 0.35f + boosted * 0.65f)
                : (smoothedLevel * 0.80f);

            if (next < 0.005f)
                next = 0f;

            if (Math.Abs(next - smoothedLevel) > 0.004f)
            {
                smoothedLevel = next;
                Invalidate();
            }
        }

        public AudioLevelBar()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            float h = Height - 2f;
            RectangleF track = new RectangleF(0.5f, 1f, Width - 2f, h);

            using (SolidBrush tb = new SolidBrush(p.InputBg))
            {
                GdiHelpers.FillRounded(e.Graphics, tb, track, h / 2f);
            }
            using (Pen borderPen = new Pen(p.CardBorder, 1f))
            {
                GdiHelpers.DrawRounded(e.Graphics, borderPen, track, h / 2f);
            }

            if (!muted && smoothedLevel > 0.01f)
            {
                float fillW = Math.Max(h, (Width - 4f) * Math.Min(1f, smoothedLevel));
                RectangleF fillRect = new RectangleF(2f, 2f, fillW, Math.Max(2f, h - 2f));
                Color barColor = smoothedLevel > 0.85f ? p.Warning : p.LivePrimary;
                using (SolidBrush fb = new SolidBrush(barColor))
                {
                    GdiHelpers.FillRounded(e.Graphics, fb, fillRect, (h - 2f) / 2f);
                }
            }
        }
    }

    internal sealed class MicAvatarBadge : Control
    {
        public bool Muted { get; set; }
        public bool HasDevice { get; set; }

        public MicAvatarBadge()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : ThemeManager.Palette.CardBg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Palette;

            Color circleCol = !HasDevice
                ? p.SwitchOffBg
                : (Muted ? p.MutedPrimary : p.LivePrimary);

            using (SolidBrush b = new SolidBrush(circleCol))
            {
                e.Graphics.FillEllipse(b, 1f, 1f, Width - 3f, Height - 3f);
            }

            float w = Width;
            float h = Height;
            float cx = w / 2f;

            using (Pen pen = new Pen(Color.White, Math.Max(1.8f, w * 0.06f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                // Microphone capsule
                float capW = w * 0.22f;
                float capH = h * 0.34f;
                RectangleF cap = new RectangleF(cx - capW / 2f, h * 0.20f, capW, capH);
                GdiHelpers.DrawRounded(e.Graphics, pen, cap, capW / 2f);

                // U-cradle arc & stand
                float arcW = w * 0.40f;
                float arcH = h * 0.34f;
                e.Graphics.DrawArc(pen, cx - arcW / 2f, h * 0.30f, arcW, arcH, 0f, 180f);
                e.Graphics.DrawLine(pen, cx, h * 0.64f, cx, h * 0.77f);
                e.Graphics.DrawLine(pen, cx - w * 0.13f, h * 0.77f, cx + w * 0.13f, h * 0.77f);

                if (Muted || !HasDevice)
                {
                    e.Graphics.DrawLine(pen, w * 0.25f, h * 0.25f, w * 0.75f, h * 0.75f);
                }
            }
        }
    }

    // =========================================================================
    // Windows 11 Fluent Control Center Form
    // =========================================================================
    internal sealed class ControlCenterForm : Form
    {
        private float dpiScale = 1f;
        private bool suppressEvents;
        private bool allowForceClose;

        private readonly ToolTip toolTip = new ToolTip();
        private readonly System.Windows.Forms.Timer meterTimer = new System.Windows.Forms.Timer();

        // Header
        private Label lblAppTitle;
        private Label lblAdminBadge;
        private Label lblVersionPill;

        // Hero Card
        private FluentCardPanel cardHero;
        private MicAvatarBadge heroAvatar;
        private Label lblHeroStatusBadge;
        private Label lblHeroDeviceName;
        private FluentButton btnHeroToggle;
        private Label lblTargetCaption;
        private FluentDropdown ddTargetDevice;
        private Label lblMeterCaption;
        private AudioLevelBar levelBar;

        // Hotkey Card
        private FluentCardPanel cardHotkey;
        private Label lblHotkeySection;
        private FluentToggleSwitch swHotkeyEnabled;
        private HotkeyCaptureBox boxHotkey;
        private FluentButton btnClearHotkey;
        private Label lblHotkeyHint;

        // Audio & Startup Card
        private FluentCardPanel cardAudio;
        private Label lblAudioSection;
        private Label lblSoundFeedback;
        private FluentButton btnTestSound;
        private FluentToggleSwitch swSoundFeedback;
        private Label lblStartupState;
        private FluentSegmentedControl segStartupState;
        private FluentToggleSwitch swStartupState;
        private Label lblAutostart;
        private FluentToggleSwitch swAutostart;

        // Appearance & Tray Card
        private FluentCardPanel cardAppearance;
        private Label lblAppearanceSection;
        private Label lblTrayClick;
        private FluentSegmentedControl segTrayClick;
        private Label lblTheme;
        private FluentSegmentedControl segTheme;
        private Label lblLanguage;
        private FluentSegmentedControl segLanguage;

        // Footer
        private Label lblFooterCredit;
        private LinkLabel lnkGitHub;
        private LinkLabel lnkSupport;

        public ControlCenterForm()
        {
            using (Graphics g = CreateGraphics())
            {
                dpiScale = g.DpiX / 96f;
                if (dpiScale < 1f) dpiScale = 1f;
            }

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(476), S(654));
            DoubleBuffered = true;

            TryLoadWindowIcon();
            BuildLayout();

            Program.StateChanged += OnProgramStateChanged;

            meterTimer.Interval = 33;
            meterTimer.Tick += OnMeterTick;

            SyncAllControlsFromState();
            ApplyThemeToControls();
        }

        private int S(int px)
        {
            return (int)Math.Round(px * dpiScale);
        }

        private void TryLoadWindowIcon()
        {
            try
            {
                string icoPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "mic_on.ico");
                if (File.Exists(icoPath))
                {
                    Icon = new Icon(icoPath);
                }
            }
            catch
            {
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ThemeManager.ApplyWindowChrome(Handle);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            meterTimer.Enabled = Visible && WindowState != FormWindowState.Minimized;
            if (Visible)
            {
                PopulateDeviceDropdown();
                SyncAllControlsFromState();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            meterTimer.Enabled = Visible && WindowState != FormWindowState.Minimized;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!allowForceClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                meterTimer.Stop();
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        public void ForceClose()
        {
            allowForceClose = true;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Program.StateChanged -= OnProgramStateChanged;
                meterTimer.Stop();
                meterTimer.Dispose();
                toolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildLayout()
        {
            int marginX = S(18);
            int cardW = S(440);

            Font fontTitle = new Font("Segoe UI Semibold", 13.5f, FontStyle.Bold, GraphicsUnit.Point);
            Font fontSection = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold, GraphicsUnit.Point);
            Font fontRow = new Font("Segoe UI", 9.25f, FontStyle.Regular, GraphicsUnit.Point);
            Font fontSmall = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
            Font fontBadge = new Font("Segoe UI Semibold", 8.25f, FontStyle.Bold, GraphicsUnit.Point);

            // Header
            lblAppTitle = new Label
            {
                Text = "MicMute 2",
                Font = fontTitle,
                Location = new Point(marginX, S(13)),
                Size = new Size(S(240), S(28)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            lblAdminBadge = new Label
            {
                Font = fontBadge,
                Location = new Point(S(330), S(17)),
                Size = new Size(S(58), S(20)),
                TextAlign = ContentAlignment.MiddleCenter,
                Visible = Program.IsElevated
            };

            lblVersionPill = new Label
            {
                Text = Program.AppVersion,
                Font = fontSmall,
                Location = new Point(S(396), S(17)),
                Size = new Size(S(62), S(20)),
                TextAlign = ContentAlignment.MiddleRight
            };

            Controls.Add(lblAppTitle);
            Controls.Add(lblAdminBadge);
            Controls.Add(lblVersionPill);

            // 1. Hero Card
            cardHero = new FluentCardPanel
            {
                Location = new Point(marginX, S(50)),
                Size = new Size(cardW, S(150)),
                CornerRadius = S(10)
            };

            heroAvatar = new MicAvatarBadge
            {
                Location = new Point(S(16), S(14)),
                Size = new Size(S(42), S(42))
            };

            lblHeroStatusBadge = new Label
            {
                Font = new Font("Segoe UI Semibold", 11f, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(S(68), S(13)),
                Size = new Size(S(220), S(22)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            lblHeroDeviceName = new Label
            {
                Font = fontSmall,
                Location = new Point(S(68), S(36)),
                Size = new Size(S(226), S(18)),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            btnHeroToggle = new FluentButton
            {
                Location = new Point(S(302), S(17)),
                Size = new Size(S(122), S(36)),
                CornerRadius = S(8)
            };
            btnHeroToggle.Click += delegate { Program.ToggleMic(); };

            lblTargetCaption = new Label
            {
                Font = fontSmall,
                Location = new Point(S(16), S(72)),
                Size = new Size(S(64), S(26)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            ddTargetDevice = new FluentDropdown
            {
                Location = new Point(S(84), S(71)),
                Size = new Size(S(340), S(28))
            };
            ddTargetDevice.SelectionChanged += OnTargetDeviceSelectionChanged;

            lblMeterCaption = new Label
            {
                Font = fontSmall,
                Location = new Point(S(16), S(112)),
                Size = new Size(S(64), S(18)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            levelBar = new AudioLevelBar
            {
                Location = new Point(S(84), S(116)),
                Size = new Size(S(340), S(11))
            };

            cardHero.Controls.Add(heroAvatar);
            cardHero.Controls.Add(lblHeroStatusBadge);
            cardHero.Controls.Add(lblHeroDeviceName);
            cardHero.Controls.Add(btnHeroToggle);
            cardHero.Controls.Add(lblTargetCaption);
            cardHero.Controls.Add(ddTargetDevice);
            cardHero.Controls.Add(lblMeterCaption);
            cardHero.Controls.Add(levelBar);
            Controls.Add(cardHero);

            // 2. Global Hotkey Card
            cardHotkey = new FluentCardPanel
            {
                Location = new Point(marginX, S(212)),
                Size = new Size(cardW, S(110)),
                CornerRadius = S(10)
            };

            lblHotkeySection = new Label
            {
                Font = fontSection,
                Location = new Point(S(16), S(12)),
                Size = new Size(S(320), S(22)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            swHotkeyEnabled = new FluentToggleSwitch
            {
                Location = new Point(S(382), S(13)),
                Size = new Size(S(42), S(22))
            };
            swHotkeyEnabled.CheckedChanged += OnHotkeyToggled;

            boxHotkey = new HotkeyCaptureBox
            {
                Location = new Point(S(16), S(43)),
                Size = new Size(S(320), S(32))
            };
            boxHotkey.HotkeyChanged += OnHotkeyComboChanged;

            btnClearHotkey = new FluentButton
            {
                Location = new Point(S(344), S(43)),
                Size = new Size(S(80), S(32)),
                Font = fontRow,
                CornerRadius = S(6)
            };
            btnClearHotkey.Click += delegate { boxHotkey.ClearHotkey(); };

            lblHotkeyHint = new Label
            {
                Font = fontSmall,
                Location = new Point(S(16), S(81)),
                Size = new Size(S(408), S(20)),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            cardHotkey.Controls.Add(lblHotkeySection);
            cardHotkey.Controls.Add(swHotkeyEnabled);
            cardHotkey.Controls.Add(boxHotkey);
            cardHotkey.Controls.Add(btnClearHotkey);
            cardHotkey.Controls.Add(lblHotkeyHint);
            Controls.Add(cardHotkey);

            // 3. Audio & Startup Card
            cardAudio = new FluentCardPanel
            {
                Location = new Point(marginX, S(334)),
                Size = new Size(cardW, S(136)),
                CornerRadius = S(10)
            };

            lblAudioSection = new Label
            {
                Font = fontSection,
                Location = new Point(S(16), S(10)),
                Size = new Size(S(380), S(22)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            lblSoundFeedback = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(38)),
                Size = new Size(S(276), S(24)),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            btnTestSound = new FluentButton
            {
                Location = new Point(S(300), S(38)),
                Size = new Size(S(72), S(24)),
                Font = fontSmall,
                CornerRadius = S(5)
            };
            btnTestSound.Click += delegate { Program.PlayPreviewSound(); };

            swSoundFeedback = new FluentToggleSwitch
            {
                Location = new Point(S(382), S(39)),
                Size = new Size(S(42), S(22))
            };
            swSoundFeedback.CheckedChanged += OnSoundFeedbackToggled;

            lblStartupState = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(70)),
                Size = new Size(S(212), S(24)),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            segStartupState = new FluentSegmentedControl
            {
                Location = new Point(S(234), S(69)),
                Size = new Size(S(138), S(26))
            };
            segStartupState.SelectedIndexChanged += OnStartupStateChanged;

            swStartupState = new FluentToggleSwitch
            {
                Location = new Point(S(382), S(71)),
                Size = new Size(S(42), S(22))
            };
            swStartupState.CheckedChanged += OnStartupStateChanged;

            lblAutostart = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(102)),
                Size = new Size(S(350), S(24)),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            swAutostart = new FluentToggleSwitch
            {
                Location = new Point(S(382), S(103)),
                Size = new Size(S(42), S(22))
            };
            swAutostart.CheckedChanged += OnAutostartToggled;

            cardAudio.Controls.Add(lblAudioSection);
            cardAudio.Controls.Add(lblSoundFeedback);
            cardAudio.Controls.Add(btnTestSound);
            cardAudio.Controls.Add(swSoundFeedback);
            cardAudio.Controls.Add(lblStartupState);
            cardAudio.Controls.Add(segStartupState);
            cardAudio.Controls.Add(swStartupState);
            cardAudio.Controls.Add(lblAutostart);
            cardAudio.Controls.Add(swAutostart);
            Controls.Add(cardAudio);

            // 4. Appearance & Tray Card
            cardAppearance = new FluentCardPanel
            {
                Location = new Point(marginX, S(482)),
                Size = new Size(cardW, S(140)),
                CornerRadius = S(10)
            };

            lblAppearanceSection = new Label
            {
                Font = fontSection,
                Location = new Point(S(16), S(10)),
                Size = new Size(S(380), S(22)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            lblTrayClick = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(38)),
                Size = new Size(S(200), S(26)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            segTrayClick = new FluentSegmentedControl
            {
                Location = new Point(S(224), S(38)),
                Size = new Size(S(200), S(26))
            };
            segTrayClick.SelectedIndexChanged += OnTrayClickChanged;

            lblTheme = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(70)),
                Size = new Size(S(200), S(26)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            segTheme = new FluentSegmentedControl
            {
                Location = new Point(S(224), S(70)),
                Size = new Size(S(200), S(26))
            };
            segTheme.SelectedIndexChanged += OnThemeChanged;

            lblLanguage = new Label
            {
                Font = fontRow,
                Location = new Point(S(16), S(102)),
                Size = new Size(S(200), S(26)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            segLanguage = new FluentSegmentedControl
            {
                Location = new Point(S(224), S(102)),
                Size = new Size(S(200), S(26))
            };
            segLanguage.SelectedIndexChanged += OnLanguageChanged;

            cardAppearance.Controls.Add(lblAppearanceSection);
            cardAppearance.Controls.Add(lblTrayClick);
            cardAppearance.Controls.Add(segTrayClick);
            cardAppearance.Controls.Add(lblTheme);
            cardAppearance.Controls.Add(segTheme);
            cardAppearance.Controls.Add(lblLanguage);
            cardAppearance.Controls.Add(segLanguage);
            Controls.Add(cardAppearance);

            // Footer
            lblFooterCredit = new Label
            {
                Text = "MicMute " + Program.AppVersion + " · by reaperhammer",
                Font = fontSmall,
                Location = new Point(marginX, S(628)),
                Size = new Size(S(250), S(18)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            lnkSupport = new LinkLabel
            {
                Font = fontSmall,
                Location = new Point(S(284), S(628)),
                Size = new Size(S(106), S(18)),
                TextAlign = ContentAlignment.MiddleRight,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Visible = !string.IsNullOrEmpty(Program.TipUrl)
            };
            lnkSupport.LinkClicked += delegate { OpenExternalUrl(Program.TipUrl); };

            lnkGitHub = new LinkLabel
            {
                Text = "GitHub ↗",
                Font = fontSmall,
                Location = new Point(S(394), S(628)),
                Size = new Size(S(64), S(18)),
                TextAlign = ContentAlignment.MiddleRight,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            lnkGitHub.LinkClicked += delegate { OpenExternalUrl(Program.RepoUrl); };

            Controls.Add(lblFooterCredit);
            Controls.Add(lnkSupport);
            Controls.Add(lnkGitHub);

            DisableMnemonicsRecursive(this);

            PopulateDeviceDropdown();
        }

        private static void DisableMnemonicsRecursive(Control parent)
        {
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control c = parent.Controls[i];
                Label lbl = c as Label;
                if (lbl != null)
                {
                    lbl.UseMnemonic = false;
                }
                if (c.HasChildren)
                {
                    DisableMnemonicsRecursive(c);
                }
            }
        }

        private static void OpenExternalUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void PopulateDeviceDropdown()
        {
            suppressEvents = true;
            try
            {
                Config cfg = Program.CurrentConfig;
                Language lang = cfg.AppLanguage;

                ddTargetDevice.Options.Clear();
                ddTargetDevice.Options.Add(new FluentDropdown.OptionItem
                {
                    Label = Translations.TargetDefaultOption(lang),
                    Mode = MicTargetMode.Default,
                    DeviceId = ""
                });
                ddTargetDevice.Options.Add(new FluentDropdown.OptionItem
                {
                    Label = Translations.TargetAllOption(lang),
                    Mode = MicTargetMode.AllActive,
                    DeviceId = ""
                });

                List<AudioDeviceInfo> devices = Program.GetCaptureDevices();
                int matchIndex = cfg.TargetMode == MicTargetMode.AllActive ? 1 : 0;

                for (int i = 0; i < devices.Count; i++)
                {
                    AudioDeviceInfo d = devices[i];
                    ddTargetDevice.Options.Add(new FluentDropdown.OptionItem
                    {
                        Label = d.Name,
                        Mode = MicTargetMode.Specific,
                        DeviceId = d.Id
                    });

                    if (cfg.TargetMode == MicTargetMode.Specific &&
                        string.Equals(d.Id, cfg.TargetDeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        matchIndex = ddTargetDevice.Options.Count - 1;
                    }
                }

                ddTargetDevice.SelectedIndex = matchIndex;
            }
            finally
            {
                suppressEvents = false;
            }
        }

        private void SyncAllControlsFromState()
        {
            suppressEvents = true;
            try
            {
                Config cfg = Program.CurrentConfig;
                Language lang = cfg.AppLanguage;
                bool muted = Program.IsMuted;
                bool hasDev = Program.HasAudioDevice;

                Text = Translations.WindowTitle(lang);
                lblAdminBadge.Text = Translations.AdminBadge(lang);
                toolTip.SetToolTip(lblAdminBadge, Translations.AdminTooltip(lang));

                // Hero
                heroAvatar.Muted = muted;
                heroAvatar.HasDevice = hasDev;
                heroAvatar.Invalidate();

                if (!hasDev)
                    lblHeroStatusBadge.Text = "●  " + Translations.StatusOfflineBadge(lang);
                else if (muted)
                    lblHeroStatusBadge.Text = "●  " + Translations.StatusMutedBadge(lang);
                else
                    lblHeroStatusBadge.Text = "●  " + Translations.StatusLiveBadge(lang);

                lblHeroDeviceName.Text = Program.ActiveDeviceSummary;
                btnHeroToggle.Text = muted ? Translations.UnmuteButtonShort(lang) : Translations.MuteButtonShort(lang);
                btnHeroToggle.Enabled = hasDev;
                lblTargetCaption.Text = Translations.TargetLabel(lang);
                lblMeterCaption.Text = Translations.InputLevelLabel(lang);
                levelBar.IsMuted = muted || !hasDev;

                // Hotkey
                lblHotkeySection.Text = Translations.SectionGlobalHotkey(lang);
                swHotkeyEnabled.Checked = cfg.HotkeyEnabled;
                boxHotkey.DisplayLanguage = lang;
                boxHotkey.Enabled = cfg.HotkeyEnabled;
                boxHotkey.HotkeyKey = cfg.HotkeyKey;
                boxHotkey.HotkeyModifiers = cfg.HotkeyModifiers;
                btnClearHotkey.Text = Translations.ClearButton(lang);
                btnClearHotkey.Enabled = cfg.HotkeyEnabled && cfg.HotkeyKey != Keys.None;

                if (cfg.HotkeyEnabled && Program.HotkeyConflict)
                    lblHotkeyHint.Text = Translations.HotkeyConflictWarning(lang);
                else
                    lblHotkeyHint.Text = Translations.HotkeyHint(lang);

                // Audio & Startup
                lblAudioSection.Text = Translations.SectionAudioStartup(lang);
                bool wavOk = Program.SoundFilesPresent;
                lblSoundFeedback.Text = wavOk ? Translations.SoundFeedbackLabel(lang) : Translations.SoundMissingNote(lang);
                btnTestSound.Text = Translations.TestSoundButton(lang);
                btnTestSound.Enabled = wavOk;
                swSoundFeedback.Checked = cfg.SoundEnabled;

                lblStartupState.Text = Translations.StartupStateLabel(lang);
                segStartupState.Items = new string[] { Translations.SegMuted(lang), Translations.SegLive(lang) };
                segStartupState.SelectedIndex = cfg.DefaultMutedState ? 0 : 1;
                segStartupState.Enabled = cfg.UseDefaultState;
                swStartupState.Checked = cfg.UseDefaultState;

                lblAutostart.Text = Translations.AutostartLabel(lang, Program.IsElevated);
                swAutostart.Checked = AutostartManager.IsEnabled(Program.IsElevated);

                // Appearance & Tray
                lblAppearanceSection.Text = Translations.SectionAppearanceTray(lang);
                lblTrayClick.Text = Translations.TrayClickLabel(lang);
                segTrayClick.Items = new string[] { Translations.SegSingleClick(lang), Translations.SegDoubleClick(lang) };
                segTrayClick.SelectedIndex = cfg.UseDoubleClick ? 1 : 0;

                lblTheme.Text = Translations.ThemeLabel(lang);
                segTheme.Items = new string[] { Translations.SegSystem(lang), Translations.SegDark(lang), Translations.SegLight(lang) };
                segTheme.SelectedIndex = (int)cfg.Theme;

                lblLanguage.Text = Translations.LanguageLabel(lang);
                segLanguage.Items = new string[] { "English", "Deutsch" };
                segLanguage.SelectedIndex = cfg.AppLanguage == Language.German ? 1 : 0;

                lnkSupport.Text = Translations.SupportLink(lang);
                toolTip.SetToolTip(lnkSupport, Translations.SupportTooltip(lang));
            }
            finally
            {
                suppressEvents = false;
            }
        }

        private void ApplyThemeToControls()
        {
            ThemePalette p = ThemeManager.Palette;
            if (IsHandleCreated)
            {
                ThemeManager.ApplyWindowChrome(Handle);
            }

            BackColor = p.WindowBg;
            ForeColor = p.TextPrimary;

            lblAppTitle.BackColor = p.WindowBg;
            lblAppTitle.ForeColor = p.TextPrimary;

            lblAdminBadge.BackColor = p.CardBg;
            lblAdminBadge.ForeColor = p.Warning;

            lblVersionPill.BackColor = p.WindowBg;
            lblVersionPill.ForeColor = p.TextMuted;

            // Hero dynamic tint
            bool muted = Program.IsMuted;
            bool hasDev = Program.HasAudioDevice;
            Color heroBg = !hasDev ? p.CardBg : (muted ? p.MutedSoftBg : p.LiveSoftBg);
            Color heroBorder = !hasDev ? p.CardBorder : (muted ? p.MutedBorder : p.LiveBorder);

            cardHero.CustomBg = heroBg;
            cardHero.CustomBorder = heroBorder;
            cardHero.BackColor = heroBg;

            lblHeroStatusBadge.BackColor = heroBg;
            lblHeroStatusBadge.ForeColor = !hasDev ? p.TextMuted : (muted ? p.MutedPrimary : p.LivePrimary);

            lblHeroDeviceName.BackColor = heroBg;
            lblHeroDeviceName.ForeColor = p.TextSecondary;

            lblTargetCaption.BackColor = heroBg;
            lblTargetCaption.ForeColor = p.TextSecondary;
            lblMeterCaption.BackColor = heroBg;
            lblMeterCaption.ForeColor = p.TextSecondary;

            if (!hasDev)
            {
                btnHeroToggle.CustomFill = null;
                btnHeroToggle.CustomHoverFill = null;
            }
            else if (muted)
            {
                btnHeroToggle.CustomFill = p.LivePrimary;
                btnHeroToggle.CustomHoverFill = Color.FromArgb(20, 205, 144);
            }
            else
            {
                btnHeroToggle.CustomFill = p.MutedPrimary;
                btnHeroToggle.CustomHoverFill = Color.FromArgb(248, 92, 92);
            }

            StyleCardLabels(cardHotkey, p, lblHotkeySection);
            lblHotkeyHint.BackColor = p.CardBg;
            lblHotkeyHint.ForeColor = (Program.CurrentConfig.HotkeyEnabled && Program.HotkeyConflict)
                ? p.Warning
                : p.TextMuted;

            StyleCardLabels(cardAudio, p, lblAudioSection);
            lblSoundFeedback.BackColor = p.CardBg;
            lblSoundFeedback.ForeColor = p.TextPrimary;
            lblStartupState.BackColor = p.CardBg;
            lblStartupState.ForeColor = p.TextPrimary;
            lblAutostart.BackColor = p.CardBg;
            lblAutostart.ForeColor = p.TextPrimary;

            StyleCardLabels(cardAppearance, p, lblAppearanceSection);
            lblTrayClick.BackColor = p.CardBg;
            lblTrayClick.ForeColor = p.TextPrimary;
            lblTheme.BackColor = p.CardBg;
            lblTheme.ForeColor = p.TextPrimary;
            lblLanguage.BackColor = p.CardBg;
            lblLanguage.ForeColor = p.TextPrimary;

            lblFooterCredit.BackColor = p.WindowBg;
            lblFooterCredit.ForeColor = p.TextMuted;

            lnkGitHub.BackColor = p.WindowBg;
            lnkGitHub.LinkColor = p.Accent;
            lnkGitHub.ActiveLinkColor = p.AccentHover;

            Color supportCol = p.IsDark ? Color.FromArgb(249, 115, 22) : Color.FromArgb(234, 88, 12);
            lnkSupport.BackColor = p.WindowBg;
            lnkSupport.LinkColor = supportCol;
            lnkSupport.ActiveLinkColor = Color.FromArgb(251, 146, 60);

            Invalidate(true);
        }

        private static void StyleCardLabels(FluentCardPanel card, ThemePalette p, Label sectionHeader)
        {
            card.BackColor = p.CardBg;
            if (sectionHeader != null)
            {
                sectionHeader.BackColor = p.CardBg;
                sectionHeader.ForeColor = p.TextPrimary;
            }
        }

        private void OnProgramStateChanged(object sender, EventArgs e)
        {
            if (IsDisposed)
                return;

            PopulateDeviceDropdown();
            SyncAllControlsFromState();
            ApplyThemeToControls();
        }

        private void OnMeterTick(object sender, EventArgs e)
        {
            if (!Visible || WindowState == FormWindowState.Minimized)
                return;

            levelBar.PushSample(Program.GetCurrentPeakLevel());
        }

        private void OnTargetDeviceSelectionChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            FluentDropdown.OptionItem opt = ddTargetDevice.SelectedOption;
            if (opt == null) return;

            Program.CurrentConfig.TargetMode = opt.Mode;
            Program.CurrentConfig.TargetDeviceId = opt.DeviceId;
            Program.ApplyUpdatedConfig(false, true, false, false, false);
        }

        private void OnHotkeyToggled(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.HotkeyEnabled = swHotkeyEnabled.Checked;
            Program.ApplyUpdatedConfig(true, false, false, false, false);
        }

        private void OnHotkeyComboChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.HotkeyKey = boxHotkey.HotkeyKey;
            Program.CurrentConfig.HotkeyModifiers = boxHotkey.HotkeyModifiers;
            Program.ApplyUpdatedConfig(true, false, false, false, false);
        }

        private void OnSoundFeedbackToggled(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.SoundEnabled = swSoundFeedback.Checked;
            Program.ApplyUpdatedConfig(false, false, false, false, false);
        }

        private void OnStartupStateChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.UseDefaultState = swStartupState.Checked;
            Program.CurrentConfig.DefaultMutedState = (segStartupState.SelectedIndex == 0);
            Program.ApplyUpdatedConfig(false, false, false, false, false);
        }

        private void OnAutostartToggled(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            AutostartManager.SetEnabled(swAutostart.Checked, Program.IsElevated);
            SyncAllControlsFromState();
        }

        private void OnTrayClickChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.UseDoubleClick = (segTrayClick.SelectedIndex == 1);
            Program.ApplyUpdatedConfig(false, false, true, false, false);
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.Theme = (AppTheme)segTheme.SelectedIndex;
            Program.ApplyUpdatedConfig(false, false, false, true, false);
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (suppressEvents) return;
            Program.CurrentConfig.AppLanguage = (segLanguage.SelectedIndex == 1) ? Language.German : Language.English;
            Program.ApplyUpdatedConfig(false, false, false, false, true);
        }
    }
}
