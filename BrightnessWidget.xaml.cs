// =====================================================================
// BrightnessWidget.xaml.cs — 화면 밝기 조절 위젯 동작 로직
// =====================================================================
// BrightnessWidget.xaml의 코드 비하인드(Code-Behind) 파일.
// XAML이 화면 배치를 담당한다면, 이 파일은 실제 밝기 읽기/쓰기와
// UI 이벤트 처리를 담당한다.
//
// 핵심 역할:
//   1) 위젯 로드 시 현재 화면 밝기를 WMI로 읽어 슬라이더에 반영
//   2) 슬라이더 조작 시 WMI로 실제 화면 밝기 변경
//   3) 닫기 버튼 클릭 시 위젯 창 종료
//
// WMI(Windows Management Instrumentation)란?
//   Windows가 제공하는 시스템 관리 API.
//   하드웨어 정보 조회·제어에 사용되며, 화면 밝기도 WMI를 통해
//   접근할 수 있다. namespace "root\WMI"의 두 클래스를 사용한다.
//     - WmiMonitorBrightness        : 현재 밝기 값 조회 (읽기)
//     - WmiMonitorBrightnessMethods : 밝기 값 변경 (쓰기)
//
// 제한 사항:
//   내장 디스플레이(노트북)에서만 동작한다.
//   외부 모니터(HDMI/DP)는 드라이버가 WMI를 지원하지 않아
//   GetCurrentBrightness()가 -1을 반환하고 SetBrightness()는 무시된다.
// =====================================================================

using System;
using System.Management;   // WMI 관련 클래스 (ManagementObjectSearcher 등)
using System.Windows;
using System.Windows.Controls;

namespace Widget_base1
{
    public partial class BrightnessWidget : WidgetBase
    {
        /// <summary>
        /// 위젯이 완전히 로드된 이후인지 추적하는 플래그.
        ///
        /// 필요한 이유:
        ///   XAML이 초기화될 때 Slider의 Value가 기본값(50)으로 설정되면서
        ///   ValueChanged 이벤트가 자동으로 발생한다.
        ///   이 시점에는 아직 현재 실제 밝기를 읽어오지 않은 상태이므로
        ///   50%로 밝기가 바뀌어 버리는 문제가 생긴다.
        ///   _isLoaded = false 동안 ValueChanged를 무시하면 이 문제를 방지할 수 있다.
        /// </summary>
        private bool _isLoaded = false;

        /// <summary>
        /// 생성자 — XAML 컴포넌트를 초기화하고 Loaded 이벤트를 등록한다.
        ///
        /// InitializeComponent():
        ///   BrightnessWidget.xaml에 정의된 모든 컨트롤(슬라이더, 버튼 등)을
        ///   코드에서 사용할 수 있도록 객체로 생성·연결해 준다.
        ///
        /// Loaded 이벤트:
        ///   창이 화면에 완전히 나타난 직후 호출된다.
        ///   생성자에서 바로 WMI를 호출하면 창이 아직 준비되지 않아
        ///   슬라이더 업데이트가 반영되지 않을 수 있으므로
        ///   Loaded 이벤트 시점에 초기화하는 것이 안전하다.
        /// </summary>
        public BrightnessWidget()
        {
            InitializeComponent();
            Loaded += BrightnessWidget_Loaded;
        }

        // ── 초기화 ───────────────────────────────────────────────────────

        /// <summary>
        /// 위젯이 화면에 완전히 로드된 직후 호출된다.
        /// 현재 화면 밝기를 WMI로 읽어 슬라이더와 퍼센트 텍스트에 반영한다.
        ///
        /// GetCurrentBrightness()가 -1을 반환하는 경우:
        ///   WMI가 지원되지 않는 환경(외부 모니터 등)이므로
        ///   슬라이더를 기본값(50%)으로 그대로 두고 진행한다.
        ///
        /// _isLoaded = true:
        ///   초기화가 완료된 후에야 슬라이더 변경을 실제 밝기에 반영하도록
        ///   플래그를 활성화한다.
        /// </summary>
        private void BrightnessWidget_Loaded(object sender, RoutedEventArgs e)
        {
            int current = GetCurrentBrightness(); // WMI로 현재 밝기 읽기 (0~100, 실패 시 -1)

            if (current >= 0) // WMI 읽기 성공 시에만 슬라이더 값 업데이트
            {
                sliderBrightness.Value = current;          // 슬라이더 위치를 현재 밝기로 이동
                txtBrightnessValue.Text = $"{current}%";   // 퍼센트 텍스트도 동기화
            }

            _isLoaded = true; // 이후 슬라이더 변경은 실제 밝기 조절로 연결
        }

        // ── 이벤트 핸들러 ────────────────────────────────────────────────

        /// <summary>
        /// 슬라이더 값이 변경될 때마다 호출된다.
        /// 퍼센트 텍스트를 갱신하고 WMI로 실제 화면 밝기를 변경한다.
        ///
        /// _isLoaded 검사:
        ///   XAML 초기화 중에도 이 이벤트가 발생하므로
        ///   로드 완료 전에는 아무 작업도 하지 않고 즉시 반환한다.
        ///
        /// (int)e.NewValue:
        ///   Slider는 double 값을 사용하므로 WMI에 전달하기 위해 int로 변환.
        ///   소수점은 버려지지만 밝기 조절에서는 1% 단위로 충분하다.
        ///
        /// e.NewValue: 사용자가 이동한 후의 새 슬라이더 값 (0.0 ~ 100.0)
        /// </summary>
        private void sliderBrightness_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isLoaded) return; // 초기화 중 발생하는 이벤트는 무시

            int value = (int)e.NewValue;                   // double → int 변환
            txtBrightnessValue.Text = $"{value}%";         // 퍼센트 텍스트 실시간 갱신
            SetBrightness(value);                          // WMI로 실제 화면 밝기 변경
        }

        /// <summary>
        /// 닫기 버튼(✕) 클릭 시 호출된다.
        /// this.Close()를 호출하면 WidgetBase에 등록된 Closed 이벤트가 자동으로 발생하여
        /// MainWindow의 widgets 리스트에서도 이 위젯이 제거된다.
        /// </summary>
        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        // ── WMI 밝기 제어 ────────────────────────────────────────────────

        /// <summary>
        /// WMI를 통해 현재 화면 밝기 값을 읽어 반환한다.
        ///
        /// WMI 쿼리 구조:
        ///   namespace : "root\WMI"
        ///     → Windows 하드웨어 관리 정보가 모여 있는 WMI 네임스페이스
        ///   class     : WmiMonitorBrightness
        ///     → 연결된 디스플레이의 밝기 정보를 제공하는 WMI 클래스
        ///   property  : CurrentBrightness
        ///     → 현재 설정된 밝기 값 (byte 타입, 0~100)
        ///
        /// 캐스팅 순서 (byte)obj["CurrentBrightness"] → (int):
        ///   WMI 속성은 object 타입으로 반환되므로,
        ///   먼저 byte로 언박싱한 뒤 int로 넓혀서 반환한다.
        ///
        /// try-catch:
        ///   외부 모니터, 가상 머신, 구형 드라이버 환경에서는
        ///   WMI 클래스 자체가 존재하지 않아 예외가 발생할 수 있다.
        ///   예외를 조용히 잡고 -1을 반환하여 호출부에서 처리하게 한다.
        ///
        /// 반환값:
        ///   성공 시: 0~100 사이의 현재 밝기 정수값
        ///   실패 시: -1 (WMI 미지원 환경)
        /// </summary>
        private int GetCurrentBrightness()
        {
            try
            {
                // ManagementObjectSearcher: WMI 쿼리를 실행하는 클래스
                // using: 쿼리 완료 후 비관리 리소스(WMI 연결)를 즉시 해제
                using var searcher = new ManagementObjectSearcher(
                    "root\\WMI",                                         // WMI 네임스페이스
                    "SELECT CurrentBrightness FROM WmiMonitorBrightness" // WMI 쿼리 (SQL 유사 문법)
                );

                // searcher.Get(): 쿼리 결과 컬렉션 반환
                // 모니터가 여러 개일 수 있지만 첫 번째 모니터 값만 읽고 즉시 반환
                foreach (ManagementObject obj in searcher.Get())
                    return (int)(byte)obj["CurrentBrightness"]; // byte → int 변환 후 반환
            }
            catch { }  // WMI 미지원 환경에서 발생하는 예외를 조용히 무시

            return -1; // WMI 읽기 실패 시 -1 반환 → 슬라이더 기본값(50%) 유지
        }

        /// <summary>
        /// WMI를 통해 화면 밝기를 지정한 값으로 변경한다.
        ///
        /// WMI 쿼리 구조:
        ///   namespace : "root\WMI"
        ///   class     : WmiMonitorBrightnessMethods
        ///     → 밝기 변경 메서드를 제공하는 WMI 클래스
        ///     → WmiMonitorBrightness(읽기 전용)와 다른 클래스임에 주의
        ///
        /// InvokeMethod("WmiSetBrightness", args):
        ///   WMI 클래스의 메서드를 코드에서 호출하는 방법.
        ///   args[0] = uint.MaxValue : 밝기 변경을 유지할 시간(ms).
        ///                             uint.MaxValue(약 49일)로 설정하면 사실상 영구 적용된다.
        ///                             0으로 설정하면 잠깐만 변경되고 원래 값으로 복귀함.
        ///   args[1] = (byte)value   : 설정할 밝기 값 (0~100).
        ///                             WMI는 byte 타입을 요구하므로 int → byte 변환 필요.
        ///
        /// try-catch:
        ///   GetCurrentBrightness와 동일하게, WMI 미지원 환경에서
        ///   예외가 발생해도 앱이 죽지 않도록 조용히 무시한다.
        ///   (슬라이더는 움직이지만 실제 밝기는 바뀌지 않는 방식으로 graceful degradation)
        ///
        /// 매개변수:
        ///   value: 설정할 밝기 (0~100)
        /// </summary>
        private void SetBrightness(int value)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "root\\WMI",                                      // WMI 네임스페이스
                    "SELECT * FROM WmiMonitorBrightnessMethods"       // 밝기 제어 클래스 조회
                );

                foreach (ManagementObject obj in searcher.Get())
                {
                    obj.InvokeMethod("WmiSetBrightness", new object[]
                    {
                        uint.MaxValue, // 밝기 유지 시간: 사실상 영구 적용
                        (byte)value    // 설정할 밝기값 (int → byte 변환)
                    });
                }
            }
            catch { }  // WMI 미지원 환경에서 발생하는 예외를 조용히 무시
        }
    }
}
