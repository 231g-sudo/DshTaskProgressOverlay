using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using WinForms = System.Windows.Forms;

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

        private readonly string pipeName;
        private readonly string statePath;
        private readonly DispatcherTimer uiTimer;
        private readonly DispatcherTimer persistTimer;
        private const int CarouselMs = 4000;
        private const int PageSize = 5;

        private Border panel;
        private Grid root;
        private StackPanel rowHost;
        private TextBlock pageText;

        private Dictionary<string, object> snapshot;
        private bool clickThrough;
        private bool restored;
        private bool everConnected;
        private bool exiting;
        private int carouselPage;
        private int lastRenderedPage = -1;
        private DateTime carouselAt = DateTime.UtcNow;
        private bool dragging;
        private Point downPoint;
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
            Width = 360;
            Height = 42;

            BuildUi();
            RestoreState();
            CreateTray();

            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;

            uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            uiTimer.Tick += (s, e) => Render();
            uiTimer.Start();

            persistTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            persistTimer.Tick += (s, e) => PersistState();
            persistTimer.Start();

            var thread = new Thread(PipeLoop) { IsBackground = true };
            thread.Start();
        }

        private void BuildUi()
        {
            root = new Grid { Margin = new Thickness(0) };

            rowHost = new StackPanel { Margin = new Thickness(4, 3, 4, 0) };

            pageText = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(120, 138, 158)),
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 1, 10, 0),
                Visibility = Visibility.Collapsed,
                Text = "",
            };

            var stack = new StackPanel();
            stack.Children.Add(rowHost);
            stack.Children.Add(pageText);

            panel = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(232, 15, 20, 30)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = stack,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 2,
                    Opacity = 0.35,
                    Color = Colors.Black,
                },
            };

            root.Children.Add(panel);
            Content = root;

            MouseLeftButtonDown += (s, e) =>
            {
                if (clickThrough) return;
                downPoint = e.GetPosition(this);
                dragging = false;
            };
            MouseMove += (s, e) =>
            {
                if (clickThrough || e.LeftButton != MouseButtonState.Pressed || dragging) return;
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - downPoint.X) < 4 && Math.Abs(p.Y - downPoint.Y) < 4) return;
                dragging = true;
                try { DragMove(); } catch { }
            };
        }

        private void ApplyPanelHeight(int visibleRows, bool hasPage)
        {
            var lines = Math.Max(1, Math.Min(visibleRows, PageSize));
            var height = 3 + lines * 32 + (hasPage ? 15 : 0) + 6;
            if (Math.Abs(Height - height) > 0.5) Height = height;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!restored)
            {
                var area = SystemParameters.WorkArea;
                Left = area.Left + (area.Width - Width) / 2;
                Top = area.Top + 24;
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            var handle = new WindowInteropHelper(this).Handle;
            int style = GetWindowLong(handle, GWL_EXSTYLE);
            style |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            SetWindowLong(handle, GWL_EXSTYLE, style);
            ApplyClickThrough();
        }

        private void ApplyClickThrough()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int style = GetWindowLong(handle, GWL_EXSTYLE);
            if (clickThrough)
                style |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
            else
                style &= ~WS_EX_TRANSPARENT;
            SetWindowLong(handle, GWL_EXSTYLE, style);
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010);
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
            var reset = new WinForms.ToolStripMenuItem("回到顶部居中");
            reset.Click += (s, e) =>
            {
                var area = SystemParameters.WorkArea;
                Left = area.Left + (area.Width - Width) / 2;
                Top = area.Top + 24;
            };
            var quit = new WinForms.ToolStripMenuItem("退出");
            quit.Click += (s, e) => Quit();
            menu.Items.Add(toggle);
            menu.Items.Add(thru);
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
                using (var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(59, 130, 246)))
                    g.FillEllipse(brush, 1, 1, 14, 14);
                using (var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(34, 211, 238), 2))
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
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
            }
            Application.Current.Shutdown();
        }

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

        private void Render()
        {
            if (exiting) return;

            var rows = Rows(snapshot, "sessions");
            if (rows.Count == 0)
            {
                rowHost.Children.Clear();
                rowHost.Children.Add(BuildPlaceholder(snapshot == null ? "未连接到 DeepSeek Harness" : "等待 DeepSeek Harness 会话"));
                pageText.Visibility = Visibility.Collapsed;
                pageText.Text = "";
                ApplyPanelHeight(1, false);
                lastRenderedPage = -1;
                return;
            }

            var pages = (rows.Count + PageSize - 1) / PageSize;
            var perPage = (rows.Count + pages - 1) / pages;
            if (perPage < 1) perPage = 1;
            var now = DateTime.UtcNow;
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

            var start = carouselPage * perPage;
            if (start != lastRenderedPage)
            {
                lastRenderedPage = start;
                Diag.Log(string.Format("page {0}/{1} rows={2}", carouselPage + 1, pages, rows.Count));
            }
            var nowMs = NowMs();
            rowHost.Children.Clear();
            for (var i = start; i < rows.Count && i < start + perPage; i++)
            {
                rowHost.Children.Add(BuildRow(rows[i], nowMs));
            }

            pageText.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            pageText.Text = pages > 1
                ? string.Format("{0} / {1}  ·  {2} 个会话", carouselPage + 1, pages, rows.Count)
                : "";
            ApplyPanelHeight(perPage, pages > 1);
        }

        private FrameworkElement BuildPlaceholder(string message)
        {
            var grid = new Grid { Height = 32 };
            grid.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush(Color.FromRgb(120, 138, 158)),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            return grid;
        }

        private FrameworkElement BuildRow(Dictionary<string, object> row, long now)
        {
            var isRunning = Flag(row, "running");
            var status = Str(row, "status");
            var isWaiting = status == "waiting" || Flag(row, "waiting");
            var isError = status == "error";
            // A finished turn reads green only while the user has not opened the
            // session yet, matching the green dot DSH's own session list shows.
            // Once that page is viewed the mark clears and the row goes back grey.
            var isDone = !isRunning && !isWaiting && !isError && status == "done" && Flag(row, "unread");
            var statusColor = isWaiting
                ? Color.FromRgb(245, 158, 11)
                : (isError
                    ? Color.FromRgb(248, 113, 113)
                    : (isRunning
                        ? Color.FromRgb(74, 222, 128)
                        : (isDone ? Color.FromRgb(52, 211, 153) : Color.FromRgb(148, 163, 184))));

            var grid = new Grid { Height = 32 };
            // A finished row reads as one green band, not only a green marker.
            if (isDone)
            {
                grid.Background = new SolidColorBrush(Color.FromArgb(48, 52, 211, 153));
            }
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var marker = new Border
            {
                Width = 3,
                Height = 15,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(statusColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 7, 0),
            };
            Grid.SetColumn(marker, 0);
            grid.Children.Add(marker);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Str(row, "title");
            var titleBlock = new TextBlock
            {
                Foreground = new SolidColorBrush(isWaiting
                    ? Color.FromRgb(253, 230, 138)
                    : (isError
                        ? Color.FromRgb(254, 202, 202)
                        : (isRunning ? Color.FromRgb(241, 245, 249)
                            : (isDone ? Color.FromRgb(209, 250, 229) : Color.FromRgb(148, 163, 184))))),
                FontSize = 11.5,
                FontWeight = isRunning || isError || isWaiting || isDone ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Text = string.IsNullOrEmpty(title) ? "未命名会话" : title,
            };
            text.Children.Add(titleBlock);

            var tool = Str(row, "tool");
            var turn = Num(row, "turn");
            var started = Num(row, "startedAt");
            var jobs = (int)Num(row, "jobs");
            var elapsed = (isRunning || isWaiting) && started > 0 && now > started ? FormatElapsed(now - started) : "";
            var parts = new List<string>();
            if (isWaiting)
            {
                // An approval and a question both park the turn on the human, but
                // they read differently: one needs a permit, the other an answer.
                var approvalTool = Str(row, "approvalTool");
                var waitKind = Str(row, "waitKind");
                var waitLabel = waitKind == "question" ? "等待回答" : "等待审批";
                parts.Add(string.IsNullOrEmpty(approvalTool) ? waitLabel : waitLabel + " " + approvalTool);
            }
            else
            {
                parts.Add(isRunning
                    ? (string.IsNullOrEmpty(tool) ? "执行中" : "执行 " + tool)
                    : (isError ? "失败" : (status == "done" ? "已完成" : "空闲")));
            }
            if ((isRunning || isWaiting) && turn > 0) parts.Add("turn " + turn);
            if (elapsed.Length > 0) parts.Add(elapsed);
            var subs = (int)Num(row, "subagents");
            var subsActive = (int)Num(row, "subagentsActive");
            if (subs > 0)
            {
                parts.Add(subsActive > 0
                    ? string.Format("子代理 {0} 次 · 并发 {1}", subs, subsActive)
                    : string.Format("子代理 {0} 次", subs));
            }
            if (jobs > 0) parts.Add(string.Format("后台任务 {0} 个", jobs));
            var subBlock = new TextBlock
            {
                Foreground = new SolidColorBrush(isWaiting
                    ? Color.FromRgb(217, 170, 60)
                    : (isError
                        ? Color.FromRgb(220, 140, 140)
                        : (isDone ? Color.FromRgb(110, 231, 183) : Color.FromRgb(120, 138, 158)))),
                FontSize = 9.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0),
                Text = string.Join("  ·  ", parts.ToArray()),
            };
            text.Children.Add(subBlock);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var done = Num(row, "todoDone");
            var total = Num(row, "todoTotal");
            if (total > 0)
            {
                var tail = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(6, 0, 4, 0),
                    Width = 34,
                };
                tail.Children.Add(new TextBlock
                {
                    Foreground = new SolidColorBrush(isDone ? Color.FromRgb(110, 231, 183) : Color.FromRgb(148, 163, 184)),
                    FontSize = 9.5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Text = string.Format("{0}/{1}", done, total),
                });
                var miniBg = new Border
                {
                    Width = 34,
                    Height = 3,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(Color.FromArgb(40, 148, 163, 184)),
                    Margin = new Thickness(0, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    ClipToBounds = true,
                };
                miniBg.Child = new Border
                {
                    Width = 34.0 * Math.Min(1.0, Math.Max(0.0, (double)done / total)),
                    Height = 3,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(isRunning || isError || isWaiting || isDone
                        ? statusColor
                        : Color.FromArgb(90, 148, 163, 184)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                tail.Children.Add(miniBg);
                Grid.SetColumn(tail, 2);
                grid.Children.Add(tail);
            }

            return grid;
        }

        private void RenderDisconnected()
        {
            if (exiting) return;
            rowHost.Children.Clear();
            rowHost.Children.Add(BuildPlaceholder("未连接到 DeepSeek Harness"));
            pageText.Visibility = Visibility.Collapsed;
            pageText.Text = "";
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static string FormatElapsed(long ms)
        {
            if (ms < 0) ms = 0;
            var span = TimeSpan.FromMilliseconds(ms);
            if (span.TotalHours >= 1) return string.Format("{0}h{1:00}m", (int)span.TotalHours, span.Minutes);
            if (span.TotalMinutes >= 1) return string.Format("{0}m{1:00}s", (int)span.TotalMinutes, span.Seconds);
            return string.Format("{0}s", span.Seconds);
        }

        private void RestoreState()
        {
            try
            {
                if (!File.Exists(statePath)) return;
                var serializer = new JavaScriptSerializer();
                var state = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(statePath));
                if (state == null) return;
                object value;
                if (state.TryGetValue("left", out value) && value != null) { Left = Convert.ToDouble(value); restored = true; }
                if (state.TryGetValue("top", out value) && value != null) { Top = Convert.ToDouble(value); restored = true; }
                if (state.TryGetValue("clickThrough", out value) && value is bool) clickThrough = (bool)value;
            }
            catch
            {
            }
        }

        private void PersistState()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(statePath));
                var state = new Dictionary<string, object>
                {
                    { "left", Left },
                    { "top", Top },
                    { "clickThrough", clickThrough },
                };
                var serializer = new JavaScriptSerializer();
                File.WriteAllText(statePath, serializer.Serialize(state));
            }
            catch
            {
            }
        }
    }
}
