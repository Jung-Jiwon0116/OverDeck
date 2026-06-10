// =====================================================================
// MusicWidget.xaml.cs — 뮤직 위젯 동작 로직
// =====================================================================
// Windows SMTC(System Media Transport Controls)를 통해
// 현재 시스템에서 재생 중인 음악 정보를 읽어오고
// 재생/일시정지/이전곡/다음곡 명령을 전달하는 위젯.
//
// SMTC란?
//   Windows가 제공하는 표준 미디어 제어 인터페이스.
//   잠금 화면 미디어 표시, 키보드 미디어 키 등이 이 시스템을 사용한다.
//   Spotify 데스크탑 앱, Chrome/Edge/Firefox에서 재생 중인
//   YouTube Music 등 SMTC를 지원하는 모든 앱과 호환된다.
//
// [추가] 소스 선택 기능:
//   기존 GetCurrentSession()은 '가장 최근에 포커스된' 앱 세션 하나만 반환했다.
//   따라서 Spotify와 YouTube Music이 동시에 켜져 있으면 마지막으로 재생한
//   앱만 제어되는 문제가 있었다.
//
//   이번 업데이트에서 GetSessions()로 전체 세션 목록을 열거하고,
//   사용자가 [Spotify] / [YouTube Music] 버튼으로 선택한 소스의
//   세션만 골라 연결하도록 변경했다.
//
// 전체 동작 흐름:
//   1) InitializeSMTC() → SMTC 매니저 획득
//   2) GetSessions()에서 selectedSource에 맞는 세션을 검색 (FindSessionBySource)
//   3) 세션에서 곡 정보·앨범 아트·재생 상태 읽어와 UI 갱신
//   4) refreshTimer(1초)가 진행 바와 시간을 실시간 업데이트
//   5) 재생 앱 목록이 바뀌면 SessionsChanged 이벤트로 자동 세션 교체
// =====================================================================

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Widget_base1
{
    public partial class MusicWidget : WidgetBase
    {
        // ── 열거형 ────────────────────────────────────────────────────

        /// <summary>
        /// 사용자가 선택할 수 있는 미디어 소스.
        ///   Spotify: Spotify 데스크탑 앱
        ///   YouTube: 브라우저(Chrome/Edge/Firefox)의 YouTube Music 등
        /// </summary>
        private enum MediaSource { Spotify, YouTube }

        // ── 필드 ──────────────────────────────────────────────────────

        /// <summary>
        /// SMTC 세션 매니저.
        /// Windows 전체의 미디어 세션(재생 앱)을 관리하는 최상위 객체.
        /// RequestAsync()로 비동기 획득하며, 세션 변경 이벤트를 제공한다.
        /// nullable: 초기화 실패 시 null이 될 수 있음
        /// </summary>
        private GlobalSystemMediaTransportControlsSessionManager? smtcManager;

        /// <summary>
        /// 현재 연결된 미디어 세션 (selectedSource에 해당하는 앱의 세션).
        /// FindSessionBySource()가 선택된 소스의 세션을 찾아 설정한다.
        /// 해당 소스가 재생 중이 아니면 null.
        /// </summary>
        private GlobalSystemMediaTransportControlsSession? currentSession;

        /// <summary>
        /// 1초 간격 타이머 — 진행 바와 재생 시간을 실시간으로 갱신한다.
        /// DispatcherTimer를 사용하는 이유:
        ///   일반 Timer와 달리 WPF UI 스레드에서 직접 실행되므로
        ///   Dispatcher.Invoke 없이 UI 컨트롤에 바로 접근할 수 있다.
        /// </summary>
        private DispatcherTimer refreshTimer;

        /// <summary>
        /// 현재 재생 상태 캐시.
        /// true = 재생 중(Playing), false = 일시정지 또는 정지.
        /// btnPlayPause 버튼의 아이콘(▶/⏸)을 결정하는 데 사용한다.
        /// </summary>
        private bool isPlaying = false;

        // ── 부드러운 진행바 보간용 필드 ───────────────────────────────
        //
        // 설계 원칙:
        //   SMTC의 Position은 앱이 보고한 마지막 값(~1초 주기)이다.
        //   LastUpdatedTime은 "마지막 seek 시각"으로, 자연 재생 중엔 고정되므로
        //   sinceReport가 계속 커져 역행 버그를 유발한다 → 사용 금지.
        //
        //   대신: 매 250ms 틱마다 SMTC 위치를 직접 읽는다.
        //   값이 이전과 달라지면 그 순간을 기준점(_smtcBaseTime)으로 기록한다.
        //   표시값 = 기준점 위치 + (지금 - 기준점 시각) → 순방향 보간만 발생.
        //
        //   seek 후에는 앱이 처리하기 전까지 SMTC가 구 위치를 반환하므로
        //   _seekPendingUntil 동안 위치 감지를 억제한다.
        private TimeSpan _smtcBasePosition = TimeSpan.Zero; // 마지막으로 감지한 SMTC 위치
        private DateTime _smtcBaseTime = DateTime.MinValue; // 그 위치를 감지한 시각
        private TimeSpan _lastKnownDuration = TimeSpan.Zero;
        private bool _isPlayingForPrediction = false;
        private DateTime _seekPendingUntil = DateTime.MinValue; // seek 직후 위치 감지 억제

        /// <summary>
        /// 사용자가 현재 선택한 미디어 소스.
        /// 기본값: MediaSource.Spotify (위젯이 열릴 때 Spotify가 선택된 상태로 시작)
        /// 소스 선택 버튼(btnSourceSpotify / btnSourceYouTube) 클릭 시 변경된다.
        /// </summary>
        private MediaSource selectedSource = MediaSource.Spotify;

        // 테마 어센트 색상 — ApplyTheme에서 계산, UpdateSourceButtons에서 사용
        private SolidColorBrush _accentBrush;
        // 비활성 버튼 배경색 — 배경색에서 파생하여 배경과 어울리는 흐린 색
        private SolidColorBrush _inactiveBrush;

        // ── 생성자 ────────────────────────────────────────────────────

        /// <summary>
        /// 생성자 — UI 초기화, 소스 버튼 초기 상태 설정, 타이머 시작, SMTC 초기화를 수행한다.
        /// </summary>
        public MusicWidget()
        {
            InitializeComponent(); // MusicWidget.xaml UI 컴포넌트 초기화

            // ── 소스 선택 버튼 초기 상태 설정 ─────────────────────
            // 기본값이 Spotify이므로 Spotify 버튼을 녹색으로 강조 표시
            UpdateSourceButtons();

            // ── refreshTimer 설정 ──────────────────────────────────
            // 1초마다 RefreshTimer_Tick을 호출하여 진행 바와 시간 갱신
            refreshTimer = new DispatcherTimer();
            refreshTimer.Interval = TimeSpan.FromMilliseconds(250);
            refreshTimer.Tick += RefreshTimer_Tick;
            refreshTimer.Start(); // 즉시 시작 (첫 Tick은 250ms 후)

            // ── 창 닫힘 이벤트 등록 ────────────────────────────────
            // 위젯이 닫힐 때 MusicWidget_Closed를 호출하여
            // 타이머 정지 및 이벤트 구독 해제(메모리 누수 방지)
            this.Closed += MusicWidget_Closed;

            // ── SMTC 초기화 ────────────────────────────────────────
            // async void 메서드 — 결과를 기다리지 않고 백그라운드에서 초기화
            // 초기화가 완료되면 자동으로 현재 재생 중인 곡 정보가 표시됨
            InitializeSMTC();
        }

        // ── SMTC 초기화 ───────────────────────────────────────────────

        /// <summary>
        /// SMTC 세션 매니저를 비동기로 획득하고 현재 세션을 연결한다.
        ///
        /// async void를 사용하는 이유:
        ///   생성자에서 호출되므로 Task를 반환할 수 없다.
        ///   실패 시 예외를 catch하여 UI에 오류 메시지를 표시한다.
        ///
        /// [추가] SessionsChanged 이벤트 구독:
        ///   기존 CurrentSessionChanged는 '포커스된' 세션 변경만 감지했다.
        ///   SessionsChanged는 세션 목록 자체의 변화(앱 시작/종료)를 감지하므로
        ///   선택한 소스(예: Spotify)가 새로 재생을 시작하거나 종료될 때도 반응할 수 있다.
        /// </summary>
        private async void InitializeSMTC()
        {
            try
            {
                // OS로부터 SMTC 세션 매니저 획득 (비동기 대기)
                smtcManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

                // 포커스된 재생 앱이 바뀔 때 알림 (예: Spotify → Chrome 전환)
                smtcManager.CurrentSessionChanged += SmtcManager_CurrentSessionChanged;

                // 세션 목록 자체가 바뀔 때 알림 (예: Spotify 앱 새로 실행·종료)
                // CurrentSessionChanged와 달리, 앱이 완전히 새로 켜지거나 꺼질 때 발생한다.
                smtcManager.SessionsChanged += SmtcManager_SessionsChanged;

                // selectedSource에 맞는 세션 찾기
                UpdateCurrentSession();

                // 현재 세션의 곡 정보·앨범 아트·재생 상태를 UI에 표시
                await UpdateMediaInfoAsync();
            }
            catch
            {
                // 권한 거부, WinRT API 미지원 환경 등 예외 처리
                // 앱 전체 종료 없이 위젯만 오류 상태로 남긴다
                txtTitle.Text = "SMTC 초기화 실패";
            }
        }

        // ── 소스 선택 버튼 ────────────────────────────────────────────

        /// <summary>
        /// [Spotify] 버튼 클릭 — 미디어 소스를 Spotify로 전환한다.
        ///
        /// 처리 순서:
        ///   1) selectedSource를 Spotify로 변경
        ///   2) 버튼 강조 상태 갱신 (Spotify 버튼 녹색, YouTube 버튼 회색)
        ///   3) Spotify 세션으로 교체
        ///   4) 새 세션의 곡 정보를 UI에 반영
        /// </summary>
        private async void btnSourceSpotify_Click(object sender, RoutedEventArgs e)
        {
            selectedSource = MediaSource.Spotify;
            UpdateSourceButtons();        // 버튼 강조 상태 갱신
            UpdateCurrentSession();       // Spotify 세션으로 교체
            await UpdateMediaInfoAsync(); // 곡 정보 갱신
        }

        /// <summary>
        /// [YouTube Music] 버튼 클릭 — 미디어 소스를 YouTube(브라우저)로 전환한다.
        ///
        /// 처리 순서:
        ///   1) selectedSource를 YouTube로 변경
        ///   2) 버튼 강조 상태 갱신 (YouTube 버튼 녹색, Spotify 버튼 회색)
        ///   3) 브라우저 세션으로 교체
        ///   4) 새 세션의 곡 정보를 UI에 반영
        /// </summary>
        private async void btnSourceYouTube_Click(object sender, RoutedEventArgs e)
        {
            selectedSource = MediaSource.YouTube;
            UpdateSourceButtons();        // 버튼 강조 상태 갱신
            UpdateCurrentSession();       // 브라우저 세션으로 교체
            await UpdateMediaInfoAsync(); // 곡 정보 갱신
        }

        /// <summary>
        /// 소스 선택 버튼의 배경색을 현재 selectedSource에 맞게 갱신한다.
        ///
        /// 선택된 버튼: #1DB954 (Spotify 녹색) — 활성 상태 강조
        /// 미선택 버튼: #333333 (어두운 회색) — 비활성 상태
        ///
        /// 호출해야 하는 시점:
        ///   - 생성자에서 초기 상태 설정 시 (기본값 Spotify 강조)
        ///   - 소스 선택 버튼 클릭 후 selectedSource 변경 시
        /// </summary>
        private void UpdateSourceButtons()
        {
            // 테마 적용 전(위젯 첫 로드 직후)에는 기본 색상 사용
            var active = _accentBrush ?? new SolidColorBrush(Color.FromRgb(0x1D, 0xB9, 0x54));
            var inactive = _inactiveBrush ?? new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A));

            btnSourceSpotify.Background = selectedSource == MediaSource.Spotify
                ? active : inactive;

            btnSourceYouTube.Background = selectedSource == MediaSource.YouTube
                ? active : inactive;
        }

        // ── 테마 적용 override ────────────────────────────────────────

        public override void ApplyTheme(ThemeSettings theme)
        {
            base.ApplyTheme(theme);

            Color baseColor;
            try
            {
                baseColor = theme.UseCustom
                    ? (Color)ColorConverter.ConvertFromString(theme.BgColor1)
                    : App.WallpaperColor1;
            }
            catch { baseColor = App.WallpaperColor1; }

            _accentBrush = new SolidColorBrush(CalcAccent(baseColor));
            _inactiveBrush = new SolidColorBrush(CalcInactive(baseColor));

            txtNowPlaying.Foreground = _accentBrush;
            progressFill.Background = _accentBrush;
            UpdateSourceButtons();
        }

        // HSL 변환: RGB → H[0,360) S[0,1] L[0,1]
        private static void ColorToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            double delta = max - min;
            if (delta < 1e-10) { h = 0; s = 0; return; }
            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
            if (max == r) h = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g) h = 60.0 * ((b - r) / delta + 2.0);
            else h = 60.0 * ((r - g) / delta + 4.0);
            if (h < 0) h += 360.0;
        }

        // HSL 변환: H[0,360) S[0,1] L[0,1] → RGB Color
        private static Color HslToColor(double h, double s, double l)
        {
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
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

        // 배경색의 색상(Hue)을 유지하면서 어둔/밝은 배경 모두에서 잘 보이는 어센트 색 계산.
        // 어두운 배경 → 밝고 선명한 액센트 / 밝은 배경 → 어둡고 선명한 액센트
        private static Color CalcAccent(Color bg)
        {
            ColorToHsl(bg, out double h, out double s, out double l);

            bool isNeutral = s < 0.12; // 채도가 낮으면 기본 색상(파란 계열) 사용
            double accentH = isNeutral ? 220.0 : h;
            double accentS = isNeutral ? 0.65 : Math.Max(s, 0.65);
            double accentL = l < 0.45 ? 0.72 : 0.30; // 어두운 배경엔 밝게, 밝은 배경엔 어둡게

            return HslToColor(accentH, accentS, accentL);
        }

        // 비활성 버튼 색: 배경과 같은 색조를 유지하되 채도를 낮추고 명도를 살짝 달리 함
        private static Color CalcInactive(Color bg)
        {
            ColorToHsl(bg, out double h, out double s, out double l);
            double inactiveL = l < 0.45
                ? Math.Max(l + 0.12, 0.18)  // 어두운 배경: 조금 밝게 (최소 18%)
                : Math.Min(l - 0.10, 0.65); // 밝은 배경: 조금 어둡게 (최대 65%)
            return HslToColor(h, s * 0.40, inactiveL);
        }

        // ── 세션 변경 이벤트 핸들러 ───────────────────────────────────

        /// <summary>
        /// 포커스된 재생 앱이 바뀔 때 SMTC 매니저가 호출하는 이벤트 핸들러.
        /// 예) Spotify에서 Chrome YouTube Music으로 포커스가 이동하는 경우.
        ///
        /// Dispatcher.Invoke를 쓰는 이유:
        ///   SMTC 이벤트는 백그라운드 스레드에서 발생한다.
        ///   WPF UI 컨트롤은 UI 스레드에서만 수정할 수 있으므로
        ///   Dispatcher.Invoke로 UI 스레드에서 실행되도록 전환한다.
        ///   (UI 스레드 위반 시 InvalidOperationException 발생)
        /// </summary>
        private void SmtcManager_CurrentSessionChanged(
            GlobalSystemMediaTransportControlsSessionManager sender,
            CurrentSessionChangedEventArgs args)
        {
            Dispatcher.Invoke(() =>
            {
                // 현재 세션이 아직 목록에 있으면(유효) 포커스 변경에 의한 자동 전환을 차단한다.
                // 예) YouTube Music 재생 중 Spotify 웹이 포커스를 가져가도 유지.
                if (IsCurrentSessionInList()) return;
                UpdateCurrentSession();
                _ = UpdateMediaInfoAsync();
            });
        }

        /// <summary>
        /// 세션 목록이 바뀔 때(앱 시작·종료) SMTC 매니저가 호출하는 이벤트 핸들러.
        ///
        /// CurrentSessionChanged와의 차이:
        ///   CurrentSessionChanged: 포커스(활성) 세션이 바뀔 때만 발생
        ///   SessionsChanged:       세션 목록 자체가 추가/제거될 때 발생
        ///                          → 선택한 소스가 새로 켜지거나 꺼질 때도 감지 가능
        /// </summary>
        private void SmtcManager_SessionsChanged(
            GlobalSystemMediaTransportControlsSessionManager sender,
            SessionsChangedEventArgs args)
        {
            Dispatcher.Invoke(() =>
            {
                // 현재 세션이 아직 목록에 있으면 다른 소스(Spotify 웹 등)가 새로 추가되어도
                // 현재 소스(YouTube Music 등)를 그대로 유지한다.
                // 현재 세션이 사라진 경우에만 새 세션을 탐색한다.
                if (IsCurrentSessionInList()) return;
                UpdateCurrentSession();
                _ = UpdateMediaInfoAsync();
            });
        }

        /// <summary>
        /// currentSession이 SMTC 세션 목록에 아직 존재하는지 확인한다.
        /// Spotify 웹처럼 같은 브라우저에서 실행되는 다른 소스가 추가될 때
        /// 자동으로 세션이 교체되는 것을 방지하는 데 사용된다.
        /// </summary>
        private bool IsCurrentSessionInList()
        {
            if (currentSession == null) return false;
            try
            {
                var sessions = smtcManager?.GetSessions();
                if (sessions == null) return false;
                foreach (var s in sessions)
                    if (s == currentSession) return true;
                return false;
            }
            catch { return false; }
        }

        // ── 현재 세션 교체 ────────────────────────────────────────────

        /// <summary>
        /// 이전 세션의 이벤트 구독을 해제하고,
        /// selectedSource에 맞는 새 세션에 이벤트를 구독한다.
        ///
        /// [변경점]
        ///   기존: smtcManager.GetCurrentSession() — 포커스된 앱 세션 반환
        ///   변경: FindSessionBySource(selectedSource) — 선택한 소스의 세션 반환
        ///
        /// 이벤트 구독 해제가 필요한 이유:
        ///   기존 세션 객체에 이벤트가 구독된 채로 방치하면
        ///   GC가 객체를 회수하지 못해 메모리 누수가 발생한다.
        ///
        /// 처리 순서:
        ///   1) 이전 세션이 있으면 이벤트 해제
        ///   2) selectedSource에 해당하는 세션 찾기 (없으면 null)
        ///   3) 새 세션이 있으면 이벤트 구독
        /// </summary>
        private void UpdateCurrentSession()
        {
            // ── 1) 이전 세션 이벤트 해제 ──────────────────────────
            if (currentSession != null)
            {
                currentSession.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
                currentSession.PlaybackInfoChanged -= Session_PlaybackInfoChanged;
            }

            // ── 2) selectedSource에 맞는 세션 찾기 ────────────────
            // 해당 소스가 재생 중이 아니면 null 반환 → "재생 중인 음악 없음" 표시
            currentSession = FindSessionBySource(selectedSource);

            // ── 3) 새 세션 이벤트 구독 ────────────────────────────
            if (currentSession != null)
            {
                currentSession.MediaPropertiesChanged += Session_MediaPropertiesChanged;
                currentSession.PlaybackInfoChanged += Session_PlaybackInfoChanged;
            }
        }

        // ── 소스별 세션 검색 ──────────────────────────────────────────

        /// <summary>
        /// 현재 활성화된 모든 SMTC 세션 중에서 source에 해당하는 세션을 찾아 반환한다.
        ///
        /// GetSessions()란?
        ///   GetCurrentSession(): 포커스된 앱 세션 하나만 반환
        ///   GetSessions():       SMTC에 등록된 모든 앱의 세션 목록 반환
        ///                        Spotify와 Chrome이 동시에 재생 중이면 둘 다 포함
        ///
        /// SourceAppUserModelId로 앱 판별:
        ///   Spotify  → "Spotify" 포함 (예: "Spotify.exe")
        ///   YouTube  → "chrome" / "msedge" / "firefox" 포함
        ///   StringComparison.OrdinalIgnoreCase: 대소문자 구분 없이 비교
        ///
        /// 반환값: 일치하는 세션을 찾으면 해당 세션, 없으면 null
        /// </summary>
        private GlobalSystemMediaTransportControlsSession? FindSessionBySource(MediaSource source)
        {
            // 세션 매니저가 아직 초기화되지 않았으면 null 반환
            var sessions = smtcManager?.GetSessions();
            if (sessions == null) return null;

            foreach (var session in sessions)
            {
                string appId = session.SourceAppUserModelId ?? "";

                switch (source)
                {
                    case MediaSource.Spotify:
                        if (appId.Contains("Spotify", StringComparison.OrdinalIgnoreCase))
                            return session;
                        break;

                    case MediaSource.YouTube:
                        // Chrome, Edge, Firefox 모두 YouTube Music을 재생할 수 있으므로 셋 다 포함
                        if (appId.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                            appId.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
                            appId.Contains("firefox", StringComparison.OrdinalIgnoreCase))
                            return session;
                        break;
                }
            }

            return null; // 해당 소스의 세션 없음 (앱이 꺼져 있거나 재생 중이 아님)
        }

        /// <summary>
        /// 현재 세션에서 곡이 바뀔 때 발생하는 이벤트 핸들러.
        /// (예: 다음 곡 재생, 플레이리스트 변경)
        /// 백그라운드 스레드에서 발생하므로 Dispatcher.Invoke로 UI 스레드 전환.
        /// </summary>
        private void Session_MediaPropertiesChanged(
            GlobalSystemMediaTransportControlsSession sender,
            MediaPropertiesChangedEventArgs args)
        {
            // async lambda로 UpdateMediaInfoAsync를 UI 스레드에서 실행
            Dispatcher.Invoke(async () => await UpdateMediaInfoAsync());
        }

        /// <summary>
        /// 재생 상태(Playing/Paused/Stopped)가 바뀔 때 발생하는 이벤트 핸들러.
        /// 재생↔일시정지 버튼 아이콘(▶/⏸)을 즉시 갱신한다.
        /// 백그라운드 스레드에서 발생하므로 Dispatcher.Invoke로 UI 스레드 전환.
        /// </summary>
        private void Session_PlaybackInfoChanged(
            GlobalSystemMediaTransportControlsSession sender,
            PlaybackInfoChangedEventArgs args)
        {
            Dispatcher.Invoke(UpdatePlaybackState);
        }

        // ── 곡 정보 업데이트 ──────────────────────────────────────────

        /// <summary>
        /// 현재 세션에서 곡 제목·아티스트·앨범 아트·재생 앱 이름을 읽어 UI에 표시한다.
        ///
        /// 전체 흐름:
        ///   1) 세션이 없으면 "재생 중인 음악 없음"을 표시하고 반환
        ///   2) TryGetMediaPropertiesAsync()로 곡 제목과 아티스트 가져옴
        ///   3) SourceAppUserModelId로 재생 앱 판별 (Spotify / 브라우저 / 기타)
        ///   4) 앨범 아트 Thumbnail이 있으면 이미지 로드, 없으면 기본 ♪ 아이콘 표시
        ///   5) UpdatePlaybackState() 호출하여 버튼 아이콘 동기화
        /// </summary>
        private async Task UpdateMediaInfoAsync()
        {
            // ── 세션 없음: UI를 빈 상태로 초기화 ─────────────────
            if (currentSession == null)
            {
                txtTitle.Text = "재생 중인 음악 없음";
                txtArtist.Text = "-";
                txtSource.Text = "";
                imgAlbumArt.Source = null;
                txtNoArt.Visibility = Visibility.Visible; // ♪ 기본 아이콘 표시
                UpdatePlaybackState();  // 버튼을 ▶로 초기화
                UpdateTitleMarquee();
                return;
            }

            try
            {
                // ── 곡 제목·아티스트 가져오기 ──────────────────────
                // TryGetMediaPropertiesAsync(): 실패 시 null 반환 (예외 대신)
                var props = await currentSession.TryGetMediaPropertiesAsync();
                txtTitle.Text = string.IsNullOrEmpty(props?.Title) ? "알 수 없음" : props.Title;
                txtArtist.Text = string.IsNullOrEmpty(props?.Artist) ? "-" : props.Artist;

                // ── 재생 앱 판별 ────────────────────────────────────
                // SourceAppUserModelId: 재생 앱의 고유 ID (Application User Model ID)
                // 예) Spotify: "Spotify.exe" 포함
                //     Chrome:  "chrome.exe" 포함
                //     Edge:    "msedge.exe" 포함
                string appId = currentSession.SourceAppUserModelId ?? "";
                if (appId.Contains("Spotify", StringComparison.OrdinalIgnoreCase))
                    txtSource.Text = "Spotify";
                else if (appId.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                         appId.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
                         appId.Contains("firefox", StringComparison.OrdinalIgnoreCase))
                    txtSource.Text = "브라우저 (YouTube Music 등)";
                else
                    // 알 수 없는 앱: ID를 그대로 표시 (빈 문자열이면 공백 처리)
                    txtSource.Text = appId.Length > 0 ? appId : "";

                // ── 앨범 아트 로드 ──────────────────────────────────
                // Thumbnail: IRandomAccessStreamReference 타입 (WinRT 스트림 참조)
                if (props?.Thumbnail != null)
                {
                    try
                    {
                        // 스트림 열기 (IRandomAccessStreamWithContentType 반환)
                        var stream = await props.Thumbnail.OpenReadAsync();

                        // ── WinRT 스트림 → byte[] → MemoryStream 변환 ──
                        // AsStream() 확장 메서드가 이 환경에서 사용 불가하므로
                        // DataReader를 통해 바이트 배열로 직접 읽어온다.
                        var buffer = new byte[stream.Size];
                        using (var dr = new Windows.Storage.Streams.DataReader(stream))
                        {
                            // stream.Size 바이트만큼 DataReader 내부 버퍼에 로드
                            await dr.LoadAsync((uint)stream.Size);
                            // 내부 버퍼에서 byte[] 배열로 복사
                            dr.ReadBytes(buffer);
                        }

                        // ── BitmapImage에 이미지 데이터 설정 ───────────
                        var bmp = new BitmapImage();
                        bmp.BeginInit(); // 초기화 시작 (Begin/EndInit 사이에 속성 설정)
                        bmp.CacheOption = BitmapCacheOption.OnLoad; // 스트림 닫아도 이미지 유지
                        bmp.StreamSource = new System.IO.MemoryStream(buffer);
                        bmp.EndInit();   // 초기화 완료 (이때 실제 디코딩 수행)

                        // Freeze(): 이미지를 불변 상태로 만들어 다른 스레드에서도 안전하게 접근
                        // (Freeze하지 않으면 다른 스레드에서 접근 시 InvalidOperationException)
                        bmp.Freeze();

                        imgAlbumArt.Source = bmp;
                        txtNoArt.Visibility = Visibility.Collapsed; // ♪ 기본 아이콘 숨김
                    }
                    catch
                    {
                        // 앨범 아트 로드 실패 시 기본 ♪ 아이콘으로 폴백
                        imgAlbumArt.Source = null;
                        txtNoArt.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    // Thumbnail이 null인 경우 (앨범 아트 없음)
                    imgAlbumArt.Source = null;
                    txtNoArt.Visibility = Visibility.Visible;
                }

                // 곡 정보 갱신 후 재생 상태(▶/⏸)도 동기화 (내부에서 예측 기준점도 갱신)
                UpdatePlaybackState();
                UpdateTitleMarquee();
            }
            catch
            {
                // 미디어 속성 읽기 실패 시 부분 오류 표시
                txtTitle.Text = "정보 없음";
                txtArtist.Text = "-";
            }
        }

        // ── 재생 상태 업데이트 ────────────────────────────────────────

        /// <summary>
        /// 현재 세션의 재생 상태를 읽어 버튼 아이콘과 isPlaying 필드를 갱신한다.
        ///
        /// PlaybackStatus 열거형:
        ///   Playing → 재생 중 → 버튼을 ⏸ (일시정지 아이콘)으로
        ///   Paused  → 일시정지 → 버튼을 ▶ (재생 아이콘)으로
        ///   Stopped → 정지 → 버튼을 ▶으로
        /// </summary>
        private void UpdatePlaybackState()
        {
            if (currentSession == null)
            {
                btnPlayPause.Content = "▶"; // 세션 없음 → 재생 아이콘으로 초기화
                isPlaying = false;
                return;
            }

            // GetPlaybackInfo(): 현재 재생 상태 정보 가져오기
            var info = currentSession.GetPlaybackInfo();

            // PlaybackStatus가 Playing인 경우에만 isPlaying = true
            isPlaying = info?.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            _isPlayingForPrediction = isPlaying;

            // 재생 상태 변경 시 현재 SMTC 위치로 기준점 초기화
            if (currentSession != null)
            {
                try
                {
                    var tl = currentSession.GetTimelineProperties();
                    if (tl != null && (tl.EndTime - tl.StartTime).TotalSeconds > 0)
                    {
                        _smtcBasePosition = tl.Position - tl.StartTime;
                        _smtcBaseTime = DateTime.UtcNow;
                        _lastKnownDuration = tl.EndTime - tl.StartTime;
                    }
                }
                catch { }
            }

            // 재생 중이면 ⏸(일시정지), 아니면 ▶(재생) 아이콘 표시
            btnPlayPause.Content = isPlaying ? "⏸" : "▶";
        }

        // ── 타이머 틱 (1초마다 실행) ─────────────────────────────────

        /// <summary>
        /// 250ms마다 진행 바와 재생 시간을 갱신하는 타이머 콜백.
        ///
        /// 매 틱마다 SMTC 위치를 직접 읽고, 값이 바뀐 순간을 기준점으로 삼아
        /// 벽시계 경과 시간으로 보간한다.
        /// LastUpdatedTime은 "seek 시각"이라 자연 재생 중엔 고정되어 있으므로
        /// 사용하지 않는다 (사용 시 sinceReport가 계속 커져 역행 버그 유발).
        /// </summary>
        private void RefreshTimer_Tick(object? sender, EventArgs e)
        {
            // ── 세션 없음: 선택한 소스가 켜졌는지 재시도 ─────────
            if (currentSession == null)
            {
                UpdateCurrentSession();
                if (currentSession != null) _ = UpdateMediaInfoAsync();
                return;
            }

            try
            {
                var tl = currentSession.GetTimelineProperties();
                if (tl == null) return;

                var duration = tl.EndTime - tl.StartTime;
                if (duration.TotalSeconds <= 0) return;
                _lastKnownDuration = duration;

                var rawPos = tl.Position - tl.StartTime;

                // ── SMTC 위치 변경 감지 → 기준점 갱신 ────────────
                // seek 직후에는 앱이 처리하기 전 구 위치를 반환하므로
                // _seekPendingUntil 동안 감지를 억제한다.
                bool seekPending = DateTime.UtcNow < _seekPendingUntil;
                if (!seekPending && rawPos != _smtcBasePosition)
                {
                    _smtcBasePosition = rawPos;
                    _smtcBaseTime = DateTime.UtcNow;
                }

                // ── 예측: 기준점 + 벽시계 경과 시간 ─────────────
                TimeSpan predicted = _smtcBasePosition;
                if (_isPlayingForPrediction && _smtcBaseTime != DateTime.MinValue)
                {
                    predicted += DateTime.UtcNow - _smtcBaseTime;
                    if (predicted > _lastKnownDuration) predicted = _lastKnownDuration;
                    if (predicted < TimeSpan.Zero) predicted = TimeSpan.Zero;
                }

                // ── UI 갱신 ────────────────────────────────────────
                txtPosition.Text = FormatTime(predicted);
                txtDuration.Text = FormatTime(_lastKnownDuration);

                double ratio = predicted.TotalSeconds / _lastKnownDuration.TotalSeconds;
                progressFill.Width = progressContainer.ActualWidth * Math.Clamp(ratio, 0, 1);
            }
            catch { }
        }

        // ── 시간 포맷 변환 ────────────────────────────────────────────

        /// <summary>
        /// TimeSpan을 "분:초" 형식 문자열로 변환한다.
        /// 예) TimeSpan(0, 2, 34) → "2:34"
        ///     TimeSpan(1, 5, 09) → "65:09" (1시간 5분 = 65분으로 표시)
        ///
        /// D2: 두 자리 강제 포맷 (초가 9이면 "9" 대신 "09"로 표시)
        /// </summary>
        private static string FormatTime(TimeSpan t)
            => $"{(int)t.TotalMinutes}:{t.Seconds:D2}";

        // ── 재생 컨트롤 버튼 이벤트 핸들러 ──────────────────────────

        /// <summary>
        /// [▶/⏸] 버튼 클릭 — 현재 재생 상태에 따라 재생 또는 일시정지 명령 전송.
        ///
        /// async void를 사용하는 이유:
        ///   이벤트 핸들러는 반환 타입이 void여야 하므로 Task 반환 불가.
        ///   await를 사용하기 위해 async void 패턴을 사용한다.
        ///
        /// TryPauseAsync/TryPlayAsync:
        ///   "Try" 접두사: 실패해도 예외를 던지지 않고 false를 반환함
        /// </summary>
        private async void btnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (currentSession == null) return;
            if (isPlaying) await currentSession.TryPauseAsync(); // 재생 중 → 일시정지
            else await currentSession.TryPlayAsync();  // 정지 중 → 재생
        }

        /// <summary>
        /// [⏮] 이전 곡 버튼 — 현재 앱에 이전 트랙 명령을 전송한다.
        /// 이전 트랙이 없으면 TrySkipPreviousAsync()가 조용히 실패한다.
        /// </summary>
        private async void btnPrev_Click(object sender, RoutedEventArgs e)
        {
            if (currentSession == null) return;
            await currentSession.TrySkipPreviousAsync();
        }

        /// <summary>
        /// [⏭] 다음 곡 버튼 — 현재 앱에 다음 트랙 명령을 전송한다.
        /// 다음 트랙이 없으면 TrySkipNextAsync()가 조용히 실패한다.
        /// </summary>
        private async void btnNext_Click(object sender, RoutedEventArgs e)
        {
            if (currentSession == null) return;
            await currentSession.TrySkipNextAsync();
        }

        /// <summary>
        /// [✕] 닫기 버튼 — 위젯 창을 닫는다.
        /// this.Close()가 Closed 이벤트를 발생시켜 MusicWidget_Closed가 자동 호출됨.
        /// </summary>
        private void btnClose_Click(object sender, RoutedEventArgs e) => this.Close();

        // ── 진행 바 클릭 탐색 ─────────────────────────────────────────

        private async void progressContainer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (currentSession == null || _lastKnownDuration.TotalSeconds <= 0) return;

            var pos = e.GetPosition(progressContainer);
            double ratio = Math.Clamp(pos.X / progressContainer.ActualWidth, 0, 1);
            long seekTicks = (long)(_lastKnownDuration.TotalSeconds * ratio * TimeSpan.TicksPerSecond);

            try
            {
                await currentSession.TryChangePlaybackPositionAsync(seekTicks);
                // seek 결과를 즉시 기준점으로 설정
                _smtcBasePosition = TimeSpan.FromTicks(seekTicks);
                _smtcBaseTime = DateTime.UtcNow;
                // 앱이 seek를 처리해 SMTC를 갱신하기 전까지 구 위치 감지 억제
                _seekPendingUntil = DateTime.UtcNow.AddSeconds(1.5);
            }
            catch { }
        }

        // ── 제목 전광판(Marquee) 애니메이션 ──────────────────────────

        private void UpdateTitleMarquee()
        {
            // 기존 애니메이션 중지 및 위치 초기화
            titleTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            titleTranslate.X = 0;

            // 레이아웃 완료 후 실제 너비 측정 (Loaded 우선순위)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                titleTranslate.BeginAnimation(TranslateTransform.XProperty, null);
                titleTranslate.X = 0;

                double containerWidth = titleClipBorder.ActualWidth;
                if (containerWidth <= 1) return;

                // Canvas 자식은 부모 크기에 제한받지 않으므로 자연 너비가 그대로 반환됨
                txtTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double textWidth = txtTitle.DesiredSize.Width;

                if (textWidth <= containerWidth) return; // 짧은 제목: 스크롤 불필요

                double overflow = textWidth - containerWidth;
                double scrollSeconds = Math.Max(overflow / 50.0, 1.5); // 50px/s

                var anim = new DoubleAnimationUsingKeyFrames
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                // 시작 1.5초 정지 → 왼쪽 스크롤 → 끝 0.8초 정지 → 처음으로 순간이동 반복
                double t1 = 1.5;
                double t2 = t1 + scrollSeconds;
                double t3 = t2 + 0.8;
                anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0))));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(0,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t1))));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t2))));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t3))));

                titleTranslate.BeginAnimation(TranslateTransform.XProperty, anim);
            }));
        }

        // ── 음악 검색 링크 열기 ──────────────────────────────────────────

        private void OpenMusicLink_Click(object sender, MouseButtonEventArgs e)
        {
            string title = txtTitle.Text;
            if (string.IsNullOrEmpty(title)
                || title == "재생 중인 음악 없음"
                || title == "정보 없음"
                || title == "SMTC 초기화 실패"
                || title == "알 수 없음")
                return;

            string artist = (txtArtist.Text == "-" || string.IsNullOrEmpty(txtArtist.Text))
                ? "" : txtArtist.Text;
            string query = Uri.EscapeDataString($"{title} {artist}".Trim());

            var menu = new System.Windows.Controls.ContextMenu();

            var ytItem = new System.Windows.Controls.MenuItem
            {
                Header = "YouTube Music에서 검색"
            };
            ytItem.Click += (s, _) => OpenUrl($"https://music.youtube.com/search?q={query}");

            var amItem = new System.Windows.Controls.MenuItem
            {
                Header = "Apple Music에서 검색"
            };
            amItem.Click += (s, _) => OpenUrl($"https://music.apple.com/search?term={query}");

            menu.Items.Add(ytItem);
            menu.Items.Add(amItem);
            menu.PlacementTarget = sender as UIElement;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private static void OpenUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = url,
                        UseShellExecute = true
                    });
            }
            catch { }
        }

        // ── 창 닫힘 정리 ──────────────────────────────────────────────

        /// <summary>
        /// 위젯이 닫힐 때 자원을 정리하여 메모리 누수를 방지한다.
        ///
        /// 정리 순서:
        ///   1) refreshTimer 정지 — 이후 Tick이 발생하지 않도록
        ///   2) currentSession 이벤트 해제
        ///   3) smtcManager 이벤트 해제 (CurrentSessionChanged + SessionsChanged)
        ///
        /// smtcManager 해제 시 null 조건 연산자(?.)를 쓰지 않는 이유:
        ///   C#에서 이벤트 -= 연산자는 ?. 없이 명시적 null 체크를 해야 한다.
        ///   `smtcManager?.CurrentSessionChanged -= ...` 는 컴파일 오류 발생.
        /// </summary>
        private void MusicWidget_Closed(object? sender, EventArgs e)
        {
            // 1) 타이머 정지
            refreshTimer.Stop();

            // 2) 현재 세션 이벤트 해제
            if (currentSession != null)
            {
                currentSession.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
                currentSession.PlaybackInfoChanged -= Session_PlaybackInfoChanged;
            }

            // 3) SMTC 매니저 이벤트 해제
            if (smtcManager != null)
            {
                smtcManager.CurrentSessionChanged -= SmtcManager_CurrentSessionChanged;
                smtcManager.SessionsChanged -= SmtcManager_SessionsChanged; // [추가]
            }
        }
    }
}
