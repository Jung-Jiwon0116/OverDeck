using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Widget_base1
{
    public class TeamItem
    {
        public string Name { get; set; } = "";
        public string LogoUrl { get; set; } = "";
    }

    public class MatchInfo
    {
        public string Date { get; set; } = "";
        public string HomeTeam { get; set; } = "";
        public string AwayTeam { get; set; } = "";
        public string Score { get; set; } = "";
        public string Status { get; set; } = "";
        public string AwayLogo { get; set; } = "";
        public string HomeLogo { get; set; } = "";
        public DateTime MatchDateTime { get; set; } = DateTime.MinValue;
        // 네이버 스포츠 생중계 링크용 게임 ID
        public string NaverGameId { get; set; } = "";
    }

    public partial class SportsWidget : WidgetBase
    {
        private static readonly HttpClient _http = new HttpClient();

        // ── 로고 캐시 (앱 실행 중 유지) ─────────────────────────────
        private static readonly ConcurrentDictionary<string, BitmapImage?> _logoCache = new();

        // ── 경기 데이터 캐시 ─────────────────────────────────────────
        // 같은 팀을 다시 조회할 때 API 호출 없이 캐시된 결과를 즉시 표시하고
        // 백그라운드에서 갱신한다. 5분 이내 캐시는 그대로 사용.
        private static readonly Dictionary<string, List<MatchInfo>> _matchCache = new();
        private static readonly Dictionary<string, DateTime> _cacheTime = new();
        private static readonly TimeSpan CACHE_DURATION = TimeSpan.FromMinutes(5);

        private DispatcherTimer _refreshTimer;
        private string _selectedLeague = "";
        private string _selectedTeam = "";

        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Widget_base1", "sports_settings.json");

        private static readonly List<string> Leagues = new() { "MLB", "NBA", "EPL", "UCL", "KBO", "K리그" };

        private static readonly Dictionary<string, string> LeagueIcons = new()
        {
            ["MLB"] = "⚾",
            ["NBA"] = "🏀",
            ["EPL"] = "⚽",
            ["UCL"] = "⚽",
            ["KBO"] = "⚾",
            ["K리그"] = "⚽",
        };

        private static readonly Dictionary<string, List<TeamItem>> LeagueTeams = new()
        {
            ["MLB"] = new List<TeamItem>
            {
                new() { Name="Arizona Diamondbacks", LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/ari.png" },
                new() { Name="Atlanta Braves",        LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/atl.png" },
                new() { Name="Baltimore Orioles",     LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/bal.png" },
                new() { Name="Boston Red Sox",        LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/bos.png" },
                new() { Name="Chicago Cubs",          LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/chc.png" },
                new() { Name="Chicago White Sox",     LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/cws.png" },
                new() { Name="Cincinnati Reds",       LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/cin.png" },
                new() { Name="Cleveland Guardians",   LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/cle.png" },
                new() { Name="Colorado Rockies",      LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/col.png" },
                new() { Name="Detroit Tigers",        LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/det.png" },
                new() { Name="Houston Astros",        LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/hou.png" },
                new() { Name="Kansas City Royals",    LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/kc.png"  },
                new() { Name="Los Angeles Angels",    LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/laa.png" },
                new() { Name="Los Angeles Dodgers",   LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/lad.png" },
                new() { Name="Miami Marlins",         LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/mia.png" },
                new() { Name="Milwaukee Brewers",     LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/mil.png" },
                new() { Name="Minnesota Twins",       LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/min.png" },
                new() { Name="New York Mets",         LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/nym.png" },
                new() { Name="New York Yankees",      LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/nyy.png" },
                new() { Name="Oakland Athletics",     LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/oak.png" },
                new() { Name="Philadelphia Phillies", LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/phi.png" },
                new() { Name="Pittsburgh Pirates",    LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/pit.png" },
                new() { Name="San Diego Padres",      LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/sd.png"  },
                new() { Name="San Francisco Giants",  LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/sf.png"  },
                new() { Name="Seattle Mariners",      LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/sea.png" },
                new() { Name="St. Louis Cardinals",   LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/stl.png" },
                new() { Name="Tampa Bay Rays",        LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/tb.png"  },
                new() { Name="Texas Rangers",         LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/tex.png" },
                new() { Name="Toronto Blue Jays",     LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/tor.png" },
                new() { Name="Washington Nationals",  LogoUrl="https://a.espncdn.com/i/teamlogos/mlb/500/wsh.png" },
            },
            ["NBA"] = new List<TeamItem>
            {
                new() { Name="Atlanta Hawks",          LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/atl.png"  },
                new() { Name="Boston Celtics",         LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/bos.png"  },
                new() { Name="Brooklyn Nets",          LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/bkn.png"  },
                new() { Name="Charlotte Hornets",      LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/cha.png"  },
                new() { Name="Chicago Bulls",          LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/chi.png"  },
                new() { Name="Cleveland Cavaliers",    LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/cle.png"  },
                new() { Name="Dallas Mavericks",       LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/dal.png"  },
                new() { Name="Denver Nuggets",         LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/den.png"  },
                new() { Name="Detroit Pistons",        LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/det.png"  },
                new() { Name="Golden State Warriors",  LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/gs.png"   },
                new() { Name="Houston Rockets",        LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/hou.png"  },
                new() { Name="Indiana Pacers",         LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/ind.png"  },
                new() { Name="Los Angeles Clippers",   LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/lac.png"  },
                new() { Name="Los Angeles Lakers",     LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/lal.png"  },
                new() { Name="Memphis Grizzlies",      LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/mem.png"  },
                new() { Name="Miami Heat",             LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/mia.png"  },
                new() { Name="Milwaukee Bucks",        LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/mil.png"  },
                new() { Name="Minnesota Timberwolves", LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/min.png"  },
                new() { Name="New Orleans Pelicans",   LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/no.png"   },
                new() { Name="New York Knicks",        LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/ny.png"   },
                new() { Name="Oklahoma City Thunder",  LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/okc.png"  },
                new() { Name="Orlando Magic",          LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/orl.png"  },
                new() { Name="Philadelphia 76ers",     LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/phi.png"  },
                new() { Name="Phoenix Suns",           LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/phx.png"  },
                new() { Name="Portland Trail Blazers", LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/por.png"  },
                new() { Name="Sacramento Kings",       LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/sac.png"  },
                new() { Name="San Antonio Spurs",      LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/sa.png"   },
                new() { Name="Toronto Raptors",        LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/tor.png"  },
                new() { Name="Utah Jazz",              LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/utah.png" },
                new() { Name="Washington Wizards",     LogoUrl="https://a.espncdn.com/i/teamlogos/nba/500/wsh.png"  },
            },
            ["EPL"] = new List<TeamItem>
            {
                new() { Name="Arsenal",           LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/359.png" },
                new() { Name="Aston Villa",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/362.png" },
                new() { Name="Bournemouth",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/349.png" },
                new() { Name="Brentford",         LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/337.png" },
                new() { Name="Brighton",          LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/331.png" },
                new() { Name="Chelsea",           LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/363.png" },
                new() { Name="Crystal Palace",    LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/384.png" },
                new() { Name="Everton",           LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/368.png" },
                new() { Name="Fulham",            LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/370.png" },
                new() { Name="Ipswich Town",      LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/373.png" },
                new() { Name="Leicester City",    LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/375.png" },
                new() { Name="Liverpool",         LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/364.png" },
                new() { Name="Manchester City",   LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/382.png" },
                new() { Name="Manchester United", LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/360.png" },
                new() { Name="Newcastle United",  LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/361.png" },
                new() { Name="Nottingham Forest", LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/393.png" },
                new() { Name="Southampton",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/376.png" },
                new() { Name="Tottenham Hotspur", LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/367.png" },
                new() { Name="West Ham United",   LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/371.png" },
                new() { Name="Wolverhampton",     LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/380.png" },
            },
            ["KBO"] = new List<TeamItem>
            {
                new() { Name="LG 트윈스",     LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/LG.png"  },
                new() { Name="한화 이글스",   LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/HH.png"  },
                new() { Name="SSG 랜더스",    LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/SK.png"  },
                new() { Name="삼성 라이온즈", LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/SS.png"  },
                new() { Name="NC 다이노스",   LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/NC.png"  },
                new() { Name="KT 위즈",       LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/KT.png"  },
                new() { Name="롯데 자이언츠", LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/LT.png"  },
                new() { Name="KIA 타이거즈",  LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/HT.png"  },
                new() { Name="두산 베어스",   LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/OB.png"  },
                new() { Name="키움 히어로즈", LogoUrl="https://sports-phinf.pstatic.net/team/kbo/default/WO.png"  },
            },
            ["K리그"] = new List<TeamItem>
            {
                new() { Name="전북 현대",       LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_4.png"  },
                new() { Name="포항 스틸러스",   LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_6.png"  },
                new() { Name="서울 FC",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_2.png"  },
                new() { Name="강원 FC",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_17.png" },
                new() { Name="대구 FC",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_20.png" },
                new() { Name="광주 FC",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_24.png" },
                new() { Name="대전 하나시티즌", LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_14.png" },
                new() { Name="FC 안양",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_27.png" },
                new() { Name="부천 FC",         LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_16.png" },
                new() { Name="인천 유나이티드", LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_7.png"  },
                new() { Name="김천 상무",       LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_29.png" },
                new() { Name="제주 SK FC",      LogoUrl="https://sports-phinf.pstatic.net/team/football/default/kleague_9.png"  },
            },
            ["UCL"] = new List<TeamItem>
            {
                new() { Name="Arsenal",          LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/359.png"  },
                new() { Name="Aston Villa",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/362.png"  },
                new() { Name="Atletico Madrid",   LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/1068.png" },
                new() { Name="Barcelona",         LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/83.png"   },
                new() { Name="Bayern Munich",     LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/132.png"  },
                new() { Name="Benfica",           LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/503.png"  },
                new() { Name="Borussia Dortmund", LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/124.png"  },
                new() { Name="Chelsea",           LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/363.png"  },
                new() { Name="Club Brugge",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/1070.png" },
                new() { Name="Feyenoord",         LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/382.png"  },
                new() { Name="Inter Milan",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/110.png"  },
                new() { Name="Juventus",          LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/111.png"  },
                new() { Name="Liverpool",         LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/364.png"  },
                new() { Name="Manchester City",   LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/382.png"  },
                new() { Name="Milan",             LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/103.png"  },
                new() { Name="Monaco",            LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/480.png"  },
                new() { Name="Paris SG",          LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/160.png"  },
                new() { Name="Porto",             LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/509.png"  },
                new() { Name="PSV Eindhoven",     LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/388.png"  },
                new() { Name="RB Leipzig",        LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/11420.png"},
                new() { Name="Real Madrid",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/86.png"   },
                new() { Name="Shakhtar Donetsk",  LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/2839.png" },
                new() { Name="Sporting CP",       LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/514.png"  },
                new() { Name="Tottenham Hotspur", LogoUrl="https://a.espncdn.com/i/teamlogos/soccer/500/367.png"  },
            },
        };

        private static readonly Dictionary<string, int> MlbTeamIds = new()
        {
            ["Arizona Diamondbacks"] = 109, ["Atlanta Braves"] = 144,
            ["Baltimore Orioles"] = 110,    ["Boston Red Sox"] = 111,
            ["Chicago Cubs"] = 112,         ["Chicago White Sox"] = 145,
            ["Cincinnati Reds"] = 113,      ["Cleveland Guardians"] = 114,
            ["Colorado Rockies"] = 115,     ["Detroit Tigers"] = 116,
            ["Houston Astros"] = 117,       ["Kansas City Royals"] = 118,
            ["Los Angeles Angels"] = 108,   ["Los Angeles Dodgers"] = 119,
            ["Miami Marlins"] = 146,        ["Milwaukee Brewers"] = 158,
            ["Minnesota Twins"] = 142,      ["New York Mets"] = 121,
            ["New York Yankees"] = 147,     ["Oakland Athletics"] = 133,
            ["Philadelphia Phillies"] = 143,["Pittsburgh Pirates"] = 134,
            ["San Diego Padres"] = 135,     ["San Francisco Giants"] = 137,
            ["Seattle Mariners"] = 136,     ["St. Louis Cardinals"] = 138,
            ["Tampa Bay Rays"] = 139,       ["Texas Rangers"] = 140,
            ["Toronto Blue Jays"] = 141,    ["Washington Nationals"] = 120
        };

        private static readonly Dictionary<string, string> MlbEspnAbbr = new()
        {
            ["Arizona Diamondbacks"] = "ari", ["Atlanta Braves"] = "atl",
            ["Baltimore Orioles"] = "bal",    ["Boston Red Sox"] = "bos",
            ["Chicago Cubs"] = "chc",         ["Chicago White Sox"] = "cws",
            ["Cincinnati Reds"] = "cin",      ["Cleveland Guardians"] = "cle",
            ["Colorado Rockies"] = "col",     ["Detroit Tigers"] = "det",
            ["Houston Astros"] = "hou",       ["Kansas City Royals"] = "kc",
            ["Los Angeles Angels"] = "laa",   ["Los Angeles Dodgers"] = "lad",
            ["Miami Marlins"] = "mia",        ["Milwaukee Brewers"] = "mil",
            ["Minnesota Twins"] = "min",      ["New York Mets"] = "nym",
            ["New York Yankees"] = "nyy",     ["Oakland Athletics"] = "oak",
            ["Philadelphia Phillies"] = "phi",["Pittsburgh Pirates"] = "pit",
            ["San Diego Padres"] = "sd",      ["San Francisco Giants"] = "sf",
            ["Seattle Mariners"] = "sea",     ["St. Louis Cardinals"] = "stl",
            ["Tampa Bay Rays"] = "tb",        ["Texas Rangers"] = "tex",
            ["Toronto Blue Jays"] = "tor",    ["Washington Nationals"] = "wsh"
        };

        private static readonly Dictionary<string, string> KboNaverKeyword = new()
        {
            ["KIA 타이거즈"] = "KIA",  ["삼성 라이온즈"] = "삼성",
            ["LG 트윈스"] = "LG",      ["두산 베어스"] = "두산",
            ["KT 위즈"] = "KT",        ["SSG 랜더스"] = "SSG",
            ["롯데 자이언츠"] = "롯데", ["한화 이글스"] = "한화",
            ["NC 다이노스"] = "NC",    ["키움 히어로즈"] = "키움"
        };

        private static readonly Dictionary<string, string> KleagueNaverKeyword = new()
        {
            ["전북 현대"] = "전북",     ["포항 스틸러스"] = "포항",
            ["서울 FC"] = "서울",        ["강원 FC"] = "강원",
            ["대구 FC"] = "대구",        ["광주 FC"] = "광주",
            ["대전 하나시티즌"] = "대전",["FC 안양"] = "안양",
            ["부천 FC"] = "부천",        ["인천 유나이티드"] = "인천",
            ["김천 상무"] = "김천",      ["제주 SK FC"] = "제주"
        };

        // ════════════════════════════════════════════════════════
        // 생성자
        // ════════════════════════════════════════════════════════

        public SportsWidget()
        {
            InitializeComponent();

            if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                _http.DefaultRequestHeaders.UserAgent.TryParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36");
                _http.DefaultRequestHeaders.Accept.TryParseAdd("application/json, text/html, */*");
                _http.DefaultRequestHeaders.Referrer = new Uri("https://sports.naver.com/");
                _http.Timeout = TimeSpan.FromSeconds(15);
            }

            BuildLeagueTabs();
            cboTeam.DisplayMemberPath = "Name";

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            _refreshTimer.Tick += async (s, e) =>
            {
                if (!string.IsNullOrEmpty(_selectedTeam))
                    await FetchMatchesAsync(forceRefresh: true);
            };
            _refreshTimer.Start();
            this.Closed += (s, e) => _refreshTimer.Stop();

            this.Loaded += async (s, e) =>
            {
                LoadSettings();
                cboTeam.Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11));

                if (!string.IsNullOrEmpty(_selectedLeague) && !string.IsNullOrEmpty(_selectedTeam))
                {
                    txtLeagueName.Text = LeagueIcons.TryGetValue(_selectedLeague, out var ico)
                        ? $"{ico} {_selectedLeague}" : _selectedLeague;
                    txtTeamName.Text = _selectedTeam;
                    await FetchMatchesAsync(forceRefresh: false);
                }
            };
        }

        // ════════════════════════════════════════════════════════
        // 리그 탭
        // ════════════════════════════════════════════════════════

        private void BuildLeagueTabs()
        {
            tabPanel.Children.Clear();
            foreach (var league in Leagues)
            {
                var btn = new Button
                {
                    Content = league,
                    FontSize = 11,
                    FontWeight = FontWeights.Normal,
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0, 0, 0, 2),
                    BorderBrush = System.Windows.Media.Brushes.Transparent,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                    Padding = new Thickness(10, 8, 10, 8),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var captured = league;
                btn.Click += (s, e) => SelectLeague(captured);
                tabPanel.Children.Add(btn);
            }
        }

        private void SelectLeague(string league)
        {
            _selectedLeague = league;

            foreach (var child in tabPanel.Children)
            {
                if (child is Button btn)
                {
                    bool isActive = btn.Content?.ToString() == league;
                    btn.Foreground = isActive
                        ? new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
                        : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                    btn.BorderBrush = isActive
                        ? new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
                        : System.Windows.Media.Brushes.Transparent;
                    btn.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }

            cboTeam.Items.Clear();
            cboTeam.DisplayMemberPath = "Name";
            if (LeagueTeams.TryGetValue(league, out var teams))
            {
                foreach (var team in teams)
                    cboTeam.Items.Add(team);
                cboTeam.SelectedIndex = 0;
            }

            matchPanel.Children.Clear();
            txtStatus.Text = "팀을 선택하고 조회하세요";

            // 리그 탭 클릭 시 상단 제목 즉시 변경
            txtLeagueName.Text = LeagueIcons.TryGetValue(league, out var ico)
                ? $"{ico} {league}" : league;
            txtTeamName.Text = "팀을 선택하세요";
        }

        // ════════════════════════════════════════════════════════
        // 설정 저장/불러오기
        // ════════════════════════════════════════════════════════

        private void SaveSettings()
        {
            try
            {
                string? dir = Path.GetDirectoryName(SettingsPath);
                if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var settings = new Dictionary<string, string>
                {
                    ["league"] = _selectedLeague,
                    ["team"] = _selectedTeam
                };
                File.WriteAllText(SettingsPath,
                    JsonSerializer.Serialize(settings,
                        new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                string json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (settings == null) return;

                if (settings.TryGetValue("league", out var league) && !string.IsNullOrEmpty(league))
                    SelectLeague(league);

                if (settings.TryGetValue("team", out var team) && !string.IsNullOrEmpty(team))
                {
                    for (int i = 0; i < cboTeam.Items.Count; i++)
                    {
                        if (cboTeam.Items[i] is TeamItem t && t.Name == team)
                        {
                            cboTeam.SelectedIndex = i;
                            _selectedTeam = team;
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        // ════════════════════════════════════════════════════════
        // UI 이벤트
        // ════════════════════════════════════════════════════════

        private async void btnSearch_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedLeague)) return;
            if (cboTeam.SelectedItem is not TeamItem selected) return;

            _selectedTeam = selected.Name;
            SaveSettings();

            txtLeagueName.Text = LeagueIcons.TryGetValue(_selectedLeague, out var ico)
                ? $"{ico} {_selectedLeague}" : _selectedLeague;
            txtTeamName.Text = _selectedTeam;

            btnSearch.IsEnabled = false;
            btnRefresh.IsEnabled = false;
            await FetchMatchesAsync(forceRefresh: true);
            btnSearch.IsEnabled = true;
            btnRefresh.IsEnabled = true;
        }

        private async void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedTeam)) return;
            btnRefresh.IsEnabled = false;
            await FetchMatchesAsync(forceRefresh: true);
            btnRefresh.IsEnabled = true;
        }

        private void btnClose_Click(object sender, RoutedEventArgs e) => this.Close();

        // ════════════════════════════════════════════════════════
        // 경기 조회 (캐시 우선, 백그라운드 갱신)
        // ════════════════════════════════════════════════════════

        private async Task FetchMatchesAsync(bool forceRefresh = false)
        {
            string cacheKey = $"{_selectedLeague}_{_selectedTeam}";

            _matchCache.TryGetValue(cacheKey, out var cachedMatches);
            _cacheTime.TryGetValue(cacheKey, out var cachedAt);

            bool hasFreshCache = cachedMatches != null
                              && cachedAt != default
                              && DateTime.Now - cachedAt < CACHE_DURATION;

            if (hasFreshCache && !forceRefresh)
            {
                await PreloadLogos(cachedMatches!);
                RenderMatches(cachedMatches!);
                txtStatus.Text = $"업데이트: {cachedAt:HH:mm} (캐시)";
                return;
            }

            if (cachedMatches != null)
            {
                await PreloadLogos(cachedMatches);
                RenderMatches(cachedMatches);
                txtStatus.Text = "갱신 중...";
            }
            else
            {
                txtStatus.Text = "불러오는 중...";
            }

            try
            {
                var result = await BuildDisplayList();
                _matchCache[cacheKey] = result;
                _cacheTime[cacheKey] = DateTime.Now;

                await PreloadLogos(result);
                RenderMatches(result);
            }
            catch (Exception ex)
            {
                if (cachedMatches != null)
                    txtStatus.Text = $"업데이트: {cachedAt:HH:mm} (갱신 실패)";
                else
                    txtStatus.Text = "오류: " + ex.Message;
            }
        }

        private async Task<List<MatchInfo>> BuildDisplayList()
        {
            var all = await FetchByLeague(extendedRange: false);

            var live = all.Where(m => m.Status == "IN_PROGRESS").ToList();
            if (live.Count > 0) return live;

            var today = DateTime.Now.Date;

            var todayScheduled = all
                .Where(m => m.MatchDateTime.Date == today && m.Status == "SCHEDULED")
                .OrderBy(m => m.MatchDateTime).ToList();
            if (todayScheduled.Count > 0)
            {
                var lastFinished = all.Where(m => m.Status == "FINISHED")
                    .OrderByDescending(m => m.MatchDateTime).Take(1).ToList();
                return lastFinished.Concat(todayScheduled.Take(1)).ToList();
            }

            var todayCancelled = all
                .Where(m => m.MatchDateTime.Date == today && m.Score == "취소").Take(1).ToList();
            if (todayCancelled.Count > 0)
            {
                var lastFinished = all.Where(m => m.Status == "FINISHED")
                    .OrderByDescending(m => m.MatchDateTime).Take(1).ToList();
                return lastFinished.Concat(todayCancelled).ToList();
            }

            var finished = all.Where(m => m.Status == "FINISHED")
                .OrderByDescending(m => m.MatchDateTime).Take(1).ToList();
            var scheduled = all.Where(m => m.Status == "SCHEDULED" && m.MatchDateTime > DateTime.Now)
                .OrderBy(m => m.MatchDateTime).Take(1).ToList();

            if (scheduled.Count == 0)
            {
                txtStatus.Text = "다음 일정 검색 중...";
                var extended = await FetchByLeague(extendedRange: true);
                scheduled = extended.Where(m => m.Status == "SCHEDULED" && m.MatchDateTime > DateTime.Now)
                    .OrderBy(m => m.MatchDateTime).Take(1).ToList();
            }

            return finished.Concat(scheduled).ToList();
        }

        private async Task<List<MatchInfo>> FetchByLeague(bool extendedRange)
        {
            return _selectedLeague switch
            {
                "MLB"  => await FetchMlbAsync(extendedRange),
                "NBA"  => await FetchNbaAsync(extendedRange),
                "EPL"  => await FetchEplAsync(extendedRange),
                "UCL"  => await FetchUclAsync(extendedRange),
                "KBO"  => await FetchKboAsync(extendedRange),
                "K리그" => await FetchKleagueAsync(extendedRange),
                _      => new List<MatchInfo>()
            };
        }

        // ════════════════════════════════════════════════════════
        // 로고 캐시
        // ════════════════════════════════════════════════════════

        private async Task PreloadLogos(List<MatchInfo> matches)
        {
            var urls = matches.SelectMany(m => new[] { m.AwayLogo, m.HomeLogo })
                .Where(u => !string.IsNullOrEmpty(u)).Distinct().ToList();
            if (urls.Count > 0) await Task.WhenAll(urls.Select(GetLogoAsync));
        }

        private static async Task<BitmapImage?> GetLogoAsync(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (_logoCache.TryGetValue(url, out var cached)) return cached;
            try
            {
                var bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = 28;
                bmp.EndInit();
                bmp.Freeze();
                _logoCache.TryAdd(url, bmp);
                return bmp;
            }
            catch { _logoCache.TryAdd(url, null); return null; }
        }

        // ════════════════════════════════════════════════════════
        // 경기 카드 UI
        // ════════════════════════════════════════════════════════

        private void RenderMatches(List<MatchInfo> matches)
        {
            matchPanel.Children.Clear();
            if (matches.Count == 0)
            {
                matchPanel.Children.Add(new TextBlock
                {
                    Text = "경기 정보를 찾을 수 없습니다",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                    Margin = new Thickness(0, 8, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                foreach (var m in matches)
                    matchPanel.Children.Add(CreateMatchCard(m));
            }
            txtStatus.Text = $"업데이트: {DateTime.Now:HH:mm}";
        }

        // ════════════════════════════════════════════════════════
        // 네이버 스포츠 URL
        // ════════════════════════════════════════════════════════

        public static readonly Dictionary<string, string> LeagueNaverUrlPublic = new()
        {
            ["MLB"]  = "https://m.sports.naver.com/wbaseball/index",
            ["NBA"]  = "https://m.sports.naver.com/wbasketball/index",
            ["EPL"]  = "https://m.sports.naver.com/wfootball/index",
            ["UCL"]  = "https://m.sports.naver.com/wfootball/index",
            ["KBO"]  = "https://m.sports.naver.com/kbaseball/index",
            ["K리그"] = "https://m.sports.naver.com/kfootball/index",
        };

        private static readonly Dictionary<string, string> LeagueNaverUrl = LeagueNaverUrlPublic;

        private void OpenNaverSports(MatchInfo m)
        {
            string url;
            if (m.Status == "IN_PROGRESS" && !string.IsNullOrEmpty(m.NaverGameId))
                url = GetLiveGameUrl(m);
            else
                url = LeagueNaverUrl.TryGetValue(_selectedLeague, out var home)
                    ? home : "https://sports.naver.com";

            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        private string GetLiveGameUrl(MatchInfo m)
        {
            // 네이버 스포츠 경기 중계 URL 패턴: m.sports.naver.com/game/{gameId}/relay
            if (!string.IsNullOrEmpty(m.NaverGameId))
                return $"https://m.sports.naver.com/game/{m.NaverGameId}/relay";

            return LeagueNaverUrl.TryGetValue(_selectedLeague, out var u)
                ? u : "https://sports.naver.com";
        }

        private UIElement CreateMatchCard(MatchInfo m)
        {
            bool isLive     = m.Status == "IN_PROGRESS";
            bool isFinished = m.Status == "FINISHED";
            bool isCancelled = m.Score == "취소";

            _logoCache.TryGetValue(m.AwayLogo, out var awayBmp);
            _logoCache.TryGetValue(m.HomeLogo, out var homeBmp);

            var card = new Border
            {
                BorderBrush     = new SolidColorBrush(Color.FromRgb(0x2D, 0x3F, 0x52)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding         = new Thickness(0, 10, 0, 10),
                Cursor          = System.Windows.Input.Cursors.Hand,
                ToolTip         = isLive ? "더블클릭: 네이버 스포츠 생중계" : "더블클릭: 네이버 스포츠"
            };

            // 더블클릭 → 네이버 스포츠 / 꾹 누르기(0.5초) → 미니 위젯
            DispatcherTimer? holdTimer = null;
            card.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    holdTimer?.Stop();
                    OpenNaverSports(m);
                    return;
                }
                if (isLive)
                {
                    holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    var capturedM      = m;
                    var capturedLeague = _selectedLeague;
                    holdTimer.Tick += (ts, te) =>
                    {
                        holdTimer.Stop();
                        LiveMatchWidget.OpenOrActivate(capturedM, capturedLeague, this);
                    };
                    holdTimer.Start();
                }
            };
            card.MouseLeftButtonUp += (s, e) => holdTimer?.Stop();
            card.MouseLeave        += (s, e) => holdTimer?.Stop();

            var outer = new StackPanel();

            // 상태 행
            var statusRow = new StackPanel
            { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            if (isLive)
                statusRow.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 6, Height = 6,
                    Fill  = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                });

            var statusColor = isCancelled  ? Color.FromRgb(0x94, 0xA3, 0xB8)
                            : isLive       ? Color.FromRgb(0xEF, 0x44, 0x44)
                            : isFinished   ? Color.FromRgb(0xCB, 0xD5, 0xE1)
                                           : Color.FromRgb(0x38, 0xBD, 0xF8);
            statusRow.Children.Add(new TextBlock
            {
                Text       = isCancelled ? "취소" : isLive ? "진행중" : isFinished ? "종료" : "예정",
                FontSize   = 10,
                FontWeight = isLive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = new SolidColorBrush(statusColor)
            });
            statusRow.Children.Add(new TextBlock
            {
                Text       = $"  ·  {m.Date}",
                FontSize   = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
            });
            outer.Children.Add(statusRow);

            // 대전 행
            var matchGrid = new Grid();
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var awayPanel = new StackPanel
            { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (awayBmp != null)
            {
                var img = new Image { Source = awayBmp, Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                awayPanel.Children.Add(img);
            }
            awayPanel.Children.Add(new TextBlock
            {
                Text              = m.AwayTeam,
                FontSize          = 12,
                Foreground        = new SolidColorBrush(isCancelled
                    ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0xE2, 0xE8, 0xF0)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming      = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(awayPanel, 0);

            var scoreBox = new Border
            {
                Background        = new SolidColorBrush(Color.FromRgb(0x1A, 0x2A, 0x3A)),
                CornerRadius      = new CornerRadius(6),
                Padding           = new Thickness(10, 5, 10, 5),
                Margin            = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            scoreBox.Child = new TextBlock
            {
                Text                = m.Score,
                FontSize            = isFinished && !isCancelled ? 14 : 12,
                FontWeight          = isFinished && !isCancelled ? FontWeights.Bold : FontWeights.Normal,
                Foreground          = new SolidColorBrush(
                    isCancelled ? Color.FromRgb(0x94, 0xA3, 0xB8) :
                    isLive      ? Color.FromRgb(0xEF, 0x44, 0x44) :
                                  Color.FromRgb(0xF1, 0xF5, 0xF9)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment       = TextAlignment.Center,
                MinWidth            = 52
            };
            Grid.SetColumn(scoreBox, 1);

            var homePanel = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                VerticalAlignment   = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            homePanel.Children.Add(new TextBlock
            {
                Text              = m.HomeTeam,
                FontSize          = 12,
                Foreground        = new SolidColorBrush(isCancelled
                    ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0xE2, 0xE8, 0xF0)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming      = TextTrimming.CharacterEllipsis
            });
            if (homeBmp != null)
            {
                var img = new Image { Source = homeBmp, Width = 22, Height = 22, Margin = new Thickness(6, 0, 0, 0) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                homePanel.Children.Add(img);
            }
            Grid.SetColumn(homePanel, 2);

            matchGrid.Children.Add(awayPanel);
            matchGrid.Children.Add(scoreBox);
            matchGrid.Children.Add(homePanel);
            outer.Children.Add(matchGrid);
            card.Child = outer;
            return card;
        }

        // ════════════════════════════════════════════════════════
        // MLB
        // ════════════════════════════════════════════════════════

        private async Task<List<MatchInfo>> FetchMlbAsync(bool extendedRange)
        {
            var result = new List<MatchInfo>();
            if (!MlbTeamIds.TryGetValue(_selectedTeam, out int teamId)) return result;

            string start = DateTime.Now.AddDays(extendedRange ? -120 : -30).ToString("yyyy-MM-dd");
            string end   = DateTime.Now.AddDays(extendedRange ?  120 :  14).ToString("yyyy-MM-dd");
            string url   = $"https://statsapi.mlb.com/api/v1/schedule?teamId={teamId}&startDate={start}&endDate={end}&sportId=1&hydrate=linescore";
            try
            {
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                foreach (var dateEl in doc.RootElement.GetProperty("dates").EnumerateArray())
                {
                    foreach (var game in dateEl.GetProperty("games").EnumerateArray())
                    {
                        string status   = game.GetProperty("status").GetProperty("abstractGameState").GetString() ?? "";
                        string awayName = game.GetProperty("teams").GetProperty("away").GetProperty("team").GetProperty("name").GetString() ?? "";
                        string homeName = game.GetProperty("teams").GetProperty("home").GetProperty("team").GetProperty("name").GetString() ?? "";
                        string gameTime = game.GetProperty("gameDate").GetString() ?? "";
                        DateTime.TryParse(gameTime, out DateTime matchDt);
                        DateTime localDt = matchDt.ToUniversalTime().AddHours(9);

                        string score, statusKey;
                        if (status == "Final")
                        {
                            int a = game.GetProperty("teams").GetProperty("away").GetProperty("score").GetInt32();
                            int h = game.GetProperty("teams").GetProperty("home").GetProperty("score").GetInt32();
                            score = $"{a} - {h}"; statusKey = "FINISHED";
                        }
                        else if (status == "Live")
                        {
                            int a = 0, h = 0;
                            try
                            {
                                a = game.GetProperty("teams").GetProperty("away").GetProperty("score").GetInt32();
                                h = game.GetProperty("teams").GetProperty("home").GetProperty("score").GetInt32();
                            }
                            catch { }
                            string inning = "";
                            try
                            {
                                var ls  = game.GetProperty("linescore");
                                int cur = ls.GetProperty("currentInning").GetInt32();
                                string st = ls.GetProperty("inningState").GetString() ?? "";
                                string kr = st switch { "Top" => "초", "Bottom" => "말", "Middle" => "중간", "End" => "종료", _ => "" };
                                inning = $"{cur}회{kr}";
                            }
                            catch { inning = "진행중"; }
                            score = $"{a} - {h} ({inning})"; statusKey = "IN_PROGRESS";
                        }
                        else
                        {
                            score = localDt != DateTime.MinValue ? localDt.ToString("HH:mm") : "-";
                            statusKey = "SCHEDULED";
                        }

                        string mlbGameId = "";
                        try { mlbGameId = game.GetProperty("gamePk").GetInt32().ToString(); } catch { }

                        result.Add(new MatchInfo
                        {
                            Date          = localDt.ToString("M/d"),
                            AwayTeam      = ShortenName(awayName),
                            HomeTeam      = ShortenName(homeName),
                            Score         = score,
                            Status        = statusKey,
                            MatchDateTime = localDt,
                            AwayLogo      = GetMlbLogo(awayName),
                            HomeLogo      = GetMlbLogo(homeName),
                            NaverGameId   = mlbGameId
                        });
                    }
                }
            }
            catch { }
            return result;
        }

        // ════════════════════════════════════════════════════════
        // NBA / EPL / UCL
        // ════════════════════════════════════════════════════════

        private async Task<List<MatchInfo>> FetchNbaAsync(bool extendedRange)
        {
            string start = DateTime.Now.AddDays(extendedRange ? -120 : -30).ToString("yyyyMMdd");
            string end   = DateTime.Now.AddDays(extendedRange ?  120 :  14).ToString("yyyyMMdd");
            return await FetchEspnAsync(
                $"https://site.api.espn.com/apis/site/v2/sports/basketball/nba/scoreboard?dates={start}-{end}&limit=300",
                _selectedTeam);
        }

        private async Task<List<MatchInfo>> FetchEplAsync(bool extendedRange)
        {
            string start = DateTime.Now.AddDays(extendedRange ? -120 : -30).ToString("yyyyMMdd");
            string end   = DateTime.Now.AddDays(extendedRange ?  120 :  14).ToString("yyyyMMdd");
            return await FetchEspnAsync(
                $"https://site.api.espn.com/apis/site/v2/sports/soccer/eng.1/scoreboard?dates={start}-{end}&limit=300",
                _selectedTeam);
        }

        private async Task<List<MatchInfo>> FetchUclAsync(bool extendedRange)
        {
            string start = DateTime.Now.AddDays(extendedRange ? -120 : -30).ToString("yyyyMMdd");
            string end   = DateTime.Now.AddDays(extendedRange ?  120 :  14).ToString("yyyyMMdd");
            return await FetchEspnAsync(
                $"https://site.api.espn.com/apis/site/v2/sports/soccer/uefa.champions/scoreboard?dates={start}-{end}&limit=300",
                _selectedTeam);
        }

        private async Task<List<MatchInfo>> FetchEspnAsync(string url, string teamKeyword)
        {
            var result = new List<MatchInfo>();
            try
            {
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("events", out var events)) return result;

                foreach (var ev in events.EnumerateArray())
                {
                    string dateRaw = ev.GetProperty("date").GetString() ?? "";
                    // ESPN은 항상 UTC("Z" suffix)로 주므로 AdjustToUniversal로 파싱
                    DateTime.TryParse(dateRaw,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                        out DateTime matchDate);
                    DateTime localDt = matchDate.AddHours(9); // UTC → KST

                    foreach (var comp in ev.GetProperty("competitions").EnumerateArray())
                    {
                        string home = "", away = "", homeScore = "", awayScore = "",
                               homeLogo = "", awayLogo = "", statusType = "", displayClock = "";
                        foreach (var competitor in comp.GetProperty("competitors").EnumerateArray())
                        {
                            string side  = competitor.GetProperty("homeAway").GetString() ?? "";
                            string score = competitor.TryGetProperty("score", out var sc) ? sc.GetString() ?? "" : "";
                            string dName = "", logo = "";
                            if (competitor.TryGetProperty("team", out var teamObj))
                            {
                                dName = teamObj.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? "" : "";
                                logo  = ExtractEspnLogo(teamObj);
                            }
                            if (side == "home") { home = dName; homeScore = score; homeLogo = logo; }
                            else { away = dName; awayScore = score; awayLogo = logo; }
                        }

                        if (!home.Contains(teamKeyword, StringComparison.OrdinalIgnoreCase) &&
                            !away.Contains(teamKeyword, StringComparison.OrdinalIgnoreCase)) continue;

                        if (comp.TryGetProperty("status", out var stEl))
                        {
                            statusType   = stEl.GetProperty("type").GetProperty("name").GetString() ?? "";
                            displayClock = stEl.TryGetProperty("displayClock", out var dc) ? dc.GetString() ?? "" : "";
                        }

                        // completed 플래그도 체크 (UCL 등에서 STATUS_FINAL 대신 사용)
                        bool isCompleted = comp.TryGetProperty("status", out var stEl2)
                            && stEl2.TryGetProperty("type", out var stType)
                            && stType.TryGetProperty("completed", out var completedEl)
                            && completedEl.GetBoolean();

                        string score2, statusKey;
                        if (statusType == "STATUS_FINAL"
                            || statusType == "STATUS_FULL_TIME"
                            || statusType == "STATUS_FULL_PEN"
                            || (statusType == "STATUS_POSTPONED" && isCompleted)
                            || isCompleted)
                        { score2 = $"{awayScore} - {homeScore}"; statusKey = "FINISHED"; }
                        else if (statusType == "STATUS_IN_PROGRESS"
                              || statusType == "STATUS_HALFTIME"
                              || statusType == "STATUS_EXTRA_TIME"
                              || statusType == "STATUS_PENALTY")
                        { string d = displayClock.Length > 0 ? $" ({displayClock})" : ""; score2 = $"{awayScore} - {homeScore}{d}"; statusKey = "IN_PROGRESS"; }
                        else
                        { score2 = localDt.ToString("HH:mm"); statusKey = "SCHEDULED"; }

                        string espnEventId = ev.TryGetProperty("id", out var eid) ? eid.GetString() ?? "" : "";

                        result.Add(new MatchInfo
                        {
                            Date          = localDt.ToString("M/d"),
                            AwayTeam      = away,
                            HomeTeam      = home,
                            Score         = score2,
                            Status        = statusKey,
                            MatchDateTime = localDt,
                            AwayLogo      = awayLogo,
                            HomeLogo      = homeLogo,
                            NaverGameId   = espnEventId
                        });
                    }
                }
            }
            catch { }
            return result;
        }

        // ════════════════════════════════════════════════════════
        // KBO / K리그
        // ════════════════════════════════════════════════════════

        private async Task<List<MatchInfo>> FetchKboAsync(bool extendedRange)
        {
            var result = new List<MatchInfo>();
            string keyword = KboNaverKeyword.TryGetValue(_selectedTeam, out var s) ? s : _selectedTeam.Split(' ')[0];
            try
            {
                string from = DateTime.Now.AddDays(extendedRange ? -120 : -7).ToString("yyyy-MM-dd");
                string to   = DateTime.Now.AddDays(extendedRange ?  120 : 14).ToString("yyyy-MM-dd");
                var json = await _http.GetStringAsync(
                    $"https://api-gw.sports.naver.com/schedule/games?fields=basic%2Cschedule%2Cbaseball%2CmanualRelayUrl&upperCategoryId=kbaseball&fromDate={from}&toDate={to}&size=500");
                result.AddRange(ParseNaverGames(json, keyword, "kbo"));
            }
            catch { }
            return result;
        }

        private async Task<List<MatchInfo>> FetchKleagueAsync(bool extendedRange)
        {
            var result = new List<MatchInfo>();
            string keyword = KleagueNaverKeyword.TryGetValue(_selectedTeam, out var s) ? s : _selectedTeam.Split(' ')[0];
            try
            {
                string from = DateTime.Now.AddDays(extendedRange ? -120 : -7).ToString("yyyy-MM-dd");
                string to   = DateTime.Now.AddDays(extendedRange ?  120 : 14).ToString("yyyy-MM-dd");
                var json = await _http.GetStringAsync(
                    $"https://api-gw.sports.naver.com/schedule/games?fields=basic%2Cschedule%2CmatchRound%2Cleague%2CleagueName%2Cpostponed%2CmanualRelayUrl&upperCategoryId=kfootball&categoryId=kleague&fromDate={from}&toDate={to}&size=500");
                result.AddRange(ParseNaverGames(json, keyword, "kleague"));
            }
            catch { }
            return result;
        }

        private List<MatchInfo> ParseNaverGames(string json, string teamKeyword, string categoryFilter)
        {
            var result = new List<MatchInfo>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("result", out var resultEl)) return result;
                if (!resultEl.TryGetProperty("games", out var games)) return result;
                if (games.ValueKind == JsonValueKind.Null) return result;

                foreach (var game in games.EnumerateArray())
                {
                    string categoryId = game.TryGetProperty("categoryId", out var cat) ? cat.GetString() ?? "" : "";
                    if (categoryId != categoryFilter) continue;

                    string home = game.TryGetProperty("homeTeamName", out var ht) ? ht.GetString() ?? "" : "";
                    string away = game.TryGetProperty("awayTeamName", out var at) ? at.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(home) || string.IsNullOrEmpty(away)) continue;
                    if (!home.Contains(teamKeyword, StringComparison.OrdinalIgnoreCase) &&
                        !away.Contains(teamKeyword, StringComparison.OrdinalIgnoreCase)) continue;

                    string gameDateTime = game.TryGetProperty("gameDateTime", out var gdt) ? gdt.GetString() ?? "" : "";
                    DateTime matchDt = DateTime.MinValue;
                    if (!string.IsNullOrEmpty(gameDateTime)) DateTime.TryParse(gameDateTime, out matchDt);

                    int homeScr    = game.TryGetProperty("homeTeamScore", out var hs) ? hs.GetInt32() : 0;
                    int awayScr    = game.TryGetProperty("awayTeamScore", out var as2) ? as2.GetInt32() : 0;
                    string statusCode = game.TryGetProperty("statusCode", out var sc) ? sc.GetString() ?? "" : "";
                    string statusInfo = game.TryGetProperty("statusInfo", out var si) ? si.GetString() ?? "" : "";
                    bool isCancelled  = game.TryGetProperty("cancel", out var cancelEl) && cancelEl.ValueKind == JsonValueKind.True;
                    string homeLogo = game.TryGetProperty("homeTeamEmblemUrl", out var hl) ? hl.GetString() ?? "" : "";
                    string awayLogo = game.TryGetProperty("awayTeamEmblemUrl", out var al) ? al.GetString() ?? "" : "";

                    string score, statusKey;
                    if (isCancelled) { score = "취소"; statusKey = "FINISHED"; }
                    else
                    {
                        switch (statusCode)
                        {
                            case "RESULT":
                                score = $"{awayScr} - {homeScr}"; statusKey = "FINISHED"; break;
                            case "STARTED":
                            case "LIVE":
                                string d = string.IsNullOrEmpty(statusInfo) ? "진행중" : statusInfo;
                                score = $"{awayScr} - {homeScr} ({d})"; statusKey = "IN_PROGRESS"; break;
                            default:
                                score = matchDt != DateTime.MinValue ? matchDt.ToString("HH:mm") : "-";
                                statusKey = "SCHEDULED"; break;
                        }
                    }

                    string naverGameId = game.TryGetProperty("gameId", out var gid) ? gid.GetString() ?? "" : "";

                    result.Add(new MatchInfo
                    {
                        Date          = matchDt != DateTime.MinValue ? matchDt.ToString("M/d") : gameDateTime,
                        AwayTeam      = away,
                        HomeTeam      = home,
                        Score         = score,
                        Status        = statusKey,
                        MatchDateTime = matchDt,
                        AwayLogo      = awayLogo,
                        HomeLogo      = homeLogo,
                        NaverGameId   = naverGameId
                    });
                }
            }
            catch { }
            return result;
        }

        // ════════════════════════════════════════════════════════
        // 보조 메서드
        // ════════════════════════════════════════════════════════

        private static string ExtractEspnLogo(JsonElement teamEl)
        {
            if (teamEl.TryGetProperty("logo", out var logoEl) && logoEl.ValueKind == JsonValueKind.String)
                return logoEl.GetString() ?? "";
            if (teamEl.TryGetProperty("logos", out var logosEl))
                foreach (var logo in logosEl.EnumerateArray())
                    if (logo.TryGetProperty("href", out var href))
                        return href.GetString() ?? "";
            return "";
        }

        private static string GetMlbLogo(string teamName) =>
            MlbEspnAbbr.TryGetValue(teamName, out var abbr)
                ? $"https://a.espncdn.com/i/teamlogos/mlb/500/{abbr}.png" : "";

        private static string ShortenName(string name)
        {
            var parts = name.Trim().Split(' ');
            return parts.Length > 2 ? string.Join(" ", parts[^2..]) : name;
        }
    }

    // ════════════════════════════════════════════════════════
    // 경기 중 미니 위젯
    // ════════════════════════════════════════════════════════

    public class LiveMatchWidget : WidgetBase
    {
        private readonly MatchInfo _match;
        private readonly string _league;
        private readonly DispatcherTimer _pollTimer;

        private static readonly Dictionary<string, LiveMatchWidget> _openWidgets = new();

        public static void OpenOrActivate(MatchInfo match, string league, WidgetBase owner)
        {
            string key = $"{league}_{match.AwayTeam}_{match.HomeTeam}";
            if (_openWidgets.TryGetValue(key, out var existing) && existing.IsLoaded)
            {
                existing.Activate();
                return;
            }

            var w = new LiveMatchWidget(match, league, key);
            w.Left = owner.Left + owner.Width + 10;
            w.Top  = owner.Top;
            _openWidgets[key] = w;
            w.Show();
        }

        public LiveMatchWidget(MatchInfo match, string league, string key)
        {
            _match  = match;
            _league = league;

            this.Title      = $"{match.AwayTeam} vs {match.HomeTeam}";
            this.Width      = 300;
            this.Height     = 95;
            this.ResizeMode = ResizeMode.CanResize;

            SetIndividualTopmost(true);
            BuildUI(match);

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _pollTimer.Tick += async (s, e) => await PollAsync();
            _pollTimer.Start();

            this.Closed += (s, e) =>
            {
                _pollTimer.Stop();
                _openWidgets.Remove(key);
            };
        }

        private Border _scoreBorder = null!;
        private TextBlock _statusText = null!;
        private TextBlock _scoreText  = null!;
        private TextBlock _dateText   = null!;

        private void BuildUI(MatchInfo m)
        {
            var border = new Border
            {
                Background      = new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)),
                CornerRadius    = new CornerRadius(12),
                BorderBrush     = new SolidColorBrush(Color.FromRgb(0x2D, 0x3F, 0x52)),
                BorderThickness = new Thickness(1)
            };
            _scoreBorder = border;

            var outer = new Grid
            {
                Margin            = new Thickness(14, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var statusRow = new StackPanel
            { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 7, Height = 7,
                Fill  = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _statusText = new TextBlock
            {
                Text       = "진행중",
                FontSize   = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                VerticalAlignment = VerticalAlignment.Center
            };
            _dateText = new TextBlock
            {
                Text       = $"  ·  {m.Date}",
                FontSize   = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(dot);
            statusRow.Children.Add(_statusText);
            statusRow.Children.Add(_dateText);
            Grid.SetRow(statusRow, 0);
            outer.Children.Add(statusRow);

            var matchGrid = new Grid();
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            matchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var awayPanel = new StackPanel
            { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(m.AwayLogo))
            {
                var awayImg = new Image
                { Width = 28, Height = 28, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(awayImg, BitmapScalingMode.HighQuality);
                _ = LoadLogoAsync(m.AwayLogo, awayImg);
                awayPanel.Children.Add(awayImg);
            }
            awayPanel.Children.Add(new TextBlock
            {
                Text              = m.AwayTeam,
                FontSize          = 13,
                FontWeight        = FontWeights.SemiBold,
                Foreground        = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming      = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(awayPanel, 0);

            var scoreBox = new Border
            {
                Background        = new SolidColorBrush(Color.FromRgb(0x0D, 0x1B, 0x2A)),
                CornerRadius      = new CornerRadius(8),
                Padding           = new Thickness(12, 6, 12, 6),
                Margin            = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _scoreText = new TextBlock
            {
                Text                = m.Score,
                FontSize            = 13,
                FontWeight          = FontWeights.Normal,
                Foreground          = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment       = TextAlignment.Center,
                MinWidth            = 70
            };
            scoreBox.Child = _scoreText;
            Grid.SetColumn(scoreBox, 1);

            var homePanel = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                VerticalAlignment   = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            homePanel.Children.Add(new TextBlock
            {
                Text              = m.HomeTeam,
                FontSize          = 13,
                FontWeight        = FontWeights.SemiBold,
                Foreground        = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming      = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(m.HomeLogo))
            {
                var homeImg = new Image
                { Width = 28, Height = 28, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(homeImg, BitmapScalingMode.HighQuality);
                _ = LoadLogoAsync(m.HomeLogo, homeImg);
                homePanel.Children.Add(homeImg);
            }
            Grid.SetColumn(homePanel, 2);

            matchGrid.Children.Add(awayPanel);
            matchGrid.Children.Add(scoreBox);
            matchGrid.Children.Add(homePanel);
            Grid.SetRow(matchGrid, 2);
            outer.Children.Add(matchGrid);

            border.Child = outer;
            this.Content = border;

            border.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    string url = !string.IsNullOrEmpty(_match.NaverGameId)
                        ? $"https://m.sports.naver.com/game/{_match.NaverGameId}/relay"
                        : (SportsWidget.LeagueNaverUrlPublic.TryGetValue(_league, out var u)
                            ? u : "https://sports.naver.com");
                    try
                    {
                        System.Diagnostics.Process.Start(
                            new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                    }
                    catch { }
                }
            };
        }

        private static async Task LoadLogoAsync(string url, Image img)
        {
            try
            {
                using var http = new HttpClient();
                var bytes = await http.GetByteArrayAsync(url).ConfigureAwait(false);
                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption    = BitmapCacheOption.OnLoad;
                bmp.StreamSource   = ms;
                bmp.DecodePixelWidth = 48;
                bmp.EndInit();
                bmp.Freeze();
                img.Dispatcher.Invoke(() => img.Source = bmp);
            }
            catch { }
        }

        private async Task PollAsync()
        {
            try
            {
                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.TryParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                http.Timeout = TimeSpan.FromSeconds(10);

                string? newScore  = null;
                string? newStatus = null;

                if (_league == "KBO" || _league == "K리그")
                {
                    string upper = _league == "KBO" ? "kbaseball" : "kfootball";
                    string today = DateTime.Now.ToString("yyyy-MM-dd");
                    string json  = await http.GetStringAsync(
                        $"https://api-gw.sports.naver.com/schedule/games?fields=basic&upperCategoryId={upper}&fromDate={today}&toDate={today}&size=50");
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("result", out var r) &&
                        r.TryGetProperty("games", out var games) &&
                        games.ValueKind != JsonValueKind.Null)
                    {
                        foreach (var game in games.EnumerateArray())
                        {
                            string gid = game.TryGetProperty("gameId", out var gidEl) ? gidEl.GetString() ?? "" : "";
                            if (gid != _match.NaverGameId) continue;

                            int h  = game.TryGetProperty("homeTeamScore", out var hs) ? hs.GetInt32() : 0;
                            int a  = game.TryGetProperty("awayTeamScore", out var aws) ? aws.GetInt32() : 0;
                            string sc = game.TryGetProperty("statusCode", out var scEl) ? scEl.GetString() ?? "" : "";
                            string si = game.TryGetProperty("statusInfo",  out var siEl) ? siEl.GetString() ?? "" : "";

                            if (sc == "RESULT")
                            { newScore = $"{a} - {h}"; newStatus = "FINISHED"; }
                            else if (sc == "STARTED" || sc == "LIVE")
                            { newScore = $"{a} - {h}{(string.IsNullOrEmpty(si) ? "" : $" ({si})")}"; newStatus = "IN_PROGRESS"; }
                            break;
                        }
                    }
                }

                if (newScore != null)
                {
                    Dispatcher.Invoke(() =>
                    {
                        _scoreText.Text = newScore;
                        if (newStatus == "FINISHED")
                        {
                            _statusText.Text     = "종료";
                            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
                            _scoreText.Foreground  = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                            _scoreText.FontSize    = 16;
                            _pollTimer.Stop();

                            var closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                            closeTimer.Tick += (s, e) => { closeTimer.Stop(); this.Close(); };
                            closeTimer.Start();
                        }
                    });
                }
            }
            catch { }
        }
    }
}
