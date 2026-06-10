using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Widget_base1
{
    // 시계 위젯 클래스
    //
    // 05.13 변경: btnClose_Click 제거. 베이스가 닫기 버튼/단축키 자동 제공.
    public partial class ClockWidget : WidgetBase
    {
        private DispatcherTimer timer;

        // 생성자
        public ClockWidget()
        {
            InitializeComponent();
            StartClock();

            // 창이 닫힐 때 타이머 자동 정리
            this.Closed += ClockWidget_Closed;
        }

        // timer을 불러와서 기기 내에 시간과 동기화
        private void StartClock()
        {
            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += Timer_Tick;
            timer.Start();
            UpdateTime();
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            UpdateTime();
        }

        private void UpdateTime()
        {
            txtTime.Text = DateTime.Now.ToString("HH:mm:ss");
        }

        // 창 종료 시 타이머 완전 정리
        private void ClockWidget_Closed(object sender, EventArgs e)
        {
            if (timer != null)
            {
                timer.Stop();
                timer.Tick -= Timer_Tick;  // 이벤트 핸들러 제거 (참조 끊기)
                timer = null;
            }
        }
    }
}
