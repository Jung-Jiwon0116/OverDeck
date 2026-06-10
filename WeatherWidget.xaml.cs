using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Windows.Devices.Geolocation;

namespace Widget_base1
{
    // 날씨 위젯 클래스
    public partial class WeatherWidget : WidgetBase
    {
        // HTTP 통신 객체
        private static readonly HttpClient _http = new HttpClient();

        // 자동 새로고침 타이머
        private DispatcherTimer _refreshTimer;

        // 날씨 코드 테이블
        private static readonly Dictionary<int, (string desc, string icon)> WeatherCodes = new()
        {
            { 0,  ("맑음",           "☀️") },
            { 1,  ("대체로 맑음",     "🌤") },
            { 2,  ("구름 조금",       "⛅") },
            { 3,  ("흐림",           "☁️") },
            { 45, ("안개",           "🌫") },
            { 48, ("짙은 안개",       "🌫") },
            { 51, ("약한 이슬비",     "🌦") },
            { 53, ("이슬비",         "🌦") },
            { 55, ("강한 이슬비",     "🌧") },
            { 61, ("약한 비",        "🌧") },
            { 63, ("비",            "🌧") },
            { 65, ("강한 비",        "🌧") },
            { 71, ("약한 눈",        "🌨") },
            { 73, ("눈",            "❄️") },
            { 75, ("강한 눈",        "❄️") },
            { 77, ("싸락눈",         "🌨") },
            { 80, ("소나기",         "🌦") },
            { 81, ("강한 소나기",     "🌧") },
            { 82, ("폭우",          "⛈") },
            { 85, ("눈 소나기",      "🌨") },
            { 86, ("강한 눈 소나기",  "🌨") },
            { 95, ("뇌우",          "⛈") },
            { 96, ("뇌우 + 우박",    "⛈") },
            { 99, ("강한 뇌우 + 우박","⛈") },
        };

        // 생성자
        public WeatherWidget()
        {
            InitializeComponent();

            // 위젯 로드 시 날씨 가져오기
            Loaded += async (s, e) =>
            {
                await FetchWeatherAsync();
            };

            // 10분마다 자동 새로고침
            _refreshTimer = new DispatcherTimer();
            _refreshTimer.Interval = TimeSpan.FromMinutes(10);

            _refreshTimer.Tick += async (s, e) =>
            {
                await FetchWeatherAsync();
            };

            _refreshTimer.Start();

            // 창 닫히면 타이머 종료
            Closed += (s, e) =>
            {
                _refreshTimer.Stop();
            };
        }

        // 현재 위치 가져오기
        private async Task<(double lat, double lon, string city)> GetLocationAsync()
        {
            try
            {
                // 위치 권한 요청
                var accessStatus = await Geolocator.RequestAccessAsync();

                // 권한 거부 시 서울 기본값 사용
                if (accessStatus != GeolocationAccessStatus.Allowed)
                {
                    return (37.5665, 126.9780, "서울");
                }

                // 위치 객체 생성
                Geolocator geolocator = new Geolocator();

                // 현재 위치 가져오기
                Geoposition position =
                    await geolocator.GetGeopositionAsync();

                double lat = position.Coordinate.Point.Position.Latitude;

                double lon = position.Coordinate.Point.Position.Longitude;

                // 현재 위치 사용 성공
                return (lat, lon, "현재 위치");
            }
            catch
            {
                // 실패 시 서울 기본값
                return (37.5665, 126.9780, "서울");
            }
        }

        // 날씨 정보 가져오기
        private async Task FetchWeatherAsync()
        {
            try
            {
                txtWeatherDesc.Text = "날씨 불러오는 중...";

                // 위치 가져오기
                var (lat, lon, city) = await GetLocationAsync();

                txtLocation.Text = city;

                // Open-Meteo API
                string url =
                    $"https://api.open-meteo.com/v1/forecast" +
                    $"?latitude={lat}" +
                    $"&longitude={lon}" +
                    $"&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code" +
                    $"&timezone=Asia%2FSeoul";

                string json = await _http.GetStringAsync(url);
                using JsonDocument doc = JsonDocument.Parse(json);
                var current = doc.RootElement.GetProperty("current");
                double temp = current.GetProperty("temperature_2m").GetDouble();
                double feels = current.GetProperty("apparent_temperature").GetDouble();
                int humidity = current.GetProperty("relative_humidity_2m").GetInt32();
                double wind = current.GetProperty("wind_speed_10m").GetDouble();
                int code = current.GetProperty("weather_code").GetInt32();
                var weather = WeatherCodes.ContainsKey(code) ? WeatherCodes[code] : ("알 수 없음", "🌡");

                // UI 출력
                txtWeatherIcon.Text = weather.Item2;
                txtTemperature.Text = $"{temp:F1}°C";
                txtWeatherDesc.Text = weather.Item1;
                txtFeelsLike.Text = $"체감온도 {feels:F1}°C";
                txtHumidity.Text = $"습도 {humidity}%";
                txtWind.Text = $"풍속 {wind:F1} m/s";
                txtUpdatedAt.Text = $"업데이트: {DateTime.Now:HH:mm}";
            }
            catch (Exception ex)
            {
                txtWeatherDesc.Text = "날씨 정보를 가져올 수 없습니다";
                txtUpdatedAt.Text = ex.Message;
            }
        }

        // 새로고침 버튼
        private async void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            btnRefresh.IsEnabled = false;
            await FetchWeatherAsync();
            btnRefresh.IsEnabled = true;
        }

        // 닫기 버튼
        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}