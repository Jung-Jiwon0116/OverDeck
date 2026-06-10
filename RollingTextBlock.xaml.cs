using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Widget_base1
{
    /// <summary>
    /// 숫자/텍스트가 롤러처럼 굴러 내려오며 교체되는 UserControl.
    ///
    /// 기존 TextBlock을 이 컨트롤로 교체하고 UpdateValue()를 호출하면
    /// 위에서 아래로 슬라이드하는 스코어 롤러 효과가 적용된다.
    ///
    /// EffectSettings.DataUpdateEffect 가 false이면 즉시 텍스트를 교체한다.
    ///
    /// 로딩 아이콘 회전 예시 (C# 코드):
    ///   LoadingIconHelper.StartSpin(myIcon);         // 새로고침 시작 시
    ///   LoadingIconHelper.StopSpin(myIcon);          // 완료 후 서서히 감속
    /// </summary>
    public partial class RollingTextBlock : UserControl
    {
        // ── Text 의존성 프로퍼티 ──────────────────────────────────────

        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(nameof(Text), typeof(string),
                typeof(RollingTextBlock),
                new PropertyMetadata(string.Empty, OnTextChanged));

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((RollingTextBlock)d).UpdateValue((string)e.NewValue);
        }

        // ── 생성자 ──────────────────────────────────────────────────

        private bool _loaded = false;

        public RollingTextBlock()
        {
            InitializeComponent();
            Loaded += (s, e) =>
            {
                _loaded = true;
                txtCurrent.Text = Text;
            };
        }

        // ── 핵심 애니메이션 ──────────────────────────────────────────

        /// <summary>
        /// 텍스트를 롤러 애니메이션으로 교체한다.
        /// 새 값이 위에서 내려오고, 현재 값은 아래로 밀려 사라진다.
        /// </summary>
        public void UpdateValue(string newValue)
        {
            if (!_loaded || string.IsNullOrEmpty(txtCurrent.Text)
                || txtCurrent.Text == newValue)
            {
                if (txtCurrent != null) txtCurrent.Text = newValue;
                return;
            }

            double h = ActualHeight > 0 ? ActualHeight : 32;

            // txtNext: 화면 위에 배치 후 내려오며 나타남
            txtNext.Text    = newValue;
            txtNext.Opacity = 0;

            var nextTr = new TranslateTransform(0, -h);
            txtNext.RenderTransform = nextTr;

            // txtCurrent: 현재 위치에서 아래로 내려가며 사라짐
            var curTr = new TranslateTransform(0, 0);
            txtCurrent.RenderTransform = curTr;

            var dur  = new Duration(TimeSpan.FromMilliseconds(300));
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

            // ── 현재 값 퇴장 ──
            curTr.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, h, dur) { EasingFunction = ease });
            txtCurrent.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1, 0, dur));

            // ── 새 값 등장 ──
            nextTr.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-h, 0, dur) { EasingFunction = ease });

            var fadeIn = new DoubleAnimation(0, 1, dur);
            fadeIn.Completed += (_, _) =>
            {
                // 애니메이션 완료 후 정리: current가 새 값이 됨
                txtCurrent.Text     = newValue;
                txtCurrent.Opacity  = 1;
                txtCurrent.RenderTransform = null;
                txtNext.Opacity     = 0;
            };
            txtNext.BeginAnimation(OpacityProperty, fadeIn);
        }
    }

    // ══════════════════════════════════════════════════════════════
    // LoadingIconHelper — 새로고침 아이콘 회전 + 감속 정지
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 새로고침 버튼 아이콘(TextBlock/Image)에 회전 애니메이션을 붙이거나 제거한다.
    ///
    /// 사용 예:
    ///   LoadingIconHelper.StartSpin(txtRefreshIcon);   // 버튼 클릭 시
    ///   LoadingIconHelper.StopSpin(txtRefreshIcon);    // 데이터 수신 완료 시
    /// </summary>
    public static class LoadingIconHelper
    {
        /// <summary>아이콘이 360도 무한 회전을 시작한다.</summary>
        public static void StartSpin(UIElement element)
        {
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            var rotate = new RotateTransform(0);
            element.RenderTransform = rotate;

            var spin = new DoubleAnimation
            {
                From             = 0,
                To               = 360,
                Duration         = new Duration(TimeSpan.FromMilliseconds(900)),
                RepeatBehavior   = RepeatBehavior.Forever,
                EasingFunction   = null,
            };
            rotate.BeginAnimation(RotateTransform.AngleProperty, spin);
        }

        /// <summary>
        /// 현재 회전 각도에서 다음 360도 경계까지 서서히 감속하며 정지한다.
        /// EasingMode.EaseOut 으로 부드럽게 멈춘다.
        /// </summary>
        public static void StopSpin(UIElement element)
        {
            if (element.RenderTransform is not RotateTransform rotate) return;

            // 현재 각도를 읽어 가장 가까운 360 배수(정지 목표)로 보정
            double current = rotate.Angle % 360;
            double target  = current > 0 ? 360.0 : 0.0;

            var stop = new DoubleAnimation(current, target,
                new Duration(TimeSpan.FromMilliseconds(600)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior   = FillBehavior.Stop,
            };
            stop.Completed += (_, _) =>
            {
                rotate.Angle = 0;
                element.RenderTransform = null;
            };
            rotate.BeginAnimation(RotateTransform.AngleProperty, stop);
        }
    }
}
