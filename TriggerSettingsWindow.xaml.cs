using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;

namespace Widget_base1
{
    public partial class TriggerSettingsWindow : Window
    {
        private TriggerSettings _working;
        public TriggerSettings Result { get; private set; }

        private System.Drawing.Rectangle _screenBounds;
        private TriggerPreviewWindow _preview;

        private static readonly Brush ColorIdle = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        private static readonly Brush ColorSelected = new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF));

        private const int MAX_DEPTH_LEFT_RIGHT = 100;

        // 자동 시작 체크박스가 코드에서 변경될 때 이벤트 핸들러가 레지스트리를
        // 수정하지 않도록 막는 플래그
        private bool _suppressAutoStartHandler = false;

        // 첫 실행 여부: true이면 Loaded 시 환영 배너(bannerFirstRun)를 표시한다.
        private readonly bool _isFirstRun;

        /// <summary>
        /// isFirstRun=true로 열면 창 상단에 환영 배너가 표시된다.
        /// App.xaml.cs의 첫 실행 감지 코드에서 true로 호출한다.
        /// </summary>
        public TriggerSettingsWindow(TriggerSettings current, bool isFirstRun = false)
        {
            InitializeComponent();
            // 콘텐츠가 화면보다 길어지면 오른쪽 스크롤바로 스크롤되도록 최대 높이 제한
            scrollHost.MaxHeight = SystemParameters.WorkArea.Height * 0.9;

            _isFirstRun = isFirstRun;
            _working = current.Clone();
            _screenBounds = GetScreenWithCursor();

            if (_working.Width <= 0) _working.Width = 80;
            if (_working.Height <= 0) _working.Height = 80;
            ClampDepthToMax();

            txtWidth.Text = ((int)_working.Width).ToString();
            txtHeight.Text = ((int)_working.Height).ToString();
            sliderDelay.Value = _working.DelaySeconds;
            txtDelay.Text = $"{_working.DelaySeconds:0.0}초";

            UpdateDirectionHighlight();
            SyncAutoStartToggle();
            LoadEffectSettings();

            double maxDepth = MaxDepthForDirection(_working.Direction);
            _preview = new TriggerPreviewWindow(_working, _screenBounds, maxDepth);
            _preview.SizeChangedByUser += OnPreviewSizeChangedByUser;

            this.Loaded += (s, e) =>
            {
                // 해상도·배율과 무관하게 창이 잘리지 않도록
                // 작업 영역 높이의 90%를 MaxHeight로 설정한다.
                this.MaxHeight = SystemParameters.WorkArea.Height * 0.90;

                // 첫 실행 안내 배너 표시 (_isFirstRun=true이고 배너 요소가 있을 때만)
                if (_isFirstRun && bannerFirstRun != null)
                    bannerFirstRun.Visibility = System.Windows.Visibility.Visible;

                if (_preview == null) return;
                try
                {
                    _preview.Owner = this;
                    _preview.Show();
                }
                catch
                {
                    try { if (!_preview.IsVisible) _preview.Show(); } catch { }
                }
            };

            this.Closed += (s, e) =>
            {
                if (_preview != null)
                {
                    _preview.SizeChangedByUser -= OnPreviewSizeChangedByUser;
                    _preview.Close();
                    _preview = null;
                }
            };
        }

        private void OnPreviewSizeChangedByUser()
        {
            txtWidth.Text = ((int)_working.Width).ToString();
            txtHeight.Text = ((int)_working.Height).ToString();
        }

        private static System.Drawing.Rectangle GetScreenWithCursor()
        {
            var pos = System.Windows.Forms.Cursor.Position;
            var screen = Screen.FromPoint(pos);
            return screen.Bounds;
        }

        // ── 방향 선택 ──────────────────────────────────────────

        private void DirLeft_Click(object sender, MouseButtonEventArgs e) => SelectDirection(TriggerDirection.Left);
        private void DirRight_Click(object sender, MouseButtonEventArgs e) => SelectDirection(TriggerDirection.Right);

        private static double MaxDepthForDirection(TriggerDirection dir) => MAX_DEPTH_LEFT_RIGHT;

        private void SelectDirection(TriggerDirection dir)
        {
            _working.Direction = dir;
            _working.Width = 80;
            _working.Height = _screenBounds.Height;
            _working.OffsetPrimary = 0;

            txtWidth.Text = ((int)_working.Width).ToString();
            txtHeight.Text = ((int)_working.Height).ToString();
            UpdateDirectionHighlight();

            _preview?.UpdateMaxDepth(MaxDepthForDirection(dir));
            _preview?.ApplyFromSettings();
        }

        private void UpdateDirectionHighlight()
        {
            pathLeft.Fill = (_working.Direction == TriggerDirection.Left) ? ColorSelected : ColorIdle;
            pathRight.Fill = (_working.Direction == TriggerDirection.Right) ? ColorSelected : ColorIdle;
        }

        // ── 적용 버튼 ──────────────────────────────────────────

        private void btnApply_Click(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtWidth.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) && w > 0)
                _working.Width = w;
            else
                txtWidth.Text = ((int)_working.Width).ToString();

            if (int.TryParse(txtHeight.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h > 0)
                _working.Height = h;
            else
                txtHeight.Text = ((int)_working.Height).ToString();

            // 화면 크기 초과 방지
            if (_working.Width > _screenBounds.Width) _working.Width = _screenBounds.Width;
            if (_working.Height > _screenBounds.Height) _working.Height = _screenBounds.Height;

            // Left/Right: Height(세로 길이)가 0 이하면 화면 전체 높이 사용
            if (_working.Height <= 0) _working.Height = _screenBounds.Height;

            ClampDepthToMax();
            ClampOffsetToScreen();

            txtWidth.Text = ((int)_working.Width).ToString();
            txtHeight.Text = ((int)_working.Height).ToString();

            _preview?.ApplyFromSettings();
        }

        private void ClampDepthToMax()
        {
            if (_working.Width > MAX_DEPTH_LEFT_RIGHT)
                _working.Width = MAX_DEPTH_LEFT_RIGHT;
        }

        private void ClampOffsetToScreen()
        {
            // Left/Right: offset은 세로(상하) 범위 내로 제한
            double maxPrimary = _screenBounds.Top + _screenBounds.Height - _working.Height;
            if (maxPrimary < _screenBounds.Top) maxPrimary = _screenBounds.Top;
            if (_working.OffsetPrimary > maxPrimary) _working.OffsetPrimary = maxPrimary;
            if (_working.OffsetPrimary < _screenBounds.Top) _working.OffsetPrimary = _screenBounds.Top;
        }

        // ── 지연 시간 슬라이더 ────────────────────────────────────

        private void sliderDelay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_working == null) return;
            _working.DelaySeconds = e.NewValue;
            if (txtDelay != null)
                txtDelay.Text = $"{e.NewValue:0.0}초";
        }

        // ── Windows 자동 시작 토글 ─────────────────────────────────

        private void SyncAutoStartToggle()
        {
            if (chkAutoStart == null) return;
            bool actual = StartupRegistry.IsEnabled();
            _suppressAutoStartHandler = true;
            try
            {
                chkAutoStart.IsChecked = actual;
                UpdateAutoStartLabel(actual);
            }
            finally
            {
                _suppressAutoStartHandler = false;
            }
        }

        private void chkAutoStart_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressAutoStartHandler) return;
            bool wantEnabled = chkAutoStart.IsChecked == true;
            bool ok = wantEnabled ? StartupRegistry.Enable() : StartupRegistry.Disable();

            if (!ok)
            {
                System.Windows.MessageBox.Show(
                    "시작 프로그램 설정을 변경하지 못했습니다.\n잠시 후 다시 시도해주세요.",
                    "알림", MessageBoxButton.OK, MessageBoxImage.Warning);
                SyncAutoStartToggle();
            }
            else
            {
                UpdateAutoStartLabel(wantEnabled);
            }
        }

        private void UpdateAutoStartLabel(bool enabled)
        {
            if (lblAutoStart != null)
                lblAutoStart.Text = enabled
                    ? "Windows 시작 시 자동 실행: ON"
                    : "Windows 시작 시 자동 실행: OFF";
        }

        // ── 확인 / 취소 ───────────────────────────────────────────

        private void btnOk_Click(object sender, RoutedEventArgs e)
        {
            btnApply_Click(sender, e);
            WidgetStorage.SaveTriggerSettings(_working);
            SaveEffectSettings();
            Result = _working;
            this.DialogResult = true;
            this.Close();
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            Result = null;
            this.DialogResult = false;
            this.Close();
        }

        // ── 위젯 효과 설정 로드 / 저장 ────────────────────────────────

        private void LoadEffectSettings()
        {
            var s = EffectSettings.Instance;
            if (togPress != null) togPress.IsChecked = s.PressEffect;
            if (togIconPush != null) togIconPush.IsChecked = s.DesktopIconPush;
        }

        private void SaveEffectSettings()
        {
            var s = EffectSettings.Instance;
            s.PressEffect = togPress?.IsChecked == true;
            s.DesktopIconPush = togIconPush?.IsChecked == true;
            s.Save();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                btnCancel_Click(sender, e);
            else if (e.Key == Key.Enter)
            {
                btnApply_Click(sender, e);
                e.Handled = true;
            }
        }
    }
}