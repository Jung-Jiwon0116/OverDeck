using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using System.Drawing;

namespace Widget_base1
{
    public partial class App : Application
    {
        // ── Win32 ──────────────────────────────────────────────────
        [DllImport("psapi.dll")]
        private static extern int EmptyWorkingSet(IntPtr hProcess);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        // GetDpiForMonitor — 모니터별 DPI (Windows 8.1+)
        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

        // MonitorFromPoint — 특정 좌표의 모니터 핸들
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int MDT_EFFECTIVE_DPI = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        private void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
        }

        // ── 타이머 / 상태 ──────────────────────────────────────────
        private DispatcherTimer mouseCheckTimer;
        private DispatcherTimer hoverTimer;
        private MainWindow mainWindow;
        private bool isMainWindowVisible = false;

        private const int IDLE_INTERVAL_MS = 1000;
        private const int ACTIVE_INTERVAL_MS = 100;

        private TriggerSettings _triggerSettings;
        public TriggerSettings CurrentTriggerSettings
            => _triggerSettings ?? TriggerSettings.CreateDefault();

        private bool _modalActive = false;
        private List<(Window window, bool hitTest, double opacity)> _modalBackup;

        // 트리거 화면 표시만 일시 억제하는 플래그.
        // 첫 실행 반응 범위 설정 창이 열려 있는 동안 true로 설정되며,
        // 창이 닫히면 false로 복원된다.
        private bool _triggerSuppressed = false;

        public bool IsShuttingDown { get; private set; } = false;

        private Mutex _singleInstanceMutex;
        private const string SingleInstanceMutexName =
            "OverDeck_Widget_base1_SingleInstance_Mutex";

        private WinForms.NotifyIcon _trayIcon;

        // ── 배경화면 색상 ──────────────────────────────────────────────
        public static System.Windows.Media.Color WallpaperColor1 { get; private set; }
            = System.Windows.Media.Color.FromRgb(0x1A, 0x1A, 0x2E);
        public static System.Windows.Media.Color WallpaperColor2 { get; private set; }
            = System.Windows.Media.Color.FromRgb(0x16, 0x21, 0x3E);

        // ── 위젯 테마 ──────────────────────────────────────────────────
        public ThemeSettings CurrentTheme { get; private set; } = new ThemeSettings();

        // ═══════════════════════════════════════════════════════════
        // DPI 변환 헬퍼
        // ═══════════════════════════════════════════════════════════
        //
        // 설계 원칙:
        //   - TriggerSettings의 Width/Height/OffsetPrimary 는 모두 【물리 픽셀】로 저장
        //   - GetCursorPos()도 물리 픽셀 → IsCursorInTriggerArea는 물리 픽셀로 비교
        //   - WPF 창(Left/Top/Width/Height)은 【논리 픽셀】
        //     → 물리→논리 변환 후 WPF 창에 대입
        //   - WinForms.Screen.Bounds / WorkingArea 는 물리 픽셀
        //
        // DPI 스케일 예) 125% → 배율=1.25
        //   물리 1920px ÷ 1.25 = 논리 1536px (WPF 창에 쓸 값)

        /// <summary>지정 물리 좌표의 모니터 DPI 배율을 반환 (예: 125% → 1.25)</summary>
        public static double GetDpiScaleForPoint(int physX, int physY)
        {
            try
            {
                var pt = new POINT { X = physX, Y = physY };
                IntPtr hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                if (hMon == IntPtr.Zero) return 1.0;

                int hr = GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dpiX, out _);
                if (hr != 0) return 1.0;

                return dpiX / 96.0;
            }
            catch { return 1.0; }
        }

        // 내부용 alias
        private static double GetDpiScaleForPhysicalPoint(int physX, int physY)
            => GetDpiScaleForPoint(physX, physY);

        // ═══════════════════════════════════════════════════════════
        // 앱 시작
        // ═══════════════════════════════════════════════════════════
        private void Application_Startup(object sender, StartupEventArgs e)
        {
            this.DispatcherUnhandledException += (s, ex) =>
            {
                MessageBox.Show("예외 발생:\n\n" + ex.Exception,
                    "오류", MessageBoxButton.OK, MessageBoxImage.Error);
                ex.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
            {
                MessageBox.Show("치명적 예외:\n\n" + ex.ExceptionObject,
                    "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            };

            _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName,
                                             out bool createdNew);
            if (!createdNew) { Shutdown(); return; }

            System.Windows.Media.RenderOptions.ProcessRenderMode =
                System.Windows.Interop.RenderMode.SoftwareOnly;

            // 트리거 설정 로드 (해상도별)
            _triggerSettings = WidgetStorage.GetTriggerSettings();

            // 테마 설정 로드
            CurrentTheme = WidgetStorage.LoadThemeSettings();

            // 배경화면 색상 추출 및 변경 감지
            RefreshWallpaperColor();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            // 마우스 감지 타이머
            mouseCheckTimer = new DispatcherTimer();
            mouseCheckTimer.Interval = TimeSpan.FromMilliseconds(IDLE_INTERVAL_MS);
            mouseCheckTimer.Tick += MouseCheckTimer_Tick;
            mouseCheckTimer.Start();

            mainWindow = new MainWindow();
            mainWindow.RestoreActiveWidgets();

            InitializeTrayIcon();

            // 해상도/DPI 변경 감지
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            this.Exit += App_Exit;

            // ── 첫 실행: 반응 범위 설정 창 자동 표시 ────────────────────
            // 신규 사용자가 트리거 영역 위치를 이해하고 설정할 수 있도록
            // 최초 1회만 설정 창을 자동으로 연다.
            // launched.flag 파일이 없으면 첫 실행으로 판단 (WidgetStorage.IsFirstLaunch).
            if (WidgetStorage.IsFirstLaunch())
            {
                WidgetStorage.MarkLaunched(); // 다음 실행부터는 표시 안 함
                Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() =>
                    {
                        // 설정 창이 열려 있는 동안 마우스 트리거 화면이 뜨지 않도록 억제
                        _triggerSuppressed = true;
                        hoverTimer?.Stop();
                        hoverTimer = null;
                        try
                        {
                            var current = WidgetStorage.GetTriggerSettings();
                            // isFirstRun=true → 설정 창 안에 환영 배너 표시
                            var dlg = new TriggerSettingsWindow(current, isFirstRun: true);
                            dlg.ShowDialog();
                            if (dlg.Result != null)
                            {
                                WidgetStorage.SaveTriggerSettings(dlg.Result);
                                ApplyTriggerSettings(dlg.Result);
                            }
                        }
                        catch { /* 설정 창 오픈 실패는 조용히 무시 */ }
                        finally
                        {
                            // 창이 닫히면(정상/취소 모두) 트리거 억제 해제
                            _triggerSuppressed = false;
                        }
                    }));
            }
            this.SessionEnding += (s, args) =>
            {
                IsShuttingDown = true;
                mainWindow?.SaveActiveWidgets();
            };
        }

        // ═══════════════════════════════════════════════════════════
        // 트레이 아이콘
        // ═══════════════════════════════════════════════════════════
        private void InitializeTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = LoadTrayIcon(),
                Visible = true,
                Text = "OverDeck 위젯",
            };

            var menu = new WinForms.ContextMenuStrip();

            var itemOpen = new WinForms.ToolStripMenuItem("실행");
            itemOpen.Click += (s, e) => OpenSettingsFromTray();


            var itemExit = new WinForms.ToolStripMenuItem("OverDeck 종료");
            itemExit.Click += (s, e) => ShutdownApp();

            menu.Items.Add(itemOpen);
            menu.Items.Add(itemExit);
            _trayIcon.ContextMenuStrip = menu;

            _trayIcon.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left)
                    OpenSettingsFromTray();
            };
        }

        private Icon LoadTrayIcon()
        {
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe))
                {
                    var icon = Icon.ExtractAssociatedIcon(exe);
                    if (icon != null) return icon;
                }
            }
            catch { }
            return SystemIcons.Application;
        }

        private void OpenSettingsFromTray()
        {
            if (mainWindow == null) mainWindow = new MainWindow();
            isMainWindowVisible = true;
            mainWindow.ShowAsMenu();
        }


        private void DisposeTrayIcon()
        {
            if (_trayIcon == null) return;
            try { _trayIcon.Visible = false; _trayIcon.ContextMenuStrip?.Dispose(); _trayIcon.Dispose(); }
            catch { }
            _trayIcon = null;
        }

        private void App_Exit(object sender, ExitEventArgs e)
        {
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
            try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }

            if (!IsShuttingDown)
            {
                IsShuttingDown = true;
                mainWindow?.SaveActiveWidgets();
            }
            DisposeTrayIcon();
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
        }

        // ═══════════════════════════════════════════════════════════
        // 마우스 감지 — 모두 물리 픽셀로 처리
        // ═══════════════════════════════════════════════════════════
        private void MouseCheckTimer_Tick(object sender, EventArgs e)
        {
            if (isMainWindowVisible) return;
            if (_modalActive) return;
            if (_triggerSuppressed) return;

            GetCursorPos(out POINT cursor);
            bool inside = IsCursorInTriggerArea(cursor.X, cursor.Y);

            if (inside)
            {
                if (mouseCheckTimer.Interval.TotalMilliseconds != ACTIVE_INTERVAL_MS)
                    mouseCheckTimer.Interval = TimeSpan.FromMilliseconds(ACTIVE_INTERVAL_MS);

                if (hoverTimer == null || !hoverTimer.IsEnabled)
                {
                    double delay = _triggerSettings?.DelaySeconds ?? 0.5;
                    hoverTimer = new DispatcherTimer();
                    hoverTimer.Interval = TimeSpan.FromSeconds(delay);
                    hoverTimer.Tick += HoverTimer_Tick;
                    hoverTimer.Start();
                }
            }
            else
            {
                if (mouseCheckTimer.Interval.TotalMilliseconds != IDLE_INTERVAL_MS)
                    mouseCheckTimer.Interval = TimeSpan.FromMilliseconds(IDLE_INTERVAL_MS);
                hoverTimer?.Stop();
                hoverTimer = null;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // 트리거 영역 판정 — 모두 물리 픽셀로 비교
        // ═══════════════════════════════════════════════════════════
        /// <summary>
        /// cursorX/Y : GetCursorPos()의 물리 픽셀 좌표
        /// _triggerSettings.Width/Height/OffsetPrimary : 물리 픽셀로 저장됨
        /// Screen.Bounds : 물리 픽셀
        /// → 전부 같은 단위이므로 DPI 변환 불필요
        /// </summary>
        private bool IsCursorInTriggerArea(int cursorX, int cursorY)
        {
            if (_triggerSettings == null) return false;

            var pt = new System.Drawing.Point(cursorX, cursorY);
            var screen = WinForms.Screen.FromPoint(pt);
            var b = screen.Bounds;   // 물리 픽셀

            double width = _triggerSettings.Width;
            double height = _triggerSettings.Height;
            double offset = _triggerSettings.OffsetPrimary;

            switch (_triggerSettings.Direction)
            {
                case TriggerDirection.Left:
                    {
                        double depth = width > 0 ? width : 5;
                        double top, bottom;
                        if (height <= 0 || height >= b.Height)
                        { top = b.Top; bottom = b.Bottom; }
                        else
                        {
                            top = Math.Max(b.Top, offset);
                            bottom = Math.Min(b.Bottom, offset + height);
                            if (top >= bottom) { top = b.Top; bottom = b.Bottom; }
                        }
                        return cursorX >= b.Left && cursorX <= b.Left + depth
                            && cursorY >= top && cursorY <= bottom;
                    }
                case TriggerDirection.Right:
                    {
                        double depth = width > 0 ? width : 5;
                        double top, bottom;
                        if (height <= 0 || height >= b.Height)
                        { top = b.Top; bottom = b.Bottom; }
                        else
                        {
                            top = Math.Max(b.Top, offset);
                            bottom = Math.Min(b.Bottom, offset + height);
                            if (top >= bottom) { top = b.Top; bottom = b.Bottom; }
                        }
                        return cursorX >= b.Right - depth && cursorX <= b.Right
                            && cursorY >= top && cursorY <= bottom;
                    }
            }
            return false;
        }

        private void HoverTimer_Tick(object sender, EventArgs e)
        {
            hoverTimer.Stop();
            hoverTimer = null;
            ShowMainWindow();
        }

        private void ShowMainWindow()
        {
            isMainWindowVisible = true;
            if (mainWindow == null) mainWindow = new MainWindow();
            mainWindow.ShowAsTrigger();
        }

        public void OnMainWindowHidden()
        {
            isMainWindowVisible = false;
            TrimMemory();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        public void MarkMainWindowHidden()
        {
            isMainWindowVisible = false;
        }

        public void ShutdownApp()
        {
            DisposeTrayIcon();
            mainWindow?.SaveActiveWidgets();
            IsShuttingDown = true;
            mouseCheckTimer?.Stop();
            hoverTimer?.Stop();

            if (mainWindow?.widgets != null)
            {
                var copy = new List<WidgetBase>(mainWindow.widgets);
                foreach (var w in copy) w.Close();
                mainWindow.widgets.Clear();
            }
            mainWindow?.Close();
            this.Shutdown();
        }

        // ═══════════════════════════════════════════════════════════
        // 배경화면 색상 추출
        // ═══════════════════════════════════════════════════════════
        private void OnUserPreferenceChanged(object sender,
            Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
            Dispatcher.BeginInvoke(() =>
            {
                RefreshWallpaperColor();
                if (mainWindow?.widgets == null) return;
                foreach (var widget in mainWindow.widgets)
                    widget.RefreshWallpaperBackground();
            });
        }

        public static void RefreshWallpaperColor()
        {
            var (c1, c2) = ExtractWallpaperColors();
            WallpaperColor1 = c1;
            WallpaperColor2 = c2;
        }

        private static (System.Windows.Media.Color c1, System.Windows.Media.Color c2) ExtractWallpaperColors()
        {
            var fallback1 = System.Windows.Media.Color.FromRgb(0x1A, 0x1A, 0x2E);
            var fallback2 = System.Windows.Media.Color.FromRgb(0x16, 0x21, 0x3E);
            try
            {
                string path = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Control Panel\Desktop",
                    "WallPaper", "") as string;
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                    return (fallback1, fallback2);
                using var src = System.Drawing.Image.FromFile(path);
                using var small = new System.Drawing.Bitmap(16, 16);
                using var gfx = System.Drawing.Graphics.FromImage(small);
                gfx.InterpolationMode =
                    System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                gfx.DrawImage(src, 0, 0, 16, 16);
                var pixels = new System.Collections.Generic.List<System.Drawing.Color>(256);
                for (int py = 0; py < 16; py++)
                    for (int px = 0; px < 16; px++)
                        pixels.Add(small.GetPixel(px, py));
                pixels.Sort((a, b) => b.GetSaturation().CompareTo(a.GetSaturation()));
                var bestA = pixels[0];
                float hA = bestA.GetHue();
                System.Drawing.Color? bestB = null;
                foreach (var c in pixels)
                {
                    float diff = Math.Abs(c.GetHue() - hA);
                    if (diff > 180f) diff = 360f - diff;
                    if (diff >= 40f && c.GetSaturation() > 0.1f) { bestB = c; break; }
                }
                var color1 = MakeDark(bestA, 0.15f);
                System.Windows.Media.Color color2;
                if (bestB.HasValue)
                    color2 = MakeDark(bestB.Value, 0.22f);
                else
                {
                    float shiftedH = (hA + 30f) % 360f;
                    float s = Math.Min(bestA.GetSaturation(), 0.6f);
                    var (r, g, b) = HslToRgb(shiftedH / 360f, s, 0.22f);
                    color2 = System.Windows.Media.Color.FromRgb(r, g, b);
                }
                return (color1, color2);
            }
            catch { return (fallback1, fallback2); }
        }

        private static System.Windows.Media.Color MakeDark(System.Drawing.Color c, float lightness)
        {
            float h = c.GetHue() / 360f;
            float s = Math.Min(c.GetSaturation(), 0.65f);
            var (r, g, b) = HslToRgb(h, s, lightness);
            return System.Windows.Media.Color.FromRgb(r, g, b);
        }

        private static (byte R, byte G, byte B) HslToRgb(float h, float s, float l)
        {
            if (s == 0f) { byte v = (byte)(l * 255f); return (v, v, v); }
            float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
            float p = 2f * l - q;
            static float Hue2Rgb(float p, float q, float t)
            {
                if (t < 0f) t += 1f;
                if (t > 1f) t -= 1f;
                if (t < 1f / 6f) return p + (q - p) * 6f * t;
                if (t < 1f / 2f) return q;
                if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
                return p;
            }
            return (
                (byte)(Hue2Rgb(p, q, h + 1f / 3f) * 255f),
                (byte)(Hue2Rgb(p, q, h) * 255f),
                (byte)(Hue2Rgb(p, q, h - 1f / 3f) * 255f)
            );
        }

        // ═══════════════════════════════════════════════════════════
        // 해상도/DPI 변경 대응
        // ═══════════════════════════════════════════════════════════
        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            Thread.Sleep(300);
            Dispatcher.Invoke(() =>
            {
                try { HandleDisplayChange(); } catch { }
            });
        }

        private void HandleDisplayChange()
        {
            var newSettings = WidgetStorage.GetTriggerSettings();
            _triggerSettings = newSettings;
            hoverTimer?.Stop();
            hoverTimer = null;

            if (mainWindow != null && mainWindow.IsVisible)
            {
                isMainWindowVisible = false;
                mainWindow.Hide();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // 테마 적용
        // ═══════════════════════════════════════════════════════════
        public void UpdateTheme(ThemeSettings theme)
        {
            CurrentTheme = theme;
            WidgetStorage.SaveThemeSettings(theme);
            if (mainWindow?.widgets == null) return;
            foreach (var w in mainWindow.widgets)
                w.ApplyTheme(theme);
        }

        // ═══════════════════════════════════════════════════════════
        // 트리거 설정 반영
        // ═══════════════════════════════════════════════════════════
        public void ApplyTriggerSettings(TriggerSettings newSettings)
        {
            if (newSettings == null) return;
            _triggerSettings = newSettings;
            hoverTimer?.Stop();
            hoverTimer = null;
        }

        // ═══════════════════════════════════════════════════════════
        // 모달 스코프
        // ═══════════════════════════════════════════════════════════
        public void BeginModalScope()
        {
            if (_modalActive) return;
            _modalActive = true;
            _modalBackup = new List<(Window, bool, double)>();
            if (mainWindow?.widgets == null) return;

            foreach (var widget in mainWindow.widgets)
            {
                if (widget == null) continue;
                _modalBackup.Add((widget, widget.IsHitTestVisible, widget.Opacity));
                widget.IsHitTestVisible = false;
                widget.Opacity *= 0.4;

                foreach (Window owned in widget.OwnedWindows)
                {
                    if (owned == null) continue;
                    _modalBackup.Add((owned, owned.IsHitTestVisible, owned.Opacity));
                    owned.IsHitTestVisible = false;
                    owned.Opacity *= 0.4;
                }
            }
        }

        public void EndModalScope()
        {
            if (!_modalActive) return;
            _modalActive = false;
            if (_modalBackup != null)
            {
                foreach (var (w, hit, op) in _modalBackup)
                {
                    if (w == null) continue;
                    try { w.IsHitTestVisible = hit; w.Opacity = op; }
                    catch { }
                }
                _modalBackup = null;
            }
        }
    }

    // ── 시작 프로그램 등록 ─────────────────────────────────────────
    public static class StartupRegistry
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "OverDeck_Widget_base1";

        public static string GetExecutablePath()
        {
            try
            {
                using var proc = System.Diagnostics.Process.GetCurrentProcess();
                return proc.MainModule?.FileName ?? string.Empty;
            }
            catch { return string.Empty; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                if (key == null) return false;
                var value = key.GetValue(AppValueName) as string;
                if (string.IsNullOrEmpty(value)) return false;
                string current = GetExecutablePath();
                if (string.IsNullOrEmpty(current)) return false;
                return string.Equals(value.Trim().Trim('"'), current,
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool Enable()
        {
            try
            {
                string exe = GetExecutablePath();
                if (string.IsNullOrEmpty(exe)) return false;
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return false;
                key.SetValue(AppValueName, "\"" + exe + "\"", RegistryValueKind.String);
                return true;
            }
            catch { return false; }
        }

        public static bool Disable()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return true;
                if (key.GetValue(AppValueName) != null)
                    key.DeleteValue(AppValueName, false);
                return true;
            }
            catch { return false; }
        }
    }
}