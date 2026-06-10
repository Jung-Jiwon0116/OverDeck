using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Widget_base1
{
    public class WidgetFavoriteData
    {
        public string TypeName { get; set; }
        public bool IsFavorite { get; set; }
        public int Order { get; set; }
    }

    public class FileFavoriteItem
    {
        public string Path { get; set; }
        public string DisplayName { get; set; }
        public int Order { get; set; }
    }

    public partial class MainWindow : Window
    {
        // ── Win32 ──────────────────────────────────────────────────
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x80;

        // ── 셸 아이콘 추출 (탐색기와 동일한 파일/폴더 아이콘) ──────
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }
        private const uint SHGFI_ICON = 0x100;
        private const uint SHGFI_LARGEICON = 0x0;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        // 경로별 아이콘 캐시 (목록 재구성 때마다 다시 추출하지 않도록)
        private static readonly Dictionary<string, ImageSource> _shellIconCache
            = new Dictionary<string, ImageSource>();

        // ── 드래그 중 자동 스크롤 + 화살표 오버레이 ──────────────
        private DispatcherTimer _dragScrollTimer;
        private ScrollViewer _dragScrollTarget;
        private const double DRAG_EDGE_RATIO = 0.22;
        private const double DRAG_SCROLL_SPEED = 12.0;

        // 화살표 오버레이 (각 ScrollViewer 위/아래에 표시)
        private Border _widgetArrowTop, _widgetArrowBottom;
        private Border _fileArrowTop, _fileArrowBottom;

        // ── 위젯 ───────────────────────────────────────────────────
        public List<WidgetBase> widgets = new List<WidgetBase>();
        private bool isMenuMode = false;
        private bool _isSlidingIn = false;
        private object _activeAnimationToken = new object();
        private double _triggerFinalPosition = 0;

        // ── 창 두께 ────────────────────────────────────────────────
        private const double TRIGGER_THICKNESS_HORIZONTAL = 100;
        private const double MENU_THICKNESS_HORIZONTAL = 200;
        private const double TRIGGER_THICKNESS_VERTICAL = 80;
        private const double MENU_THICKNESS_VERTICAL = 214;

        // 가로(Top/Bottom) 모드 레이아웃 상수
        // (4) 버전 기준으로 세로모드 기본 높이를 줄여 위젯 목록과 파일 목록이
        // 각각 2.5행 / 3.5행 정도 보이도록 조정하였다.
        private const double SECTION_W = 160;
        // 세로모드 목록 높이 — 드래그로 조절하며 list_sizes.json에 저장된다.
        // 디폴트 값이 곧 최소 높이이며, 이보다 더 작게는 줄일 수 없다.
        private const double WIDGET_LIST_DEFAULT_H = 180;  // 위젯 목록 기본=최소 높이
        private const double FILE_LIST_DEFAULT_H = 210;  // 파일 목록 기본=최소 높이
        private double _widgetListHeight = WIDGET_LIST_DEFAULT_H;
        private double _fileListHeight = FILE_LIST_DEFAULT_H;
        private const double LIST_DRAG_MAX_H = 700;  // 드래그 최대 높이
        private const double WIDGET_LIST_MAX_W_H = 180;  // 가로모드 위젯 목록 최대 너비 (기존 320)
        private const double FILE_LIST_MAX_W_H = 245;  // 가로모드 파일 목록 최대 너비

        // ── 위젯 즐겨찾기 ──────────────────────────────────────────
        private static readonly string WidgetFavoritesFile =
            WidgetStorage.GetAppDataPath("widget_favorites.json");

        private static readonly (string Emoji, string Label, string TypeName)[] AllWidgetDefs =
        {
            ("🕐", "시계",        "ClockWidget"),
            ("☀",  "밝기",        "BrightnessWidget"),
            ("", "블루투스",    "BluetoothWidget"),
            // [Final_1 변경] 위 블루투스 항목: Fixed는 ("🔵", ...) — Segoe MDL2 Assets PUA 문자로 교체
            ("📅", "캘린더",      "CalendarWidget"),
            ("🎵", "뮤직",        "MusicWidget"),
            ("📌", "스티커 메모", "StickyNoteWidget"),
            ("✅", "투두리스트",  "TodoWidget"),
            ("🌤", "날씨",        "WeatherWidget"),
            ("⚽", "스포츠",      "SportsWidget"),
            ("📁", "파일 탐색기", "SmartFileWidget"),
        };

        private Dictionary<string, WidgetFavoriteData> _widgetFavorites
            = new Dictionary<string, WidgetFavoriteData>();

        // 드래그 임계값 관리
        private Point? _widgetDragStart = null;
        private Button _draggedWidgetBtn = null;

        // ── 파일 즐겨찾기 ──────────────────────────────────────────
        private static readonly string FileFavoritesFile =
            WidgetStorage.GetAppDataPath("file_favorites.json");

        private List<FileFavoriteItem> _fileFavorites = new List<FileFavoriteItem>();
        private FileFavoriteItem _draggedFileItem = null;

        // 수동 더블클릭
        private DateTime _lastFileClickTime = DateTime.MinValue;
        private FileFavoriteItem _lastFileClickItem = null;

        // ── 방향 헬퍼 ─────────────────────────────────────────────
        private TriggerDirection CurrentDirection
            => ((App)Application.Current).CurrentTriggerSettings.Direction;
        private bool IsHorizontal(TriggerDirection d)
            => d == TriggerDirection.Left || d == TriggerDirection.Right;

        private Rect GetWorkAreaForCursor(bool inclTaskbar = false)
        {
            // WinForms.Screen은 물리 픽셀을 반환한다.
            // WPF 창의 Left/Top/Width/Height는 논리 픽셀이므로
            // DPI 배율(scale)로 나눠서 변환해야 한다.
            var pt = System.Windows.Forms.Cursor.Position;  // 물리 픽셀
            var screen = System.Windows.Forms.Screen.FromPoint(pt);

            // 커서가 있는 모니터의 DPI 배율
            double scale = App.GetDpiScaleForPoint(pt.X, pt.Y);

            // inclTaskbar=true(트리거/메뉴 표시 시) → 작업표시줄 포함 전체 화면
            // 트리거 창이 작업표시줄 영역까지 덮어야 나왔다 들어갔다 현상이 없다
            System.Drawing.Rectangle physRect;
            if (inclTaskbar)
                physRect = screen.Bounds;       // 물리: 작업표시줄 포함
            else
                physRect = screen.WorkingArea;  // 물리: 작업표시줄 제외

            // 물리 → 논리 픽셀 변환
            return new Rect(
                physRect.Left / scale,
                physRect.Top / scale,
                physRect.Width / scale,
                physRect.Height / scale);
        }

        // ═══════════════════════════════════════════════════════════
        // 생성자
        // ═══════════════════════════════════════════════════════════
        public MainWindow()
        {
            InitializeComponent();
            Rect wa = SystemParameters.WorkArea;
            this.Left = wa.Right; this.Top = wa.Top;

            this.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                    SetWindowLong(hwnd, GWL_EXSTYLE,
                        GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
            };
            this.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && isMenuMode)
                { isMenuMode = false; HideToBackground(); e.Handled = true; }
            };
            this.Loaded += (s, e) =>
            {
                LoadListSizes();
                LoadWidgetFavorites();
                LoadFileFavorites();
                RebuildWidgetTiles();
                RebuildFileFavoritePanel();
                SyncToggleLabels();
                InitScrollArrows();
            };
        }

        // ═══════════════════════════════════════════════════════════
        // 슬라이드 애니메이션
        // ═══════════════════════════════════════════════════════════

        public void ShowAsTrigger()
        {
            iconMode.Visibility = Visibility.Visible;
            menuMode.Visibility = Visibility.Collapsed;
            isMenuMode = false;
            RestoreWidgetTopmost();
            ClearAllAnims();

            Rect wa = GetWorkAreaForCursor(true);
            TriggerDirection dir = CurrentDirection;
            DependencyProperty ap; double from, to;

            // Left/Right
            this.Width = TRIGGER_THICKNESS_HORIZONTAL;
            this.Height = wa.Height; this.Top = wa.Top;
            ap = Window.LeftProperty;
            from = dir == TriggerDirection.Right ? wa.Right : wa.Left - this.Width;
            to = dir == TriggerDirection.Right ? wa.Right - this.Width : wa.Left;
            this.Left = from;
            _triggerFinalPosition = to;
            this.Show(); this.Activate(); _isSlidingIn = true;
            var tok = NewToken();
            Animate(ap, from, to, 220, tok, () => { _isSlidingIn = false; CheckMouseAndAutoHide(); });
        }

        public void ShowAsMenu()
        {
            if (this.IsVisible && isMenuMode) { this.Activate(); return; }
            if (this.IsVisible && !isMenuMode) { SwitchToMenuMode(); this.Activate(); return; }
            ClearAllAnims();
            iconMode.Visibility = Visibility.Collapsed;
            menuMode.Visibility = Visibility.Visible;
            isMenuMode = true;
            PushWidgetsBehindMenu();
            ApplyMenuLayoutForDirection();

            Rect wa = GetWorkAreaForCursor(IsHorizontal(CurrentDirection));
            TriggerDirection dir = CurrentDirection;
            DependencyProperty ap; double from, to;

            // Left/Right
            this.Width = MENU_THICKNESS_HORIZONTAL; this.Height = wa.Height; this.Top = wa.Top;
            ap = Window.LeftProperty;
            from = dir == TriggerDirection.Right ? wa.Right : wa.Left - this.Width;
            to = dir == TriggerDirection.Right ? wa.Right - this.Width : wa.Left;
            this.Left = from;
            this.Show(); this.Activate();
            Animate(ap, from, to, 150, NewToken(), null);
        }

        private void iconMode_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isSlidingIn)
            {
                NewToken();
                this.BeginAnimation(Window.LeftProperty, null); this.Left = _triggerFinalPosition;
                _isSlidingIn = false;
            }
            SwitchToMenuMode();
        }

        private void SwitchToMenuMode()
        {
            iconMode.Visibility = Visibility.Collapsed;
            menuMode.Visibility = Visibility.Visible;
            isMenuMode = true;
            PushWidgetsBehindMenu();
            ApplyMenuLayoutForDirection();

            Rect wa = GetWorkAreaForCursor(IsHorizontal(CurrentDirection));
            TriggerDirection dir = CurrentDirection;
            double cL = (double)GetValue(Window.LeftProperty);
            double cT = (double)GetValue(Window.TopProperty);
            double cW = (double)GetValue(Window.WidthProperty);
            double cH = (double)GetValue(Window.HeightProperty);
            ClearAllAnims();
            this.Left = cL; this.Top = cT; this.Width = cW; this.Height = cH;
            _isSlidingIn = false;

            // Left/Right
            double tW = MENU_THICKNESS_HORIZONTAL, tH = wa.Height, tT = wa.Top;
            double tL = dir == TriggerDirection.Right ? wa.Right - tW : wa.Left;
            this.Top = tT; this.Height = tH;
            var tok = NewToken();
            Animate(Window.WidthProperty, cW, tW, 120, tok, null);
            Animate(Window.LeftProperty, cL, tL, 120, tok, null);
        }

        private void Window_MouseLeave(object sender, MouseEventArgs e)
        { if (isMenuMode) return; HideToBackground(); }

        private void CheckMouseAndAutoHide()
        {
            if (isMenuMode) return;
            Point p = Mouse.GetPosition(this);
            if (p.X < 0 || p.X > this.Width || p.Y < 0 || p.Y > this.Height)
                HideToBackground();
        }

        private void HideToBackground()
        {
            Rect wa = GetWorkAreaForCursor(!isMenuMode);
            TriggerDirection dir = CurrentDirection;
            // Left/Right
            double cur = (double)GetValue(Window.LeftProperty);
            this.BeginAnimation(Window.LeftProperty, null); this.Left = cur;
            double target = dir == TriggerDirection.Right ? wa.Right : wa.Left - this.Width;
            _isSlidingIn = false;
            var tok = NewToken();
            var anim = MakeAnim(cur, target, 300);
            anim.Completed += (s, a) =>
            {
                ((App)Application.Current).OnMainWindowHidden();
                if (!ReferenceEquals(_activeAnimationToken, tok)) return;
                RestoreWidgetTopmost();
                this.Hide();
            };
            this.BeginAnimation(Window.LeftProperty, anim);
        }

        // ── 애니메이션 헬퍼 ────────────────────────────────────────
        private void ClearAllAnims()
        {
            this.BeginAnimation(Window.WidthProperty, null);
            this.BeginAnimation(Window.HeightProperty, null);
            this.BeginAnimation(Window.LeftProperty, null);
            this.BeginAnimation(Window.TopProperty, null);
        }
        private object NewToken() { var t = new object(); _activeAnimationToken = t; return t; }
        private static DoubleAnimation MakeAnim(double from, double to, int ms)
            => new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms) };
        private void Animate(DependencyProperty prop, double from, double to, int ms, object tok, Action onDone)
        {
            var anim = MakeAnim(from, to, ms);
            anim.Completed += (s, e) =>
            {
                if (!ReferenceEquals(_activeAnimationToken, tok)) return;
                this.BeginAnimation(prop, null); this.SetValue(prop, to);
                onDone?.Invoke();
            };
            this.BeginAnimation(prop, anim);
        }

        // ═══════════════════════════════════════════════════════════
        // 레이아웃 방향 전환
        // ═══════════════════════════════════════════════════════════

        // Top/Bottom 방향 → menuContentPanel이 Horizontal
        private bool IsTopBottomMode() => !IsHorizontal(CurrentDirection);

        private void ApplyMenuLayoutForDirection()
        {
            if (menuContentPanel == null) return;
            bool topBottom = IsTopBottomMode();

            if (!topBottom)
            {
                // ── 좌/우 모드: menuContentPanel 세로 ──
                menuContentPanel.Orientation = Orientation.Vertical;
                menuContentPanel.VerticalAlignment = VerticalAlignment.Top;
                if (menuMode != null)
                {
                    menuMode.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    menuMode.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                    menuMode.Padding = new Thickness(12, 12, 6, 12);
                }

                // 위젯 목록: 2열, 세로 스크롤
                if (widgetListScroll != null)
                {
                    widgetListScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    widgetListScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                    widgetListScroll.MaxHeight = _widgetListHeight;
                    widgetListScroll.MinHeight = _widgetListHeight;
                    widgetListScroll.MaxWidth = double.PositiveInfinity;
                    widgetListScroll.Tag = null;
                }
                if (widgetListPanel != null)
                {
                    widgetListPanel.Columns = 2; widgetListPanel.Rows = 0;
                    // 위쪽 정렬: 목록을 늘려도 타일은 제 크기를 유지하고 남는 공간이 아래로 빈다
                    widgetListPanel.VerticalAlignment = VerticalAlignment.Top;
                }

                // 파일 즐겨찾기: 2열, 세로 스크롤
                if (fileFavoriteScroll != null)
                {
                    fileFavoriteScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    fileFavoriteScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                    fileFavoriteScroll.MaxHeight = _fileListHeight;
                    fileFavoriteScroll.MinHeight = _fileListHeight;
                    fileFavoriteScroll.MaxWidth = double.PositiveInfinity;
                    fileFavoriteScroll.Tag = null;
                }

                // 세로 메뉴에서만 높이 조절 핸들 표시
                if (widgetListResizer != null) widgetListResizer.Visibility = Visibility.Visible;
                if (fileListResizer != null) fileListResizer.Visibility = Visibility.Visible;

                // 파일 패널도 위쪽 정렬 (남는 공간은 아래로 빔)
                if (fileFavoritePanel != null) fileFavoritePanel.VerticalAlignment = VerticalAlignment.Top;

                // 토글: 항상 2열 가로
                if (toggleButtonPanel != null) toggleButtonPanel.Columns = 2;

                RebuildFileFavoritePanel();
                ClearHorizontalSizeConstraints();
            }
            else
            {
                // ── 위/아래 모드: menuContentPanel 가로 ──
                menuContentPanel.Orientation = Orientation.Horizontal;
                menuContentPanel.VerticalAlignment = VerticalAlignment.Center;
                if (menuMode != null)
                {
                    menuMode.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                    menuMode.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    menuMode.Padding = new Thickness(12, 8, 6, 8);
                }

                // 위젯 목록: 2행, 가로 스크롤
                if (widgetListScroll != null)
                {
                    widgetListScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Visible;
                    widgetListScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    widgetListScroll.MaxHeight = double.PositiveInfinity;
                    widgetListScroll.MinHeight = 0;
                    widgetListScroll.MaxWidth = WIDGET_LIST_MAX_W_H;
                    widgetListScroll.Tag = "hmode";
                }
                if (widgetListPanel != null)
                {
                    widgetListPanel.Rows = 2; widgetListPanel.Columns = 0;
                    widgetListPanel.VerticalAlignment = VerticalAlignment.Stretch;
                }

                // 파일 즐겨찾기: 2행, 가로 스크롤
                if (fileFavoriteScroll != null)
                {
                    fileFavoriteScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Visible;
                    fileFavoriteScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    fileFavoriteScroll.MaxHeight = double.PositiveInfinity;
                    fileFavoriteScroll.MinHeight = 0;
                    fileFavoriteScroll.MaxWidth = FILE_LIST_MAX_W_H;
                    fileFavoriteScroll.Tag = "hmode";
                }

                // 가로 메뉴에서는 세로 높이 조절 핸들 숨김
                if (widgetListResizer != null) widgetListResizer.Visibility = Visibility.Collapsed;
                if (fileListResizer != null) fileListResizer.Visibility = Visibility.Collapsed;

                // 파일 패널 정렬 복원 (가로 모드 기존 동작)
                if (fileFavoritePanel != null) fileFavoritePanel.VerticalAlignment = VerticalAlignment.Stretch;

                // 토글: 항상 2열 가로
                if (toggleButtonPanel != null) toggleButtonPanel.Columns = 2;

                RebuildFileFavoritePanel();
                ApplyHorizontalSizeConstraints();
            }
        }

        // ── 목록 높이 드래그 조절 ────────────────────────────────────
        // min: 목록별 최소 높이(=디폴트). 이보다 작게는 줄지 않는다.
        private static double ClampListHeight(double v, double min)
            => v < min ? min
             : (v > LIST_DRAG_MAX_H ? LIST_DRAG_MAX_H : v);

        private void WidgetListResizer_DragDelta(object sender, DragDeltaEventArgs e)
        {
            _widgetListHeight = ClampListHeight(_widgetListHeight + e.VerticalChange, WIDGET_LIST_DEFAULT_H);
            if (widgetListScroll != null && !IsTopBottomMode())
            {
                widgetListScroll.MaxHeight = _widgetListHeight;
                widgetListScroll.MinHeight = _widgetListHeight;
            }
        }

        private void FileListResizer_DragDelta(object sender, DragDeltaEventArgs e)
        {
            _fileListHeight = ClampListHeight(_fileListHeight + e.VerticalChange, FILE_LIST_DEFAULT_H);
            if (fileFavoriteScroll != null && !IsTopBottomMode())
            {
                fileFavoriteScroll.MaxHeight = _fileListHeight;
                fileFavoriteScroll.MinHeight = _fileListHeight;
            }
        }

        // 드래그가 끝났을 때만 디스크에 저장(드래그 도중 매번 저장하지 않음)
        private void ListResizer_DragCompleted(object sender, DragCompletedEventArgs e)
            => SaveListSizes();

        // ── 목록 높이 저장 / 로드 ────────────────────────────────────
        private static readonly string ListSizesFile =
            WidgetStorage.GetAppDataPath("list_sizes.json");

        private class ListSizeData
        {
            public double WidgetListHeight { get; set; }
            public double FileListHeight { get; set; }
        }

        private void LoadListSizes()
        {
            try
            {
                if (File.Exists(ListSizesFile))
                {
                    var d = JsonSerializer.Deserialize<ListSizeData>(
                        File.ReadAllText(ListSizesFile));
                    if (d != null)
                    {
                        if (d.WidgetListHeight > 0) _widgetListHeight = ClampListHeight(d.WidgetListHeight, WIDGET_LIST_DEFAULT_H);
                        if (d.FileListHeight > 0) _fileListHeight = ClampListHeight(d.FileListHeight, FILE_LIST_DEFAULT_H);
                    }
                }
            }
            catch { }
        }

        private void SaveListSizes()
        {
            try
            {
                WidgetStorage.EnsureAppFolder();
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(ListSizesFile,
                    JsonSerializer.Serialize(
                        new ListSizeData
                        {
                            WidgetListHeight = _widgetListHeight,
                            FileListHeight = _fileListHeight
                        }, opts));
            }
            catch { }
        }

        // ── 가로(Top/Bottom) 모드 크기 제약 ─────────────────────────
        private void ApplyHorizontalSizeConstraints()
        {
            const double GAP = 10;
            const double TOGGLE_BTN_SIZE = 74;
            // MENU_THICKNESS_VERTICAL(214) - 패딩(8+8=16) - 레이블(18+5=23) = 175 → 169
            const double H_BORDER_H = 169;

            // 섹션 1: 위젯 추가
            if (widgetSectionPanel != null)
            {
                widgetSectionPanel.Margin = new Thickness(0, 0, GAP, 0);
                widgetSectionPanel.VerticalAlignment = VerticalAlignment.Center;
                widgetSectionPanel.Width = WIDGET_LIST_MAX_W_H + 12;
            }
            if (lblAddWidget != null) lblAddWidget.Margin = new Thickness(0, 0, 0, 5);
            if (widgetListBorder != null)
            {
                widgetListBorder.Margin = new Thickness(0);
                widgetListBorder.MinHeight = H_BORDER_H;
                widgetListBorder.MaxHeight = H_BORDER_H;
            }

            // 섹션 2: 파일 즐겨찾기
            if (fileSectionPanel != null)
            {
                fileSectionPanel.Margin = new Thickness(0, 0, GAP, 0);
                fileSectionPanel.VerticalAlignment = VerticalAlignment.Center;
                fileSectionPanel.Width = FILE_LIST_MAX_W_H + 12;
            }
            if (lblFileFavorites != null) lblFileFavorites.Margin = new Thickness(0, 0, 0, 5);
            if (fileFavoriteBorder != null)
            {
                fileFavoriteBorder.Margin = new Thickness(0);
                fileFavoriteBorder.MinHeight = H_BORDER_H;
                fileFavoriteBorder.MaxHeight = H_BORDER_H;
            }

            // 섹션 3: 투명도 + 토글
            if (opacityTogglePanel != null)
            {
                opacityTogglePanel.Margin = new Thickness(0, 0, GAP, 0);
                opacityTogglePanel.VerticalAlignment = VerticalAlignment.Center;
            }
            if (lblOpacity != null) lblOpacity.Margin = new Thickness(0, 0, 0, 5);
            if (sliderOpacity != null)
            { sliderOpacity.Width = SECTION_W; sliderOpacity.Margin = new Thickness(0, 0, 0, 4); }
            if (toggleButtonPanel != null) toggleButtonPanel.Margin = new Thickness(0);

            // 섹션 4: 설정+색상 — 1열 2행, 고정 너비
            if (btnSettings != null)
            {
                btnSettings.Width = double.NaN;
                btnSettings.Height = double.NaN;
                btnSettings.MinHeight = TOGGLE_BTN_SIZE + 1;
                btnSettings.Padding = new Thickness(4, 0, 4, 0);
                btnSettings.Margin = new Thickness(0, 0, 0, 3);
                btnSettings.VerticalAlignment = VerticalAlignment.Center;
            }
            if (btnColorSettings != null)
            {
                btnColorSettings.Width = double.NaN;
                btnColorSettings.Height = double.NaN;
                btnColorSettings.MinHeight = TOGGLE_BTN_SIZE + 1;
                btnColorSettings.Padding = new Thickness(4, 0, 4, 0);
                btnColorSettings.Margin = new Thickness(0);
                btnColorSettings.VerticalAlignment = VerticalAlignment.Center;
            }
            if (settingsButtonPanel != null)
            {
                settingsButtonPanel.VerticalAlignment = VerticalAlignment.Center;
                settingsButtonPanel.Margin = new Thickness(0, 0, GAP, 0);
                settingsButtonPanel.RowDefinitions.Clear();
                settingsButtonPanel.ColumnDefinitions.Clear();
                settingsButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                settingsButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                settingsButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TOGGLE_BTN_SIZE) });
                Grid.SetRow(btnSettings, 0); Grid.SetColumn(btnSettings, 0);
                Grid.SetRow(btnColorSettings, 1); Grid.SetColumn(btnColorSettings, 0);
            }

            // 섹션 5: 모든 위젯 닫기
            if (btnCloseAllWidgets != null)
            {
                btnCloseAllWidgets.Width = TOGGLE_BTN_SIZE;
                btnCloseAllWidgets.Height = double.NaN;
                btnCloseAllWidgets.MinHeight = TOGGLE_BTN_SIZE * 2 + 3;
                btnCloseAllWidgets.Padding = new Thickness(4, 0, 4, 0);
                btnCloseAllWidgets.Margin = new Thickness(0, 0, GAP, 0);
                btnCloseAllWidgets.VerticalAlignment = VerticalAlignment.Center;
            }

            // 섹션 6: 닫기+종료 — 1열 2행
            if (btnHideMenu != null)
            {
                btnHideMenu.Width = TOGGLE_BTN_SIZE;
                btnHideMenu.Height = TOGGLE_BTN_SIZE;
                btnHideMenu.Padding = new Thickness(2, 0, 2, 0);
                btnHideMenu.Margin = new Thickness(0, 0, 0, 3);
                btnHideMenu.VerticalAlignment = VerticalAlignment.Top;
            }
            if (btnExitApp != null)
            {
                btnExitApp.Width = TOGGLE_BTN_SIZE;
                btnExitApp.Height = TOGGLE_BTN_SIZE;
                btnExitApp.Padding = new Thickness(2, 0, 2, 0);
                btnExitApp.Margin = new Thickness(0);
                btnExitApp.VerticalAlignment = VerticalAlignment.Top;
            }
            if (closeButtonPanel != null)
            {
                closeButtonPanel.VerticalAlignment = VerticalAlignment.Center;
                closeButtonPanel.ColumnDefinitions.Clear();
                closeButtonPanel.RowDefinitions.Clear();
                closeButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                closeButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                closeButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TOGGLE_BTN_SIZE) });
                Grid.SetRow(btnHideMenu, 0); Grid.SetColumn(btnHideMenu, 0); Grid.SetColumnSpan(btnHideMenu, 1);
                Grid.SetRow(btnExitApp, 1); Grid.SetColumn(btnExitApp, 0); Grid.SetColumnSpan(btnExitApp, 1);
            }
        }

        // ── 세로(Left/Right) 모드 크기 복원 ──────────────────────────
        private void ClearHorizontalSizeConstraints()
        {
            if (widgetSectionPanel != null)
            {
                widgetSectionPanel.Margin = new Thickness(0, 0, 0, 15);
                widgetSectionPanel.Width = double.NaN;
            }
            if (lblAddWidget != null) lblAddWidget.Margin = new Thickness(0, 0, 0, 5);
            if (widgetListBorder != null)
            {
                widgetListBorder.Margin = new Thickness(0);
                widgetListBorder.MinHeight = 180;
                widgetListBorder.MaxHeight = double.PositiveInfinity;
            }

            if (fileSectionPanel != null)
            {
                fileSectionPanel.Margin = new Thickness(0, 0, 0, 15);
                fileSectionPanel.Width = double.NaN;
            }
            if (lblFileFavorites != null) lblFileFavorites.Margin = new Thickness(0, 0, 0, 5);
            if (fileFavoriteBorder != null)
            {
                fileFavoriteBorder.Margin = new Thickness(0);
                fileFavoriteBorder.MinHeight = 210;
                fileFavoriteBorder.MaxHeight = double.PositiveInfinity;
            }

            if (opacityTogglePanel != null) opacityTogglePanel.Margin = new Thickness(0, 0, 0, 12);
            if (lblOpacity != null) lblOpacity.Margin = new Thickness(0, 0, 0, 5);
            if (sliderOpacity != null)
            { sliderOpacity.Width = double.NaN; sliderOpacity.Margin = new Thickness(0, 0, 0, 4); }
            if (toggleButtonPanel != null) toggleButtonPanel.Margin = new Thickness(0, 0, 0, 0);

            // 설정 버튼: 세로 전체 너비
            if (btnSettings != null)
            {
                btnSettings.Width = double.NaN;
                btnSettings.Height = double.NaN;
                btnSettings.MinHeight = 0;
                btnSettings.Padding = new Thickness(8, 10, 8, 10);
                btnSettings.Margin = new Thickness(0, 0, 0, 3);
                btnSettings.VerticalAlignment = VerticalAlignment.Stretch;
            }
            if (btnColorSettings != null)
            {
                btnColorSettings.Width = double.NaN;
                btnColorSettings.Height = 32;   // 설정 버튼(⚙)과 동일한 고정 높이
                btnColorSettings.MinHeight = 0;
                btnColorSettings.Padding = new Thickness(0);   // 설정 버튼과 동일 (FlatButton 기본)
                btnColorSettings.Margin = new Thickness(0);
                btnColorSettings.VerticalAlignment = VerticalAlignment.Stretch;
            }

            // settingsButtonPanel: 2행 1열 복원
            if (settingsButtonPanel != null)
            {
                settingsButtonPanel.VerticalAlignment = VerticalAlignment.Stretch;
                settingsButtonPanel.Margin = new Thickness(0, 0, 0, 8);
                settingsButtonPanel.RowDefinitions.Clear();
                settingsButtonPanel.ColumnDefinitions.Clear();
                settingsButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                settingsButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                settingsButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetRow(btnSettings, 0); Grid.SetColumn(btnSettings, 0);
                Grid.SetRow(btnColorSettings, 1); Grid.SetColumn(btnColorSettings, 0);
            }

            // 모든 위젯 닫기: 세로로 길게
            if (btnCloseAllWidgets != null)
            {
                btnCloseAllWidgets.Width = double.NaN;
                btnCloseAllWidgets.Height = 44;
                btnCloseAllWidgets.MinHeight = 0;
                btnCloseAllWidgets.Padding = new Thickness(4, 0, 4, 0);
                btnCloseAllWidgets.Margin = new Thickness(0, 0, 0, 8);
                btnCloseAllWidgets.VerticalAlignment = VerticalAlignment.Stretch;
            }

            // closeButtonPanel: 2열 가로 복원
            if (closeButtonPanel != null)
            {
                closeButtonPanel.VerticalAlignment = VerticalAlignment.Stretch;
                closeButtonPanel.RowDefinitions.Clear();
                closeButtonPanel.ColumnDefinitions.Clear();
                closeButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                closeButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                closeButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetRow(btnHideMenu, 0); Grid.SetColumn(btnHideMenu, 0); Grid.SetColumnSpan(btnHideMenu, 1);
                Grid.SetRow(btnExitApp, 0); Grid.SetColumn(btnExitApp, 1); Grid.SetColumnSpan(btnExitApp, 1);
            }

            if (btnHideMenu != null)
            {
                btnHideMenu.Width = double.NaN;
                btnHideMenu.Height = 38;
                btnHideMenu.Padding = new Thickness(4, 0, 4, 0);
                btnHideMenu.Margin = new Thickness(0, 0, 3, 0);
                btnHideMenu.VerticalAlignment = VerticalAlignment.Stretch;
            }
            if (btnExitApp != null)
            {
                btnExitApp.Width = double.NaN;
                btnExitApp.Height = 38;
                btnExitApp.Padding = new Thickness(4, 0, 4, 0);
                btnExitApp.Margin = new Thickness(3, 0, 0, 0);
                btnExitApp.VerticalAlignment = VerticalAlignment.Stretch;
            }

            SetVAlignment(VerticalAlignment.Stretch);
        }

        private void SetVAlignment(VerticalAlignment va)
        {
            if (widgetSectionPanel != null) widgetSectionPanel.VerticalAlignment = va;
            if (fileSectionPanel != null) fileSectionPanel.VerticalAlignment = va;
            if (opacityTogglePanel != null) opacityTogglePanel.VerticalAlignment = va;
            if (settingsButtonPanel != null) settingsButtonPanel.VerticalAlignment = va;
            if (btnCloseAllWidgets != null) btnCloseAllWidgets.VerticalAlignment = va;
            if (closeButtonPanel != null) closeButtonPanel.VerticalAlignment = va;
        }

        public void RelayoutForCurrentDirection()
        {
            if (!this.IsVisible || !isMenuMode) return;
            NewToken(); ClearAllAnims();
            Rect wa = GetWorkAreaForCursor(IsHorizontal(CurrentDirection));
            TriggerDirection dir = CurrentDirection;
            // Left/Right
            double w = MENU_THICKNESS_HORIZONTAL;
            this.Width = w; this.Height = wa.Height; this.Top = wa.Top;
            this.Left = dir == TriggerDirection.Right ? wa.Right - w : wa.Left;
            ApplyMenuLayoutForDirection();
        }

        // ═══════════════════════════════════════════════════════════
        // 스크롤
        // ═══════════════════════════════════════════════════════════
        private const double SCROLL_SENS = 0.4;

        private void MenuModeScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is not ScrollViewer sv) return;
            if (IsOverScroll(e, widgetListScroll)) return;
            if (IsOverScroll(e, fileFavoriteScroll)) return;
            // 가로 모드 외부 스크롤: 휠 방향 그대로 (reverseH: false)
            SmoothScroll(sv, e, reverseH: false);
        }

        private bool IsOverScroll(MouseWheelEventArgs e, ScrollViewer sv)
        {
            if (sv == null || !sv.IsVisible) return false;
            Point p = e.GetPosition(sv);
            return p.X >= 0 && p.Y >= 0 && p.X <= sv.ActualWidth && p.Y <= sv.ActualHeight;
        }

        private void WidgetListScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer sv) SmoothScroll(sv, e, reverseH: false);
        }

        private void FileFavoriteScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer sv) { SmoothScroll(sv, e, reverseH: false); e.Handled = true; }
        }

        // [Final_1] SmoothScroll 내부에 스크롤 방향 설명 주석 추가 — Fixed에는 주석 없음
        private void SmoothScroll(ScrollViewer sv, MouseWheelEventArgs e, bool reverseH)
        {
            double delta = e.Delta * SCROLL_SENS;
            if (sv.ScrollableHeight > 0)
            {
                // 세로 스크롤: 휠 위 → 위로 (delta > 0 → offset 감소)
                double o = Math.Max(0, Math.Min(sv.VerticalOffset - delta, sv.ScrollableHeight));
                sv.ScrollToVerticalOffset(o); e.Handled = true;
            }
            else if (sv.ScrollableWidth > 0)
            {
                // 가로 스크롤:
                //   reverseH=false: 휠 위(delta>0) → offset 감소 → 왼쪽
                //                   휠 아래(delta<0) → offset 증가 → 오른쪽
                //   reverseH=true:  반전 (휠 아래 → 왼쪽, 휠 위 → 오른쪽)
                double sign = reverseH ? -1.0 : 1.0;
                double o = Math.Max(0, Math.Min(sv.HorizontalOffset - delta * sign, sv.ScrollableWidth));
                sv.ScrollToHorizontalOffset(o); e.Handled = true;
            }
        }

        // ── 드래그 중 자동 스크롤 + 화살표 오버레이 ──────────────

        // 화살표 오버레이를 각 ScrollViewer 위에 삽입
        private void InitScrollArrows()
        {
            _widgetArrowTop = CreateArrow(isTop: true);
            _widgetArrowBottom = CreateArrow(isTop: false);
            _fileArrowTop = CreateArrow(isTop: true);
            _fileArrowBottom = CreateArrow(isTop: false);

            // widgetListScroll 부모는 Border(widgetListBorder) → Grid로 교체
            if (widgetListBorder != null && widgetListScroll != null)
            {
                widgetListBorder.Child = null;
                var g = new Grid();
                g.Children.Add(widgetListScroll);
                g.Children.Add(_widgetArrowTop);
                g.Children.Add(_widgetArrowBottom);
                widgetListBorder.Child = g;
            }

            // fileFavoriteScroll 부모는 이미 Grid → 직접 추가
            if (fileFavoriteScroll?.Parent is Grid fileGrid)
            {
                fileGrid.Children.Add(_fileArrowTop);
                fileGrid.Children.Add(_fileArrowBottom);
            }
        }

        // 화살표 Border 생성 (▲/▼, 반투명 그라디언트)
        private static Border CreateArrow(bool isTop)
        {
            var arrow = new TextBlock
            {
                Text = isTop ? "▲" : "▼",
                FontSize = 16,
                Foreground = System.Windows.Media.Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };

            // 그라디언트 배경: 화살표 방향쪽이 진하고 반대쪽은 투명
            var grad = new System.Windows.Media.LinearGradientBrush();
            grad.StartPoint = isTop ? new System.Windows.Point(0, 0) : new System.Windows.Point(0, 1);
            grad.EndPoint = isTop ? new System.Windows.Point(0, 1) : new System.Windows.Point(0, 0);
            grad.GradientStops.Add(new System.Windows.Media.GradientStop(
                System.Windows.Media.Color.FromArgb(180, 30, 30, 30), 0.0));
            grad.GradientStops.Add(new System.Windows.Media.GradientStop(
                System.Windows.Media.Color.FromArgb(0, 30, 30, 30), 1.0));

            var border = new Border
            {
                Background = grad,
                Height = 28,
                VerticalAlignment = isTop ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = arrow,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(border, 10);
            return border;
        }

        private void StartDragScroll(ScrollViewer target)
        {
            _dragScrollTarget = target;
            if (_dragScrollTimer == null)
            {
                _dragScrollTimer = new DispatcherTimer
                { Interval = TimeSpan.FromMilliseconds(30) };
                _dragScrollTimer.Tick += DragScrollTimer_Tick;
            }
            _dragScrollTimer.Start();
        }

        private void StopDragScroll()
        {
            _dragScrollTimer?.Stop();
            _dragScrollTarget = null;
            // 모든 화살표 숨김
            SetArrowVisibility(_widgetArrowTop, false);
            SetArrowVisibility(_widgetArrowBottom, false);
            SetArrowVisibility(_fileArrowTop, false);
            SetArrowVisibility(_fileArrowBottom, false);
        }

        private static void SetArrowVisibility(Border arrow, bool show)
        {
            if (arrow != null)
                arrow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void DragScrollTimer_Tick(object sender, EventArgs e)
        {
            var sv = _dragScrollTarget;
            if (sv == null || !sv.IsVisible) { StopDragScroll(); return; }

            if (!GetCursorPos(out POINT pt)) return;
            var svPt = sv.PointFromScreen(new System.Windows.Point(pt.X, pt.Y));

            double h = sv.ActualHeight;
            double w = sv.ActualWidth;
            bool isVertical = sv.ScrollableHeight > 0;

            // 어떤 ScrollViewer인지에 따라 화살표 쌍 선택
            Border arrTop = ReferenceEquals(sv, widgetListScroll) ? _widgetArrowTop : _fileArrowTop;
            Border arrBottom = ReferenceEquals(sv, widgetListScroll) ? _widgetArrowBottom : _fileArrowBottom;

            bool showTop = false, showBottom = false;

            if (isVertical)
            {
                double edge = h * DRAG_EDGE_RATIO;
                bool inTop = svPt.Y >= 0 && svPt.Y < edge;
                bool inBottom = svPt.Y > h - edge && svPt.Y <= h;

                if (inTop && sv.VerticalOffset > 0)
                {
                    double ratio = 1.0 - svPt.Y / edge;
                    sv.ScrollToVerticalOffset(
                        Math.Max(0, sv.VerticalOffset - DRAG_SCROLL_SPEED * ratio));
                }
                if (inBottom && sv.VerticalOffset < sv.ScrollableHeight)
                {
                    double ratio = 1.0 - (h - svPt.Y) / edge;
                    sv.ScrollToVerticalOffset(
                        Math.Min(sv.ScrollableHeight, sv.VerticalOffset + DRAG_SCROLL_SPEED * ratio));
                }

                // 스크롤 가능 방향에만 화살표 표시
                showTop = inTop && sv.VerticalOffset > 0;
                showBottom = inBottom && sv.VerticalOffset < sv.ScrollableHeight;
            }
            else if (sv.ScrollableWidth > 0)
            {
                double edge = w * DRAG_EDGE_RATIO;
                bool inLeft = svPt.X >= 0 && svPt.X < edge;
                bool inRight = svPt.X > w - edge && svPt.X <= w;

                if (inLeft)
                {
                    double ratio = 1.0 - svPt.X / edge;
                    sv.ScrollToHorizontalOffset(
                        Math.Max(0, sv.HorizontalOffset - DRAG_SCROLL_SPEED * ratio));
                }
                if (inRight)
                {
                    double ratio = 1.0 - (w - svPt.X) / edge;
                    sv.ScrollToHorizontalOffset(
                        Math.Min(sv.ScrollableWidth, sv.HorizontalOffset + DRAG_SCROLL_SPEED * ratio));
                }

                showTop = inLeft && sv.HorizontalOffset > 0;
                showBottom = inRight && sv.HorizontalOffset < sv.ScrollableWidth;
            }

            SetArrowVisibility(arrTop, showTop);
            SetArrowVisibility(arrBottom, showBottom);
        }

        // ═══════════════════════════════════════════════════════════
        // 위젯 즐겨찾기 + 타일
        // ═══════════════════════════════════════════════════════════

        private void LoadWidgetFavorites()
        {
            try
            {
                if (File.Exists(WidgetFavoritesFile))
                {
                    var list = JsonSerializer.Deserialize<List<WidgetFavoriteData>>(
                        File.ReadAllText(WidgetFavoritesFile));
                    if (list != null) { _widgetFavorites = list.ToDictionary(x => x.TypeName); return; }
                }
            }
            catch { }
            _widgetFavorites = new Dictionary<string, WidgetFavoriteData>();
            for (int i = 0; i < AllWidgetDefs.Length; i++)
            {
                var d = AllWidgetDefs[i];
                _widgetFavorites[d.TypeName] = new WidgetFavoriteData
                { TypeName = d.TypeName, IsFavorite = false, Order = i };
            }
        }

        private void SaveWidgetFavorites()
        {
            try
            {
                WidgetStorage.EnsureAppFolder();
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(WidgetFavoritesFile,
                    JsonSerializer.Serialize(
                        _widgetFavorites.Values.OrderBy(x => x.Order).ToList(), opts));
            }
            catch { }
        }

        private void RebuildWidgetTiles()
        {
            if (widgetListPanel == null) return;
            widgetListPanel.Children.Clear();

            var sorted = AllWidgetDefs
                .Select(def =>
                {
                    if (!_widgetFavorites.TryGetValue(def.TypeName, out var fav))
                    {
                        fav = new WidgetFavoriteData
                        { TypeName = def.TypeName, IsFavorite = false, Order = 999 };
                        _widgetFavorites[def.TypeName] = fav;
                    }
                    return (def, fav);
                })
                .OrderBy(x => x.fav.IsFavorite ? 0 : 1)
                .ThenBy(x => x.fav.Order)
                .ToList();

            for (int i = 0; i < sorted.Count; i++)
            {
                sorted[i].fav.Order = i;
                widgetListPanel.Children.Add(CreateWidgetTile(sorted[i].def, sorted[i].fav));
            }
        }

        // ════════════════════════════════════════════════════════════
        // CreateWidgetTile
        // 핵심 설계:
        //   - 타일 전체를 Grid로 구성 (Button 없음)
        //   - 별 TextBlock을 우상단 오버레이
        //   - 클릭 영역을 Border(투명)로 감싸 HitTest 제어
        //   - 별 클릭: TextBlock의 MouseLeftButtonDown
        //   - 타일 나머지 영역 클릭: 별 TextBlock을 제외한 border Click
        //   → Button 내부 충돌 완전 제거
        // ════════════════════════════════════════════════════════════
        private Button CreateWidgetTile(
            (string Emoji, string Label, string TypeName) def,
            WidgetFavoriteData fav)
        {
            // ── 이모지 + 레이블 (HitTest 꺼서 클릭 통과) ──
            var emojiTb = new TextBlock
            {
                Text = def.Emoji,
                FontSize = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 2),
                IsHitTestVisible = false,
            };
            // [Final_1] Segoe MDL2 Assets 아이콘 PUA 문자 전용 폰트 처리 — Fixed에 없음
            // Segoe MDL2 Assets 아이콘 (Unicode PUA E000-F8FF) 은 전용 폰트로 렌더링
            if (def.Emoji.Length == 1 && def.Emoji[0] is >= '' and <= '')
                emojiTb.FontFamily = new FontFamily("Segoe MDL2 Assets");
            var labelTb = new TextBlock
            {
                Text = def.Label,
                FontSize = 11,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4),
                IsHitTestVisible = false,
            };
            var contentStack = new StackPanel { IsHitTestVisible = false };
            contentStack.Children.Add(emojiTb);
            contentStack.Children.Add(labelTb);

            // ── 별 TextBlock: 우상단 오버레이 ──
            string typeName = def.TypeName;
            var starTb = new TextBlock
            {
                Text = fav.IsFavorite ? "★" : "☆",
                FontSize = 16,
                Foreground = fav.IsFavorite
                                      ? new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00))
                                      : new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 3, 0),
                Cursor = Cursors.Hand,
                IsHitTestVisible = true,
                ToolTip = fav.IsFavorite ? "즐겨찾기 해제" : "즐겨찾기 추가",
            };

            // ── Grid 레이아웃: 내용 + 별 오버레이 ──
            var innerGrid = new Grid();
            innerGrid.Children.Add(contentStack);
            innerGrid.Children.Add(starTb);

            // ── Button (위젯 생성) ──
            var tile = new Button
            {
                Style = (Style)this.Resources["WidgetTileButton"],
                Content = innerGrid,
                Tag = typeName,
                AllowDrop = true,
            };

            // ══ 위젯 생성 클릭 ══
            // Button.Click은 마우스 PreviewDown이 Handled=true가 아닌 경우에만 발화됨.
            // starTb는 PreviewMouseLeftButtonDown에서 Handled=true → Button.Click 차단.
            // 그 외 영역 클릭 → Button.Click → AddWidgetByTypeName.
            tile.Click += (s, ev) =>
            {
                // ev.Handled가 이미 true이면 별 클릭이므로 무시
                if (!ev.Handled)
                    AddWidgetByTypeName(typeName);
            };

            // ══ 별 TextBlock 클릭: PreviewMouseDown으로 Button.Click 차단 ══
            starTb.PreviewMouseLeftButtonDown += (s, ev) =>
            {
                ev.Handled = true;   // Button.Click 차단

                if (!_widgetFavorites.TryGetValue(typeName, out var f)) return;
                f.IsFavorite = !f.IsFavorite;

                // 즐겨찾기↔비즐겨찾기 그룹 내 순서 재계산
                var favs = _widgetFavorites.Values.Where(x => x.IsFavorite).OrderBy(x => x.Order).ToList();
                var nonFavs = _widgetFavorites.Values.Where(x => !x.IsFavorite).OrderBy(x => x.Order).ToList();
                int idx = 0;
                foreach (var ff in favs) ff.Order = idx++;
                foreach (var ff in nonFavs) ff.Order = idx++;

                SaveWidgetFavorites();
                RebuildWidgetTiles();
            };

            // ══ 드래그: 임계값 방식 (작은 이동은 클릭으로 처리) ══
            tile.PreviewMouseLeftButtonDown += (s, ev) =>
            {
                _widgetDragStart = ev.GetPosition(widgetListPanel);
                _draggedWidgetBtn = tile;
            };
            tile.PreviewMouseLeftButtonUp += (s, ev) =>
            {
                _widgetDragStart = null;
                _draggedWidgetBtn = null;
                StopDragScroll();
            };
            tile.PreviewMouseMove += (s, ev) =>
            {
                if (ev.LeftButton != MouseButtonState.Pressed) return;
                if (_widgetDragStart == null || _draggedWidgetBtn == null) return;

                Point cur = ev.GetPosition(widgetListPanel);
                Vector diff = cur - _widgetDragStart.Value;
                if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

                var btn = _draggedWidgetBtn;
                _widgetDragStart = null;
                _draggedWidgetBtn = null;

                StartDragScroll(widgetListScroll);
                DragDrop.DoDragDrop(btn, typeName, DragDropEffects.Move);
                StopDragScroll();
            };

            // ══ Drop: Insert 방식 ══
            tile.Drop += (s, ev) =>
            {
                string draggedType = ev.Data.GetData(typeof(string)) as string
                                  ?? ev.Data.GetData(DataFormats.StringFormat) as string;
                if (draggedType == null || draggedType == typeName) return;

                if (!_widgetFavorites.TryGetValue(draggedType, out var df)) return;
                if (!_widgetFavorites.TryGetValue(typeName, out var tf)) return;
                if (df.IsFavorite != tf.IsFavorite) return;   // 그룹 간 이동 불가

                bool isFav = df.IsFavorite;
                var grp = _widgetFavorites.Values
                    .Where(x => x.IsFavorite == isFav)
                    .OrderBy(x => x.Order)
                    .ToList();

                int fi = grp.IndexOf(df);
                int ti = grp.IndexOf(tf);
                if (fi < 0 || ti < 0) return;

                grp.RemoveAt(fi);
                grp.Insert(ti, df);

                // Order 재부여: 즐겨찾기 그룹은 0부터, 비즐겨찾기는 즐겨찾기 수부터
                int baseOrd = isFav ? 0 : _widgetFavorites.Values.Count(x => x.IsFavorite);
                for (int i = 0; i < grp.Count; i++) grp[i].Order = baseOrd + i;

                SaveWidgetFavorites();
                RebuildWidgetTiles();
            };
            tile.DragOver += (s, ev) => { ev.Effects = DragDropEffects.Move; ev.Handled = true; };

            return tile;
        }

        // ═══════════════════════════════════════════════════════════
        // 파일 즐겨찾기
        // ═══════════════════════════════════════════════════════════

        private void LoadFileFavorites()
        {
            try
            {
                if (File.Exists(FileFavoritesFile))
                {
                    var list = JsonSerializer.Deserialize<List<FileFavoriteItem>>(
                        File.ReadAllText(FileFavoritesFile));
                    if (list != null)
                    { _fileFavorites = list.OrderBy(x => x.Order).ToList(); return; }
                }
            }
            catch { }
            _fileFavorites = new List<FileFavoriteItem>();
        }

        private void SaveFileFavorites()
        {
            try
            {
                WidgetStorage.EnsureAppFolder();
                for (int i = 0; i < _fileFavorites.Count; i++) _fileFavorites[i].Order = i;
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(FileFavoritesFile,
                    JsonSerializer.Serialize(_fileFavorites, opts));
            }
            catch { }
        }

        // menuContentPanel.Orientation == Horizontal → Top/Bottom 모드
        private bool IsTopBottomLayoutActive()
            => menuContentPanel?.Orientation == Orientation.Horizontal;

        private void RebuildFileFavoritePanel()
        {
            if (fileFavoritePanel == null) return;
            fileFavoritePanel.Children.Clear();

            bool hasItems = _fileFavorites.Count > 0;
            if (lblFileDrop != null)
                lblFileDrop.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
            if (fileFavoriteScroll != null)
                fileFavoriteScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;

            bool hMode = IsTopBottomLayoutActive();
            // hMode(Top/Bottom) → 2행 UniformGrid (가로 확장)
            // !hMode(Left/Right) → 2열 UniformGrid (세로 확장)  ← 위젯 섹션과 동일
            if (hMode) { fileFavoritePanel.Rows = 2; fileFavoritePanel.Columns = 0; }
            else { fileFavoritePanel.Columns = 2; fileFavoritePanel.Rows = 0; }

            foreach (var item in _fileFavorites)
                fileFavoritePanel.Children.Add(BuildFileCard(item, hMode));

            // 가로 모드: 스크롤을 오른쪽 끝으로 초기화
            if (hMode && fileFavoriteScroll != null)
            {
                // Dispatcher로 렌더링 완료 후 스크롤
                fileFavoriteScroll.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() => fileFavoriteScroll.ScrollToRightEnd()));
            }
        }

        // ════════════════════════════════════════════════════════════
        // BuildFileCard
        //
        // 편집/삭제 버튼 이벤트 충돌 해결 핵심 원칙:
        //   1. editBtn/deleteBtn에 PreviewMouseLeftButtonDown 핸들러 달지 않음
        //      → Button이 내부적으로 클릭을 감지하도록 놔둬야 Click이 발화됨
        //   2. outer의 PreviewMouseLeftButtonDown에서만 버튼 여부를 확인
        //      → OriginalSource가 Button 관련이면 fileDragStart 설정 안 함
        //   3. 편집 핸들러: nameTb가 포함된 Panel을 미리 배열로 캡처 (런타임 탐색 X)
        //   4. 삭제 핸들러: 클로저로 item 직접 참조
        // ════════════════════════════════════════════════════════════
        private UIElement BuildFileCard(FileFavoriteItem item, bool hMode)
        {
            bool isDir = Directory.Exists(item.Path);
            string icon = isDir ? "📁" : GetFileEmoji(item.Path);

            // ── 외곽 Border ──
            var outer = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x3F, 0x3F, 0x3F)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(3),
                Cursor = Cursors.Hand,
                AllowDrop = true,
                // 세로/가로 공통: 위젯 타일과 동일한 패딩
                Padding = new Thickness(0, 4, 0, 4),
            };
            // 가로 모드: 고정 너비(위젯 타일과 동일)
            if (hMode) outer.Width = 70;

            // ── 이름 TextBlock ──
            // 클로저에서 직접 사용하기 위해 미리 선언
            TextBlock nameTb = new TextBlock
            {
                Text = item.DisplayName,
                FontSize = 11,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 62,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
            };

            // nameTb가 직접 속한 Panel을 미리 캡처 (레이아웃 구성 후 할당)
            Panel[] nameTbContainer = { null };

            // ── 편집 버튼 ──
            // ★ PreviewMouseLeftButtonDown 핸들러를 달지 않음
            //   → Button 내부 클릭 감지가 정상 작동해야 Click이 발화됨
            var editBtn = MakeSmallBtn("✏", "이름 변경");
            editBtn.Click += (s, e) =>
            {
                e.Handled = true;
                var container = nameTbContainer[0];
                if (container == null) return;

                // 이미 TextBox가 있으면 중복 방지
                if (container.Children.OfType<TextBox>().Any()) return;

                var tb = new TextBox
                {
                    Text = item.DisplayName,
                    FontSize = nameTb.FontSize,
                    MaxWidth = nameTb.MaxWidth,
                    MinWidth = 40,
                    Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x2D)),
                    Foreground = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x7B, 0xA8)),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                };

                bool saved = false;
                void Save()
                {
                    if (saved) return;
                    saved = true;
                    string v = tb.Text.Trim();
                    if (!string.IsNullOrEmpty(v)) item.DisplayName = v;
                    SaveFileFavorites();
                    RebuildFileFavoritePanel();
                }

                tb.LostFocus += (_, __) => Save();
                tb.KeyDown += (_, ke) =>
                {
                    if (ke.Key == Key.Enter) { ke.Handled = true; Save(); }
                    if (ke.Key == Key.Escape) { saved = true; RebuildFileFavoritePanel(); }
                };

                int idx = container.Children.IndexOf(nameTb);
                if (idx < 0) return;
                container.Children.RemoveAt(idx);
                container.Children.Insert(idx, tb);

                tb.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Input,
                    new Action(() => { tb.Focus(); tb.SelectAll(); }));
            };

            // ── 삭제 버튼 ──
            // ★ PreviewMouseLeftButtonDown 핸들러를 달지 않음
            var deleteBtn = MakeSmallBtn("✕", "삭제");
            deleteBtn.Click += (s, e) =>
            {
                e.Handled = true;
                _fileFavorites.Remove(item);
                for (int i = 0; i < _fileFavorites.Count; i++) _fileFavorites[i].Order = i;
                SaveFileFavorites();
                RebuildFileFavoritePanel();
            };

            // ── 더블클릭 열기 (MouseLeftButtonDown 버블링) ──
            outer.MouseLeftButtonDown += (s, e) =>
            {
                var now = DateTime.Now;
                bool dbl = ReferenceEquals(_lastFileClickItem, item)
                           && (now - _lastFileClickTime).TotalMilliseconds
                               <= System.Windows.Forms.SystemInformation.DoubleClickTime;
                _lastFileClickTime = now;
                _lastFileClickItem = item;
                if (!dbl) return;
                _lastFileClickItem = null;
                e.Handled = true;
                try
                {
                    System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo
                        { FileName = item.Path, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"열기 실패: {ex.Message}", "오류",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            // ── 드래그 (PreviewMouseMove 임계값 방식) ──
            // outer의 PreviewMouseLeftButtonDown에서 버튼 원본이면 드래그 무시
            Point? dragStart = null;
            outer.PreviewMouseLeftButtonDown += (s, e) =>
            {
                // OriginalSource가 버튼이거나 버튼 안의 자식이면 드래그 시작 안 함
                var src = e.OriginalSource as DependencyObject;
                if (IsOrUnderButton(src)) return;
                dragStart = e.GetPosition(fileFavoritePanel);
            };
            outer.PreviewMouseLeftButtonUp += (s, e) => { dragStart = null; StopDragScroll(); };
            outer.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || dragStart == null) return;
                Point cur = e.GetPosition(fileFavoritePanel);
                Vector diff = cur - dragStart.Value;
                if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragStart = null;
                _draggedFileItem = item;
                StartDragScroll(fileFavoriteScroll);
                DragDrop.DoDragDrop(outer, "file_card", DragDropEffects.Move);
                StopDragScroll();
            };

            outer.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent("file_card") ? DragDropEffects.Move
                          : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy
                          : DragDropEffects.None;
                e.Handled = true;
            };
            outer.Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                { FileFavorite_Drop(s, e); return; }
                if (!e.Data.GetDataPresent("file_card") || _draggedFileItem == null) return;
                if (ReferenceEquals(_draggedFileItem, item)) return;

                int fi = _fileFavorites.IndexOf(_draggedFileItem);
                int ti = _fileFavorites.IndexOf(item);
                if (fi < 0 || ti < 0) return;

                _fileFavorites.RemoveAt(fi);
                _fileFavorites.Insert(ti, _draggedFileItem);
                for (int i = 0; i < _fileFavorites.Count; i++) _fileFavorites[i].Order = i;
                SaveFileFavorites();
                RebuildFileFavoritePanel();
                _draggedFileItem = null;
            };

            // ══ 레이아웃 구성 ══════════════════════════════════════
            // 세로/가로 공통: 위젯 타일과 동일한 구조
            //   [✏ (좌상단)         ✕ (우상단)]   ← 편집/삭제 오버레이
            //   [      이모지 (중앙)             ]
            //   [      이름   (중앙)             ]

            // ── 아이콘: 탐색기와 동일한 셸 아이콘 우선, 실패 시 이모지 폴백 ──
            FrameworkElement iconElement;
            var shellIcon = GetShellIcon(item.Path, isDir);
            if (shellIcon != null)
            {
                var img = new Image
                {
                    Source = shellIcon,
                    Width = hMode ? 26 : 30,
                    Height = hMode ? 26 : 30,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 2),
                    IsHitTestVisible = false,
                    SnapsToDevicePixels = true,
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconElement = img;
            }
            else
            {
                iconElement = new TextBlock
                {
                    Text = icon,
                    FontSize = 22,   // 가로모드에서 2행이 잘리지 않도록 축소
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 2),
                    IsHitTestVisible = false,
                };
            }

            // nameTb를 감싸는 1-자식 StackPanel: 편집 시 TextBox로 교체되는 컨테이너
            var nameSp = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                // IsHitTestVisible 을 true 로 놔야 TextBox가 포커스를 받을 수 있음
                IsHitTestVisible = true,
            };
            nameSp.Children.Add(nameTb);
            nameTbContainer[0] = nameSp;   // ← 편집 핸들러에서 참조

            var contentSp = new StackPanel { IsHitTestVisible = false };
            contentSp.Children.Add(iconElement);
            contentSp.Children.Add(nameSp);

            editBtn.HorizontalAlignment = HorizontalAlignment.Left;
            editBtn.VerticalAlignment = VerticalAlignment.Top;
            editBtn.Margin = new Thickness(2, 2, 0, 0);
            deleteBtn.HorizontalAlignment = HorizontalAlignment.Right;
            deleteBtn.VerticalAlignment = VerticalAlignment.Top;
            deleteBtn.Margin = new Thickness(0, 2, 2, 0);

            var grid = new Grid();
            grid.Children.Add(contentSp);
            grid.Children.Add(editBtn);
            grid.Children.Add(deleteBtn);
            outer.Child = grid;

            return outer;
        }

        // src 또는 그 비주얼 조상이 ButtonBase인지 확인
        private static bool IsOrUnderButton(DependencyObject src)
        {
            var cur = src;
            while (cur != null)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
                cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        // FindAncestorButton은 IsOrUnderButton으로 통합됨 (하위 호환용 유지)
        private static System.Windows.Controls.Primitives.ButtonBase FindAncestorButton(DependencyObject obj)
        {
            var cur = System.Windows.Media.VisualTreeHelper.GetParent(obj);
            while (cur != null)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase btn) return btn;
                cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
            }
            return null;
        }

        private Button MakeSmallBtn(string content, string tip) => new Button
        {
            Content = content,
            Width = 16,
            Height = 16,
            FontSize = 9,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x28, 0x28, 0x28)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Padding = new Thickness(0),
            ToolTip = tip,
        };

        // 탐색기에서 사용하는 실제 파일/폴더 아이콘을 ImageSource로 반환 (실패 시 null)
        private ImageSource GetShellIcon(string path, bool isDir)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_shellIconCache.TryGetValue(path, out var cached)) return cached;

            var shfi = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            bool exists = isDir ? Directory.Exists(path) : File.Exists(path);
            // 실제 경로가 없으면 확장자/속성만으로라도 아이콘을 얻는다
            if (!exists) flags |= SHGFI_USEFILEATTRIBUTES;
            uint attr = isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;

            IntPtr res = SHGetFileInfo(path, attr, ref shfi,
                (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
            if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero) return null;

            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                _shellIconCache[path] = src;
                return src;
            }
            catch { return null; }
            finally { DestroyIcon(shfi.hIcon); }
        }

        private string GetFileEmoji(string path)
            => System.IO.Path.GetExtension(path).ToLower() switch
            {
                ".txt" or ".md" or ".log" => "📄",
                ".pdf" => "📕",
                ".doc" or ".docx" => "📝",
                ".xls" or ".xlsx" => "📊",
                ".ppt" or ".pptx" => "📊",
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => "🖼",
                ".mp3" or ".wav" or ".flac" or ".m4a" => "🎵",
                ".mp4" or ".avi" or ".mkv" or ".mov" => "🎬",
                ".zip" or ".rar" or ".7z" => "🗜",
                ".exe" or ".msi" => "⚙",
                ".lnk" => "🔗",
                _ => "📄",
            };

        // ── 파일 드롭 영역 ─────────────────────────────────────────
        private void FileFavorite_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                        ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void FileFavorite_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
            foreach (var path in paths)
            {
                if (_fileFavorites.Any(f => f.Path == path)) continue;
                string dn = System.IO.Path.GetFileName(path);
                if (string.IsNullOrEmpty(dn)) dn = path;
                _fileFavorites.Add(new FileFavoriteItem
                { Path = path, DisplayName = dn, Order = _fileFavorites.Count });
            }
            SaveFileFavorites();
            RebuildFileFavoritePanel();
        }

        // ═══════════════════════════════════════════════════════════
        // 설정 컨트롤
        // ═══════════════════════════════════════════════════════════

        private void sliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (widgets != null) foreach (var w in widgets) w.SetOpacity(e.NewValue);
        }

        private void chkTopmost_Changed(object sender, RoutedEventArgs e)
        {
            SyncToggleLabels();
            if (widgets != null)
            { bool v = chkTopmost.IsChecked == true; foreach (var w in widgets) w.SetTopmost(v); }
        }

        private void chkClickThrough_Changed(object sender, RoutedEventArgs e)
        {
            SyncToggleLabels();
            if (widgets != null)
            { bool v = chkClickThrough.IsChecked == true; foreach (var w in widgets) w.SetClickThrough(v); }
        }

        private void SyncToggleLabels()
        {
            if (lblTopmost != null)
                lblTopmost.Text = chkTopmost?.IsChecked == true ? "상단고정 ON" : "상단고정 OFF";
            if (lblClickThrough != null)
                lblClickThrough.Text = chkClickThrough?.IsChecked == true ? "클릭통과 ON" : "클릭통과 OFF";
        }

        private void btnSettings_Click(object sender, RoutedEventArgs e)
        {
            var app = (App)Application.Current;
            app.BeginModalScope();
            try
            {
                var current = WidgetStorage.GetTriggerSettings();
                var dlg = new TriggerSettingsWindow(current);
                if (dlg.ShowDialog() == true && dlg.Result != null)
                { app.ApplyTriggerSettings(dlg.Result); RelayoutForCurrentDirection(); }
            }
            catch (Exception ex)
            { MessageBox.Show("설정 창 오류\n\n" + ex, "오류", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { app.EndModalScope(); }
        }

        private void btnColorSettings_Click(object sender, RoutedEventArgs e)
        {
            var app = (App)Application.Current;
            app.BeginModalScope();
            try
            {
                var dlg = new ColorSettingsWindow(app.CurrentTheme);
                if (dlg.ShowDialog() == true && dlg.Result != null)
                    app.UpdateTheme(dlg.Result);
            }
            catch (Exception ex)
            { MessageBox.Show("색상 설정 창 오류\n\n" + ex, "오류", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { app.EndModalScope(); }
        }

        private void btnHideMenu_Click(object sender, RoutedEventArgs e)
        { isMenuMode = false; HideToBackground(); }

        private void btnExitApp_Click(object sender, RoutedEventArgs e)
            => ((App)Application.Current).ShutdownApp();

        private void btnCloseAllWidgets_Click(object sender, RoutedEventArgs e)
        {
            // [Final_1] 위젯이 없을 때 MessageBox 안내 추가 — Fixed는 조용히 return만 함
            if (widgets == null || widgets.Count == 0)
            {
                MessageBox.Show("현재 열려 있는 위젯이 없습니다.",
                    "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 열려 있는 위젯 목록을 복사한 뒤 순회 (Close 중 컬렉션이 변경될 수 있으므로)
            var toClose = new List<WidgetBase>(widgets);
            foreach (var widget in toClose)
            {
                try { widget.Close(); }
                catch { /* 이미 닫힌 위젯은 무시 */ }
            }
            widgets.Clear();
            SaveActiveWidgets();
        }

        // ═══════════════════════════════════════════════════════════
        // 위젯 추가 / 영속성
        // ═══════════════════════════════════════════════════════════

        // 메뉴 열릴 때: 모든 위젯을 Topmost=false로 내려 메뉴 뒤로 보냄
        private void PushWidgetsBehindMenu()
        {
            if (widgets == null) return;
            foreach (var w in widgets)
                w.Topmost = false;
        }

        // 메뉴 닫힐 때: 각 위젯의 Topmost 설정을 원래대로 복원
        private void RestoreWidgetTopmost()
        {
            if (widgets == null) return;
            // SetTopmost(현재 전역값)을 호출하면 WidgetBase 내부에서
            // _globalTopmost | _individualTopmost 를 다시 계산해 적용함
            bool globalTopmost = chkTopmost?.IsChecked == true;
            foreach (var w in widgets)
                w.SetTopmost(globalTopmost);
        }

        public void AddWidgetByTypeName(string typeName)
        {
            // ── StickyNoteWidget 전용 분기 ─────────────────────────────────────
            // [Final_1 변경] StickyNote 처리: ShowOrActivateLastNote 사용
            //   Fixed: OpenOrCreateNote(widgets) + 처리 방식 주석 다름
            // 메뉴 버튼 클릭 시 마지막 수정 메모를 열거나 앞으로 가져온다.
            // 새 메모 생성은 메모 안의 + 버튼에서만 가능하다.
            if (typeName == "StickyNoteWidget")
            {
                StickyNoteStore.ShowOrActivateLastNote(widgets);
                SaveActiveWidgets();
                return;
            }

            var existing = widgets.FirstOrDefault(w => w.GetType().Name == typeName);
            // [Final_1 변경] existing != null 시 조건 없이 Activate — Fixed는 !isMenuMode일 때만 Activate
            if (existing != null) { existing.Activate(); return; }
            var widget = CreateWidgetByTypeName(typeName);
            if (widget == null) return;
            widget.ApplyStoredLayout();
            widget.Show();
            // [Final_1 제거] Fixed: if (isMenuMode) widget.Topmost = false; — Final_1에서 제거됨
            ApplyCurrentSettings(widget);
            widgets.Add(widget);
            SaveActiveWidgets();

            // 위젯 배치 후 바탕화면 아이콘 밀기 (DesktopIconPush 설정이 ON일 때만)
            if (EffectSettings.Instance.DesktopIconPush)
            {
                // 레이아웃이 완전히 확정된 후 실행 (Dispatcher 큐 끝에서 호출)
                widget.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() =>
                    {
                        // DIP → 물리 픽셀 변환 (아이콘 좌표계와 통일)
                        var src = System.Windows.PresentationSource.FromVisual(widget);
                        double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                        double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                        double w = (widget.ActualWidth > 0 ? widget.ActualWidth : widget.Width);
                        double h = (widget.ActualHeight > 0 ? widget.ActualHeight : widget.Height);
                        var rect = new System.Windows.Rect(
                            widget.Left * sx, widget.Top * sy, w * sx, h * sy);
                        DesktopIconPusher.PushIconsForWidget(rect);
                    }));
            }
        }

        private WidgetBase CreateWidgetByTypeName(string tn)
        {
            try
            {
                return tn switch
                {
                    "ClockWidget" => new ClockWidget(),
                    "BrightnessWidget" => new BrightnessWidget(),
                    "BluetoothWidget" => new BluetoothWidget(),
                    "CalendarWidget" => new CalendarWidget(),
                    "MusicWidget" => new MusicWidget(),
                    "StickyNoteWidget" => new StickyNoteWidget(),
                    "TodoWidget" => new TodoWidget(),
                    "WeatherWidget" => new WeatherWidget(),
                    "SportsWidget" => new SportsWidget(),
                    "SmartFileWidget" => new SmartFileWidget(),
                    _ => null,
                };
            }
            catch (Exception ex)
            {
                string log = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "OverDeck", $"widget_error_{tn}.txt");
                System.IO.File.WriteAllText(log,
                    $"[{DateTime.Now:HH:mm:ss}] {tn} 생성 실패\n{ex}");
                return null;
            }
        }

        private void ApplyCurrentSettings(WidgetBase w)
        {
            w.SetOpacity(sliderOpacity.Value);
            w.SetTopmost(chkTopmost.IsChecked == true);
            w.SetClickThrough(chkClickThrough.IsChecked == true);
        }

        public void SaveActiveWidgets()
        {
            if (widgets == null) return;

            // StickyNoteWidget은 여러 창이 동시에 열릴 수 있으므로 widgets 목록에서 제외하고
            // OpenWindows가 존재할 경우 타입명을 한 번만 포함시킨다.
            // 복원 시에는 StickyNoteStore.RestoreOpenNotes()가 IsOpen=true인 메모들을 개별 복원한다.
            var names = widgets
                .Where(w => !(w is StickyNoteWidget))
                .Select(w => w.GetType().Name)
                .ToList();

            if (StickyNoteStore.OpenWindows.Count > 0 && !names.Contains("StickyNoteWidget"))
                names.Add("StickyNoteWidget");

            WidgetStorage.SaveActiveWidgets(names);
        }

        public void RestoreActiveWidgets()
        {
            var saved = WidgetStorage.LoadActiveWidgets();
            if (saved == null || saved.Count == 0) return;

            foreach (var tn in saved)
            {
                // StickyNoteWidget은 IsOpen=true인 메모를 StickyNoteStore가 개별 복원한다.
                // 일반 CreateWidgetByTypeName을 쓰면 빈 메모 1개만 생성되므로 별도 처리한다.
                if (tn == "StickyNoteWidget")
                {
                    StickyNoteStore.RestoreOpenNotes();
                    continue;
                }

                var w = CreateWidgetByTypeName(tn);
                if (w == null) continue;
                w.ApplyStoredLayout(); w.Show();
                ApplyCurrentSettings(w);
                widgets.Add(w);
            }
        }

        public void SyncAutoStartCheckbox() { /* TriggerSettingsWindow에서 관리 */ }
    }
}