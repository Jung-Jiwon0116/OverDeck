// =====================================================================
// WidgetBase.cs — 모든 위젯의 공통 부모 클래스
// =====================================================================
// WPF Window를 상속하여 위젯에 필요한 공통 기능을 제공한다.
//
// 제공 기능:
//   1) 투명 창 설정 (WindowStyle.None + AllowsTransparency)
//   2) 좌클릭 드래그 이동 + 8방향 테두리 리사이즈 (Win32 SendMessage 방식)
//   3) 우상단 컨트롤 패널 (WidgetControlPanel 별도 창): 💧투명도/👆클릭통과/📌상단고정/✕닫기
//   4) 우하단 리사이즈 그립 (WidgetResizeGrip 별도 창)
//   5) OS 레벨 클릭 통과 (WS_EX_TRANSPARENT)
//   6) 개별 위젯 투명도·상단고정·클릭통과 (컨트롤 패널) + 전체 설정 (설정창)
//   7) 위치·크기 자동 저장/복원 (WidgetStorage → %AppData%\OverDeck\)
//   8) Ctrl+W 단축키로 위젯 닫기
//   9) Alt+Tab/작업표시줄에서 숨김 (WS_EX_TOOLWINDOW)
//
// 크기 조절 구현 방식:
//   WindowStyle.None 인 투명 창에서는 표준 WPF ResizeMode만으로
//   크기 조절 핸들이 표시되지 않는다.
//   대신 Win32 SendMessage(WM_NCLBUTTONDOWN, HT값)을 이용하여
//   "사용자가 비클라이언트 영역(창 테두리)을 누른 것처럼" 위장하면
//   Windows 자체 크기 조절 로직을 활성화할 수 있다.
//
//   흐름:
//     MouseMove  → GetResizeEdge()로 마우스 위치 분류 → 커서 모양 변경
//     MouseDown  → 테두리 영역이면 SendMessage로 리사이즈 위임
//               → 일반 영역이면 DragMove()로 이동
//     MouseLeave → 커서를 기본 화살표로 복원
// =====================================================================

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Widget_base1
{
    public class WidgetBase : Window
    {
        // ══════════════════════════════════════════════════════════════
        // Win32 P/Invoke 선언
        // ══════════════════════════════════════════════════════════════

        // OS 레벨 클릭 통과 / 창 스타일 적용용
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        /// <summary>
        /// Win32 SendMessage: 특정 창(hWnd)에 윈도우 메시지를 전송한다.
        /// WM_NCLBUTTONDOWN + HT값 조합으로 네이티브 리사이즈 드래그를 시작한다.
        /// </summary>
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
                                                  IntPtr wParam, IntPtr lParam);

        // ══════════════════════════════════════════════════════════════
        // Win32 상수
        // ══════════════════════════════════════════════════════════════

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_LAYERED = 0x80000;
        // 작업표시줄 + Alt+Tab 목록에서 제외
        private const int WS_EX_TOOLWINDOW = 0x80;

        /// <summary>
        /// WM_NCLBUTTONDOWN: "비클라이언트 영역에서 마우스 왼쪽 버튼을 눌렀다"는 메시지.
        /// wParam에 HT* 값을 담아 보내면 해당 방향으로 리사이즈가 시작된다.
        /// </summary>
        private const int WM_NCLBUTTONDOWN = 0xA1;

        // ── Aero Snap / 최대화 차단용 ────────────────────────────────────
        //
        // Windows는 창을 화면 위쪽 끝으로 끌면 자동으로 전체화면(Aero Snap)으로 만든다.
        // 위젯에서는 이 동작이 적용되면 다음 문제가 발생한다:
        //   1) 위젯 크기가 화면 전체로 변해 컨트롤 패널/그립 위치가 어긋남
        //   2) 클릭 통과 모드가 켜져 있으면 그 상태에서 빠져나올 방법이 없음
        // 위쪽 끝 스냅이든 사용자가 명시적으로 호출한 것이든 결국 시스템은
        // WM_SYSCOMMAND(SC_MAXIMIZE)를 보내므로, 이 메시지만 가로채면 차단된다.
        private const int WM_SYSCOMMAND = 0x0112;
        // wParam의 하위 4비트는 마우스/키보드 힌트라서 0xFFF0 마스크 후 비교한다.
        private const int SC_MASK = 0xFFF0;
        private const int SC_MAXIMIZE = 0xF030;

        // HT(HitTest) 값: Windows가 창의 각 부위를 구분하는 코드 (MSDN WM_NCHITTEST 기준)
        private const int HTLEFT = 10; // 왼쪽 테두리
        private const int HTRIGHT = 11; // 오른쪽 테두리
        private const int HTTOP = 12; // 위쪽 테두리
        private const int HTTOPLEFT = 13; // 좌상단 모서리
        private const int HTTOPRIGHT = 14; // 우상단 모서리
        private const int HTBOTTOM = 15; // 아래쪽 테두리
        private const int HTBOTTOMLEFT = 16; // 좌하단 모서리
        private const int HTBOTTOMRIGHT = 17; // 우하단 모서리

        /// <summary>
        /// 크기 조절 감지 영역의 두께 (픽셀).
        /// 마우스 포인터가 위젯 테두리로부터 이 값 이내에 들어오면
        /// 크기 조절 커서로 바뀌고, 클릭 시 리사이즈가 시작된다.
        /// </summary>
        private const int RESIZE_BORDER = 8;

        // ══════════════════════════════════════════════════════════════
        // 배경 색상 (배경화면 추출)
        // ══════════════════════════════════════════════════════════════

        protected virtual bool UseWallpaperBackground => true;

        // StickyNoteWidget은 false로 오버라이드하여 테마 적용 제외
        protected virtual bool SupportsTheme => true;

        // TextBlock 원본 색상 캐시 (커스텀 테마 첫 적용 시 채워짐, 복원 시 비워짐)
        private System.Collections.Generic.Dictionary<TextBlock, Brush?>? _originalForegrounds;

        internal void RefreshWallpaperBackground() => ApplyWallpaperTint();

        // ── 테마 적용 ─────────────────────────────────────────────────
        public virtual void ApplyTheme(ThemeSettings theme)
        {
            if (!SupportsTheme) return;

            var root = _contentBorder;
            // InitMicroInteractions 이후엔 outerGrid > innerGrid > rootBorder 구조
            if (root == null)
            {
                var outer = this.Content as Grid;
                var inner = outer?.Children.OfType<Grid>().FirstOrDefault();
                root = inner?.Children.OfType<Border>().FirstOrDefault()
                    ?? outer?.Children.OfType<Border>().FirstOrDefault()
                    ?? this.Content as Border;
            }
            if (root == null) return;

            TextElement.SetFontFamily(root, new System.Windows.Media.FontFamily("Segoe UI Variable"));
            root.ClearValue(TextElement.FontSizeProperty);

            if (!theme.UseCustom)
            {
                // 커스텀 비활성화 → 배경화면 색 + 원본 텍스트 색 복원
                ApplyWallpaperTint();
                RestoreOriginalTextColors();
                return;
            }

            // ── 배경 그라데이션 ─────────────────────────────────────
            if (TryParseHexColor(theme.BgColor1, out Color c1) &&
                TryParseHexColor(theme.BgColor2, out Color c2))
            {
                var brush = new LinearGradientBrush
                {
                    StartPoint = new System.Windows.Point(0, 0),
                    EndPoint   = new System.Windows.Point(1, 1)
                };
                brush.GradientStops.Add(new GradientStop(c1, 0.0));
                brush.GradientStops.Add(new GradientStop(c2, 1.0));
                root.Background = brush;
            }

            // ── 텍스트 색 — 비주얼 트리 직접 순회 ──────────────────
            // TextElement.SetForeground(inherited, level7)는 XAML 로컬 값(level2)에
            // 가려져 동작하지 않으므로 각 TextBlock에 직접 적용한다.
            if (TryParseHexColor(theme.TextColor, out Color tc))
                ApplyTextColorToTree(root, new SolidColorBrush(tc));

        }

        private void ApplyTextColorToTree(Border root, SolidColorBrush newBrush)
        {
            if (_originalForegrounds == null)
                _originalForegrounds = new System.Collections.Generic.Dictionary<TextBlock, Brush?>();

            WalkTextBlocks(root, tb =>
            {
                // 최초 1회만 원본 값 캐시 (중복 적용 시 원본을 덮어쓰지 않음)
                if (!_originalForegrounds.ContainsKey(tb))
                {
                    var localVal = tb.ReadLocalValue(TextBlock.ForegroundProperty);
                    _originalForegrounds[tb] = localVal == DependencyProperty.UnsetValue
                        ? null          // 로컬 값 없음 → 복원 시 ClearValue
                        : tb.Foreground; // 로컬 값 있음 → 복원 시 원본으로
                }
                tb.Foreground = newBrush;
            });
        }

        private void RestoreOriginalTextColors()
        {
            if (_originalForegrounds == null) return;
            foreach (var kvp in _originalForegrounds)
            {
                try
                {
                    if (kvp.Value == null)
                        kvp.Key.ClearValue(TextBlock.ForegroundProperty);
                    else
                        kvp.Key.Foreground = kvp.Value;
                }
                catch { }
            }
            _originalForegrounds = null;
        }

        private static void WalkTextBlocks(DependencyObject parent, System.Action<TextBlock> action)
        {
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is TextBlock tb) action(tb);
                WalkTextBlocks(child, action);
            }
        }

        private static bool TryParseHexColor(string hex, out Color color)
        {
            color = Colors.White;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            try
            {
                color = (Color)ColorConverter.ConvertFromString(
                    hex.StartsWith("#") ? hex : "#" + hex);
                return true;
            }
            catch { return false; }
        }

        private void ApplyWallpaperTint()
        {
            if (!UseWallpaperBackground) return;
            // InitMicroInteractions 호출 후에는 this.Content가 Grid로 감싸져 있으므로
            // 캐시된 _contentBorder를 우선 사용한다.
            var rootBorder = _contentBorder ?? (this.Content as Border);
            if (rootBorder == null) return;
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint   = new Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop(App.WallpaperColor1, 0.0));
            brush.GradientStops.Add(new GradientStop(App.WallpaperColor2, 1.0));
            rootBorder.Background = brush;
        }

        // ══════════════════════════════════════════════════════════════
        // 개별 위젯 상태
        // ══════════════════════════════════════════════════════════════

        private bool _individualTopmost = false;
        private bool _individualClickThrough = false;
        private double _individualOpacity = 1.0; // 0.1 ~ 1.0

        // 설정창에서 내려준 글로벌 토글 값
        private bool _globalTopmost = false;
        private bool _globalClickThrough = false;
        private double _globalOpacity = 1.0;

        // 컨트롤 패널 (별도 자식 창: 💧👆📌✕)
        private WidgetControlPanel _controlPanel;

        // 리사이즈 그립 (별도 자식 창, 우하단)
        private WidgetResizeGrip _resizeGrip;

        // 위치/크기 저장 디바운스 타이머 (변경 후 0.5초 지나면 저장)
        private System.Windows.Threading.DispatcherTimer _saveLayoutTimer;

        // ── Aero Snap 차단용 ─────────────────────────────────────────
        // DragMove() 진입 전 크기를 저장해두고, 반환 후 크기가 바뀌었으면(= OS가 스냅함)
        // 원래 크기로 복원한다. SC_MAXIMIZE는 WndProc에서 따로 막고 있다.
        private double _snapGuardW;
        private double _snapGuardH;

        // ── 마이크로 인터랙션 (Press) ──────────────────────────────────
        private ScaleTransform _animScale;   // Wrapper Grid 스케일 (press 전용)
        private Border _contentBorder;       // 원본 루트 Border 참조 (wallpaper tint용)

        // ══════════════════════════════════════════════════════════════
        // 생성자
        // ══════════════════════════════════════════════════════════════

        public WidgetBase()
        {
            // ── 창 스타일 ───────────────────────────────────────────────
            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = System.Windows.Media.Brushes.Transparent;
            // CanResize: SendMessage 방식 리사이즈가 동작하려면 반드시 CanResize여야 함
            // NoResize이면 Windows가 WM_NCLBUTTONDOWN 리사이즈 메시지를 무시함
            this.ResizeMode = ResizeMode.CanResize;
            this.ShowInTaskbar = false;
            this.Topmost = true;
            // 컨트롤 패널(110px)이 완전히 가려지지 않도록 최소 크기 보장
            this.MinWidth = 150;
            this.MinHeight = 80;

            // ── 깜빡임 방지 ─────────────────────────────────────────────
            // 위젯이 Show()되는 순간 XAML 기본 위치(또는 OS cascade 위치)에 잠깐
            // 그려졌다가 ApplyStoredLayout이 저장된 위치로 옮기면서 깜빡이는 현상을 막는다.
            //
            // 전략: 처음에 Opacity=0으로 시작 → 화면에 안 보임 (위치 이동 보이지 않음).
            //       Loaded 안에서 ApplyEffectiveOpacity()가 자동으로 _globalOpacity *
            //       _individualOpacity 값으로 Opacity를 정확히 복원한다.
            //       Visibility=Hidden 방식은 일부 환경에서 Loaded 이벤트 자체가
            //       발화되지 않아 위젯이 영영 보이지 않는 버그를 일으키므로 사용 불가.
            //       Opacity 방식은 모든 이벤트가 정상 발생하면서 시각만 가린다.
            this.Opacity = 0;

            // ── 이벤트 등록 ─────────────────────────────────────────────
            this.MouseLeftButtonDown += WidgetBase_MouseLeftButtonDown;
            // 8방향 리사이즈 커서 변경
            this.MouseMove += WidgetBase_MouseMove;
            this.MouseLeave += WidgetBase_MouseLeave;
            this.MouseLeftButtonUp += (s, e) => AnimPressUp();

            // 메인 창의 자식 컨트롤 클릭 시 투명도 팝업 닫기
            // (PreviewMouseDown은 터널링이라 자식 컨트롤보다 먼저 받음)
            this.PreviewMouseDown += (s, e) => _controlPanel?.CloseOpacityPopup();

            this.Closed += WidgetBase_Closed;
            this.Loaded += WidgetBase_Loaded;

            // Ctrl+W로 위젯 닫기
            this.KeyDown += WidgetBase_KeyDown;

            // ── Aero Snap 최대화 2차 방어 ────────────────────────────────
            // WndProc에서 SC_MAXIMIZE를 막지 못한 경로(예: 다른 도구나 API로
            // WindowState가 Maximized로 강제 설정되는 케이스)를 대비한 안전망.
            // WindowState가 Maximized로 바뀌는 즉시 Normal로 되돌린다.
            this.StateChanged += (s, e) =>
            {
                if (this.WindowState == WindowState.Maximized)
                {
                    this.WindowState = WindowState.Normal;
                }
            };

            // 창이 이동/크기 변경되면 컨트롤 패널 위치 갱신 + 레이아웃 저장 예약
            this.LocationChanged += (s, e) =>
            {
                UpdateControlPanelPosition();
                ScheduleLayoutSave();
            };
            this.SizeChanged += (s, e) =>
            {
                UpdateControlPanelPosition();
                ScheduleLayoutSave();
            };

            // 0.5초 디바운스 타이머: 드래그 중 매 픽셀마다 파일 쓰지 않도록 방지
            _saveLayoutTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500),
            };
            _saveLayoutTimer.Tick += (s, e) =>
            {
                _saveLayoutTimer.Stop();
                SaveLayoutNow();
            };

            // SourceInitialized: HWND가 생성된 직후, 창이 표시되기 직전에 발생
            // → WS_EX_TOOLWINDOW 적용 (Alt+Tab, 작업표시줄 숨김)
            // → WndProc 후크 등록 (Aero Snap 최대화 차단)
            this.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int style = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TOOLWINDOW);

                // WndProc 후크: WM_SYSCOMMAND/SC_MAXIMIZE 가로채서 무시
                HwndSource source = HwndSource.FromHwnd(hwnd);
                source?.AddHook(WndProc);
            };
        }

        // ══════════════════════════════════════════════════════════════
        // Win32 메시지 후크 — Aero Snap 차단 + 리사이즈 완료 감지
        // ══════════════════════════════════════════════════════════════

        // WM_WINDOWPOSCHANGING : 창 위치/크기가 바뀌기 직전 — 여기서 막으면 애니메이션 미발생
        private const int WM_WINDOWPOSCHANGING = 0x0046;
        // WM_EXITSIZEMOVE      : 이동/리사이즈 드래그가 완전히 끝난 시점
        private const int WM_EXITSIZEMOVE      = 0x0232;
        // SWP_NOSIZE           : WINDOWPOS.flags 비트 — 크기 변경을 건너뜀
        private const uint SWP_NOSIZE          = 0x0001;

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd, hwndInsertAfter;
            public int    x, y, cx, cy;
            public uint   flags;
        }

        /// <summary>
        /// 위젯 창에 들어오는 Win32 메시지 후크.
        ///
        /// [SC_MAXIMIZE 차단]
        ///   화면 위쪽 드래그 → 최대화 시스템 커맨드를 무시.
        ///
        /// [WM_WINDOWPOSCHANGING 차단 — 스냅 애니메이션 원천 봉쇄]
        ///   DragMove 루프 안(_snapGuardW > 0)에서 크기 변경이 요청되면
        ///   WINDOWPOS 구조체에 SWP_NOSIZE 플래그를 추가해 크기 변경 자체를 막는다.
        ///   → 스냅 러버밴드 애니메이션이 아예 뜨지 않는다.
        ///   SC_SIZE(키보드 스냅)와 달리, 우리 리사이즈 그립은 WM_NCLBUTTONDOWN을
        ///   직접 사용하므로 이 경로로 오지 않아 영향 없음.
        ///
        /// [WM_EXITSIZEMOVE — 리사이즈 완료 후 아이콘 밀기]
        ///   이동 드래그(DragMove 중, _snapGuardW > 0)가 아닌 경우만 처리.
        ///   이동 드래그의 아이콘 밀기는 DragMove() 반환 직후 별도로 호출됨.
        /// </summary>
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND)
            {
                int cmd = wParam.ToInt32() & SC_MASK;
                if (cmd == SC_MAXIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
            }

            if (msg == WM_WINDOWPOSCHANGING && _snapGuardW > 0)
            {
                // DragMove 루프 중 크기가 바뀌려 하면 스냅 → 크기 변경 차단
                var wp = System.Runtime.InteropServices.Marshal
                             .PtrToStructure<WINDOWPOS>(lParam);
                if ((wp.flags & SWP_NOSIZE) == 0)
                {
                    wp.cx    = (int)_snapGuardW;
                    wp.cy    = (int)_snapGuardH;
                    wp.flags |= SWP_NOSIZE;
                    System.Runtime.InteropServices.Marshal
                        .StructureToPtr(wp, lParam, false);
                }
            }

            if (msg == WM_EXITSIZEMOVE && _snapGuardW == 0)
            {
                // 리사이즈 드래그 완료 (이동 드래그는 _snapGuardW > 0 이므로 제외).
                // WPF 레이아웃 패스가 끝난 뒤 호출해야 ActualWidth/Height가 최신값이다.
                Dispatcher.BeginInvoke(new Action(PushIconsAfterMove),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }

            return IntPtr.Zero;
        }

        // ══════════════════════════════════════════════════════════════
        // 크기 조절 — 핵심 로직
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 주어진 마우스 위치(창 기준 좌표)가 어느 크기 조절 영역인지 판정하여
        /// 해당 Win32 HT 코드를 반환한다. 크기 조절 영역이 아니면 0을 반환한다.
        ///
        /// 판정 기준 (RESIZE_BORDER = 8px):
        ///   모서리(대각선) 조건을 테두리(단방향) 조건보다 먼저 확인해야
        ///   정확한 방향이 반환된다.
        /// </summary>
        private int GetResizeEdge(Point pos)
        {
            bool left = pos.X < RESIZE_BORDER;
            bool right = pos.X > ActualWidth - RESIZE_BORDER;
            bool top = pos.Y < RESIZE_BORDER;
            bool bottom = pos.Y > ActualHeight - RESIZE_BORDER;

            // 모서리 먼저 확인 (4방향 테두리보다 우선순위 높음)
            if (top && left) return HTTOPLEFT;
            if (top && right) return HTTOPRIGHT;
            if (bottom && left) return HTBOTTOMLEFT;
            if (bottom && right) return HTBOTTOMRIGHT;

            // 단일 방향 테두리
            if (left) return HTLEFT;
            if (right) return HTRIGHT;
            if (top) return HTTOP;
            if (bottom) return HTBOTTOM;

            return 0; // 크기 조절 영역 아님
        }

        // ══════════════════════════════════════════════════════════════
        // 이벤트 핸들러
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 마우스 왼쪽 버튼을 누를 때 호출된다.
        ///
        /// 테두리 8px 이내 클릭:
        ///   Win32 SendMessage(WM_NCLBUTTONDOWN, HT값)으로
        ///   Windows 네이티브 리사이즈 드래그를 시작한다.
        ///   → DPI 처리, 스냅, MinWidth/MinHeight 등이 모두 자동 처리됨.
        ///
        /// 일반 영역 클릭:
        ///   DragMove()로 창 이동 드래그를 시작한다.
        /// </summary>
        private void WidgetBase_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            AnimPressDown();

            int edge = GetResizeEdge(e.GetPosition(this));

            if (edge != 0)
            {
                // 크기 조절 영역: Windows에 리사이즈 처리를 위임
                var hwnd = new WindowInteropHelper(this).Handle;
                SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)edge, IntPtr.Zero);
            }
            else
            {
                // 일반 영역: 드래그 이동
                // DragMove()는 마우스를 뗄 때까지 블로킹 → 반환 시점이 곧 드롭 완료.
                // Aero Snap은 DragMove 루프 안에서 OS가 처리하므로 반환 후 크기를 확인한다.
                _snapGuardW = ActualWidth  > 0 ? ActualWidth  : Width;
                _snapGuardH = ActualHeight > 0 ? ActualHeight : Height;

                // 드래그 중 실시간 아이콘 밀기:
                // LocationChanged는 DragMove 내부 메시지 루프에서도 발생한다.
                // 80ms 간격으로 throttle해서 Win32 호출 빈도를 제한한다.
                long lastPushMs = 0;
                EventHandler liveHandler = null;
                if (EffectSettings.Instance.DesktopIconPush)
                {
                    liveHandler = (s, _) =>
                    {
                        long now = Environment.TickCount64;
                        if (now - lastPushMs < 80) return;
                        lastPushMs = now;
                        PushIconsAfterMove();
                    };
                    this.LocationChanged += liveHandler;
                }

                try { this.DragMove(); } catch { }

                if (liveHandler != null)
                    this.LocationChanged -= liveHandler;

                RestoreFromSnap();
                PushIconsAfterMove();  // 드롭 완료 후 최종 1회
            }
        }

        /// <summary>
        /// DragMove() 반환 후 크기가 변했으면 Aero Snap이 발생한 것이므로 원래 크기로 복원한다.
        /// 위치(Left/Top)는 드래그한 곳으로 유지한다.
        /// </summary>
        private void RestoreFromSnap()
        {
            if (_snapGuardW <= 0 || _snapGuardH <= 0) return;
            if (Math.Abs(this.Width  - _snapGuardW) > 20 ||
                Math.Abs(this.Height - _snapGuardH) > 20)
            {
                this.Width  = _snapGuardW;
                this.Height = _snapGuardH;
            }
            _snapGuardW = 0;
            _snapGuardH = 0;
        }

        /// <summary>
        /// 이동 또는 리사이즈 완료 후 위젯 테두리와 겹치는 바탕화면 아이콘을 밀어낸다.
        ///
        /// 좌표계 변환:
        ///   Window.Left/Top/Width/Height  → WPF 논리 픽셀(DIP, 96 DPI 기준)
        ///   LVM_GETITEMPOSITION 아이콘 좌표 → 물리 픽셀(OS 실제 해상도 기준)
        ///   두 값이 그대로 비교되면 125%·150% DPI 환경에서 테두리가 틀어짐.
        ///   PresentationSource.TransformToDevice 행렬로 DIP → 물리 픽셀 변환 후 전달.
        /// </summary>
        private void PushIconsAfterMove()
        {
            if (!EffectSettings.Instance.DesktopIconPush) return;

            // DIP → 물리 픽셀 배율 (96 DPI = 1.0, 125% = 1.25, 150% = 1.5 …)
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            double w = (ActualWidth  > 0 ? ActualWidth  : Width);
            double h = (ActualHeight > 0 ? ActualHeight : Height);

            var rect = new System.Windows.Rect(
                this.Left * sx,
                this.Top  * sy,
                w * sx,
                h * sy);

            DesktopIconPusher.PushIconsForWidget(rect);
        }

        /// <summary>
        /// 마우스가 위젯 위에서 움직일 때마다 호출된다.
        /// GetResizeEdge()로 현재 위치를 판정하고 방향에 맞는 커서 모양으로 변경한다.
        ///
        /// 커서 모양 매핑:
        ///   HTTOPLEFT  / HTBOTTOMRIGHT → SizeNWSE (↖↘, 대각선)
        ///   HTTOPRIGHT / HTBOTTOMLEFT  → SizeNESW (↗↙, 대각선)
        ///   HTLEFT     / HTRIGHT       → SizeWE   (↔, 좌우)
        ///   HTTOP      / HTBOTTOM      → SizeNS   (↕, 상하)
        ///   그 외                      → Arrow    (일반 화살표)
        /// </summary>
        private void WidgetBase_MouseMove(object sender, MouseEventArgs e)
        {
            int edge = GetResizeEdge(e.GetPosition(this));

            this.Cursor = edge switch
            {
                HTTOPLEFT or HTBOTTOMRIGHT => Cursors.SizeNWSE,
                HTTOPRIGHT or HTBOTTOMLEFT => Cursors.SizeNESW,
                HTLEFT or HTRIGHT => Cursors.SizeWE,
                HTTOP or HTBOTTOM => Cursors.SizeNS,
                _ => Cursors.Arrow
            };
        }

        /// <summary>
        /// 마우스 포인터가 위젯 창 영역 밖으로 나갈 때 호출된다.
        /// 커서를 기본 화살표로 복원하여 다른 창 위에서 리사이즈 커서가 남지 않게 한다.
        /// </summary>
        private void WidgetBase_MouseLeave(object sender, MouseEventArgs e)
        {
            this.Cursor = Cursors.Arrow;
        }

        /// <summary>
        /// Ctrl+W 또는 ESC 단축키로 위젯 닫기.
        /// TextBox 등 텍스트 입력 컨트롤에 포커스가 있을 땐 무시
        /// (메모/투두/스티커 위젯에서 텍스트 편집 중에 닫히지 않도록).
        ///
        /// ESC 동작:
        ///   - 위젯 위에 포커스가 있을 때 ESC 한 번으로 닫기
        ///   - 입력 컨트롤에 포커스가 있으면 우선 그 포커스를 해제하는 효과를
        ///     기대할 수 있으나, 본 위젯들의 입력 컨트롤은 ESC를 별도 처리하지
        ///     않으므로 입력 중에는 그냥 무시하는 정책을 유지한다.
        ///     (텍스트 편집 도중 ESC로 위젯 자체가 닫히면 사용자 의도와 다름)
        /// </summary>
        private void WidgetBase_KeyDown(object sender, KeyEventArgs e)
        {
            // 입력 컨트롤에 포커스가 있으면 단축키 모두 무시 (Ctrl+W, ESC 공통)
            var focused = Keyboard.FocusedElement;
            if (focused is TextBox || focused is RichTextBox || focused is PasswordBox)
                return;

            // Ctrl+W
            if (e.Key == Key.W &&
                (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                this.Close();
                e.Handled = true;
                return;
            }

            // ESC (수정자 키 없이 단독으로 눌렸을 때만)
            if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                this.Close();
                e.Handled = true;
                return;
            }
        }

        /// <summary>
        /// 창이 화면에 완전히 로드된 직후 호출된다.
        /// WidgetControlPanel(우상단 버튼)과 WidgetResizeGrip(우하단 그립)을 생성한다.
        /// </summary>
        private void WidgetBase_Loaded(object sender, RoutedEventArgs e)
        {
            if (_controlPanel != null) return;

            _controlPanel = new WidgetControlPanel(this);
            _controlPanel.Show();

            _resizeGrip = new WidgetResizeGrip(this);
            _resizeGrip.Show();

            UpdateControlPanelPosition();

            // 초기 상태를 컨트롤 패널/창에 반영
            ApplyEffectiveOpacity();
            ApplyEffectiveTopmost();
            ApplyEffectiveClickThrough();
            ApplyWallpaperTint();
            InitMicroInteractions();
            // InitMicroInteractions 이후 _contentBorder가 확정되므로 여기서 테마 적용
            var app = System.Windows.Application.Current as App;
            if (app != null) ApplyTheme(app.CurrentTheme);
        }

        /// <summary>
        /// 위젯 창이 닫힐 때 호출된다.
        /// 위치·크기를 저장하고, 컨트롤 패널/그립을 닫고,
        /// MainWindow의 widgets 리스트에서 자신을 제거한다.
        /// </summary>
        private void WidgetBase_Closed(object sender, System.EventArgs e)
        {
            // 닫히기 직전 마지막 위치/크기를 즉시 저장 (디바운스 대기 중이던 것도 강제 반영)
            _saveLayoutTimer?.Stop();
            SaveLayoutNow();

            _controlPanel?.Close();
            _controlPanel = null;

            _resizeGrip?.Close();
            _resizeGrip = null;

            var mainWindow = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            if (mainWindow != null)
            {
                mainWindow.widgets.Remove(this);

                // 사용자가 직접 위젯을 닫은 경우 활성 목록을 갱신해서
                // 다음 실행 때 이 위젯이 다시 뜨지 않게 한다.
                // 단, 앱 전체 종료 중이면 ShutdownApp이 미리 활성 목록을 저장해뒀으므로
                // 더 이상 건드리지 않는다.
                var app = Application.Current as App;
                if (app == null || !app.IsShuttingDown)
                {
                    mainWindow.SaveActiveWidgets();
                }
            }
        }

        // ══════════════════════════════════════════════════════════════
        // 컨트롤 패널 + 리사이즈 그립 위치 관리
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 컨트롤 패널(우상단)과 리사이즈 그립(우하단)의 위치를
        /// 메인 창 위치/크기에 맞게 갱신한다.
        /// 창이 이동하거나 크기가 바뀔 때마다 호출된다.
        /// </summary>
        private void UpdateControlPanelPosition()
        {
            if (_controlPanel != null)
            {
                _controlPanel.Left = this.Left + this.Width - _controlPanel.Width;
                _controlPanel.Top = this.Top;
                _controlPanel.UpdateOpacityPopupPosition();
            }

            if (_resizeGrip != null)
            {
                _resizeGrip.Left = this.Left + this.Width - _resizeGrip.Width;
                _resizeGrip.Top = this.Top + this.Height - _resizeGrip.Height;
            }
        }

        // 컨트롤 패널이 크기를 바꿨을 때 위치 재계산 요청 (내부 호환용)
        internal void RefreshControlPanelPosition()
        {
            UpdateControlPanelPosition();
        }

        // 컨트롤 패널이 슬라이더 팝업 생성 시 현재 개별 투명도 값을 가져감
        internal double GetIndividualOpacity()
        {
            return _individualOpacity;
        }

        // ══════════════════════════════════════════════════════════════
        // 위치·크기 저장
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 저장 예약 (디바운스): 0.5초 동안 추가 변경이 없으면 실제로 저장한다.
        /// 드래그 중 매 픽셀마다 파일을 쓰지 않도록 보호한다.
        /// </summary>
        private void ScheduleLayoutSave()
        {
            if (_saveLayoutTimer == null) return;
            _saveLayoutTimer.Stop();
            _saveLayoutTimer.Start();
        }

        /// <summary>현재 위치·크기를 WidgetStorage를 통해 즉시 저장한다.</summary>
        private void SaveLayoutNow()
        {
            if (double.IsNaN(this.Left) || double.IsNaN(this.Top)) return;
            if (this.Width <= 0 || this.Height <= 0) return;

            string typeName = this.GetType().Name; // "ClockWidget", "BluetoothWidget" 등
            WidgetStorage.SaveLayout(typeName, this.Left, this.Top, this.Width, this.Height);
        }

        /// <summary>
        /// 저장된 레이아웃을 현재 위젯에 적용한다.
        /// MainWindow가 위젯을 Show() 하기 전에 이 메서드를 호출해야
        /// 창이 깜빡이지 않고 올바른 위치에서 바로 나타난다.
        /// </summary>
        public void ApplyStoredLayout()
        {
            string typeName = this.GetType().Name;
            var info = WidgetStorage.GetLayout(typeName);
            if (info == null) return;

            // 멀티모니터 구성이 바뀌어 화면 밖으로 나간 경우 위치 무시
            double screenW = SystemParameters.PrimaryScreenWidth;
            double screenH = SystemParameters.PrimaryScreenHeight;
            if (info.Left >= 0 && info.Left < screenW - 50 &&
                info.Top >= 0 && info.Top < screenH - 50)
            {
                this.Left = info.Left;
                this.Top = info.Top;
            }
            if (info.Width >= this.MinWidth && info.Height >= this.MinHeight)
            {
                this.Width = info.Width;
                this.Height = info.Height;
            }
        }

        // ══════════════════════════════════════════════════════════════
        // 컨트롤 패널이 호출하는 개별 위젯 API
        // ══════════════════════════════════════════════════════════════

        internal void SetIndividualTopmost(bool value)
        {
            _individualTopmost = value;
            ApplyEffectiveTopmost();
        }

        internal void SetIndividualClickThrough(bool value)
        {
            _individualClickThrough = value;
            ApplyEffectiveClickThrough();
        }

        internal void SetIndividualOpacity(double value)
        {
            _individualOpacity = value;
            ApplyEffectiveOpacity();
        }

        // ══════════════════════════════════════════════════════════════
        // 설정창에서 호출하는 전체 위젯 API
        // ══════════════════════════════════════════════════════════════

        /// <summary>전체 투명도 설정 (설정창 슬라이더가 호출). 실제 적용은 전체×개별의 곱.</summary>
        public void SetOpacity(double opacity)
        {
            _globalOpacity = opacity;
            ApplyEffectiveOpacity();
        }

        /// <summary>전체 상단 고정 설정 (설정창 체크박스가 호출).</summary>
        public void SetTopmost(bool isTopmost)
        {
            _globalTopmost = isTopmost;
            ApplyEffectiveTopmost();
        }

        /// <summary>전체 클릭 통과 설정 (설정창 체크박스가 호출).</summary>
        public void SetClickThrough(bool enable)
        {
            _globalClickThrough = enable;
            ApplyEffectiveClickThrough();
        }

        // ══════════════════════════════════════════════════════════════
        // 실제 적용 로직
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 투명도 = 전체 × 개별. 컨트롤 패널/그립에도 같은 값 적용.
        /// </summary>
        private void ApplyEffectiveOpacity()
        {
            double effective = _globalOpacity * _individualOpacity;
            this.Opacity = effective;
            if (_controlPanel != null) _controlPanel.Opacity = effective;
            if (_resizeGrip != null) _resizeGrip.Opacity = effective;
        }

        /// <summary>
        /// 상단 고정. 컨트롤 패널/그립도 같이 따라간다.
        /// 글로벌 OR 개별 중 하나라도 true면 상단 고정.
        /// </summary>
        private void ApplyEffectiveTopmost()
        {
            bool effective = _globalTopmost || _individualTopmost;
            this.Topmost = effective;
            if (_controlPanel != null) _controlPanel.Topmost = effective;
            if (_resizeGrip != null) _resizeGrip.Topmost = effective;
        }

        /// <summary>
        /// 클릭 통과: 메인 창에 OS 레벨 적용. 컨트롤 패널은 항상 클릭 가능.
        /// 클릭 통과 ON 시 리사이즈 그립은 숨긴다 (의도 자체가 안 맞음).
        /// </summary>
        private void ApplyEffectiveClickThrough()
        {
            bool effective = _globalClickThrough || _individualClickThrough;
            ApplyOsClickThrough(this, effective);

            if (_resizeGrip != null)
            {
                _resizeGrip.Visibility = effective ? Visibility.Hidden : Visibility.Visible;
            }
        }

        /// <summary>
        /// OS 레벨 클릭 통과 적용/해제 (WS_EX_TRANSPARENT).
        /// HWND가 없으면 SourceInitialized 이후로 지연 적용한다.
        /// </summary>
        private void ApplyOsClickThrough(Window window, bool enable)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                window.SourceInitialized += (s, e) => ApplyOsClickThrough(window, enable);
                return;
            }

            int currentStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

            if (enable)
            {
                SetWindowLong(hwnd, GWL_EXSTYLE,
                    currentStyle | WS_EX_TRANSPARENT | WS_EX_LAYERED);
            }
            else
            {
                // TRANSPARENT만 끈다. LAYERED는 WPF 합성 렌더링에 필요하므로 유지.
                SetWindowLong(hwnd, GWL_EXSTYLE,
                    currentStyle & ~WS_EX_TRANSPARENT);
            }
        }

        // ══════════════════════════════════════════════════════════════
        // 마이크로 인터랙션 — 초기화
        // ══════════════════════════════════════════════════════════════

        private void InitMicroInteractions()
        {
            if (!EffectSettings.Instance.PressEffect) return;

            if (!(this.Content is Border rootBorder)) return;
            _contentBorder = rootBorder;

            // rootBorder를 새 부모에 추가하기 전에 반드시 기존 부모(Window.Content)에서 분리해야 한다.
            this.Content = null;

            var innerWrapper = new Grid();
            innerWrapper.RenderTransformOrigin = new Point(0.5, 0.5);
            _animScale = new ScaleTransform(1.0, 1.0);
            innerWrapper.RenderTransform = _animScale;
            innerWrapper.Children.Add(rootBorder);

            var outerGrid = new Grid();
            outerGrid.Children.Add(innerWrapper);
            this.Content = outerGrid;
        }

        // ══════════════════════════════════════════════════════════════
        // 마이크로 인터랙션 — Press (클릭 탄성)
        // ══════════════════════════════════════════════════════════════

        private void AnimPressDown()
        {
            if (_animScale == null || !EffectSettings.Instance.PressEffect) return;

            // 즉각 수축 (80ms) → 물리적으로 꾹 눌리는 느낌
            var dur = new Duration(TimeSpan.FromMilliseconds(80));
            _animScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(_animScale.ScaleX, 0.97, dur));
            _animScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(_animScale.ScaleY, 0.97, dur));
        }

        private void AnimPressUp()
        {
            if (_animScale == null || !EffectSettings.Instance.PressEffect) return;

            // BackEase: 목표치를 살짝 초과했다가 돌아오는 고무 탄성 복귀
            double target = 1.0;
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
            var dur  = new Duration(TimeSpan.FromMilliseconds(380));

            _animScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(_animScale.ScaleX, target, dur) { EasingFunction = ease });
            _animScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(_animScale.ScaleY, target, dur) { EasingFunction = ease });
        }

    }
}
