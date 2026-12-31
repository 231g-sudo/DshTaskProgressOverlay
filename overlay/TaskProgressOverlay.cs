using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using WpfPath = System.Windows.Shapes.Path;

namespace DshTaskProgress
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            string pipeName = args.Length > 0 ? args[0] : "dsh-progress-v1";
            Diag.Log("boot pipe=" + pipeName);
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Diag.Log("ui-exception " + e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Diag.Log("domain-exception " + e.ExceptionObject);
            };
            var window = new OverlayWindow(pipeName);
            window.Show();
            app.Run();
        }
    }

    internal static class Diag
    {
        private static string cachedDir;

        public static string DataDir()
        {
            if (cachedDir != null) return cachedDir;

            var candidates = new List<string>();
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".dsh-progress"));
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
                candidates.Add(Path.Combine(local, "dsh-task-progress"));
            candidates.Add(Path.Combine(Path.GetTempPath(), "dsh-task-progress"));

            foreach (var candidate in candidates)
            {
                try
                {
                    Directory.CreateDirectory(candidate);
                    cachedDir = candidate;
                    return cachedDir;
                }
                catch
                {
                }
            }

            cachedDir = candidates[0];
            return cachedDir;
        }

        public static void Log(string message)
        {
            try
            {
                var dir = DataDir();
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "overlay.log"),
                    DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(Path.GetTempPath(), "overlay-log-error.txt"),
                        DateTime.Now.ToString("HH:mm:ss") + "  dir=" + DataDir() + "  " + ex + Environment.NewLine);
                }
                catch
                {
                }
            }
        }
    }

    internal enum RowStateKind
    {
        Waiting,
        Running,
        Error,
        UnreadDone,
        ReadDone
    }

    internal sealed class ThemePalette
    {
        public double MarkerGlowOpacity;

        public Color BaseTop;
        public Color BaseMid;
        public Color BaseBottom;
        public Color SheenTop;
        public Color SheenMid;
        public Color SheenClear;
        public Color RimTop;
        public Color RimMid;
        public Color RimBottom;

        public Color NormalBg;
        public Color NormalBorder;
        public Color ReadBg;
        public Color ReadBorder;
        public Color WaitingBg;
        public Color WaitingBorder;
        public Color WaitingTitle;
        public Color WaitingAccent;
        public Color RunningBg;
        public Color RunningBorder;
        public Color ErrorBg;
        public Color ErrorBorder;
        public Color ErrorTitle;
        public Color ErrorAccent;
        public Color UnreadBg;
        public Color UnreadBorder;
        public Color UnreadAccent;
        public Color UnreadFraction;
        public Color RunningAccent;
        public Color ReadAccent;
        public Color TitlePrimary;
        public Color ReadTitle;
        public Color Meta;
        public Color ReadMeta;
        public Color Fraction;
        public Color ReadFraction;
        public Color Track;
        public Color ReadTrack;
        public Color PageText;
    }

    // Real acrylic blur supplied by the desktop compositor. The WPF content is
    // painted transparently over this material; if Windows cannot supply it,
    // the existing opaque palette is used instead.
    // The system's Acrylic material is a rectangle on a layered WPF window:
    // neither DWM rounding nor a native window region clips that material.
    // Keep the approved opaque, rounded appearance rather than leaking its
    // compositor corners outside the visible capsule.
    internal static class WindowGlass
    {
        public static bool IsAvailable()
        {
            return false;
        }

        public static bool Enable(Window window, Color tint, double radius)
        {
            return false;
        }

        public static void Disable(Window window)
        {
        }

        public static bool ApplyRoundedRegion(Window window, double radius)
        {
            return false;
        }
    }

    internal sealed class OverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int index, int newStyle);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        private const int CarouselMs = 4000;
        private const int PageSize = 5;
        private const double CardWidth = 384.0;
        private const double MiniWidth = 300.0;
        private const double MiniHeight = 44.0;
        private const double FullRadius = 18.0;
        private const double MiniRadius = 22.0;
        private const double RowInset = 6.0;
        private const double FooterHeight = 30.0;
        private const double FooterButtonRight = 6.0;
        private const double FooterButtonBottom = 3.0;
        private const double ControlButtonSize = 24.0;
        private const double ControlButtonGap = 4.0;
        private const double MiniModeButtonRight = 4.0;
        private const double FooterThemeButtonRight = FooterButtonRight + ControlButtonSize + ControlButtonGap;
        private const double FooterSettingsButtonRight = FooterThemeButtonRight + ControlButtonSize + ControlButtonGap;
        private const double MiniThemeButtonRight = MiniModeButtonRight + ControlButtonSize + ControlButtonGap;
        private const double MiniContentRight = MiniThemeButtonRight + ControlButtonSize + ControlButtonGap;
        private const double SettingsWindowWidth = 328.0;
        private const double SettingsWindowGap = 10.0;
        private const double AnchorSlop = 48.0;
        private const double OuterHairline = 0.5;
        private const double LegacyWidth = 360.0;
        private const double RowCardHeight = 36.0;
        private const double RowGap = 2.0;
        private const double ProgressTrackWidth = 46.0;
        private const long InactivityThresholdMs = 30000;
        private static readonly TimeSpan ProgressDuration = TimeSpan.FromMilliseconds(180);
        private static readonly TimeSpan PageFadeDuration = TimeSpan.FromMilliseconds(150);
        private static readonly TimeSpan PressDownDuration = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan PressUpDuration = TimeSpan.FromMilliseconds(170);
        private const double PressedScale = 0.95;
        private static readonly FontFamily UiFont = new FontFamily("SF Pro Text, Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, sans-serif");
        private static readonly Geometry UpChevron = Geometry.Parse("M 7.5,14.5 L 12,9.5 L 16.5,14.5");
        private static readonly Geometry DownChevron = Geometry.Parse("M 7.5,9.5 L 12,14.5 L 16.5,9.5");
        private static readonly Geometry SunGeometry = CreateSunGeometry();
        private static readonly Geometry MoonGeometry = Geometry.Parse("M 12,3 A 6,6 0 0 0 21,12 A 9,9 0 1 1 12,3 Z");
        private static readonly Geometry GearGeometry = CreateGearGeometry();

        private readonly string pipeName;
        private readonly string statePath;
        private readonly DispatcherTimer uiTimer;
        private readonly DispatcherTimer persistTimer;
        private readonly DispatcherTimer settingsDismissTimer;
        private bool settingsPointerWasDown;
        private bool settingsEscapeWasDown;

        private Grid root;
        private Grid chrome;
        private Grid content;
        private Grid miniPanel;
        private MiniVisual miniView;
        private Button modeButton;
        private WpfPath modeChevron;
        private Button themeButton;
        private WpfPath themeGlyph;
        private Button settingsButton;
        private WpfPath settingsGlyph;
        private bool toggleHover;
        private bool pressingToggle;
        private bool themeHover;
        private bool pressingTheme;
        private bool settingsHover;
        private bool pressingSettings;
        private bool settingsOpen;
        private bool miniMode;
        private int miniIndex = -1;
        private Border baseLayer;
        private Border sheenLayer;
        private Border rimLayer;
        private Border placeholderCard;
        private TextBlock placeholderText;
        private StackPanel rowHost;
        private TextBlock pageText;
        private readonly Dictionary<string, RowVisual> rowViews = new Dictionary<string, RowVisual>();

        private Window settingsWindow;
        private Border settingsSurface;
        private TextBlock settingsTitle;
        private TextBlock settingsNote;
        private Button settingsResetButton;
        private bool settingsResetHover;
        private bool updatingSettingsUi;
        private readonly List<TextBlock> settingsGroupLabels = new List<TextBlock>();
        private readonly List<CheckBox> settingsChecks = new List<CheckBox>();
        private bool glassActive;
        private bool sourceReady;
        private string lastGlassReason = "";
        private DateTime nextGlassCheck = DateTime.MinValue;
        private ScaleTransform modePressScale;
        private ScaleTransform themePressScale;
        private ScaleTransform settingsPressScale;
        private bool modePressApplied;
        private bool themePressApplied;
        private bool settingsPressApplied;
        private bool showStatus = true;
        private bool showTool = true;
        private bool showTurn = true;
        private bool showElapsed = true;
        private bool showSubagents = true;
        private bool showJobs = true;
        private bool showTodo = true;
        private bool showMiniOthers = true;
        private bool showFooterStats = true;
        private bool showApprovalInfo = false;
        private bool showStep = false;
        private bool showInactivity = false;

        private ThemePalette palette;
        private bool activeDark;
        private string themePreference = "system";
        private DateTime nextThemeCheck = DateTime.MinValue;
        private WinForms.ToolStripMenuItem themeSystemItem;
        private WinForms.ToolStripMenuItem themeLightItem;
        private WinForms.ToolStripMenuItem themeDarkItem;

        private Dictionary<string, object> snapshot;
        private bool clickThrough;
        private bool positionReady;
        private bool legacyRestore;
        private bool legacyNeedsMigration;
        private bool hasSavedPosition;
        private double savedLeft;
        private double savedTop;
        private bool anchorBottom;
        private double anchoredBottomEdge;
        private double anchorCenterX;
        private double anchorCenterY;
        private double cardHeight;
        private bool exiting;

        private int carouselPage;
        private int lastRenderedPage = -1;
        private int lastShownPage = -1;
        private DateTime carouselAt = DateTime.UtcNow;
        private bool dragging;
        private Point downPoint;
        private bool everConnected;
        private int failedConnects;
        private WinForms.NotifyIcon tray;
        private System.Drawing.Bitmap trayBitmap;

        public OverlayWindow(string pipeName)
        {
            this.pipeName = pipeName;
            statePath = Path.Combine(Diag.DataDir(), "overlay-state.json");

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Width = CardWidth;
            Height = 100.0;

            // Theme preference and position live in the same small JSON state file.
            // Placement is resolved against the first measured card height below.
            RestoreState();
            activeDark = ResolveDarkPreference();
            palette = activeDark ? BuildDarkPalette(false) : BuildLightPalette(false);

            BuildUi();
            BuildSettingsWindow();
            CreateTray();
            UpdateThemeMenuChecks();
            Render();

            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            IsVisibleChanged += delegate
            {
                if (!IsVisible && settingsOpen) CloseSettingsWindow();
            };
            SizeChanged += delegate
            {
                if (glassActive && sourceReady) WindowGlass.ApplyRoundedRegion(this, CurrentRadius);
            };

            uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            uiTimer.Tick += (s, e) => Render();
            uiTimer.Start();

            persistTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            persistTimer.Tick += (s, e) => PersistState();
            persistTimer.Start();

            settingsDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            settingsDismissTimer.Tick += delegate { CheckSettingsOutsideClick(); };

            var thread = new Thread(PipeLoop) { IsBackground = true };
            thread.Start();
        }

        // ---------- theme ----------

        private static bool ReadSystemUsesLightTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object value = key.GetValue("AppsUseLightTheme");
                        if (value != null) return Convert.ToInt32(value) != 0;
                    }
                }
            }
            catch
            {
            }
            return true;
        }

        private bool ResolveDarkPreference()
        {
            if (themePreference == "dark") return true;
            if (themePreference == "light") return false;
            return !ReadSystemUsesLightTheme();
        }

        private void EnsureSystemThemeFresh()
        {
            if (themePreference != "system") return;
            DateTime now = DateTime.UtcNow;
            if (now < nextThemeCheck) return;
            nextThemeCheck = now.AddSeconds(1.0);
            bool dark = !ReadSystemUsesLightTheme();
            if (dark == activeDark) return;
            activeDark = dark;
            RebuildPalette();
            ApplyTheme();
        }

        private void SetThemePreference(string preference)
        {
            themePreference = preference == "dark" ? "dark" : (preference == "light" ? "light" : "system");
            nextThemeCheck = DateTime.UtcNow.AddSeconds(1.0);
            bool dark = ResolveDarkPreference();
            activeDark = dark;
            RebuildPalette();
            ApplyTheme();
            UpdateThemeMenuChecks();
            if (snapshot != null) Render();
            PersistState();
        }

        private void ToggleTheme()
        {
            SetThemePreference(activeDark ? "light" : "dark");
        }

        private void RebuildPalette()
        {
            palette = activeDark ? BuildDarkPalette(glassActive) : BuildLightPalette(glassActive);
        }

        private void UpdateThemeMenuChecks()
        {
            if (themeSystemItem == null) return;
            themeSystemItem.Checked = themePreference == "system";
            themeLightItem.Checked = themePreference == "light";
            themeDarkItem.Checked = themePreference == "dark";
        }

        private void ApplyTheme()
        {
            if (palette == null) return;
            ApplyThemeToChrome();
            ApplyThemeToPlaceholder();
            foreach (RowVisual view in rowViews.Values) view.ApplyPalette(palette);
            if (miniView != null) miniView.ApplyPalette(palette);
            UpdateModeButtonVisual();
            UpdateThemeButtonVisual();
            UpdateSettingsButtonVisual();
            UpdateSettingsWindowTheme();
            ApplyGlassAppearance();
        }

        private void ApplyThemeToChrome()
        {
            if (chrome == null || palette == null) return;
            baseLayer.Background = glassActive ? Brushes.Transparent : BuildBaseBrush(palette);
            sheenLayer.Background = BuildSheenBrush(palette);
            rimLayer.BorderBrush = BuildRimBrush(palette);
            pageText.Foreground = Solid(palette.PageText);
        }

        private void ApplyThemeToPlaceholder()
        {
            if (placeholderCard == null || palette == null) return;
            placeholderCard.Background = Solid(palette.ReadBg);
            placeholderCard.BorderBrush = Solid(palette.ReadBorder);
            placeholderText.Foreground = Solid(palette.ReadMeta);
        }

        private static ThemePalette BuildDarkPalette(bool glass = false)
        {
            // Apple dark surfaces and typography. The existing row model is unchanged:
            // running and unread titles stay neutral; state colour lives on the marker,
            // tinted surfaces and progress fill exactly as before.
            ThemePalette p = new ThemePalette();
            p.MarkerGlowOpacity = 0.0;

            p.BaseTop = C(0xFF272729);
            p.BaseMid = C(0xFF272729);
            p.BaseBottom = C(0xFF272729);
            p.SheenTop = C(0x00272729);
            p.SheenMid = C(0x00272729);
            p.SheenClear = C(0x00272729);
            p.RimTop = C(0x24FFFFFF);
            p.RimMid = C(0x24FFFFFF);
            p.RimBottom = C(0x24FFFFFF);

            p.NormalBg = C(0xFF2A2A2C);
            p.NormalBorder = C(0x1AFFFFFF);
            p.ReadBg = C(0xFF252527);
            p.ReadBorder = C(0x14FFFFFF);
            p.WaitingBg = C(0x24FFB340);
            p.WaitingBorder = C(0x59FFB340);
            p.WaitingTitle = C(0xFFFFB340);
            p.WaitingAccent = C(0xFFFFB340);
            p.ErrorBg = C(0x26FF938D);
            p.ErrorBorder = C(0x59FF938D);
            p.ErrorTitle = C(0xFFFF938D);
            p.ErrorAccent = C(0xFFFF938D);
            p.UnreadBg = C(0x2440C8E0);
            p.UnreadBorder = C(0x5940C8E0);
            p.UnreadAccent = C(0xFF40C8E0);
            p.UnreadFraction = C(0xFF40C8E0);
            p.RunningAccent = C(0xFF30DB5B);
            p.RunningBg = C(0x2430DB5B);
            p.RunningBorder = C(0x5930DB5B);
            p.ReadAccent = C(0xFFCCCCCC);
            p.TitlePrimary = C(0xFFFFFFFF);
            p.ReadTitle = C(0xFFCCCCCC);
            p.Meta = C(0xFFCCCCCC);
            p.ReadMeta = C(0xFFCCCCCC);
            p.Fraction = C(0xFFCCCCCC);
            p.ReadFraction = C(0xFFCCCCCC);
            p.Track = C(0x29FFFFFF);
            p.ReadTrack = C(0x14FFFFFF);
            p.PageText = C(0xFFCCCCCC);
            if (glass)
            {
                // Acrylic supplies the blurred base. Row surfaces are translucent
                // over it; dense colour-critical status rows stay nearly opaque.
                p.BaseTop = C(0xD10A0A0B);
                p.BaseMid = C(0xD10A0A0B);
                p.BaseBottom = C(0xD10A0A0B);
                p.NormalBg = C(0x8C2A2A2C);
                p.NormalBorder = C(0x24FFFFFF);
                p.ReadBg = C(0x8C252527);
                p.ReadBorder = C(0x1CFFFFFF);
                p.WaitingBg = C(0xC0453B2C);
                p.ErrorBg = C(0xC0473738);
                p.UnreadBg = C(0xC02B3D43);
                p.RunningBg = C(0xC022452B);
                p.RimTop = C(0x29FFFFFF);
                p.RimMid = C(0x29FFFFFF);
                p.RimBottom = C(0x29FFFFFF);
            }
            return p;
        }

        private static ThemePalette BuildLightPalette(bool glass = false)
        {
            // Apple light surfaces. Soft status tints and flat markers keep the original
            // waiting/running/error/unread/read hierarchy and the original neutral titles.
            ThemePalette p = new ThemePalette();
            p.MarkerGlowOpacity = 0.0;

            p.BaseTop = C(0xFFF5F5F7);
            p.BaseMid = C(0xFFF5F5F7);
            p.BaseBottom = C(0xFFF5F5F7);
            p.SheenTop = C(0x00F5F5F7);
            p.SheenMid = C(0x00F5F5F7);
            p.SheenClear = C(0x00F5F5F7);
            p.RimTop = C(0xFFE0E0E0);
            p.RimMid = C(0xFFE0E0E0);
            p.RimBottom = C(0xFFE0E0E0);

            p.NormalBg = C(0xFFFFFFFF);
            p.NormalBorder = C(0xFFE0E0E0);
            p.ReadBg = C(0xFFFAFAFC);
            p.ReadBorder = C(0xFFF0F0F0);
            p.WaitingBg = C(0x12C03000);
            p.WaitingBorder = C(0x4DC03000);
            p.WaitingTitle = C(0xFFC03000);
            p.WaitingAccent = C(0xFFC03000);
            p.ErrorBg = C(0x10D00014);
            p.ErrorBorder = C(0x4DD00014);
            p.ErrorTitle = C(0xFFD00014);
            p.ErrorAccent = C(0xFFD00014);
            p.UnreadBg = C(0x10006D9F);
            p.UnreadBorder = C(0x4D006D9F);
            p.UnreadAccent = C(0xFF006D9F);
            p.UnreadFraction = C(0xFF006D9F);
            p.RunningAccent = C(0xFF1B7832);
            p.RunningBg = C(0x261B7832);
            p.RunningBorder = C(0x4D1B7832);
            p.ReadAccent = C(0xFF7A7A7A);
            p.TitlePrimary = C(0xFF1D1D1F);
            p.ReadTitle = C(0xFF333333);
            p.Meta = C(0xFF333333);
            p.ReadMeta = C(0xFF333333);
            p.Fraction = C(0xFF333333);
            p.ReadFraction = C(0xFF333333);
            p.Track = C(0xFFD2D2D7);
            p.ReadTrack = C(0xFFF0F0F0);
            p.PageText = C(0xFF333333);
            if (glass)
            {
                // Keep the light frosted base bright enough for coloured status
                // titles. The neutral and read rows carry most of the glass.
                p.BaseTop = C(0xD1F5F5F7);
                p.BaseMid = C(0xD1F5F5F7);
                p.BaseBottom = C(0xD1F5F5F7);
                p.NormalBg = C(0x66FFFFFF);
                p.NormalBorder = C(0xE6E0E0E0);
                p.ReadBg = C(0x4DFAFAFC);
                p.ReadBorder = C(0x99F0F0F0);
                p.WaitingBg = C(0xF0F1E7E6);
                p.ErrorBg = C(0xF0F3E6E9);
                p.UnreadBg = C(0xF0E6ECF1);
                p.RunningBg = C(0xF0D5E2D8);
            }
            return p;
        }

        // ---------- window and layout ----------

        private void BuildUi()
        {
            // Deliberately no transparent background on root: only painted pixels inside
            // the rounded chrome may receive mouse input. The outer bounds equal the body.
            root = new Grid
            {
                Width = CardWidth,
            };
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);

            chrome = new Grid
            {
                Width = CardWidth,
                Height = 60,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            baseLayer = new Border { CornerRadius = new CornerRadius(FullRadius) };
            sheenLayer = new Border { CornerRadius = new CornerRadius(FullRadius) };
            rimLayer = new Border
            {
                CornerRadius = new CornerRadius(FullRadius),
                BorderThickness = new Thickness(OuterHairline),
            };
            chrome.Children.Add(baseLayer);
            chrome.Children.Add(sheenLayer);
            chrome.Children.Add(rimLayer);
            root.Children.Add(chrome);

            content = new Grid
            {
                Width = CardWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = miniMode ? Visibility.Collapsed : Visibility.Visible,
            };
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            rowHost = new StackPanel { Margin = new Thickness(RowInset, RowInset, RowInset, 0) };
            Grid.SetRow(rowHost, 0);
            content.Children.Add(rowHost);

            pageText = new TextBlock
            {
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.Medium,
                Height = FooterHeight,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                TextAlignment = TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(16, 0, FooterSettingsButtonRight + ControlButtonSize + RowInset, 0),
                Visibility = Visibility.Visible,
            };
            Typography.SetNumeralAlignment(pageText, FontNumeralAlignment.Tabular);
            Grid.SetRow(pageText, 1);
            content.Children.Add(pageText);

            placeholderCard = new Border
            {
                Height = RowCardHeight,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, RowGap),
            };
            placeholderText = new TextBlock
            {
                FontFamily = UiFont,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 16, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            placeholderCard.Child = placeholderText;

            root.Children.Add(content);

            miniPanel = new Grid
            {
                Width = MiniWidth,
                Height = MiniHeight,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = miniMode ? Visibility.Visible : Visibility.Collapsed,
            };
            miniView = new MiniVisual();
            miniPanel.Children.Add(miniView.Card);
            root.Children.Add(miniPanel);

            modeButton = new Button
            {
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, FooterButtonRight, FooterButtonBottom),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Focusable = false,
                IsTabStop = false,
                Cursor = Cursors.Hand,
            };
            ControlTemplate buttonTemplate = new ControlTemplate(typeof(Button));
            FrameworkElementFactory chromeFactory = new FrameworkElementFactory(typeof(Border));
            chromeFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            chromeFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            FrameworkElementFactory contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            chromeFactory.AppendChild(contentFactory);
            buttonTemplate.VisualTree = chromeFactory;
            modeButton.Template = buttonTemplate;
            modeChevron = new WpfPath
            {
                Data = miniMode ? DownChevron : UpChevron,
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                Stretch = Stretch.None,
                // Optical calibration for the three 24px tools: the simple
                // chevron keeps its original stroke; dense sun/gear glyphs use a
                // slightly finer stroke. Geometry, centres and hit slots stay untouched.
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            modeButton.Content = modeChevron;
            modeButton.Click += (s, e) =>
            {
                pressingToggle = false;
                AnimatePress(modeButton, modePressScale, ref modePressApplied, false);
                ToggleDisplayMode();
                UpdateToggleHover(Mouse.GetPosition(this));
            };
            modeButton.LostMouseCapture += (s, e) =>
            {
                pressingToggle = false;
                AnimatePress(modeButton, modePressScale, ref modePressApplied, false);
                UpdateToggleHover(Mouse.GetPosition(this));
            };
            themeButton = new Button
            {
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, FooterThemeButtonRight, FooterButtonBottom),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Focusable = false,
                IsTabStop = false,
                Cursor = Cursors.Hand,
                Template = buttonTemplate,
            };
            themeGlyph = new WpfPath
            {
                Data = MoonGeometry,
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                Stretch = Stretch.None,
                StrokeThickness = 1.45,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            themeButton.Content = themeGlyph;
            themeButton.Click += (s, e) =>
            {
                pressingTheme = false;
                AnimatePress(themeButton, themePressScale, ref themePressApplied, false);
                ToggleTheme();
                UpdateThemeHover(Mouse.GetPosition(this));
            };
            themeButton.LostMouseCapture += (s, e) =>
            {
                pressingTheme = false;
                AnimatePress(themeButton, themePressScale, ref themePressApplied, false);
                UpdateThemeHover(Mouse.GetPosition(this));
            };
            settingsButton = new Button
            {
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, FooterSettingsButtonRight, FooterButtonBottom),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Focusable = false,
                IsTabStop = false,
                Cursor = Cursors.Hand,
                Template = buttonTemplate,
            };
            settingsGlyph = new WpfPath
            {
                Data = GearGeometry,
                Width = ControlButtonSize,
                Height = ControlButtonSize,
                Stretch = Stretch.None,
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            settingsButton.Content = settingsGlyph;
            settingsButton.Click += (s, e) =>
            {
                pressingSettings = false;
                AnimatePress(settingsButton, settingsPressScale, ref settingsPressApplied, false);
                ToggleSettingsWindow();
                UpdateSettingsHover(Mouse.GetPosition(this));
            };
            settingsButton.LostMouseCapture += (s, e) =>
            {
                pressingSettings = false;
                AnimatePress(settingsButton, settingsPressScale, ref settingsPressApplied, false);
                UpdateSettingsHover(Mouse.GetPosition(this));
            };
            modePressScale = PreparePressScale(modeButton);
            themePressScale = PreparePressScale(themeButton);
            settingsPressScale = PreparePressScale(settingsButton);
            root.Children.Add(modeButton);
            root.Children.Add(themeButton);
            root.Children.Add(settingsButton);
            Content = root;

            ApplyThemeToChrome();
            ApplyThemeToPlaceholder();
            UpdateModeButtonVisual();
            UpdateThemeButtonVisual();
            UpdateSettingsButtonVisual();

            // Preview handlers see the press before the button captures it. The
            // button itself owns clicks; drags may only start on the visible body.
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (clickThrough) return;
                Point p = e.GetPosition(this);
                if (!IsPointInVisibleBody(p)) return;
                if (IsPointInToggle(p))
                {
                    pressingToggle = true;
                    AnimatePress(modeButton, modePressScale, ref modePressApplied, true);
                    return;
                }
                if (IsPointInTheme(p))
                {
                    pressingTheme = true;
                    AnimatePress(themeButton, themePressScale, ref themePressApplied, true);
                    return;
                }
                if (IsPointInSettings(p))
                {
                    pressingSettings = true;
                    AnimatePress(settingsButton, settingsPressScale, ref settingsPressApplied, true);
                    return;
                }
                if (settingsOpen) CloseSettingsWindow("body-press");
                downPoint = p;
                dragging = false;
            };
            PreviewMouseMove += (s, e) =>
            {
                Point p = e.GetPosition(this);
                if (pressingToggle || pressingTheme || pressingSettings) return;
                UpdateToggleHover(p);
                UpdateThemeHover(p);
                UpdateSettingsHover(p);
                if (clickThrough || e.LeftButton != MouseButtonState.Pressed || dragging) return;
                if (!IsPointInVisibleBody(p)) return;
                if (Math.Abs(p.X - downPoint.X) < 4 && Math.Abs(p.Y - downPoint.Y) < 4) return;
                dragging = true;
                if (settingsOpen) CloseSettingsWindow("drag");
                try { DragMove(); } catch { }
                dragging = false;
                UpdateAnchorAfterDrag();
            };
            MouseLeave += (s, e) =>
            {
                if (pressingToggle || pressingTheme || pressingSettings) return;
                if (toggleHover || themeHover || settingsHover)
                {
                    toggleHover = false;
                    themeHover = false;
                    settingsHover = false;
                    UpdateModeButtonVisual();
                    UpdateThemeButtonVisual();
                    UpdateSettingsButtonVisual();
                }
            };
        }

        private bool IsPointInVisibleBody(Point p)
        {
            double width = CurrentWidth;
            double height = cardHeight;
            if (height <= 0) return false;
            if (p.X < 0 || p.Y < 0 || p.X > width || p.Y > height) return false;
            double radius = CurrentRadius;
            double dx = 0;
            if (p.X < radius) dx = radius - p.X;
            else if (p.X > width - radius) dx = p.X - (width - radius);
            double dy = 0;
            if (p.Y < radius) dy = radius - p.Y;
            else if (p.Y > height - radius) dy = p.Y - (height - radius);
            return dx * dx + dy * dy <= radius * radius + 0.001;
        }

        private bool IsPointInToggle(Point p)
        {
            if (cardHeight <= 0) return false;
            double right = CurrentWidth - (miniMode ? MiniModeButtonRight : FooterButtonRight);
            double left = right - ControlButtonSize;
            double top = miniMode ? (cardHeight - ControlButtonSize) / 2.0 : cardHeight - FooterButtonBottom - ControlButtonSize;
            return p.X >= left && p.X <= right && p.Y >= top && p.Y <= top + ControlButtonSize;
        }

        private bool IsPointInTheme(Point p)
        {
            if (cardHeight <= 0) return false;
            double right = CurrentWidth - (miniMode ? MiniThemeButtonRight : FooterThemeButtonRight);
            double left = right - ControlButtonSize;
            double top = miniMode ? (cardHeight - ControlButtonSize) / 2.0 : cardHeight - FooterButtonBottom - ControlButtonSize;
            return p.X >= left && p.X <= right && p.Y >= top && p.Y <= top + ControlButtonSize;
        }

        private bool IsPointInSettings(Point p)
        {
            if (miniMode || cardHeight <= 0) return false;
            double right = CurrentWidth - FooterSettingsButtonRight;
            double left = right - ControlButtonSize;
            double top = cardHeight - FooterButtonBottom - ControlButtonSize;
            return p.X >= left && p.X <= right && p.Y >= top && p.Y <= top + ControlButtonSize;
        }

        private void UpdateToggleHover(Point p)
        {
            bool inside = !clickThrough && IsPointInVisibleBody(p) && IsPointInToggle(p);
            if (inside == toggleHover) return;
            toggleHover = inside;
            UpdateModeButtonVisual();
        }

        private void UpdateThemeHover(Point p)
        {
            bool inside = !clickThrough && IsPointInVisibleBody(p) && IsPointInTheme(p);
            if (inside == themeHover) return;
            themeHover = inside;
            UpdateThemeButtonVisual();
        }

        private void UpdateSettingsHover(Point p)
        {
            bool inside = !clickThrough && IsPointInVisibleBody(p) && IsPointInSettings(p);
            if (inside == settingsHover) return;
            settingsHover = inside;
            UpdateSettingsButtonVisual();
        }

        private void UpdateModeButtonVisual()
        {
            if (modeButton == null || modeChevron == null || palette == null) return;
            modeButton.VerticalAlignment = miniMode ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            modeButton.Margin = miniMode
                ? new Thickness(0, 0, MiniModeButtonRight, 0)
                : new Thickness(0, 0, FooterButtonRight, FooterButtonBottom);
            modeChevron.Data = miniMode ? DownChevron : UpChevron;
            modeChevron.Stroke = Solid(toggleHover
                ? palette.TitlePrimary
                : (miniMode && !activeDark ? palette.ReadMeta : palette.Meta));
            modeButton.Background = toggleHover
                ? Solid(activeDark ? C(0x1FFFFFFF) : C(0xA3D2D2D7))
                : (miniMode ? Brushes.Transparent : Solid(activeDark ? C(0x14FFFFFF) : C(0x5CD2D2D7)));
            System.Windows.Automation.AutomationProperties.SetName(modeButton, miniMode ? "展开为完整模式" : "收起为迷你模式");
            System.Windows.Automation.AutomationProperties.SetHelpText(modeButton, miniMode ? "向下展开" : "向上收起");
        }

        private void UpdateThemeButtonVisual()
        {
            if (themeButton == null || themeGlyph == null || palette == null) return;
            themeButton.VerticalAlignment = miniMode ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            themeButton.Margin = miniMode
                ? new Thickness(0, 0, MiniThemeButtonRight, 0)
                : new Thickness(0, 0, FooterThemeButtonRight, FooterButtonBottom);
            themeGlyph.Data = activeDark ? SunGeometry : MoonGeometry;
            themeGlyph.Stroke = Solid(themeHover
                ? palette.TitlePrimary
                : (miniMode && !activeDark ? palette.ReadMeta : palette.Meta));
            themeButton.Background = themeHover
                ? Solid(activeDark ? C(0x1FFFFFFF) : C(0xA3D2D2D7))
                : (miniMode ? Brushes.Transparent : Solid(activeDark ? C(0x14FFFFFF) : C(0x5CD2D2D7)));
            System.Windows.Automation.AutomationProperties.SetName(themeButton, activeDark ? "切换到浅色模式" : "切换到深色模式");
            System.Windows.Automation.AutomationProperties.SetHelpText(themeButton, "切换深色 / 浅色主题");
        }

        private void UpdateSettingsButtonVisual()
        {
            if (settingsButton == null || settingsGlyph == null || palette == null) return;
            settingsButton.Visibility = miniMode ? Visibility.Collapsed : Visibility.Visible;
            settingsGlyph.Stroke = Solid((settingsHover || settingsOpen)
                ? palette.TitlePrimary
                : palette.Meta);
            settingsButton.Background = (settingsHover || settingsOpen)
                ? Solid(activeDark ? C(0x1FFFFFFF) : C(0xA3D2D2D7))
                : Solid(activeDark ? C(0x14FFFFFF) : C(0x5CD2D2D7));
            System.Windows.Automation.AutomationProperties.SetName(settingsButton, "显示要素设置");
            System.Windows.Automation.AutomationProperties.SetHelpText(
                settingsButton,
                settingsOpen ? "关闭显示要素设置" : "打开显示要素设置");
        }

        private static ScaleTransform PreparePressScale(Button button)
        {
            ScaleTransform scale = new ScaleTransform(1.0, 1.0);
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = scale;
            return scale;
        }

        private static void AnimatePress(Button button, ScaleTransform scale, ref bool applied, bool pressed)
        {
            if (button == null || scale == null || applied == pressed) return;
            applied = pressed;
            double target = pressed ? PressedScale : 1.0;
            Duration duration = new Duration(pressed ? PressDownDuration : PressUpDuration);
            DoubleAnimation scaleX = new DoubleAnimation(target, duration);
            DoubleAnimation scaleY = new DoubleAnimation(target, duration);
            scaleX.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            scaleY.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            scaleX.FillBehavior = FillBehavior.HoldEnd;
            scaleY.FillBehavior = FillBehavior.HoldEnd;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
        }

        private static Geometry CreateSunGeometry()
        {
            var group = new GeometryGroup();
            group.Children.Add(new EllipseGeometry(new Point(12, 12), 3.1, 3.1));
            for (int i = 0; i < 8; i++)
            {
                double angle = Math.PI * i / 4.0;
                double cos = Math.Cos(angle);
                double sin = Math.Sin(angle);
                group.Children.Add(new LineGeometry(
                    new Point(12 + 5.7 * cos, 12 + 5.7 * sin),
                    new Point(12 + 8.2 * cos, 12 + 8.2 * sin)));
            }
            group.Freeze();
            return group;
        }

        private static Geometry CreateGearGeometry()
        {
            var group = new GeometryGroup();
            var outline = new StreamGeometry();
            using (StreamGeometryContext context = outline.Open())
            {
                const int teeth = 8;
                const double outerRadius = 7.0;
                const double innerRadius = 5.15;
                double halfTooth = Math.PI * 10.0 / 180.0;
                double pitch = 2.0 * Math.PI / teeth;
                bool started = false;
                for (int i = 0; i < teeth; i++)
                {
                    double center = i * pitch - Math.PI / 2.0;
                    Point[] points = new Point[]
                    {
                        Polar(12.0, 12.0, outerRadius, center - halfTooth),
                        Polar(12.0, 12.0, outerRadius, center + halfTooth),
                        Polar(12.0, 12.0, innerRadius, center + halfTooth),
                        Polar(12.0, 12.0, innerRadius, center + pitch - halfTooth),
                    };
                    foreach (Point point in points)
                    {
                        if (!started)
                        {
                            context.BeginFigure(point, false, true);
                            started = true;
                        }
                        else
                        {
                            context.LineTo(point, true, true);
                        }
                    }
                }
            }
            outline.Freeze();
            group.Children.Add(outline);
            group.Children.Add(new EllipseGeometry(new Point(12.0, 12.0), 2.05, 2.05));
            group.Freeze();
            return group;
        }

        private static Point Polar(double cx, double cy, double radius, double angle)
        {
            return new Point(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!positionReady) Render();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            var handle = new WindowInteropHelper(this).Handle;
            int style = GetWindowLong(handle, GWL_EXSTYLE);
            style |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            SetWindowLong(handle, GWL_EXSTYLE, style);
            ApplyClickThrough();
            sourceReady = true;
            EnsureGlassFresh(true);
        }

        private void EnsureGlassFresh(bool force)
        {
            if (!sourceReady || exiting || palette == null) return;
            DateTime now = DateTime.UtcNow;
            if (!force && now < nextGlassCheck) return;
            nextGlassCheck = now.AddSeconds(1.0);
            bool available = WindowGlass.IsAvailable();
            if (available == glassActive) return;
            if (available)
            {
                ThemePalette target = activeDark ? BuildDarkPalette(true) : BuildLightPalette(true);
                if (WindowGlass.Enable(this, target.BaseTop, CurrentRadius))
                {
                    glassActive = true;
                    RebuildPalette();
                    ApplyTheme();
                    Diag.Log("glass on acrylic");
                    lastGlassReason = "";
                }
                else if (lastGlassReason != "enable-failed")
                {
                    lastGlassReason = "enable-failed";
                    Diag.Log("glass off enable-failed");
                }
            }
            else
            {
                glassActive = false;
                WindowGlass.Disable(this);
                if (settingsWindow != null) WindowGlass.Disable(settingsWindow);
                RebuildPalette();
                ApplyTheme();
                if (lastGlassReason != "system-unavailable")
                {
                    lastGlassReason = "system-unavailable";
                    Diag.Log("glass off system-unavailable");
                }
            }
        }

        private static Color SettingsGlassTint(bool dark)
        {
            return dark ? C(0xE6000000) : C(0xE6FFFFFF);
        }

        private void ApplyGlassAppearance()
        {
            if (!glassActive || palette == null || exiting) return;
            WindowGlass.Enable(this, palette.BaseTop, CurrentRadius);
            if (settingsWindow != null)
            {
                IntPtr settingsHandle = new WindowInteropHelper(settingsWindow).Handle;
                if (settingsHandle != IntPtr.Zero)
                {
                    WindowGlass.Enable(settingsWindow, SettingsGlassTint(activeDark), 16.0);
                }
            }
        }

        private void ApplyClickThrough()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            if (clickThrough && settingsOpen) CloseSettingsWindow("click-through");
            int style = GetWindowLong(handle, GWL_EXSTYLE);
            if (clickThrough)
                style |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
            else
                style &= ~WS_EX_TRANSPARENT;
            SetWindowLong(handle, GWL_EXSTYLE, style);
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010);
            if (glassActive) WindowGlass.ApplyRoundedRegion(this, CurrentRadius);
            if (clickThrough)
            {
                pressingToggle = false;
                pressingTheme = false;
                pressingSettings = false;
                AnimatePress(modeButton, modePressScale, ref modePressApplied, false);
                AnimatePress(themeButton, themePressScale, ref themePressApplied, false);
                AnimatePress(settingsButton, settingsPressScale, ref settingsPressApplied, false);
                toggleHover = false;
                themeHover = false;
                settingsHover = false;
            }
            if (modeButton != null) modeButton.Cursor = clickThrough ? Cursors.Arrow : Cursors.Hand;
            if (themeButton != null) themeButton.Cursor = clickThrough ? Cursors.Arrow : Cursors.Hand;
            if (settingsButton != null) settingsButton.Cursor = clickThrough ? Cursors.Arrow : Cursors.Hand;
            UpdateModeButtonVisual();
            UpdateThemeButtonVisual();
            UpdateSettingsButtonVisual();
        }

        private void CreateTray()
        {
            tray = new WinForms.NotifyIcon();
            trayBitmap = BuildTrayBitmap();
            tray.Icon = System.Drawing.Icon.FromHandle(trayBitmap.GetHicon());
            tray.Text = "DSH 任务进度";
            tray.Visible = true;

            var menu = new WinForms.ContextMenuStrip();
            var toggle = new WinForms.ToolStripMenuItem("显示 / 隐藏");
            toggle.Click += (s, e) =>
            {
                if (IsVisible) Hide();
                else Show();
            };
            var thru = new WinForms.ToolStripMenuItem("点击穿透");
            thru.CheckOnClick = true;
            thru.Checked = clickThrough;
            thru.Click += (s, e) =>
            {
                clickThrough = thru.Checked;
                ApplyClickThrough();
            };

            var themeMenu = new WinForms.ToolStripMenuItem("主题");
            themeSystemItem = new WinForms.ToolStripMenuItem("跟随系统");
            themeLightItem = new WinForms.ToolStripMenuItem("浅色");
            themeDarkItem = new WinForms.ToolStripMenuItem("深色");
            themeSystemItem.Click += (s, e) => SetThemePreference("system");
            themeLightItem.Click += (s, e) => SetThemePreference("light");
            themeDarkItem.Click += (s, e) => SetThemePreference("dark");
            themeMenu.DropDownItems.Add(themeSystemItem);
            themeMenu.DropDownItems.Add(themeLightItem);
            themeMenu.DropDownItems.Add(themeDarkItem);

            var reset = new WinForms.ToolStripMenuItem("回到顶部居中");
            reset.Click += (s, e) => ResetPosition();
            var quit = new WinForms.ToolStripMenuItem("退出");
            quit.Click += (s, e) => Quit();
            menu.Items.Add(toggle);
            menu.Items.Add(thru);
            menu.Items.Add(themeMenu);
            menu.Items.Add(reset);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(quit);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) =>
            {
                if (IsVisible) Hide();
                else Show();
            };
        }

        private static System.Drawing.Bitmap BuildTrayBitmap()
        {
            var bitmap = new System.Drawing.Bitmap(16, 16);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                using (var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0, 102, 204)))
                    g.FillEllipse(brush, 1, 1, 14, 14);
                using (var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 255, 255), 2))
                    g.DrawArc(pen, 3, 3, 10, 10, -90, 240);
            }
            return bitmap;
        }

        private void Quit()
        {
            if (exiting) return;
            exiting = true;
            uiTimer.Stop();
            persistTimer.Stop();
            CloseSettingsWindow();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
            }
            Application.Current.Shutdown();
        }

        // ---------- display element settings ----------

        private void BuildSettingsWindow()
        {
            settingsWindow = new Window
            {
                Title = "显示要素设置",
                Width = SettingsWindowWidth,
                SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = true,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true,
            };
            settingsWindow.SizeChanged += delegate
            {
                if (glassActive && settingsWindow.IsVisible) WindowGlass.ApplyRoundedRegion(settingsWindow, 16.0);
            };

            settingsSurface = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 14),
            };
            TextOptions.SetTextFormattingMode(settingsSurface, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(settingsSurface, TextRenderingMode.Grayscale);

            StackPanel panel = new StackPanel();
            settingsTitle = new TextBlock
            {
                Text = "显示要素",
                FontFamily = UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(1, 0, 0, 1),
            };
            panel.Children.Add(settingsTitle);

            AddSettingsGroup(panel, "完整行与迷你摘要", new string[]
            {
                "状态说明", "当前工具名"
            });
            AddSettingsGroup(panel, "完整行附加信息", new string[]
            {
                "turn N", "step N", "耗时", "子代理次数与并发", "后台任务数", "todo 分数与进度条"
            });
            AddSettingsGroup(panel, "等待与活跃度", new string[]
            {
                "审批说明与来源", "无新事件时长"
            });
            AddSettingsGroup(panel, "迷你胶囊", new string[]
            {
                "其余会话数 +N"
            });
            AddSettingsGroup(panel, "完整模式底栏", new string[]
            {
                "会话数与分页"
            });

            Grid footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            settingsNote = new TextBlock
            {
                Text = "标题、状态配色与操作按钮始终显示",
                FontFamily = UiFont,
                FontSize = 10,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 10, 0),
            };
            Grid.SetColumn(settingsNote, 0);
            footer.Children.Add(settingsNote);

            settingsResetButton = new Button
            {
                Content = "恢复默认",
                FontFamily = UiFont,
                FontSize = 11,
                MinWidth = 82,
                Height = 28,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Focusable = true,
                Template = CreateSettingsResetTemplate(),
            };
            settingsResetButton.Click += delegate { ResetDisplayOptions(); };
            settingsResetButton.MouseEnter += delegate
            {
                settingsResetHover = true;
                UpdateSettingsResetVisual();
            };
            settingsResetButton.MouseLeave += delegate
            {
                settingsResetHover = false;
                UpdateSettingsResetVisual();
            };
            Grid.SetColumn(settingsResetButton, 1);
            footer.Children.Add(settingsResetButton);
            panel.Children.Add(footer);

            settingsSurface.Child = panel;
            settingsWindow.Content = settingsSurface;
            settingsWindow.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseSettingsWindow();
                }
            };
            settingsWindow.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (exiting) return;
                e.Cancel = true;
                CloseSettingsWindow("window-closing");
            };

            writingSettingsChecks = true;
            UpdateSettingsChecksFromOptions();
            writingSettingsChecks = false;
            UpdateSettingsWindowTheme();
        }

        private bool writingSettingsChecks;

        private void AddSettingsGroup(StackPanel panel, string heading, string[] labels)
        {
            TextBlock header = new TextBlock
            {
                Text = heading,
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 7, 0, 3),
            };
            settingsGroupLabels.Add(header);
            panel.Children.Add(header);
            foreach (string label in labels)
            {
                CheckBox check = new CheckBox
                {
                    Content = label,
                    FontFamily = UiFont,
                    FontSize = 12,
                    Height = 27,
                    Padding = new Thickness(0),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Focusable = true,
                    Margin = new Thickness(0, 1, 0, 1),
                };
                check.Checked += SettingsCheckChanged;
                check.Unchecked += SettingsCheckChanged;
                check.MouseEnter += delegate
                {
                    if (palette == null) return;
                    check.Background = Solid(activeDark ? C(0x14FFFFFF) : C(0x0F1D1D1F));
                };
                check.MouseLeave += delegate { check.Background = Brushes.Transparent; };
                settingsChecks.Add(check);
                panel.Children.Add(check);
            }
        }

        private static ControlTemplate CreateSettingsCheckTemplate(bool dark)
        {
            ControlTemplate template = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory row = new FrameworkElementFactory(typeof(Border));
            row.Name = "SettingsCheckRow";
            row.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            row.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            row.SetValue(Border.PaddingProperty, new Thickness(8, 5, 8, 5));

            FrameworkElementFactory layout = new FrameworkElementFactory(typeof(DockPanel));
            layout.SetValue(DockPanel.LastChildFillProperty, true);

            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "SettingsCheckBox";
            box.SetValue(FrameworkElement.WidthProperty, 16.0);
            box.SetValue(FrameworkElement.HeightProperty, 16.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(Border.BackgroundProperty, Solid(dark ? C(0x16FFFFFF) : C(0x0AD2D2D7)));
            box.SetValue(Border.BorderBrushProperty, Solid(dark ? C(0xFFCCCCCC) : C(0xFF7A7A7A)));
            box.SetValue(DockPanel.DockProperty, Dock.Left);
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory tick = new FrameworkElementFactory(typeof(WpfPath));
            tick.Name = "SettingsCheckTick";
            tick.SetValue(WpfPath.DataProperty, Geometry.Parse("M 1.35,6.15 L 4.75,9.35 L 10.65,2.65"));
            tick.SetValue(WpfPath.StrokeProperty, Solid(C(0xFFFFFFFF)));
            tick.SetValue(WpfPath.StrokeThicknessProperty, 1.65);
            tick.SetValue(WpfPath.StrokeStartLineCapProperty, PenLineCap.Round);
            tick.SetValue(WpfPath.StrokeEndLineCapProperty, PenLineCap.Round);
            tick.SetValue(WpfPath.StrokeLineJoinProperty, PenLineJoin.Round);
            tick.SetValue(FrameworkElement.WidthProperty, 12.0);
            tick.SetValue(FrameworkElement.HeightProperty, 12.0);
            tick.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            tick.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(tick);
            layout.AppendChild(box);

            FrameworkElementFactory label = new FrameworkElementFactory(typeof(ContentPresenter));
            label.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            label.SetValue(TextElement.ForegroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            layout.AppendChild(label);
            row.AppendChild(layout);
            template.VisualTree = row;

            Color accent = C(0xFF0066CC);
            Trigger selected = new Trigger();
            selected.Property = ToggleButton.IsCheckedProperty;
            selected.Value = true;
            selected.Setters.Add(new Setter(Border.BackgroundProperty, Solid(accent), "SettingsCheckBox"));
            selected.Setters.Add(new Setter(Border.BorderBrushProperty, Solid(accent), "SettingsCheckBox"));
            selected.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SettingsCheckTick"));
            template.Triggers.Add(selected);
            return template;
        }

        private static ControlTemplate CreateSettingsResetTemplate()
        {
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 10, 0));
            border.AppendChild(content);
            template.VisualTree = border;
            return template;
        }

        private void UpdateSettingsWindowTheme()
        {
            if (settingsWindow == null || settingsSurface == null || palette == null) return;
            settingsSurface.Background = glassActive ? Brushes.Transparent : Solid(activeDark ? C(0xFF000000) : C(0xFFFFFFFF));
            settingsSurface.BorderBrush = Solid(activeDark ? C(0x1FFFFFFF) : C(0xFFE0E0E0));
            settingsTitle.Foreground = Solid(palette.TitlePrimary);
            settingsNote.Foreground = Solid(palette.ReadMeta);
            foreach (TextBlock header in settingsGroupLabels) header.Foreground = Solid(palette.PageText);
            foreach (CheckBox check in settingsChecks)
            {
                check.Foreground = Solid(palette.TitlePrimary);
                check.Background = Brushes.Transparent;
                check.Template = CreateSettingsCheckTemplate(activeDark);
            }
            UpdateSettingsResetVisual();
        }

        private void UpdateSettingsResetVisual()
        {
            if (settingsResetButton == null || palette == null) return;
            settingsResetButton.Foreground = Solid(activeDark ? C(0xFFFFFFFF) : C(0xFF1D1D1F));
            settingsResetButton.Background = Solid(settingsResetHover
                ? (activeDark ? C(0xFF252527) : C(0xFFF0F0F0))
                : (activeDark ? C(0xFF2A2A2C) : C(0xFFFAFAFC)));
            settingsResetButton.BorderBrush = Solid(settingsResetHover
                ? (activeDark ? C(0xFFCCCCCC) : C(0xFFE0E0E0))
                : (activeDark ? C(0x29FFFFFF) : C(0xFFF0F0F0)));
        }

        private static bool Checked(CheckBox check)
        {
            return check.IsChecked == true;
        }

        private void UpdateSettingsChecksFromOptions()
        {
            if (settingsChecks.Count != 12) return;
            settingsChecks[0].IsChecked = showStatus;
            settingsChecks[1].IsChecked = showTool;
            settingsChecks[2].IsChecked = showTurn;
            settingsChecks[3].IsChecked = showStep;
            settingsChecks[4].IsChecked = showElapsed;
            settingsChecks[5].IsChecked = showSubagents;
            settingsChecks[6].IsChecked = showJobs;
            settingsChecks[7].IsChecked = showTodo;
            settingsChecks[8].IsChecked = showApprovalInfo;
            settingsChecks[9].IsChecked = showInactivity;
            settingsChecks[10].IsChecked = showMiniOthers;
            settingsChecks[11].IsChecked = showFooterStats;
        }

        private void ReadSettingsChecksFromOptions()
        {
            if (settingsChecks.Count != 12) return;
            showStatus = Checked(settingsChecks[0]);
            showTool = Checked(settingsChecks[1]);
            showTurn = Checked(settingsChecks[2]);
            showStep = Checked(settingsChecks[3]);
            showElapsed = Checked(settingsChecks[4]);
            showSubagents = Checked(settingsChecks[5]);
            showJobs = Checked(settingsChecks[6]);
            showTodo = Checked(settingsChecks[7]);
            showApprovalInfo = Checked(settingsChecks[8]);
            showInactivity = Checked(settingsChecks[9]);
            showMiniOthers = Checked(settingsChecks[10]);
            showFooterStats = Checked(settingsChecks[11]);
        }

        private void SettingsCheckChanged(object sender, RoutedEventArgs e)
        {
            if (writingSettingsChecks || updatingSettingsUi) return;
            ReadSettingsChecksFromOptions();
            PersistState();
            Render();
        }

        private void ResetDisplayOptions()
        {
            updatingSettingsUi = true;
            showStatus = true;
            showTool = true;
            showTurn = true;
            showElapsed = true;
            showSubagents = true;
            showJobs = true;
            showTodo = true;
            showMiniOthers = true;
            showFooterStats = true;
            showApprovalInfo = false;
            showStep = false;
            showInactivity = false;
            UpdateSettingsChecksFromOptions();
            updatingSettingsUi = false;
            PersistState();
            Render();
        }

        private void ToggleSettingsWindow()
        {
            if (settingsOpen)
            {
                CloseSettingsWindow("gear");
            }
            else if (!miniMode)
            {
                OpenSettingsWindow();
            }
            UpdateSettingsButtonVisual();
        }

        private void OpenSettingsWindow()
        {
            if (settingsOpen || settingsWindow == null) return;
            settingsOpen = true;
            settingsPointerWasDown = false;
            settingsEscapeWasDown = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
            UpdateSettingsWindowTheme();
            settingsWindow.Left = Left + CurrentWidth + SettingsWindowGap;
            settingsWindow.Top = Top;
            settingsWindow.Show();
            settingsWindow.UpdateLayout();
            PositionSettingsWindow();
            if (glassActive)
            {
                WindowGlass.Enable(settingsWindow, SettingsGlassTint(activeDark), 16.0);
            }
            settingsWindow.Activate();
            settingsWindow.Focus();
            settingsDismissTimer.Start();
            Diag.Log("settings open");
            UpdateSettingsButtonVisual();
        }

        private void CloseSettingsWindow(string reason)
        {
            if (!settingsOpen)
            {
                return;
            }
            settingsOpen = false;
            settingsDismissTimer.Stop();
            Diag.Log("settings close " + (reason ?? ""));
            if (settingsWindow != null && settingsWindow.IsVisible) settingsWindow.Hide();
            UpdateSettingsButtonVisual();
        }

        private void CloseSettingsWindow()
        {
            CloseSettingsWindow("unspecified");
        }

        private void PositionSettingsWindow()
        {
            if (!settingsOpen || settingsWindow == null) return;
            Rect area = SystemParameters.WorkArea;
            double width = settingsWindow.ActualWidth > 0 ? settingsWindow.ActualWidth : SettingsWindowWidth;
            double height = settingsWindow.ActualHeight > 0 ? settingsWindow.ActualHeight : 420.0;
            double gap = SettingsWindowGap;
            double rightLeft = Left + CurrentWidth + gap;
            double leftLeft = Left - width - gap;
            bool fitsRight = rightLeft >= area.Left && rightLeft + width <= area.Right;
            bool fitsLeft = leftLeft >= area.Left && leftLeft + width <= area.Right;
            double x;
            if (fitsRight) x = rightLeft;
            else if (fitsLeft) x = leftLeft;
            else
            {
                double rightSpace = area.Right - (Left + CurrentWidth);
                double leftSpace = Left - area.Left;
                x = rightSpace >= leftSpace ? rightLeft : leftLeft;
            }
            double maxLeft = Math.Max(area.Left, area.Right - width);
            double maxTop = Math.Max(area.Top, area.Bottom - height);
            settingsWindow.Left = Clamp(x, area.Left, maxLeft);
            settingsWindow.Top = Clamp(Top, area.Top, maxTop);
        }

        private void CheckSettingsOutsideClick()
        {
            if (!settingsOpen || settingsWindow == null) return;
            bool escapeDown = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
            if (escapeDown && !settingsEscapeWasDown)
            {
                CloseSettingsWindow("escape");
                return;
            }
            settingsEscapeWasDown = escapeDown;
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (!down)
            {
                settingsPointerWasDown = false;
                return;
            }
            if (settingsPointerWasDown) return;
            settingsPointerWasDown = true;

            NativePoint cursor;
            if (!GetCursorPos(out cursor)) return;
            try
            {
                Point panelPoint = settingsWindow.PointFromScreen(new Point(cursor.X, cursor.Y));
                if (panelPoint.X >= 0 && panelPoint.Y >= 0
                    && panelPoint.X <= settingsWindow.ActualWidth
                    && panelPoint.Y <= settingsWindow.ActualHeight)
                    return;

                Point overlayPoint = PointFromScreen(new Point(cursor.X, cursor.Y));
                if (!clickThrough && IsPointInVisibleBody(overlayPoint)
                    && (IsPointInToggle(overlayPoint) || IsPointInTheme(overlayPoint) || IsPointInSettings(overlayPoint)))
                    return;
            }
            catch
            {
            }
            CloseSettingsWindow("outside-click");
        }

        private double MeasureContentHeight()
        {
            content.Width = CardWidth;
            content.Height = double.NaN;
            content.InvalidateMeasure();
            content.Measure(new Size(CardWidth, double.PositiveInfinity));
            double measured = Math.Ceiling(content.DesiredSize.Height);
            return measured > 0 ? measured : RowCardHeight + 7.0;
        }

        private double CurrentWidth
        {
            get { return miniMode ? MiniWidth : CardWidth; }
        }

        private double CurrentRadius
        {
            get { return miniMode ? MiniRadius : FullRadius; }
        }

        private void ApplyChromeShape()
        {
            if (chrome == null) return;
            CornerRadius corners = new CornerRadius(CurrentRadius);
            baseLayer.CornerRadius = corners;
            sheenLayer.CornerRadius = corners;
            rimLayer.CornerRadius = corners;
            if (glassActive && sourceReady) WindowGlass.ApplyRoundedRegion(this, CurrentRadius);
        }

        private void UpdateModeVisibility()
        {
            if (content == null || miniPanel == null) return;
            content.Visibility = miniMode ? Visibility.Collapsed : Visibility.Visible;
            miniPanel.Visibility = miniMode ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void FadeIn(UIElement element)
        {
            if (element == null) return;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, PageFadeDuration);
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            fade.FillBehavior = FillBehavior.HoldEnd;
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void ToggleDisplayMode()
        {
            if (exiting) return;
            double oldLeft = Left;
            double oldTop = Top;
            double oldWidth = CurrentWidth;
            double oldHeight = cardHeight;
            miniMode = !miniMode;
            toggleHover = false;
            pressingSettings = false;
            AnimatePress(settingsButton, settingsPressScale, ref settingsPressApplied, false);
            settingsHover = false;
            UpdateModeVisibility();
            EnsureSystemThemeFresh();

            if (!miniMode)
            {
                // Expanding lands on the page that owns the session currently shown
                // by the mini summary, then restarts the normal 4-second carousel.
                var rows = Rows(snapshot, "sessions");
                if (rows.Count > 0)
                {
                    int pages = (rows.Count + PageSize - 1) / PageSize;
                    int perPage = (rows.Count + pages - 1) / pages;
                    if (perPage < 1) perPage = 1;
                    if (perPage > PageSize) perPage = PageSize;
                    int summaryRow = miniIndex >= 0 && miniIndex < rows.Count ? miniIndex : 0;
                    carouselPage = summaryRow / perPage;
                    if (carouselPage >= pages) carouselPage = pages - 1;
                }
                else
                {
                    carouselPage = 0;
                }
                carouselAt = DateTime.UtcNow;
                // Populate the retained full rows before measuring: after starting
                // directly in mini mode the hidden panel has not been laid out yet.
                RenderFull(false);
            }

            double newWidth = CurrentWidth;
            double newHeight = miniMode ? MiniHeight : MeasureContentHeight();
            Rect area = SystemParameters.WorkArea;
            bool nearRight = (area.Right - (oldLeft + oldWidth)) <= AnchorSlop;
            bool nearBottom = (area.Bottom - (oldTop + oldHeight)) <= AnchorSlop;
            // Keep the continuous centre anchor so WPF's whole-pixel window
            // placement cannot accumulate a 1px drift when toggling back and forth.
            double newLeft = nearRight
                ? oldLeft + oldWidth - newWidth
                : anchorCenterX - newWidth / 2.0;
            double newTop = nearBottom
                ? oldTop + oldHeight - newHeight
                : anchorCenterY - newHeight / 2.0;
            double maxLeft = Math.Max(area.Left, area.Right - newWidth);
            double maxTop = Math.Max(area.Top, area.Bottom - newHeight);
            newLeft = Clamp(newLeft, area.Left, maxLeft);
            newTop = Clamp(newTop, area.Top, maxTop);
            anchorBottom = nearBottom || (maxTop > area.Top && newTop >= maxTop - 0.5);
            anchoredBottomEdge = newTop + newHeight;
            anchorCenterX = newLeft + newWidth / 2.0;
            anchorCenterY = newTop + newHeight / 2.0;
            legacyNeedsMigration = false;
            positionReady = true;

            ApplyGeometry(newLeft, newTop, newHeight);
            if (miniMode) RenderMini();
            FadeIn(miniMode ? (UIElement)miniPanel : content);
            UpdateModeButtonVisual();
            UpdateThemeButtonVisual();
            UpdateSettingsButtonVisual();
            PersistState();
            Diag.Log(string.Format("mode {0} rect={1:0.##}x{2:0.##} at ({3:0.##},{4:0.##})",
                miniMode ? "mini" : "full", newWidth, newHeight, newLeft, newTop));
        }

        private void ApplyGeometry(double newLeft, double newTop, double newCardHeight)
        {
            cardHeight = newCardHeight;
            double width = CurrentWidth;
            Width = width;
            Height = newCardHeight;
            root.Width = width;
            root.Height = newCardHeight;
            chrome.Width = width;
            chrome.Height = newCardHeight;
            content.Width = CardWidth;
            if (!miniMode) content.Height = newCardHeight;
            miniPanel.Width = MiniWidth;
            miniPanel.Height = MiniHeight;
            Left = newLeft;
            Top = newTop;
            ApplyChromeShape();
            if (settingsOpen) PositionSettingsWindow();
        }

        private void ApplyLayout(int visibleRows, bool hasPage)
        {
            double newCardHeight = miniMode ? MiniHeight : MeasureContentHeight();
            double width = CurrentWidth;
            Rect area = SystemParameters.WorkArea;
            double maxLeft = Math.Max(area.Left, area.Right - width);
            double maxTop = Math.Max(area.Top, area.Bottom - newCardHeight);
            double newLeft;
            double newTop;

            if (legacyNeedsMigration && snapshot != null)
            {
                // Version 1 had a 360px card. Keep a card that lived near the
                // right/bottom edge pinned there; otherwise keep its top-left.
                double oldRight = savedLeft + LegacyWidth;
                double oldBottom = savedTop + LegacyHeight(visibleRows, hasPage);
                double gapRight = area.Right - oldRight;
                double gapBottom = area.Bottom - oldBottom;
                bool nearRight = gapRight >= -AnchorSlop && gapRight <= AnchorSlop;
                bool nearBottom = gapBottom >= -AnchorSlop && gapBottom <= AnchorSlop;
                newLeft = nearRight ? oldRight - CardWidth : savedLeft;
                newTop = nearBottom ? oldBottom - newCardHeight : savedTop;
                newLeft = Clamp(newLeft, area.Left, maxLeft);
                newTop = Clamp(newTop, area.Top, maxTop);
                anchorBottom = nearBottom || (maxTop > area.Top && newTop >= maxTop - 0.5);
                anchoredBottomEdge = newTop + newCardHeight;
                anchorCenterX = newLeft + width / 2.0;
                anchorCenterY = newTop + newCardHeight / 2.0;
                positionReady = true;
                legacyNeedsMigration = false;
                Diag.Log(string.Format("migrated v1 layout: old=({0:0.##},{1:0.##}) new=({2:0.##},{3:0.##}) card={4:0.##}x{5:0.##} anchorBottom={6}",
                    savedLeft, savedTop, newLeft, newTop, CardWidth, newCardHeight, anchorBottom));
            }
            else if (!positionReady)
            {
                if (hasSavedPosition && legacyRestore)
                {
                    // The first frame can arrive just after Show(). Hold the old
                    // position provisionally until the real row count is known.
                    newLeft = Clamp(savedLeft, area.Left, maxLeft);
                    newTop = Clamp(savedTop, area.Top, maxTop);
                    anchorBottom = false;
                    anchoredBottomEdge = newTop + newCardHeight;
                    positionReady = true;
                }
                else if (hasSavedPosition)
                {
                    newLeft = Clamp(savedLeft, area.Left, maxLeft);
                    newTop = anchorBottom ? anchoredBottomEdge - newCardHeight : savedTop;
                    newTop = Clamp(newTop, area.Top, maxTop);
                    anchoredBottomEdge = newTop + newCardHeight;
                    positionReady = true;
                }
                else
                {
                    newLeft = Clamp(area.Left + (area.Width - width) / 2.0, area.Left, maxLeft);
                    newTop = Clamp(area.Top + 24.0, area.Top, maxTop);
                    anchorBottom = false;
                    anchoredBottomEdge = newTop + newCardHeight;
                    positionReady = true;
                }
                anchorCenterX = newLeft + width / 2.0;
                anchorCenterY = newTop + newCardHeight / 2.0;
            }
            else
            {
                double currentLeft = Left;
                double currentTop = Top;
                bool sizeChanged = Math.Abs(newCardHeight - cardHeight) > 0.01;
                newLeft = currentLeft;
                newTop = (sizeChanged && anchorBottom) ? anchoredBottomEdge - newCardHeight : currentTop;
                newLeft = Clamp(newLeft, area.Left, maxLeft);
                newTop = Clamp(newTop, area.Top, maxTop);
                anchoredBottomEdge = newTop + newCardHeight;
                if (sizeChanged)
                {
                    anchorCenterX = newLeft + width / 2.0;
                    anchorCenterY = newTop + newCardHeight / 2.0;
                }
            }

            ApplyGeometry(newLeft, newTop, newCardHeight);
        }

        private void UpdateAnchorAfterDrag()
        {
            Rect area = SystemParameters.WorkArea;
            double currentLeft = Left;
            double currentTop = Top;
            double bottom = currentTop + cardHeight;
            double gap = area.Bottom - bottom;
            anchorBottom = gap >= -AnchorSlop && gap <= AnchorSlop;
            double maxLeft = Math.Max(area.Left, area.Right - CurrentWidth);
            double maxTop = Math.Max(area.Top, area.Bottom - cardHeight);
            double newLeft = Clamp(currentLeft, area.Left, maxLeft);
            double newTop = Clamp(currentTop, area.Top, maxTop);
            if (anchorBottom)
            {
                anchoredBottomEdge = Math.Min(area.Bottom, bottom);
                newTop = Clamp(anchoredBottomEdge - cardHeight, area.Top, maxTop);
            }
            anchoredBottomEdge = newTop + cardHeight;
            anchorCenterX = newLeft + CurrentWidth / 2.0;
            anchorCenterY = newTop + cardHeight / 2.0;
            Left = newLeft;
            Top = newTop;
        }

        private void ResetPosition()
        {
            Rect area = SystemParameters.WorkArea;
            double maxLeft = Math.Max(area.Left, area.Right - CurrentWidth);
            double maxTop = Math.Max(area.Top, area.Bottom - cardHeight);
            double newLeft = Clamp(area.Left + (area.Width - CurrentWidth) / 2.0, area.Left, maxLeft);
            double newTop = Clamp(area.Top + 24.0, area.Top, maxTop);
            anchorBottom = false;
            anchoredBottomEdge = newTop + cardHeight;
            anchorCenterX = newLeft + CurrentWidth / 2.0;
            anchorCenterY = newTop + cardHeight / 2.0;
            legacyNeedsMigration = false;
            positionReady = true;
            ApplyGeometry(newLeft, newTop, cardHeight);
            PersistState();
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static double LegacyHeight(int visibleRows, bool hasPage)
        {
            int lines = Math.Max(1, Math.Min(visibleRows, PageSize));
            return 3.0 + lines * 32.0 + (hasPage ? 15.0 : 0.0) + 6.0;
        }

        // ---------- pipe ----------

        private void PipeLoop()
        {
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (!exiting)
            {
                try
                {
                    using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.In))
                    {
                        pipe.Connect(2500);
                        everConnected = true;
                        failedConnects = 0;
                        Diag.Log("pipe-connected");
                        using (var reader = new StreamReader(pipe, Encoding.UTF8))
                        {
                            string line;
                            while (!exiting && (line = reader.ReadLine()) != null)
                            {
                                var parsed = ParseSnapshot(line);
                                if (parsed != null)
                                {
                                    var frame = parsed;
                                    Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        snapshot = frame;
                                        Render();
                                    }));
                                }
                            }
                        }
                    }
                }
                catch
                {
                }

                if (exiting) return;
                failedConnects++;

                bool lost = everConnected && failedConnects >= 3;
                bool never = !everConnected && DateTime.UtcNow > deadline;
                if (lost || never)
                {
                    Diag.Log(lost ? "pipe-lost" : "never-connected");
                    Dispatcher.BeginInvoke(new Action(Quit));
                    return;
                }
                Thread.Sleep(900);
            }
        }

        private static Dictionary<string, object> ParseSnapshot(string line)
        {
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                return serializer.Deserialize<Dictionary<string, object>>(line);
            }
            catch
            {
                return null;
            }
        }

        private static string Str(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict != null && dict.TryGetValue(key, out value) && value != null) return Convert.ToString(value);
            return "";
        }

        private static long Num(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict != null && dict.TryGetValue(key, out value) && value != null)
            {
                long parsed;
                if (long.TryParse(Convert.ToString(value), out parsed)) return parsed;
            }
            return 0;
        }

        // Row keys must work for both snapshot shapes: the local plugin sends a
        // session id, while the privacy-hardened plugin strips ids and only keeps
        // display fields. Prefer id, then a stable combination of visible fields.
        private static string RowKey(Dictionary<string, object> row, int index)
        {
            string id = Str(row, "id");
            if (id.Length > 0) return "id|" + id;
            string title = Str(row, "title");
            long startedAt = Num(row, "startedAt");
            long turn = Num(row, "turn");
            if (title.Length > 0 || startedAt > 0 || turn > 0)
            {
                return "row|" + title + "|" + startedAt.ToString(CultureInfo.InvariantCulture) + "|" + turn.ToString(CultureInfo.InvariantCulture);
            }
            return "index|" + index.ToString(CultureInfo.InvariantCulture);
        }

        private static bool Flag(Dictionary<string, object> dict, string key)
        {
            object value;
            return dict != null && dict.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        private static List<Dictionary<string, object>> Rows(Dictionary<string, object> dict, string key)
        {
            var result = new List<Dictionary<string, object>>();
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null) return result;
            var array = value as IEnumerable;
            if (array == null) return result;
            foreach (var item in array)
            {
                var row = item as Dictionary<string, object>;
                if (row != null) result.Add(row);
            }
            return result;
        }

        // ---------- render ----------

        private void Render()
        {
            if (exiting) return;
            EnsureSystemThemeFresh();
            EnsureGlassFresh(false);
            if (miniMode)
            {
                RenderMini();
                return;
            }
            RenderFull(true);
        }

        private void RenderMini()
        {
            var rows = Rows(snapshot, "sessions");
            if (rows.Count == 0)
            {
                miniIndex = -1;
                RowStateKind placeholderKind = RowStateKind.ReadDone;
                if (!miniView.HasStyle || miniView.Kind != placeholderKind || !ReferenceEquals(miniView.CurrentPalette, palette))
                    miniView.SetStyle(palette, placeholderKind);
                miniView.UpdateContent(snapshot == null ? "未连接" : "等待会话", "", 0);
                ApplyLayout(1, false);
                return;
            }

            int best = 0;
            RowStateKind bestKind = KindOf(rows[0]);
            int bestPriority = PriorityOf(bestKind);
            for (int i = 1; i < rows.Count; i++)
            {
                RowStateKind kind = KindOf(rows[i]);
                int priority = PriorityOf(kind);
                if (priority < bestPriority)
                {
                    best = i;
                    bestKind = kind;
                    bestPriority = priority;
                }
            }
            miniIndex = best;
            if (!miniView.HasStyle || miniView.Kind != bestKind || !ReferenceEquals(miniView.CurrentPalette, palette))
                miniView.SetStyle(palette, bestKind);
            string title = Str(rows[best], "title");
            if (string.IsNullOrEmpty(title)) title = "未命名会话";
            miniView.UpdateContent(title, MiniStatusText(rows[best], bestKind), showMiniOthers ? rows.Count - 1 : 0);
            ApplyLayout(1, false);
        }

        private void RenderFull(bool applyLayout)
        {
            var rows = Rows(snapshot, "sessions");
            if (rows.Count == 0)
            {
                rowViews.Clear();
                rowHost.Children.Clear();
                placeholderText.Text = snapshot == null ? "未连接到 DeepSeek Harness" : "等待 DeepSeek Harness 会话";
                rowHost.Children.Add(placeholderCard);
                pageText.Visibility = Visibility.Visible;
                pageText.Text = "";
                lastRenderedPage = -1;
                lastShownPage = -1;
                rowHost.BeginAnimation(UIElement.OpacityProperty, null);
                rowHost.Opacity = 1.0;
                if (applyLayout) ApplyLayout(1, false);
                return;
            }

            int pages = (rows.Count + PageSize - 1) / PageSize;
            int perPage = (rows.Count + pages - 1) / pages;
            if (perPage < 1) perPage = 1;
            if (perPage > PageSize) perPage = PageSize;
            DateTime now = DateTime.UtcNow;
            if (pages <= 1)
            {
                carouselPage = 0;
                carouselAt = now;
            }
            else if (carouselPage >= pages)
            {
                carouselPage = 0;
                carouselAt = now;
            }
            else if ((now - carouselAt).TotalMilliseconds >= CarouselMs)
            {
                carouselPage = (carouselPage + 1) % pages;
                carouselAt = now;
            }

            int start = carouselPage * perPage;
            if (start != lastRenderedPage)
            {
                lastRenderedPage = start;
                Diag.Log(string.Format("page {0}/{1} rows={2}", carouselPage + 1, pages, rows.Count));
            }

            long nowMs = NowMs();
            // Anonymised snapshots have no id, so derive one key per snapshot
            // row up front and disambiguate rare collisions before touching
            // rowViews. Every row then owns exactly one RowVisual for this tick.
            var keys = new string[rows.Count];
            var usedKeys = new HashSet<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                string baseKey = RowKey(rows[i], i);
                string key = baseKey;
                int suffix = 2;
                while (!usedKeys.Add(key)) key = baseKey + "#" + suffix++.ToString(CultureInfo.InvariantCulture);
                keys[i] = key;
            }
            var desired = new List<RowVisual>();
            for (int i = start; i < rows.Count && i < start + perPage; i++)
            {
                string key = keys[i];
                RowVisual view;
                bool isNew = !rowViews.TryGetValue(key, out view);
                if (isNew)
                {
                    view = new RowVisual();
                    rowViews[key] = view;
                }
                UpdateRow(view, rows[i], nowMs, palette, !isNew);
                desired.Add(view);
            }

            // Rows off screen are no longer in the session snapshot; release them.
            if (rowViews.Count > rows.Count)
            {
                var live = new HashSet<string>();
                for (int i = 0; i < rows.Count; i++) live.Add(keys[i]);
                var stale = new List<string>();
                foreach (string key in rowViews.Keys) if (!live.Contains(key)) stale.Add(key);
                for (int i = 0; i < stale.Count; i++) rowViews.Remove(stale[i]);
            }

            // Retain row controls between ticks. Clearing and rebuilding every
            // 500ms would restart the progress transition instead of letting it
            // settle. Only rebuild the child list when membership or order moves.
            bool sameChildren = rowHost.Children.Count == desired.Count;
            if (sameChildren)
            {
                for (int i = 0; i < desired.Count; i++)
                {
                    if (!ReferenceEquals(rowHost.Children[i], desired[i].Card))
                    {
                        sameChildren = false;
                        break;
                    }
                }
            }
            if (!sameChildren)
            {
                rowHost.Children.Clear();
                for (int i = 0; i < desired.Count; i++) rowHost.Children.Add(desired[i].Card);
            }

            bool pageChanged = carouselPage != lastShownPage;
            lastShownPage = carouselPage;
            if (pageChanged)
            {
                rowHost.BeginAnimation(UIElement.OpacityProperty, null);
                rowHost.Opacity = 1.0;
                DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, PageFadeDuration);
                fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                fade.FillBehavior = FillBehavior.HoldEnd;
                rowHost.BeginAnimation(UIElement.OpacityProperty, fade);
            }

            pageText.Visibility = Visibility.Visible;
            pageText.Text = showFooterStats
                ? (pages > 1
                    ? string.Format("{0} / {1}  ·  {2} 个会话", carouselPage + 1, pages, rows.Count)
                    : string.Format("{0} 个会话", rows.Count))
                : "";
            if (applyLayout) ApplyLayout(perPage, pages > 1);
        }

        private void UpdateRow(RowVisual view, Dictionary<string, object> row, long now, ThemePalette p, bool animate)
        {
            bool isRunning = Flag(row, "running");
            string status = Str(row, "status");
            bool isWaiting = status == "waiting" || Flag(row, "waiting");
            bool isError = status == "error";
            // A finished turn reads green only while the user has not opened the
            // session yet, matching the green dot DSH's own session list shows.
            bool isDone = !isRunning && !isWaiting && !isError && status == "done" && Flag(row, "unread");
            RowStateKind kind = isWaiting
                ? RowStateKind.Waiting
                : (isError
                    ? RowStateKind.Error
                    : (isRunning
                        ? RowStateKind.Running
                        : (isDone ? RowStateKind.UnreadDone : RowStateKind.ReadDone)));

            string title = Str(row, "title");
            if (string.IsNullOrEmpty(title)) title = "未命名会话";

            string tool = Str(row, "tool");
            long turn = Num(row, "turn");
            long step = Num(row, "step");
            long started = Num(row, "startedAt");
            long lastEvent = Num(row, "lastEventAt");
            long jobs = Num(row, "jobs");
            bool active = isRunning || isWaiting;
            string elapsed = active && started > 0 && now > started ? FormatElapsed(now - started) : "";
            var parts = new List<string>();
            if (showStatus)
            {
                if (isWaiting)
                {
                    // An approval and a question both park the turn on the human, but
                    // they read differently: one needs a permit, the other an answer.
                    string approvalTool = Str(row, "approvalTool");
                    string waitKind = Str(row, "waitKind");
                    string waitLabel = waitKind == "question" ? "等待回答" : "等待审批";
                    parts.Add(showTool && !string.IsNullOrEmpty(approvalTool)
                        ? waitLabel + " " + approvalTool
                        : waitLabel);
                }
                else
                {
                    parts.Add(isRunning
                        ? (showTool && !string.IsNullOrEmpty(tool) ? "执行 " + tool : "执行中")
                        : (isError ? "失败" : (status == "done" ? "已完成" : "空闲")));
                }
            }
            if (showApprovalInfo && isWaiting && Str(row, "waitKind") != "question")
            {
                string reason = CollapseWhitespace(Str(row, "approvalReason"));
                bool fromChild = Flag(row, "approvalFromChild");
                if (fromChild)
                {
                    parts.Add(reason.Length > 0 ? "子代理请求：" + reason : "子代理请求");
                }
                else if (reason.Length > 0)
                {
                    parts.Add("事由：" + reason);
                }
            }
            if (showTurn && active && turn > 0) parts.Add("turn " + turn);
            if (showStep && active && step > 0) parts.Add("step " + step);
            if (showElapsed && elapsed.Length > 0) parts.Add(elapsed);
            if (showInactivity && active && lastEvent > 0 && now > lastEvent)
            {
                long quiet = now - lastEvent;
                if (quiet >= InactivityThresholdMs) parts.Add("无新事件 " + FormatElapsed(quiet));
            }
            long subs = Num(row, "subagents");
            long subsActive = Num(row, "subagentsActive");
            if (showSubagents && subs > 0)
            {
                parts.Add(subsActive > 0
                    ? string.Format("子代理 {0} 次 · 并发 {1}", subs, subsActive)
                    : string.Format("子代理 {0} 次", subs));
            }
            if (showJobs && jobs > 0) parts.Add(string.Format("后台任务 {0} 个", jobs));

            if (!view.HasStyle || view.Kind != kind || !ReferenceEquals(view.CurrentPalette, p))
                view.SetStyle(p, kind);
            view.UpdateContent(title, string.Join(" · ", parts.ToArray()));
            view.UpdateProgress(
                showTodo ? Num(row, "todoDone") : 0,
                showTodo ? Num(row, "todoTotal") : 0,
                animate);
        }

        private static RowStateKind KindOf(Dictionary<string, object> row)
        {
            bool isRunning = Flag(row, "running");
            string status = Str(row, "status");
            bool isWaiting = status == "waiting" || Flag(row, "waiting");
            bool isError = status == "error";
            bool isDone = !isRunning && !isWaiting && !isError && status == "done" && Flag(row, "unread");
            return isWaiting
                ? RowStateKind.Waiting
                : (isError
                    ? RowStateKind.Error
                    : (isRunning
                        ? RowStateKind.Running
                        : (isDone ? RowStateKind.UnreadDone : RowStateKind.ReadDone)));
        }

        private static int PriorityOf(RowStateKind kind)
        {
            switch (kind)
            {
                case RowStateKind.Waiting: return 0;
                case RowStateKind.Error: return 1;
                case RowStateKind.Running: return 2;
                case RowStateKind.UnreadDone: return 3;
                default: return 4;
            }
        }

        private string MiniStatusText(Dictionary<string, object> row, RowStateKind kind)
        {
            if (!showStatus) return "";
            if (kind == RowStateKind.Waiting)
            {
                string approvalTool = Str(row, "approvalTool");
                string waitKind = Str(row, "waitKind");
                string waitLabel = waitKind == "question" ? "等待回答" : "等待审批";
                return showTool && !string.IsNullOrEmpty(approvalTool) ? waitLabel + " " + approvalTool : waitLabel;
            }
            if (kind == RowStateKind.Running)
            {
                string tool = Str(row, "tool");
                return showTool && !string.IsNullOrEmpty(tool) ? "执行 " + tool : "执行中";
            }
            if (kind == RowStateKind.Error) return "失败";
            if (kind == RowStateKind.UnreadDone) return "已完成";
            return Str(row, "status") == "done" ? "已完成" : "空闲";
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static string FormatElapsed(long ms)
        {
            if (ms < 0) ms = 0;
            TimeSpan span = TimeSpan.FromMilliseconds(ms);
            if (span.TotalHours >= 1) return string.Format("{0}h{1:00}m", (int)span.TotalHours, span.Minutes);
            if (span.TotalMinutes >= 1) return string.Format("{0}m{1:00}s", (int)span.TotalMinutes, span.Seconds);
            return string.Format("{0}s", span.Seconds);
        }

        private static string CollapseWhitespace(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var collapsed = new StringBuilder(text.Length);
            bool pendingSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (collapsed.Length > 0) pendingSpace = true;
                    continue;
                }
                if (pendingSpace)
                {
                    collapsed.Append(' ');
                    pendingSpace = false;
                }
                collapsed.Append(ch);
            }
            return collapsed.ToString();
        }

        // ---------- compact summary ----------

        private sealed class MiniVisual
        {
            public readonly Border Card;
            public RowStateKind Kind;
            public ThemePalette CurrentPalette;
            public bool HasStyle;
            private readonly Border marker;
            private readonly TextBlock title;
            private readonly TextBlock meta;
            private readonly TextBlock plus;

            public MiniVisual()
            {
                Card = new Border
                {
                    Width = MiniWidth,
                    Height = MiniHeight,
                    CornerRadius = new CornerRadius(MiniRadius),
                    BorderThickness = new Thickness(OuterHairline),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                };
                // Keep the right end clear for the always-visible theme and mode buttons.
                Grid grid = new Grid { Margin = new Thickness(0, 0, MiniContentRight, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                marker = new Border
                {
                    Width = 3.5,
                    Height = 20,
                    CornerRadius = new CornerRadius(2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(13, 0, 9, 0),
                };
                DropShadowEffect glow = new DropShadowEffect
                {
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Direction = 0,
                    RenderingBias = RenderingBias.Quality,
                };
                marker.Effect = glow;
                Grid.SetColumn(marker, 0);
                grid.Children.Add(marker);

                StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                title = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                meta = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 10,
                    FontWeight = FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0),
                };
                text.Children.Add(title);
                text.Children.Add(meta);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);

                plus = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(6, 0, 0, 0),
                };
                Typography.SetNumeralAlignment(plus, FontNumeralAlignment.Tabular);
                Grid.SetColumn(plus, 2);
                grid.Children.Add(plus);
                Card.Child = grid;
            }

            public void ApplyPalette(ThemePalette p)
            {
                if (!HasStyle) return;
                SetStyle(p, Kind);
            }

            public void SetStyle(ThemePalette p, RowStateKind kind)
            {
                Kind = kind;
                CurrentPalette = p;
                HasStyle = true;
                Color accent = AccentFor(p, kind);
                Card.Background = Solid(RowBackgroundFor(p, kind));
                Card.BorderBrush = Solid(RowBorderFor(p, kind));
                marker.Background = BuildMarkerBrush(accent);
                DropShadowEffect glow = marker.Effect as DropShadowEffect;
                if (glow != null)
                {
                    glow.Color = accent;
                    glow.Opacity = p.MarkerGlowOpacity;
                }
                title.Foreground = Solid(TitleFor(p, kind));
                title.FontWeight = kind == RowStateKind.ReadDone ? FontWeights.Normal : FontWeights.SemiBold;
                meta.Foreground = Solid(kind == RowStateKind.ReadDone ? p.ReadMeta : p.Meta);
                plus.Foreground = Solid(kind == RowStateKind.ReadDone ? p.ReadMeta : p.Fraction);
            }

            public void UpdateContent(string titleText, string metaText, int otherCount)
            {
                title.Text = titleText;
                meta.Text = metaText;
                meta.Visibility = string.IsNullOrEmpty(metaText) ? Visibility.Collapsed : Visibility.Visible;
                plus.Text = otherCount > 0 ? string.Format(CultureInfo.InvariantCulture, "+{0}", otherCount) : "";
                plus.Visibility = otherCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // ---------- retained row ----------

        private sealed class RowVisual
        {
            public readonly Border Card;
            public RowStateKind Kind;
            public ThemePalette CurrentPalette;
            public bool HasStyle;
            private readonly Border marker;
            private readonly TextBlock title;
            private readonly TextBlock meta;
            private readonly StackPanel tail;
            private readonly TextBlock fraction;
            private readonly Border track;
            private readonly Border fill;
            private bool hasProgress;
            private double progressTarget;

            public RowVisual()
            {
                Card = new Border
                {
                    Height = RowCardHeight,
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, RowGap),
                };

                Grid grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                marker = new Border
                {
                    Width = 3.5,
                    Height = 18,
                    CornerRadius = new CornerRadius(2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 8, 0),
                };
                DropShadowEffect glow = new DropShadowEffect
                {
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Direction = 0,
                    RenderingBias = RenderingBias.Quality,
                };
                marker.Effect = glow;
                Grid.SetColumn(marker, 0);
                grid.Children.Add(marker);

                StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                title = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                meta = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 10,
                    FontWeight = FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0),
                };
                text.Children.Add(title);
                text.Children.Add(meta);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);

                tail = new StackPanel
                {
                    Width = ProgressTrackWidth,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 10, 0),
                    Visibility = Visibility.Collapsed,
                };
                fraction = new TextBlock
                {
                    FontFamily = UiFont,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right,
                };
                Typography.SetNumeralAlignment(fraction, FontNumeralAlignment.Tabular);
                tail.Children.Add(fraction);

                track = new Border
                {
                    Width = ProgressTrackWidth,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 2.5, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    ClipToBounds = true,
                };
                fill = new Border
                {
                    Height = 4,
                    Width = 0,
                    CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                track.Child = fill;
                tail.Children.Add(track);
                Grid.SetColumn(tail, 2);
                grid.Children.Add(tail);

                Card.Child = grid;
            }

            public void ApplyPalette(ThemePalette p)
            {
                if (!HasStyle) return;
                SetStyle(p, Kind);
            }

            public void SetStyle(ThemePalette p, RowStateKind kind)
            {
                Kind = kind;
                CurrentPalette = p;
                HasStyle = true;
                Color accent = AccentFor(p, kind);
                Card.Background = Solid(RowBackgroundFor(p, kind));
                Card.BorderBrush = Solid(RowBorderFor(p, kind));
                marker.Background = BuildMarkerBrush(accent);
                DropShadowEffect glow = marker.Effect as DropShadowEffect;
                if (glow != null)
                {
                    glow.Color = accent;
                    glow.Opacity = p.MarkerGlowOpacity;
                }
                title.Foreground = Solid(TitleFor(p, kind));
                title.FontWeight = kind == RowStateKind.ReadDone ? FontWeights.Normal : FontWeights.SemiBold;
                meta.Foreground = Solid(kind == RowStateKind.ReadDone ? p.ReadMeta : p.Meta);
                fraction.Foreground = Solid(FractionFor(p, kind));
                track.Background = Solid(kind == RowStateKind.ReadDone ? p.ReadTrack : p.Track);
                fill.Background = Solid(accent);
            }

            public void UpdateContent(string titleText, string metaText)
            {
                title.Text = titleText;
                meta.Text = metaText;
                meta.Visibility = string.IsNullOrEmpty(metaText) ? Visibility.Collapsed : Visibility.Visible;
            }

            public void UpdateProgress(long done, long total, bool animate)
            {
                if (total <= 0)
                {
                    tail.Visibility = Visibility.Collapsed;
                    if (hasProgress)
                    {
                        fill.BeginAnimation(Border.WidthProperty, null);
                        fill.Width = 0;
                    }
                    hasProgress = false;
                    progressTarget = 0;
                    fraction.Text = "";
                    return;
                }

                tail.Visibility = Visibility.Visible;
                fraction.Text = string.Format("{0}/{1}", done, total);
                double ratio = Math.Max(0.0, Math.Min(1.0, (double)done / (double)total));
                double target = ProgressTrackWidth * ratio;

                if (!hasProgress)
                {
                    fill.BeginAnimation(Border.WidthProperty, null);
                    fill.Width = target;
                    hasProgress = true;
                    progressTarget = target;
                    if (animate && target > 0.0) StartFillAnimation(0.0, target);
                }
                else if (Math.Abs(target - progressTarget) > 0.001)
                {
                    double from = fill.Width;
                    fill.BeginAnimation(Border.WidthProperty, null);
                    fill.Width = target;
                    progressTarget = target;
                    if (animate && Math.Abs(from - target) > 0.01) StartFillAnimation(from, target);
                }
            }

            private void StartFillAnimation(double from, double to)
            {
                DoubleAnimation animation = new DoubleAnimation(from, to, ProgressDuration);
                animation.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                animation.FillBehavior = FillBehavior.HoldEnd;
                fill.BeginAnimation(Border.WidthProperty, animation);
            }
        }

        // ---------- state ----------

        private void RestoreState()
        {
            try
            {
                if (!File.Exists(statePath)) return;
                var serializer = new JavaScriptSerializer();
                var state = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(statePath));
                if (state == null) return;
                object value;
                string theme = Str(state, "theme");
                if (theme == "dark" || theme == "light" || theme == "system") themePreference = theme;
                if (state.TryGetValue("clickThrough", out value) && value is bool) clickThrough = (bool)value;
                if (state.TryGetValue("elements", out value))
                {
                    var elements = value as Dictionary<string, object>;
                    if (elements != null)
                    {
                        if (elements.TryGetValue("status", out value) && value is bool) showStatus = (bool)value;
                        if (elements.TryGetValue("tool", out value) && value is bool) showTool = (bool)value;
                        if (elements.TryGetValue("turn", out value) && value is bool) showTurn = (bool)value;
                        if (elements.TryGetValue("elapsed", out value) && value is bool) showElapsed = (bool)value;
                        if (elements.TryGetValue("subagents", out value) && value is bool) showSubagents = (bool)value;
                        if (elements.TryGetValue("jobs", out value) && value is bool) showJobs = (bool)value;
                        if (elements.TryGetValue("todo", out value) && value is bool) showTodo = (bool)value;
                        if (elements.TryGetValue("miniOthers", out value) && value is bool) showMiniOthers = (bool)value;
                        if (elements.TryGetValue("footerStats", out value) && value is bool) showFooterStats = (bool)value;
                        if (elements.TryGetValue("approvalInfo", out value) && value is bool) showApprovalInfo = (bool)value;
                        if (elements.TryGetValue("step", out value) && value is bool) showStep = (bool)value;
                        if (elements.TryGetValue("inactivity", out value) && value is bool) showInactivity = (bool)value;
                    }
                }

                long version = 1;
                if (state.TryGetValue("version", out value) && value != null) long.TryParse(Convert.ToString(value), out version);
                if (version >= 2 && Str(state, "displayMode") == "mini") miniMode = true;
                if (state.TryGetValue("left", out value) && value != null && state.TryGetValue("top", out value) && value != null)
                {
                    double left;
                    double top;
                    if (double.TryParse(Convert.ToString(state["left"]), out left) && double.TryParse(Convert.ToString(state["top"]), out top)
                        && !double.IsNaN(left) && !double.IsNaN(top) && !double.IsInfinity(left) && !double.IsInfinity(top))
                    {
                        hasSavedPosition = true;
                        savedLeft = left;
                        savedTop = top;
                        legacyRestore = version < 2;
                        legacyNeedsMigration = legacyRestore;
                        if (!legacyRestore)
                        {
                            if (state.TryGetValue("anchorBottom", out value) && value is bool) anchorBottom = (bool)value;
                            if (state.TryGetValue("bottom", out value) && value != null)
                            {
                                double bottom;
                                if (double.TryParse(Convert.ToString(value), out bottom)) anchoredBottomEdge = bottom;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private void PersistState()
        {
            if (legacyNeedsMigration || !positionReady) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(statePath));
                double visibleLeft = Left;
                double visibleTop = Top;
                var state = new Dictionary<string, object>
                {
                    { "version", 2 },
                    { "left", visibleLeft },
                    { "top", visibleTop },
                    { "bottom", visibleTop + cardHeight },
                    { "anchorBottom", anchorBottom },
                    { "clickThrough", clickThrough },
                    { "theme", themePreference },
                    { "displayMode", miniMode ? "mini" : "full" },
                    {
                        "elements", new Dictionary<string, object>
                        {
                            { "status", showStatus },
                            { "tool", showTool },
                            { "turn", showTurn },
                            { "elapsed", showElapsed },
                            { "subagents", showSubagents },
                            { "jobs", showJobs },
                            { "todo", showTodo },
                            { "miniOthers", showMiniOthers },
                            { "footerStats", showFooterStats },
                            { "approvalInfo", showApprovalInfo },
                            { "step", showStep },
                            { "inactivity", showInactivity },
                        }
                    },
                };
                var serializer = new JavaScriptSerializer();
                File.WriteAllText(statePath, serializer.Serialize(state));
            }
            catch
            {
            }
        }

        // ---------- drawing helpers ----------

        private static Color AccentFor(ThemePalette p, RowStateKind kind)
        {
            switch (kind)
            {
                case RowStateKind.Waiting: return p.WaitingAccent;
                case RowStateKind.Running: return p.RunningAccent;
                case RowStateKind.Error: return p.ErrorAccent;
                case RowStateKind.UnreadDone: return p.UnreadAccent;
                default: return p.ReadAccent;
            }
        }

        private static Color TitleFor(ThemePalette p, RowStateKind kind)
        {
            switch (kind)
            {
                case RowStateKind.Waiting: return p.WaitingTitle;
                case RowStateKind.Error: return p.ErrorTitle;
                case RowStateKind.ReadDone: return p.ReadTitle;
                default: return p.TitlePrimary;
            }
        }

        private static Color FractionFor(ThemePalette p, RowStateKind kind)
        {
            if (kind == RowStateKind.UnreadDone) return p.UnreadFraction;
            if (kind == RowStateKind.ReadDone) return p.ReadFraction;
            return p.Fraction;
        }

        private static Color RowBackgroundFor(ThemePalette p, RowStateKind kind)
        {
            switch (kind)
            {
                case RowStateKind.Waiting: return p.WaitingBg;
                case RowStateKind.Running: return p.RunningBg;
                case RowStateKind.Error: return p.ErrorBg;
                case RowStateKind.UnreadDone: return p.UnreadBg;
                case RowStateKind.ReadDone: return p.ReadBg;
                default: return p.NormalBg;
            }
        }

        private static Color RowBorderFor(ThemePalette p, RowStateKind kind)
        {
            switch (kind)
            {
                case RowStateKind.Waiting: return p.WaitingBorder;
                case RowStateKind.Running: return p.RunningBorder;
                case RowStateKind.Error: return p.ErrorBorder;
                case RowStateKind.UnreadDone: return p.UnreadBorder;
                case RowStateKind.ReadDone: return p.ReadBorder;
                default: return p.NormalBorder;
            }
        }

        private static SolidColorBrush BuildBaseBrush(ThemePalette p)
        {
            return Solid(p.BaseTop);
        }

        private static SolidColorBrush BuildSheenBrush(ThemePalette p)
        {
            return Solid(Colors.Transparent);
        }

        private static SolidColorBrush BuildRimBrush(ThemePalette p)
        {
            return Solid(p.RimTop);
        }

        private static SolidColorBrush BuildMarkerBrush(Color accent)
        {
            return Solid(accent);
        }

        private static LinearGradientBrush Grad2(Color from, Color to, Point start, Point end)
        {
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = start;
            brush.EndPoint = end;
            brush.GradientStops.Add(new GradientStop(from, 0.0));
            brush.GradientStops.Add(new GradientStop(to, 1.0));
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush Grad3(Color from, Color mid, Color to, Point start, Point end)
        {
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = start;
            brush.EndPoint = end;
            brush.GradientStops.Add(new GradientStop(from, 0.0));
            brush.GradientStops.Add(new GradientStop(mid, 0.52));
            brush.GradientStops.Add(new GradientStop(to, 1.0));
            brush.Freeze();
            return brush;
        }

        private static SolidColorBrush Solid(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (byte)Math.Round(from.A + (to.A - from.A) * amount),
                (byte)Math.Round(from.R + (to.R - from.R) * amount),
                (byte)Math.Round(from.G + (to.G - from.G) * amount),
                (byte)Math.Round(from.B + (to.B - from.B) * amount));
        }

        private static Color C(uint argb)
        {
            return Color.FromArgb(
                (byte)((argb >> 24) & 0xFF),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
        }
    }
}
