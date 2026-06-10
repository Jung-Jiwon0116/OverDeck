// =====================================================================
// TriggerPreviewWindow.cs — 트리거 영역 미리보기 창
// =====================================================================
// 반응 영역 설정 화면이 열렸을 때 화면에 띄우는 반투명 흰 사각형.
// 사용자가 현재 설정된 트리거 영역의 위치/크기를 시각적으로 확인하고
// 드래그로 영역을 옮기거나 크기를 조절할 수 있도록 한다.
//
// 특징:
//   - WindowStyle.None + AllowsTransparency=true + ShowInTaskbar=false
//   - WS_EX_TOOLWINDOW로 Alt+Tab/작업표시줄 숨김
//   - SetWindowPos(HWND_TOPMOST)로 작업표시줄/다른 창보다 항상 위
//   - Direction에 따라 이동 축이 제한됨 (Top/Bottom→가로만, Left/Right→세로만)
//   - 가장자리에 항상 붙어 있어야 함 (해당 방향의 가장자리 좌표 고정)
//
// 리사이즈 동작:
//   - 화면 가장자리에 붙은 변은 리사이즈 불가
//   - 반대편 변(자유로운 변)을 잡고 드래그하면 폭/높이 변경
//     예) Right 방향 → 왼쪽 변을 드래그 → 폭 변경
//   - 길이 방향(가장자리와 평행한 축)은 화면 전체이므로 리사이즈 대상 아님
//
// 좌표 계산 기준:
//   "마우스 포인터가 있는 모니터"의 작업영역(WorkArea가 아닌 Bounds — 트리거는
//   작업표시줄 위로도 동작해야 한다고 가정. 다만 사용자 시각적 편의를 위해
//   WorkArea를 쓰는 것도 옳음. 여기서는 Bounds(전체 화면)를 사용한다.)
// =====================================================================

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Widget_base1
{
    public class TriggerPreviewWindow : Window
    {
        private TriggerSettings _settings;
        private System.Drawing.Rectangle _screenBounds;  // 물리 픽셀

        // DPI 배율 (예: 125% → 1.25). 생성 시 계산, 해상도 변경 시 갱신.
        private double _dpiScale = 1.0;

        private double _maxDepth;

        private enum DragMode { None, Move, Resize }
        private DragMode _dragMode = DragMode.None;
        private Point _dragStartCursorScreen;
        private double _dragStartOffset;
        private double _dragStartSize;

        private const double RESIZE_HANDLE_PX = 8;
        private const double MIN_SIZE = 2;

        public event Action SizeChangedByUser;

        // Win32 — Alt+Tab/작업표시줄에서 숨김 + 항상 최상단
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x08;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
                                                int X, int Y, int cx, int cy, uint uFlags);

        /// <summary>
        /// 트리거 영역 미리보기 창을 생성한다.
        /// </summary>
        /// <param name="settings">사용자가 편집 중인 설정 객체(공유 참조)</param>
        /// <param name="screenBounds">미리보기가 놓이는 모니터 영역</param>
        /// <param name="maxDepth">
        ///   깊이 방향(가장자리에서 안쪽으로 들어오는 두께) 최대값.
        ///   사용자가 변을 드래그해 리사이즈할 때 이 값을 초과하지 못한다.
        ///   0 이하로 주면 제한 없음(이전 동작).
        /// </param>
        public TriggerPreviewWindow(TriggerSettings settings,
                                    System.Drawing.Rectangle screenBounds,
                                    double maxDepth = 0)
        {
            _settings = settings;
            _screenBounds = screenBounds;
            _maxDepth = maxDepth;

            // DPI 배율: screenBounds 중심점 기준
            int cx = screenBounds.Left + screenBounds.Width / 2;
            int cy = screenBounds.Top + screenBounds.Height / 2;
            _dpiScale = App.GetDpiScaleForPoint(cx, cy);

            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            // 살짝 더 진한 흰색 (이전 알파 120 → 160) — 잘 보이도록
            this.Background = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
            this.ShowInTaskbar = false;
            this.Topmost = true;
            this.ResizeMode = ResizeMode.NoResize;

            // 마우스 캡처/드래그 처리를 위해 Focusable=true 가 필요.
            // (Focusable=false 였을 때 CaptureMouse가 묵묵히 실패해 드래그가 안 됐다.)
            this.Focusable = true;

            // 부모 다이얼로그가 모달로 떠 있어도 이 창은 부모 위에서 동작해야 하므로
            // ShowActivated=false로 두어 "열리면서 부모를 비활성화시키지 않는다".
            // 단, 사용자가 직접 클릭하면 활성화될 수 있어야 마우스 캡처가 잘 동작한다.
            this.ShowActivated = false;

            // 더 굵고 진한 테두리 — 작업표시줄/다른 창 위에서도 확실히 보이게
            this.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x6B, 0x9D, 0xFF));  // 파란 강조
            this.BorderThickness = new Thickness(2);

            // 마우스 이벤트
            this.MouseLeftButtonDown += OnMouseDown;
            this.MouseMove += OnMouseMove;
            this.MouseLeftButtonUp += OnMouseUp;
            // 캡처 손실 시 드래그 강제 종료 (Alt+Tab 등)
            this.LostMouseCapture += (s, e) => _dragMode = DragMode.None;

            this.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int style = GetWindowLong(hwnd, GWL_EXSTYLE);
                // WS_EX_TOOLWINDOW: Alt+Tab/작업표시줄에서 제외
                // WS_EX_TOPMOST   : 최상단 유지
                //
                // NOTE: 이전에는 WS_EX_NOACTIVATE도 함께 부여했지만, 이 플래그는
                //       창을 클릭해도 활성화시키지 않게 만들어 WPF의 마우스 캡처가
                //       제대로 동작하지 않는 부작용이 있었다.
                //       그 결과 사용자가 사각형을 드래그해도 이동/리사이즈가 안 됐다.
                //       이제는 NOACTIVATE를 빼서 클릭 시 정상적으로 캡처되도록 한다.
                SetWindowLong(hwnd, GWL_EXSTYLE,
                              style | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);

                // 작업표시줄보다도 확실히 위로 올림
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                             SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            };

            // 창이 활성화될 때마다 다시 한 번 최상단으로 올림
            // (다이얼로그 클릭 등으로 Z-order가 바뀌어도 위로 복귀)
            this.Activated += (s, e) => BringToTop();
            this.Deactivated += (s, e) => BringToTop();

            ApplyFromSettings();
        }

        private void BringToTop()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                         SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        /// <summary>
        /// 깊이 방향 최대값을 갱신한다. 방향이 바뀌면 호출해야 한다.
        /// 0 이하 값은 "제한 없음"으로 간주.
        /// </summary>
        public void UpdateMaxDepth(double newMaxDepth)
        {
            _maxDepth = newMaxDepth;
        }

        /// <summary>
        /// _settings(물리 픽셀)를 WPF 창(논리 픽셀)에 반영한다.
        /// _settings.Width/Height/OffsetPrimary는 물리 픽셀이므로
        /// DPI 배율로 나눠 논리 픽셀로 변환한 뒤 this.Left/Top/Width/Height에 대입.
        /// </summary>
        public void ApplyFromSettings()
        {
            double s = _dpiScale;  // 예: 1.25 (125%)

            // 설정값(물리px) → WPF 창 크기(논리px)
            double logW = Math.Max(MIN_SIZE, _settings.Width / s);
            double logH = Math.Max(MIN_SIZE, _settings.Height / s);
            this.Width = logW;
            this.Height = logH;

            // 화면 경계(물리px) → 논리px
            double bLeft = _screenBounds.Left / s;
            double bTop = _screenBounds.Top / s;
            double bRight = _screenBounds.Right / s;
            double bBottom = _screenBounds.Bottom / s;

            switch (_settings.Direction)
            {
                case TriggerDirection.Left:
                    this.Left = bLeft;
                    this.Top = ClampOffset(_settings.OffsetPrimary / s,
                                            bTop, bBottom - logH);
                    break;

                case TriggerDirection.Right:
                    this.Left = bRight - logW;
                    this.Top = ClampOffset(_settings.OffsetPrimary / s,
                                            bTop, bBottom - logH);
                    break;
            }

            UpdateOffsetFromCurrentPosition();
        }

        private static double ClampOffset(double value, double min, double max)
        {
            if (max < min) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        // 현재 WPF 창 위치(논리px) → 물리px로 역변환하여 OffsetPrimary 갱신
        private void UpdateOffsetFromCurrentPosition()
        {
            // Left/Right: offset은 세로(Top) 기준
            _settings.OffsetPrimary = this.Top * _dpiScale;
        }

        // ── 리사이즈 가능한 변 판정 ─────────────────────────────────────
        //
        // 각 방향에서 "화면 가장자리 반대편 변"이 리사이즈 핸들이 된다.
        //   Top    → 아래쪽 변   (창의 Bottom 근처)
        //   Bottom → 위쪽 변     (창의 Top 근처)
        //   Left   → 오른쪽 변   (창의 Right 근처)
        //   Right  → 왼쪽 변     (창의 Left 근처)
        //
        // pos는 창 좌표(Window-relative).

        private bool IsOnResizeEdge(Point pos)
        {
            switch (_settings.Direction)
            {
                case TriggerDirection.Left:
                    return pos.X >= this.Width - RESIZE_HANDLE_PX;
                case TriggerDirection.Right:
                    return pos.X <= RESIZE_HANDLE_PX;
            }
            return false;
        }

        private Cursor GetCursorForPosition(Point pos)
        {
            if (IsOnResizeEdge(pos))
                return Cursors.SizeWE; // Left/Right → 가로 리사이즈
            return Cursors.SizeAll;
        }

        // ── 마우스 처리 ─────────────────────────────────────────────────

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            Point local = e.GetPosition(this);
            _dragStartCursorScreen = GetCursorScreenPosition();  // 논리px

            if (IsOnResizeEdge(local))
            {
                _dragMode = DragMode.Resize;
                // _settings.Width/Height는 물리px — DoResize で /s して使う
                _dragStartSize = _settings.Width;
            }
            else
            {
                _dragMode = DragMode.Move;
                _dragStartOffset = _settings.OffsetPrimary;  // 물리px
            }
            this.CaptureMouse();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            Point local = e.GetPosition(this);

            // 드래그 중이 아니면 커서만 갱신
            if (_dragMode == DragMode.None)
            {
                this.Cursor = GetCursorForPosition(local);
                return;
            }

            Point now = GetCursorScreenPosition();

            if (_dragMode == DragMode.Move)
            {
                DoMove(now);
            }
            else if (_dragMode == DragMode.Resize)
            {
                DoResize(now);
            }
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragMode == DragMode.None) return;
            bool wasResize = (_dragMode == DragMode.Resize);
            _dragMode = DragMode.None;
            this.ReleaseMouseCapture();
            UpdateOffsetFromCurrentPosition();

            // 리사이즈 결과를 다이얼로그에 알림 → 텍스트박스 동기화
            if (wasResize)
                SizeChangedByUser?.Invoke();
        }

        // ── 이동 처리 ───────────────────────────────────────────────────

        private void DoMove(Point now)
        {
            double s = _dpiScale;
            // GetCursorScreenPosition()은 물리px → 논리px로 변환 후 사용
            double bLeft = _screenBounds.Left / s;
            double bTop = _screenBounds.Top / s;
            double bRight = _screenBounds.Right / s;
            double bBottom = _screenBounds.Bottom / s;

            // Left/Right: 세로 이동만 허용
            double delta = now.Y - _dragStartCursorScreen.Y;
            double newTop = ClampOffset(_dragStartOffset / s + delta,
                                        bTop, bBottom - this.Height);
            this.Top = newTop;
            _settings.OffsetPrimary = newTop * s;
        }

        // ── 리사이즈 처리 ──────────────────────────────────────────────

        private void DoResize(Point now)
        {
            double s = _dpiScale;
            double bRight = _screenBounds.Right / s;
            double bBottom = _screenBounds.Bottom / s;

            // maxDepth(물리px) → 논리px 상한 (Left/Right는 폭 조절)
            double depthCapW = _maxDepth > 0
                ? Math.Min(_screenBounds.Width / s, _maxDepth / s)
                : _screenBounds.Width / s;

            switch (_settings.Direction)
            {
                case TriggerDirection.Left:
                    {
                        double delta = now.X - _dragStartCursorScreen.X;
                        double newW = ClampSize(_dragStartSize / s + delta, MIN_SIZE, depthCapW);
                        this.Width = newW;
                        _settings.Width = newW * s;
                        break;
                    }
                case TriggerDirection.Right:
                    {
                        double delta = -(now.X - _dragStartCursorScreen.X);
                        double newW = ClampSize(_dragStartSize / s + delta, MIN_SIZE, depthCapW);
                        this.Width = newW;
                        _settings.Width = newW * s;
                        this.Left = bRight - newW;
                        break;
                    }
            }
        }

        private static double ClampSize(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        // ── 화면 좌표 ──────────────────────────────────────────────────

        // WPF의 Mouse.GetPosition은 창 상대 좌표라 화면 절대 좌표는 Win32로 가져온다.
        // GetCursorPos는 물리픽셀 → DPI 배율로 나눠 WPF 논리픽셀로 변환 후 반환.
        // (드래그 델타 계산에서 WPF 창 좌표와 단위를 맞추기 위함)
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        private Point GetCursorScreenPosition()
        {
            GetCursorPos(out POINT p);
            // 물리px → 논리px
            return new Point(p.X / _dpiScale, p.Y / _dpiScale);
        }
    }
}