using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Widget_base1
{
    // WidgetBase에 딸린 컨트롤 패널 창.
    //
    // [동작 방식 — 클릭 토글]
    //  - 우상단에 "···" 힌트 점 3개 + ✕ 버튼이 항상 표시된다.
    //  - 힌트존을 클릭하면 💧👆📌 패널이 슬라이드 인.
    //  - 다시 클릭하면 슬라이드 아웃. 마우스가 벗어나도 닫히지 않는다.
    //
    // [버튼 상태별 색상]
    //  Normal  : 배경 투명,  아이콘 흰색
    //  Hover   : 배경 연회색, 아이콘 흰색
    //  Pressed : 배경 흰색,  아이콘 어두운색 (색반전)
    //  Checked : 배경 흰색,  아이콘 어두운색 (색반전 유지)
    //
    // [hit-test 주의]
    //  투명 WPF 창에서 Background=Transparent이면 빈 픽셀은 마우스 이벤트를 통과시킨다.
    //  hit-test가 필요한 영역은 Color.FromArgb(1,0,0,0) 을 Background로 사용한다.
    public class WidgetControlPanel : Window
    {
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_TRANSPARENT = 0x20;

        private IntPtr _hwnd = IntPtr.Zero;

        private const double HintZoneWidth = 24;
        private const double CloseAreaWidth = 30;
        private const double RightPad = 4;
        private const double AlwaysWidth = HintZoneWidth + CloseAreaWidth + RightPad;
        private const double SlideWidth = 90;

        public const double PanelWidth = AlwaysWidth + SlideWidth;
        public const double PanelHeight = 32;

        private readonly WidgetBase _owner;
        private ToggleButton _btnOpacity;

        // 슬라이더 팝업(필요할 때만 생성)
        private OpacityPopup _opacityPopup;

        private Border _slidePanel;
        private bool _isPanelVisible = false;
        private Ellipse[] _hintDots;

        private static readonly SolidColorBrush _bgNormal = new SolidColorBrush(Colors.Transparent);
        private static readonly SolidColorBrush _bgHover = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush _bgPressed = new SolidColorBrush(Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush _fgNormal = Brushes.White;
        private static readonly SolidColorBrush _fgPressed = new SolidColorBrush(Color.FromArgb(0xFF, 0x1E, 0x1E, 0x1E));

        public WidgetControlPanel(WidgetBase owner)
        {
            _owner = owner;

            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = Brushes.Transparent;
            this.ResizeMode = ResizeMode.NoResize;
            this.ShowInTaskbar = false;
            this.Topmost = true;
            this.Owner = owner;
            this.Width = PanelWidth;
            this.Height = PanelHeight;
            this.ShowActivated = false;
            this.Focusable = false;

            BuildContent();

            this.SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                if (_hwnd == IntPtr.Zero) return;
                int style = GetWindowLong(_hwnd, GWL_EXSTYLE);
                SetWindowLong(_hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
                // WM_NCHITTEST 후킹: 메뉴 닫힘 시 슬라이드 영역만 클릭 통과
                HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            };

            // Ctrl+W 단축키 (패널에 포커스가 있을 때 대비)
            this.KeyDown += (s, e) =>
            {
                if (e.Key == Key.W &&
                    (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _owner.Close();
                    e.Handled = true;
                }
            };

            // 컨트롤 패널이 닫힐 때 팝업도 닫기
            this.Closed += (s, e) => CloseOpacityPopup();

            this.MouseLeave += (s, e) => TryHideOnMouseLeave();
        }

        // 메인 위젯이나 외부에서 팝업을 강제로 닫고 싶을 때
        public void CloseOpacityPopup()
        {
            if (_btnOpacity != null && _btnOpacity.IsChecked == true)
                _btnOpacity.IsChecked = false;
        }

        // 메인 위젯이 위치 바뀌면 호출 → 팝업도 같이 이동
        public void UpdateOpacityPopupPosition()
        {
            if (_opacityPopup == null) return;
            PositionPopup();
        }

        // ──────────── UI 빌드 ────────────

        private void BuildContent()
        {
            var root = new Grid
            {
                Background = Brushes.Transparent
            };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SlideWidth) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HintZoneWidth) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CloseAreaWidth + RightPad) });

            _btnOpacity = CreateToggleButton("💧", "이 위젯만 투명도 조절");
            _btnOpacity.Checked += (s, _) => OpenOpacityPopup();
            _btnOpacity.Unchecked += (s, _) => CloseOpacityPopupInternal();

            var btnClickThrough = CreateToggleButton("👆", "이 위젯만 클릭 통과");
            btnClickThrough.Checked += (s, _) => _owner.SetIndividualClickThrough(true);
            btnClickThrough.Unchecked += (s, _) => _owner.SetIndividualClickThrough(false);

            var btnTopmost = CreateToggleButton("📌", "이 위젯만 상단 고정");
            btnTopmost.Checked += (s, _) => _owner.SetIndividualTopmost(true);
            btnTopmost.Unchecked += (s, _) => _owner.SetIndividualTopmost(false);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
            btnRow.Children.Add(_btnOpacity);
            btnRow.Children.Add(btnClickThrough);
            btnRow.Children.Add(btnTopmost);

            _slidePanel = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                CornerRadius = new CornerRadius(6, 0, 0, 6),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(6, 3, 4, 3),
                Child = btnRow,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(1.0, 0.5),
                RenderTransform = new ScaleTransform(0.0, 1.0),
            };
            Grid.SetColumn(_slidePanel, 0);
            root.Children.Add(_slidePanel);

            var hintZone = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Cursor = Cursors.Hand,
                ToolTip = "위젯 설정",
            };
            var dotCanvas = new Canvas
            {
                Width = HintZoneWidth,
                Height = PanelHeight,
                IsHitTestVisible = false,
            };
            _hintDots = new Ellipse[3];
            double dotY = PanelHeight / 2 - 2;
            double[] dotX = { 3, 9, 15 };
            for (int i = 0; i < 3; i++)
            {
                var dot = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
                };
                Canvas.SetLeft(dot, dotX[i]);
                Canvas.SetTop(dot, dotY);
                dotCanvas.Children.Add(dot);
                _hintDots[i] = dot;
            }
            hintZone.Child = dotCanvas;
            hintZone.MouseLeftButtonDown += HintZone_MouseLeftButtonDown;
            Grid.SetColumn(hintZone, 1);
            root.Children.Add(hintZone);

            var btnClose = CreateButton("✕", "위젯 닫기");
            btnClose.Click += (s, _) => _owner.Close();

            var closeArea = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Child = btnClose,
            };
            Grid.SetColumn(closeArea, 2);
            root.Children.Add(closeArea);

            this.Content = root;
        }

        // 마우스가 패널 창 밖으로 나갔을 때:
        // 투명도 팝업이 열려 있으면 닫지 않는다.
        private void TryHideOnMouseLeave()
        {
            if (_opacityPopup != null) return;
            HideSlidePanel();
        }

        // WM_NCHITTEST 후킹:
        // 메뉴가 닫혀 있을 때 슬라이드 영역(Column 0) 위의 클릭을 HTTRANSPARENT로
        // 반환해 하위 창(WidgetBase)으로 통과시킨다.
        // hintZone(Column 1)과 closeArea(Column 2)는 HTCLIENT를 유지해 클릭 정상 처리.
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;
        private const int HTCLIENT = 1;

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam,
                               ref bool handled)
        {
            if (msg == WM_NCHITTEST && !_isPanelVisible)
            {
                // lParam: 스크린 좌표 (LOWORD=x, HIWORD=y), 멀티모니터 음수 좌표 대응
                int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));

                // WPF Left는 논리 픽셀, screenX는 물리 픽셀 → DPI 배율 적용
                var src = PresentationSource.FromVisual(this);
                double dpiScale = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double clientX = screenX - this.Left * dpiScale;

                // Column 0 (SlideWidth) 영역이면 통과
                if (clientX < SlideWidth * dpiScale)
                {
                    handled = true;
                    return (IntPtr)HTTRANSPARENT;
                }
            }
            return IntPtr.Zero;
        }

        private void HintZone_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isPanelVisible) HideSlidePanel();
            else ShowSlidePanel();
            e.Handled = true;
        }

        private void ShowSlidePanel()
        {
            if (_isPanelVisible) return;
            _isPanelVisible = true;
            _slidePanel.IsHitTestVisible = true;

            var st = (ScaleTransform)_slidePanel.RenderTransform;
            st.BeginAnimation(ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0,
                    new Duration(TimeSpan.FromMilliseconds(180)))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                });
            _slidePanel.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0,
                    new Duration(TimeSpan.FromMilliseconds(150))));
        }

        private void HideSlidePanel()
        {
            if (!_isPanelVisible) return;
            _isPanelVisible = false;
            CloseOpacityPopupInternal();

            var st = (ScaleTransform)_slidePanel.RenderTransform;
            var sa = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.0,
                new Duration(TimeSpan.FromMilliseconds(150)))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase
                { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            sa.Completed += (_, _) =>
            {
                _slidePanel.IsHitTestVisible = false;
            };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
            _slidePanel.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.0,
                    new Duration(TimeSpan.FromMilliseconds(120))));
        }

        // ──────────── 슬라이더 팝업 제어 ────────────

        private void OpenOpacityPopup()
        {
            if (_opacityPopup != null) return;

            _opacityPopup = new OpacityPopup(_owner, _owner.GetIndividualOpacity());
            // 팝업이 스스로 닫힐 때(=다른 곳 클릭) 토글 상태 동기화
            _opacityPopup.ClosedByUser += (s, e) =>
            {
                if (_btnOpacity != null && _btnOpacity.IsChecked == true)
                {
                    // Unchecked 이벤트가 다시 CloseOpacityPopupInternal을 호출하지 않도록
                    // _opacityPopup을 먼저 null로 만든다 (CloseOpacityPopupInternal 가드).
                    _opacityPopup = null;
                    _btnOpacity.IsChecked = false;
                }
            };
            // 팝업이 어떤 이유로든 닫히면 참조 정리
            _opacityPopup.Closed += (s, e) => _opacityPopup = null;

            PositionPopup();
            _opacityPopup.Show();
        }

        private void CloseOpacityPopupInternal()
        {
            if (_opacityPopup == null) return;
            var p = _opacityPopup;
            _opacityPopup = null;
            p.Close();
        }

        private void PositionPopup()
        {
            if (_opacityPopup == null) return;

            // 컨트롤 패널 바로 아래, 우측 정렬
            _opacityPopup.Left = this.Left + this.Width - _opacityPopup.Width;
            _opacityPopup.Top = this.Top + this.Height;
        }

        // ──────────── 정적 헬퍼 ────────────

        private static Button CreateButton(string content, string tooltip)
        {
            var btn = new Button
            {
                Content = content,
                Width = 22,
                Height = 22,
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                ToolTip = tooltip,
                Focusable = false,
                BorderThickness = new Thickness(0),
                Background = _bgNormal,
                Foreground = _fgNormal,
                Template = MakeSimpleTemplate(typeof(Button)),
            };
            btn.MouseEnter += (s, _) => { if (s is Button b) b.Background = _bgHover; };
            btn.MouseLeave += (s, _) => { if (s is Button b) { b.Background = _bgNormal; b.Foreground = _fgNormal; } };
            btn.PreviewMouseDown += (s, _) => { if (s is Button b) { b.Background = _bgPressed; b.Foreground = _fgPressed; } };
            btn.PreviewMouseUp += (s, _) => { if (s is Button b) { b.Background = b.IsMouseOver ? _bgHover : _bgNormal; b.Foreground = _fgNormal; } };
            return btn;
        }

        private static ToggleButton CreateToggleButton(string content, string tooltip)
        {
            var btn = new ToggleButton
            {
                Content = content,
                Width = 22,
                Height = 22,
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                ToolTip = tooltip,
                Focusable = false,
                BorderThickness = new Thickness(0),
                Background = _bgNormal,
                Foreground = _fgNormal,
                Template = MakeSimpleTemplate(typeof(ToggleButton)),
            };
            btn.MouseEnter += (s, _) => { if (s is ToggleButton b && b.IsChecked != true) b.Background = _bgHover; };
            btn.MouseLeave += (s, _) => { if (s is ToggleButton b && b.IsChecked != true) { b.Background = _bgNormal; b.Foreground = _fgNormal; } };
            btn.PreviewMouseDown += (s, _) => { if (s is ToggleButton b) { b.Background = _bgPressed; b.Foreground = _fgPressed; } };
            btn.Checked += (s, _) => { if (s is ToggleButton b) { b.Background = _bgPressed; b.Foreground = _fgPressed; } };
            btn.Unchecked += (s, _) => { if (s is ToggleButton b) { b.Background = b.IsMouseOver ? _bgHover : _bgNormal; b.Foreground = _fgNormal; } };
            return btn;
        }

        private static ControlTemplate MakeSimpleTemplate(Type targetType)
        {
            var tpl = new ControlTemplate(targetType);
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            bd.SetBinding(Border.BackgroundProperty,
                new System.Windows.Data.Binding("Background")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            tb.SetBinding(TextBlock.FontSizeProperty,
                new System.Windows.Data.Binding("FontSize")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            tb.SetBinding(TextBlock.TextProperty,
                new System.Windows.Data.Binding("Content")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            tb.SetBinding(TextBlock.ForegroundProperty,
                new System.Windows.Data.Binding("Foreground")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            bd.AppendChild(tb);
            tpl.VisualTree = bd;
            return tpl;
        }
    }


    // ─────────────────────────────────────────────────────────────
    // 위젯 우하단에 떠 있는 작은 리사이즈 그립.
    //
    // 사용자가 이 그립을 좌클릭 드래그하면 메인 위젯 크기가 조절된다.
    // 컨트롤 패널과 같은 패턴(WidgetBase의 자식 창)이라 같은 파일에 둠.
    //
    // 별도 창인 이유:
    //  메인 창에 OS 클릭 통과가 걸려도 그립은 살아있음.
    //  단, 클릭 통과 ON일 땐 그립도 숨김(크기 조절 의도 자체가 안 맞음).
    // ─────────────────────────────────────────────────────────────
    public class WidgetResizeGrip : Window
    {
        // Windows API
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x80;

        // 시스템 리사이즈 명령
        private const int WM_SYSCOMMAND = 0x112;
        private const int SC_SIZE = 0xF000;
        private const int WMSZ_BOTTOMRIGHT = 8;

        public const double GripSize = 16;

        private readonly WidgetBase _owner;

        public WidgetResizeGrip(WidgetBase owner)
        {
            _owner = owner;

            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = Brushes.Transparent;
            this.ResizeMode = ResizeMode.NoResize;
            this.ShowInTaskbar = false;
            this.Topmost = true;
            this.Owner = owner;
            this.Width = GripSize;
            this.Height = GripSize;
            this.ShowActivated = false;
            this.Focusable = false;

            BuildContent();

            // NOACTIVATE + TOOLWINDOW
            this.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int style = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            };
        }

        private void BuildContent()
        {
            // 그립 모양: 우하단 대각선 줄무늬 3줄(전형적인 리사이즈 그립 모양)
            var canvas = new Canvas
            {
                Background = Brushes.Transparent,
                Width = GripSize,
                Height = GripSize,
                Cursor = Cursors.SizeNWSE,
            };

            var brush = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
            var outline = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00));

            void AddDiagonalLine(double offset, double length)
            {
                // 우하단에서 시작해 좌상단 방향으로 짧은 대각선
                canvas.Children.Add(new Line
                {
                    X1 = GripSize - 2,
                    Y1 = GripSize - 2 - offset,
                    X2 = GripSize - 2 - length,
                    Y2 = GripSize - 2,
                    Stroke = brush,
                    StrokeThickness = 2,
                });
                // 어두운 테두리(가독성)
                canvas.Children.Add(new Line
                {
                    X1 = GripSize - 1,
                    Y1 = GripSize - 1 - offset,
                    X2 = GripSize - 1 - length,
                    Y2 = GripSize - 1,
                    Stroke = outline,
                    StrokeThickness = 1,
                });
            }

            AddDiagonalLine(4, 4);
            AddDiagonalLine(8, 8);
            AddDiagonalLine(12, 12);

            canvas.MouseLeftButtonDown += Canvas_MouseLeftButtonDown;

            this.Content = canvas;
        }

        private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // 메인 창에 "우하단 가장자리 리사이즈 시작" 시스템 명령을 보냄.
            // 이 한 번의 호출로 OS가 마우스 캡처와 드래그 처리를 모두 해준다.
            IntPtr ownerHwnd = new WindowInteropHelper(_owner).Handle;
            if (ownerHwnd == IntPtr.Zero) return;

            ReleaseCapture();
            SendMessage(ownerHwnd, WM_SYSCOMMAND,
                (IntPtr)(SC_SIZE + WMSZ_BOTTOMRIGHT), IntPtr.Zero);
            e.Handled = true;
        }
    }


    // ─────────────────────────────────────────────────────────────
    // 개별 위젯 투명도 슬라이더 전용 팝업 창.
    //
    // WidgetControlPanel과 분리된 별도 창이라서 위젯 너비에 영향받지 않고
    // 슬라이더가 잘리지 않는다.
    //
    // 닫힘 조건:
    //  - 자기 자신을 클릭한 경우는 닫히지 않음 (작업 중)
    //  - 그 외 어디든 클릭(컨트롤 패널 포함) → 닫힘
    //    → Deactivated 이벤트 한 줄로 자연스럽게 처리됨
    // ─────────────────────────────────────────────────────────────
    public class OpacityPopup : Window
    {
        // WS_EX_TOOLWINDOW: 작업표시줄과 Alt+Tab 목록에서 제외
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x80;

        public const double PopupWidth = 250;
        public const double PopupHeight = 38;

        private readonly WidgetBase _owner;
        private Slider _slider;

        // 팝업이 자기 자신에 의해 닫힐 때 호출됨 (Deactivated, ESC 등)
        // 컨트롤 패널이 이걸 받아서 💧 토글을 OFF로 동기화한다.
        public event EventHandler ClosedByUser;

        public OpacityPopup(WidgetBase owner, double currentValue)
        {
            _owner = owner;

            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = Brushes.Transparent;
            this.ResizeMode = ResizeMode.NoResize;
            this.ShowInTaskbar = false;
            this.Topmost = true;
            this.Owner = owner;
            this.Width = PopupWidth;
            this.Height = PopupHeight;

            BuildContent(currentValue);

            // TOOLWINDOW 적용
            this.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int style = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TOOLWINDOW);
            };

            // 다른 곳 클릭 시(= 포커스 잃을 때) 자동 닫힘
            this.Deactivated += (s, e) =>
            {
                ClosedByUser?.Invoke(this, EventArgs.Empty);
                this.Close();
            };

            // ESC 키로도 닫기 (옵션)
            this.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    ClosedByUser?.Invoke(this, EventArgs.Empty);
                    this.Close();
                    e.Handled = true;
                }
                else if (e.Key == Key.W &&
                    (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _owner.Close();
                    e.Handled = true;
                }
            };
        }

        // 외부에서 슬라이더 값을 강제로 동기화하고 싶을 때
        public void SetValue(double value)
        {
            if (_slider != null) _slider.Value = value;
        }

        private void BuildContent(double currentValue)
        {
            _slider = new Slider
            {
                Minimum = 0.1,
                Maximum = 1.0,
                Value = currentValue,
                Width = 190,
                LargeChange = 0.05,
                SmallChange = 0.01,
                IsMoveToPointEnabled = false,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _slider.ValueChanged += (s, e) =>
            {
                _owner.SetIndividualOpacity(e.NewValue);
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(8, 4, 8, 4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            stack.Children.Add(new TextBlock
            {
                Text = "💧",
                Foreground = Brushes.White,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
            stack.Children.Add(_slider);

            this.Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1E, 0x1E, 0x1E)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x55, 0x55, 0x55)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = stack,
            };
        }
    }


    // ─────────────────────────────────────────────────────────────
    // 위젯 영속성(persistence) 저장소.
    //
    // 모든 위젯 관련 파일은 %AppData%\OverDeck\ 폴더에 저장된다.
    //   - widget_layout.json : 베이스가 관리하는 위치/크기 정보 (타입별)
    //   - 팀원이 자기 위젯 데이터를 저장하려면 같은 폴더에 자기 파일을 두면 됨
    //     예) memos.json, todos.json 등
    //
    // 팀원 사용 예시:
    //   var path = WidgetStorage.GetAppDataPath("memos.json");
    //   File.WriteAllText(path, JsonSerializer.Serialize(myData));
    // ─────────────────────────────────────────────────────────────
    public static class WidgetStorage
    {
        // %AppData%\OverDeck
        private static readonly string AppFolder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OverDeck");

        private static readonly string LayoutFile = System.IO.Path.Combine(AppFolder, "widget_layout.json");
        // 종료 시점에 어떤 위젯들이 켜져 있었는지 저장하는 파일
        private static readonly string ActiveFile = System.IO.Path.Combine(AppFolder, "active_widgets.json");

        // 위젯 1개의 레이아웃 정보
        public class LayoutInfo
        {
            public double Left { get; set; }
            public double Top { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
        }

        // 메모리 캐시. 첫 호출 시 디스크에서 로드, 이후엔 캐시 사용.
        private static Dictionary<string, LayoutInfo> _cache;

        // 폴더가 없으면 만든다.
        public static void EnsureAppFolder()
        {
            try
            {
                if (!Directory.Exists(AppFolder))
                    Directory.CreateDirectory(AppFolder);
            }
            catch { /* 권한 문제 등은 조용히 무시 */ }
        }

        // 팀원이 자기 위젯 데이터 파일 경로를 얻고 싶을 때 호출.
        // 예: WidgetStorage.GetAppDataPath("memos.json")
        //   → C:\Users\xxx\AppData\Roaming\OverDeck\memos.json
        public static string GetAppDataPath(string fileName)
        {
            EnsureAppFolder();
            return System.IO.Path.Combine(AppFolder, fileName);
        }

        // ──────────── 레이아웃(위치/크기) 저장·불러오기 ────────────

        // 디스크에서 전체 레이아웃 캐시 로드
        private static void LoadCache()
        {
            if (_cache != null) return;
            _cache = new Dictionary<string, LayoutInfo>();
            try
            {
                if (!File.Exists(LayoutFile)) return;
                string json = File.ReadAllText(LayoutFile);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, LayoutInfo>>(json);
                if (loaded != null) _cache = loaded;
            }
            catch { /* 파일 깨졌으면 빈 캐시로 시작 */ }
        }

        // 메모리 캐시 → 디스크
        private static void SaveCache()
        {
            EnsureAppFolder();
            try
            {
                var opts = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(_cache, opts);
                File.WriteAllText(LayoutFile, json);
            }
            catch { /* 저장 실패는 조용히 무시 (다음 저장 때 다시 시도됨) */ }
        }

        // 특정 위젯 타입의 마지막 레이아웃 가져오기. 없으면 null.
        public static LayoutInfo GetLayout(string widgetTypeName)
        {
            LoadCache();
            return _cache.TryGetValue(widgetTypeName, out var info) ? info : null;
        }

        // 특정 위젯 타입의 레이아웃 저장
        public static void SaveLayout(string widgetTypeName, double left, double top, double width, double height)
        {
            LoadCache();
            _cache[widgetTypeName] = new LayoutInfo
            {
                Left = left,
                Top = top,
                Width = width,
                Height = height,
            };
            SaveCache();
        }

        // ──────────── 활성 위젯 목록(켜져 있는 위젯) 저장·불러오기 ────────────
        //
        // 프로그램 종료 시점에 어떤 위젯들이 켜져 있었는지 기록한다.
        // 다음 실행 시 이 목록을 읽어서 같은 위젯들을 자동 복원한다.
        // 위치/크기는 widget_layout.json에 따로 저장되므로 여기서는 타입 이름만 다룬다.

        // 활성 위젯 타입 목록 저장
        public static void SaveActiveWidgets(IEnumerable<string> widgetTypeNames)
        {
            EnsureAppFolder();
            try
            {
                // 중복 제거하고 리스트로 직렬화
                var list = new List<string>();
                foreach (var name in widgetTypeNames)
                {
                    if (!string.IsNullOrEmpty(name) && !list.Contains(name))
                        list.Add(name);
                }

                var opts = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(list, opts);
                File.WriteAllText(ActiveFile, json);
            }
            catch { /* 저장 실패는 조용히 무시 */ }
        }

        // 활성 위젯 타입 목록 불러오기. 없으면 빈 리스트.
        public static List<string> LoadActiveWidgets()
        {
            try
            {
                if (!File.Exists(ActiveFile)) return new List<string>();
                string json = File.ReadAllText(ActiveFile);
                var loaded = JsonSerializer.Deserialize<List<string>>(json);
                return loaded ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        // 활성 위젯 목록 파일 삭제 (전체 초기화용, 필요 시 사용)
        public static void ClearActiveWidgets()
        {
            try
            {
                if (File.Exists(ActiveFile)) File.Delete(ActiveFile);
            }
            catch { /* 무시 */ }
        }

        // ──────────── 트리거 영역 설정 저장·불러오기 (해상도별 분리) ────────────
        //
        // 해상도(또는 DPI 스케일)가 다르면 절대 픽셀 좌표가 완전히 달라지므로
        // 파일명에 현재 주 모니터 물리 해상도를 포함시켜 독립적으로 관리한다.
        //
        // 파일명 예: trigger_settings_1920x1080.json
        //            trigger_settings_2560x1440.json
        //
        // 레거시 파일(trigger_settings.json)이 있으면 최초 1회 현재 해상도로 마이그레이션.

        private static readonly string TriggerFileLegacy =
            System.IO.Path.Combine(AppFolder, "trigger_settings.json");

        /// <summary>
        /// 현재 주 모니터의 물리 해상도를 "WxH" 문자열로 반환.
        /// GetSystemMetrics(SM_CXSCREEN/SM_CYSCREEN)는 DPI 스케일과 무관한 물리 픽셀.
        /// </summary>
        public static string GetResolutionKey()
        {
            try
            {
                // Screen.PrimaryScreen.Bounds는 논리 픽셀일 수 있으므로
                // 실제 물리 픽셀을 얻기 위해 모든 화면 크기를 합산한 가상 데스크톱 사용.
                // 가장 안전한 방법: PrimaryScreen의 Bounds (WinForms는 물리 픽셀 단위)
                var s = System.Windows.Forms.Screen.PrimaryScreen;
                return $"{s.Bounds.Width}x{s.Bounds.Height}";
            }
            catch
            {
                // 폴백: SystemParameters (논리 픽셀이지만 없는 것보단 낫다)
                int w = (int)System.Windows.SystemParameters.PrimaryScreenWidth;
                int h = (int)System.Windows.SystemParameters.PrimaryScreenHeight;
                return $"{w}x{h}";
            }
        }

        private static string GetTriggerFilePath(string resolutionKey = null)
        {
            string key = resolutionKey ?? GetResolutionKey();
            return System.IO.Path.Combine(AppFolder, $"trigger_settings_{key}.json");
        }

        public static TriggerSettings GetTriggerSettings(string resolutionKey = null)
        {
            EnsureAppFolder();
            string key = resolutionKey ?? GetResolutionKey();
            string path = GetTriggerFilePath(key);

            TriggerSettings loaded = null;

            // 1) 해상도별 파일이 있으면 로드
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    loaded = JsonSerializer.Deserialize<TriggerSettings>(json);
                }
            }
            catch { }

            // 2) 해상도별 파일이 없으면 레거시 파일에서 마이그레이션 시도
            if (loaded == null)
            {
                try
                {
                    if (File.Exists(TriggerFileLegacy))
                    {
                        string json = File.ReadAllText(TriggerFileLegacy);
                        loaded = JsonSerializer.Deserialize<TriggerSettings>(json);
                        if (loaded != null)
                            SaveTriggerSettings(loaded, key);   // 해상도별 파일로 마이그레이션
                    }
                }
                catch { }
            }

            // 3) 모두 없으면 기본값
            if (loaded == null)
                return TriggerSettings.CreateDefault();

            // ── 로드된 설정 자동 복구 ──────────────────────────────
            // Left/Right 방향에서 Height(세로 길이)가 화면 높이보다 작으면
            // OffsetPrimary=0이고 Height<screenH인 경우 트리거 범위가 부족해진다.
            // Height <= 0이거나, OffsetPrimary=0이고 Height가 화면 높이의 절반 미만이면
            // 화면 전체 높이로 복구한다.
            try
            {
                var screen = System.Windows.Forms.Screen.PrimaryScreen;
                int screenW = screen.Bounds.Width;
                int screenH = screen.Bounds.Height;

                // Left/Right: Width(깊이)는 1~100px 정상 범위
                if (loaded.Width <= 0) loaded.Width = 80;
                if (loaded.Width > 100) loaded.Width = 100;
                // Height(세로 길이): 0 이하이거나
                // OffsetPrimary=0인데 Height가 화면 높이보다 작으면 → 전체 높이로 복구
                if (loaded.Height <= 0
                    || (loaded.OffsetPrimary <= 0 && loaded.Height < screenH))
                {
                    loaded.Height = screenH;
                    loaded.OffsetPrimary = 0;
                }
            }
            catch { }

            return loaded;
        }

        public static void SaveTriggerSettings(TriggerSettings s, string resolutionKey = null)
        {
            EnsureAppFolder();
            string path = GetTriggerFilePath(resolutionKey);
            try
            {
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(path, JsonSerializer.Serialize(s, opts));
            }
            catch { /* 무시 */ }
        }

        // ──────────── 테마 설정 저장·불러오기 ────────────────────────────
        private static readonly string ThemeFile =
            System.IO.Path.Combine(AppFolder, "theme_settings.json");

        public static ThemeSettings LoadThemeSettings()
        {
            try
            {
                if (File.Exists(ThemeFile))
                {
                    var t = JsonSerializer.Deserialize<ThemeSettings>(File.ReadAllText(ThemeFile));
                    if (t != null) return t;
                }
            }
            catch { }
            return new ThemeSettings();
        }

        public static void SaveThemeSettings(ThemeSettings s)
        {
            EnsureAppFolder();
            try
            {
                File.WriteAllText(ThemeFile,
                    JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        // ──────────── 첫 실행 감지 ────────────────────────────────────
        // launched.flag 파일의 존재 여부로 첫 실행 여부를 판단한다.
        // App.xaml.cs에서 첫 실행 시 반응 범위 설정 창을 자동으로 열기 위해 사용한다.

        private static readonly string LaunchFlagFile =
            System.IO.Path.Combine(AppFolder, "launched.flag");

        /// <summary>
        /// launched.flag 파일이 없으면 첫 실행으로 판단해 true를 반환한다.
        /// MarkLaunched() 호출 전까지 true가 반환된다.
        /// </summary>
        public static bool IsFirstLaunch()
        {
            try { EnsureAppFolder(); return !File.Exists(LaunchFlagFile); }
            catch { return false; }
        }

        /// <summary>
        /// launched.flag 파일을 생성해 이후 실행에서 IsFirstLaunch()가 false를 반환하게 한다.
        /// 첫 실행 처리 직후에 호출해야 중복 표시를 방지한다.
        /// </summary>
        public static void MarkLaunched()
        {
            try
            {
                EnsureAppFolder();
                File.WriteAllText(LaunchFlagFile, DateTime.Now.ToString("O"));
            }
            catch { }
        }
    }

    // ─────────────────────────────────────────────────────────────
    // [신규 추가] 트리거 영역 설정 데이터 모델
    // ─────────────────────────────────────────────────────────────
    //
    // Direction: 화면의 어느 가장자리에 트리거 영역을 두는지
    // Width / Height: 트리거 영역의 크기 (픽셀)
    // OffsetPrimary: 가장자리 방향과 수직인 축의 오프셋
    //   - Top/Bottom: 가로 오프셋 (좌측 가장자리로부터 X)
    //   - Left/Right: 세로 오프셋 (상단 가장자리로부터 Y)
    // DelaySeconds: 마우스 호버 후 트리거 발동까지의 지연 (0.0~5.0, 0.5 단위)
    //
    // 좌표는 "주 모니터 기준 논리 좌표"로 저장한다.
    // 멀티모니터 환경에서는 마우스 포인터가 있는 화면을 기준으로
    // 실제 위치를 계산하므로 어느 모니터든 동일 비율로 동작한다.
    // ─────────────────────────────────────────────────────────────
    public enum TriggerDirection
    {
        Left,
        Right
    }

    public class TriggerSettings
    {
        public TriggerDirection Direction { get; set; } = TriggerDirection.Right;
        public double Width { get; set; } = 80;
        public double Height { get; set; } = 1080;
        public double OffsetPrimary { get; set; } = 0;
        public double DelaySeconds { get; set; } = 0.5;

        // 기본값 생성: 우측 가장자리 전체 높이, 지연 0.5초
        public static TriggerSettings CreateDefault()
        {
            return new TriggerSettings
            {
                Direction = TriggerDirection.Right,
                Width = 80,
                Height = System.Windows.SystemParameters.PrimaryScreenHeight,
                OffsetPrimary = 0,
                DelaySeconds = 0.5
            };
        }

        // 깊은 복사 (취소 시 원복용)
        public TriggerSettings Clone()
        {
            return new TriggerSettings
            {
                Direction = this.Direction,
                Width = this.Width,
                Height = this.Height,
                OffsetPrimary = this.OffsetPrimary,
                DelaySeconds = this.DelaySeconds
            };
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 위젯 테마 설정 (색상 / 글꼴)
    // ─────────────────────────────────────────────────────────────
    public class ThemeSettings
    {
        public bool UseCustom { get; set; } = false;
        public string BgColor1 { get; set; } = "#1A1A2E";
        public string BgColor2 { get; set; } = "#162136";
        public string TextColor { get; set; } = "#FFFFFF";
        public string FontFamily { get; set; } = "";
        public double FontSize { get; set; } = 0; // 0 = 위젯 기본값 유지

        public ThemeSettings Clone() => new ThemeSettings
        {
            UseCustom = UseCustom,
            BgColor1 = BgColor1,
            BgColor2 = BgColor2,
            TextColor = TextColor,
            FontFamily = FontFamily,
            FontSize = FontSize
        };
    }
}