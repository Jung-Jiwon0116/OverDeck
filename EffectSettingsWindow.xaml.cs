using System.Windows;
using System.Windows.Input;

namespace Widget_base1
{
    public partial class EffectSettingsWindow : Window
    {
        public EffectSettingsWindow()
        {
            InitializeComponent();
            LoadCurrentSettings();
        }

        // ── 현재 설정 → 토글 UI에 반영 ──────────────────────────────

        private void LoadCurrentSettings()
        {
            var s = EffectSettings.Instance;
            togPress.IsChecked    = s.PressEffect;
            togIconPush.IsChecked = s.DesktopIconPush;
        }

        // ── 저장 ─────────────────────────────────────────────────────

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            var s = EffectSettings.Instance;
            s.PressEffect     = togPress.IsChecked    == true;
            s.DesktopIconPush = togIconPush.IsChecked == true;
            s.Save();

            // 런타임 적용: 다음 위젯이 열릴 때부터 반영됨
            // (이미 열려있는 위젯의 Hover/Press 효과는 재시작 시 적용)
            DialogResult = true;
            Close();
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        // ── 창 드래그 이동 ───────────────────────────────────────────

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                try { DragMove(); } catch { }
        }

        // ── 키보드 단축키 ────────────────────────────────────────────

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                btnSave_Click(sender, null);
                e.Handled = true;
            }
        }
    }
}
