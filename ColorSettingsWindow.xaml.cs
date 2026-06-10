using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Widget_base1
{
    public partial class ColorSettingsWindow : Window
    {
        // ── 색상 프리셋 ───────────────────────────────────────────────
        // (이름, 배경색1, 텍스트색) — 배경색2는 배경색1에서 자동 계산
        private static readonly (string Name, string C1, string Text)[] Presets =
        {
            ("Dark",     "#1A1A2E", "#FFFFFF"),
            ("Crimson",  "#5C0A1A", "#FFFFFF"),
            ("Sunset",   "#7A2E00", "#FFFFFF"),
            ("Gold",     "#4A3600", "#FFFFFF"),
            ("Emerald",  "#0A3D20", "#FFFFFF"),
            ("Ocean",    "#0A2A6A", "#FFFFFF"),
            ("Midnight", "#0C0840", "#FFFFFF"),
            ("Violet",   "#380A6A", "#FFFFFF"),
        };

        // ── 상태 ──────────────────────────────────────────────────────
        private ThemeSettings _working;
        private string _activeTarget = "bg1"; // "bg1" | "text"

        // 현재 편집 중인 색의 HSV 값 (H: 0~360, S/V: 0~1)
        private double _h = 220, _s = 0.6, _v = 0.3;

        private bool _svDragging = false;
        private bool _hueDragging = false;
        private bool _suppressHexUpdate = false;

        public ThemeSettings Result { get; private set; }

        // ── 생성자 ───────────────────────────────────────────────────
        public ColorSettingsWindow(ThemeSettings current)
        {
            InitializeComponent();
            // 콘텐츠가 화면보다 길어지면 오른쪽 스크롤바로 스크롤되도록 최대 높이 제한
            scrollHost.MaxHeight = SystemParameters.WorkArea.Height * 0.9;
            _working = current.Clone();

            // 처음 여는 경우(UseCustom=false)에는 현재 배경화면 색을 기본값으로 채워
            if (!_working.UseCustom)
            {
                _working.UseCustom = true;
                _working.BgColor1 = ColorToHex(App.WallpaperColor1);
                _working.BgColor2 = AutoBgColor2(ColorToHex(App.WallpaperColor1));
            }

            // 이벤트 루프 방지: IsChecked 설정 전에 핸들러를 임시 차단
            chkUseCustom.Checked -= chkUseCustom_Changed;
            chkUseCustom.Unchecked -= chkUseCustom_Changed;
            chkUseCustom.IsChecked = _working.UseCustom;
            chkUseCustom.Checked += chkUseCustom_Changed;
            chkUseCustom.Unchecked += chkUseCustom_Changed;

            this.Loaded += (_, _) =>
            {
                BuildPresets();
                UpdateSwatches();
                SelectTarget("bg1");
            };

            // Canvas 크기 확정 후 rectHueBase 너비 동기화
            svCanvas.SizeChanged += (_, _) => UpdatePickerFromHsv();
        }

        // ── 배경색2 자동 계산 (배경색1의 명도를 60%로 낮춘 어두운 버전) ──
        private static string AutoBgColor2(string hex1)
        {
            if (!TryParseColor(hex1, out Color c)) return "#000000";
            ColorToHsv(c, out double h, out double s, out double v);
            return ColorToHex(HsvToColor(h, s, v * 0.60));
        }

        // ── 프리셋 패널 빌드 ─────────────────────────────────────────
        private Border _activePresetBorder = null;

        private void BuildPresets()
        {
            presetPanel.Children.Clear();
            foreach (var (name, c1, text) in Presets)
            {
                string c2 = AutoBgColor2(c1);

                // 그라데이션 미리보기 브러시
                var gradBrush = new LinearGradientBrush
                {
                    StartPoint = new System.Windows.Point(0, 0),
                    EndPoint = new System.Windows.Point(1, 1)
                };
                if (TryParseColor(c1, out Color col1))
                    gradBrush.GradientStops.Add(new GradientStop(col1, 0.0));
                if (TryParseColor(c2, out Color col2))
                    gradBrush.GradientStops.Add(new GradientStop(col2, 1.0));

                var capturedC1 = c1;
                var capturedText = text;

                var presetBorder = new Border
                {
                    Width = 36,
                    Height = 28,
                    CornerRadius = new CornerRadius(5),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
                    BorderThickness = new Thickness(1),
                    Background = gradBrush,
                    Margin = new Thickness(0, 0, 6, 6),
                    Cursor = Cursors.Hand,
                    ToolTip = name,
                };

                presetBorder.MouseLeftButtonUp += (s, e) =>
                {
                    ApplyPreset(capturedC1, capturedText);
                    HighlightPreset(presetBorder);
                };

                presetPanel.Children.Add(presetBorder);
            }
        }

        private void ApplyPreset(string c1, string text)
        {
            _working.BgColor1 = c1;
            _working.BgColor2 = AutoBgColor2(c1);
            _working.TextColor = text;
            _working.UseCustom = true;

            chkUseCustom.Checked -= chkUseCustom_Changed;
            chkUseCustom.Unchecked -= chkUseCustom_Changed;
            chkUseCustom.IsChecked = true;
            chkUseCustom.Checked += chkUseCustom_Changed;
            chkUseCustom.Unchecked += chkUseCustom_Changed;

            UpdateSwatches();
            SelectTarget(_activeTarget);
        }

        private void HighlightPreset(Border selected)
        {
            if (_activePresetBorder != null)
            {
                _activePresetBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
                _activePresetBorder.BorderThickness = new Thickness(1);
            }
            selected.BorderBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF));
            selected.BorderThickness = new Thickness(2);
            _activePresetBorder = selected;
        }

        // ── 대상 선택 (배경색 / 텍스트 색) ───────────────────────────
        private void SelectTarget(string target)
        {
            _activeTarget = target;

            SetButtonBorder(btnTargetBg1, target == "bg1");
            SetButtonBorder(btnTargetText, target == "text");

            string hex = target switch
            {
                "bg1" => _working.BgColor1,
                "text" => _working.TextColor,
                _ => "#FFFFFF"
            };

            if (TryParseColor(hex, out Color c))
                ColorToHsv(c, out _h, out _s, out _v);

            UpdatePickerFromHsv();
        }

        private void SetButtonBorder(Button btn, bool active)
        {
            var color = active
                ? Color.FromRgb(0x6B, 0x9D, 0xFF)
                : Color.FromRgb(0x55, 0x55, 0x55);
            btn.BorderBrush = new SolidColorBrush(color);
            btn.BorderThickness = new Thickness(active ? 2 : 1);
        }

        private void btnTarget_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
                SelectTarget(tag);
        }

        // ── 스와치 갱신 ──────────────────────────────────────────────
        private void UpdateSwatches()
        {
            SetSwatchColor(btnTargetBg1, _working.BgColor1);
            SetSwatchColor(btnTargetText, _working.TextColor);
        }

        private void SetSwatchColor(Button btn, string hex)
        {
            if (!TryParseColor(hex, out Color c)) return;
            var brush = new SolidColorBrush(c);
            var border = FindChildByNamePrefix(btn, "swatch");
            if (border != null) border.Background = brush;
        }

        private Border FindChildByNamePrefix(DependencyObject parent, string prefix)
        {
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is Border b && b.Name?.StartsWith(prefix) == true)
                    return b;
                var found = FindChildByNamePrefix(child, prefix);
                if (found != null) return found;
            }
            return null;
        }

        // ── HSV → UI 갱신 ────────────────────────────────────────────
        private void UpdatePickerFromHsv()
        {
            Color hueColor = HsvToColor(_h, 1.0, 1.0);
            rectHueBase.Fill = new SolidColorBrush(hueColor);

            double svW = svCanvas.ActualWidth > 0 ? svCanvas.ActualWidth : 340;
            double svH = 180.0;
            double cx = _s * svW - 6;
            double cy = (1 - _v) * svH - 6;
            Canvas.SetLeft(svCursor, Math.Clamp(cx, -6, svW - 6));
            Canvas.SetTop(svCursor, Math.Clamp(cy, -6, svH - 6));

            svCursor.Stroke = _v > 0.5 && _s < 0.5 ? Brushes.Black : Brushes.White;

            double hy = (_h / 360.0) * 180 - 1.5;
            Canvas.SetTop(hueCursor, Math.Clamp(hy, 0, 177));

            Color current = HsvToColor(_h, _s, _v);
            _suppressHexUpdate = true;
            txtHex.Text = ColorToHex(current);
            _suppressHexUpdate = false;

            colorPreview.Background = new SolidColorBrush(current);
            rectHueBase.Width = svW;
        }

        // ── SV Canvas 드래그 ─────────────────────────────────────────
        private void SvCanvas_Down(object sender, MouseButtonEventArgs e)
        {
            _svDragging = true;
            svCanvas.CaptureMouse();
            UpdateSvFromMouse(e.GetPosition(svCanvas));
        }

        private void SvCanvas_Move(object sender, MouseEventArgs e)
        {
            if (!_svDragging) return;
            UpdateSvFromMouse(e.GetPosition(svCanvas));
        }

        private void SvCanvas_Up(object sender, MouseButtonEventArgs e)
        {
            _svDragging = false;
            svCanvas.ReleaseMouseCapture();
        }

        private void UpdateSvFromMouse(Point pos)
        {
            double w = svCanvas.ActualWidth > 0 ? svCanvas.ActualWidth : 340;
            _s = Math.Clamp(pos.X / w, 0, 1);
            _v = Math.Clamp(1 - pos.Y / 180.0, 0, 1);
            CommitColor();
            UpdatePickerFromHsv();
        }

        // ── Hue Canvas 드래그 ─────────────────────────────────────────
        private void HueCanvas_Down(object sender, MouseButtonEventArgs e)
        {
            _hueDragging = true;
            hueCanvas.CaptureMouse();
            UpdateHueFromMouse(e.GetPosition(hueCanvas));
        }

        private void HueCanvas_Move(object sender, MouseEventArgs e)
        {
            if (!_hueDragging) return;
            UpdateHueFromMouse(e.GetPosition(hueCanvas));
        }

        private void HueCanvas_Up(object sender, MouseButtonEventArgs e)
        {
            _hueDragging = false;
            hueCanvas.ReleaseMouseCapture();
        }

        private void UpdateHueFromMouse(Point pos)
        {
            _h = Math.Clamp(pos.Y / 180.0 * 360.0, 0, 360);
            CommitColor();
            UpdatePickerFromHsv();
        }

        // ── Hex 직접 입력 ─────────────────────────────────────────────
        private void txtHex_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressHexUpdate) return;
            string hex = txtHex.Text.Trim();
            if (!hex.StartsWith("#")) hex = "#" + hex;
            if (hex.Length == 7 && TryParseColor(hex, out Color c))
            {
                colorPreview.Background = new SolidColorBrush(c);
            }
        }

        private void txtHex_LostFocus(object sender, RoutedEventArgs e)
        {
            string hex = txtHex.Text.Trim();
            if (!hex.StartsWith("#")) hex = "#" + hex;
            if (TryParseColor(hex, out Color c))
            {
                ColorToHsv(c, out _h, out _s, out _v);
                CommitColor();
                UpdatePickerFromHsv();
            }
            else
            {
                _suppressHexUpdate = true;
                txtHex.Text = ColorToHex(HsvToColor(_h, _s, _v));
                _suppressHexUpdate = false;
            }
        }

        // ── 현재 HSV를 working 설정에 반영 ──────────────────────────
        private void CommitColor()
        {
            string hex = ColorToHex(HsvToColor(_h, _s, _v));
            switch (_activeTarget)
            {
                case "bg1":
                    _working.BgColor1 = hex;
                    _working.BgColor2 = AutoBgColor2(hex);
                    break;
                case "text":
                    _working.TextColor = hex;
                    break;
            }
            UpdateSwatches();
        }

        // ── 체크박스 ──────────────────────────────────────────────────
        private void chkUseCustom_Changed(object sender, RoutedEventArgs e)
        {
            _working.UseCustom = chkUseCustom.IsChecked == true;
        }

        // ── 버튼 핸들러 ───────────────────────────────────────────────
        private void btnReset_Click(object sender, RoutedEventArgs e)
        {
            _working.UseCustom = false;
            _working.BgColor1 = "#1A1A2E";
            _working.BgColor2 = AutoBgColor2("#1A1A2E");
            _working.TextColor = "#FFFFFF";

            chkUseCustom.IsChecked = false;

            UpdateSwatches();
            SelectTarget("bg1");
        }

        private void btnOk_Click(object sender, RoutedEventArgs e)
        {
            txtHex_LostFocus(null, null);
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

        private void btnClose_Click(object sender, RoutedEventArgs e)
            => btnCancel_Click(sender, e);

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) btnCancel_Click(sender, e);
            else if (e.Key == Key.Enter) btnOk_Click(sender, e);
        }

        // ── HSV ↔ Color 변환 ─────────────────────────────────────────

        private static Color HsvToColor(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
            double m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromRgb(
                (byte)Math.Round((r + m) * 255),
                (byte)Math.Round((g + m) * 255),
                (byte)Math.Round((b + m) * 255));
        }

        private static void ColorToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max < 1e-6 ? 0 : d / max;
            if (d < 1e-6) { h = 0; return; }
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        private static string ColorToHex(Color c)
            => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        private static bool TryParseColor(string hex, out Color color)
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
    }
}