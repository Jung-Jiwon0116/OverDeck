// =====================================================================
// BluetoothWidget.xaml.cs — 블루투스 제어 위젯 동작 로직
// =====================================================================
// 핵심 역할:
//   1) 위젯 로드 시 Windows Radio API로 BT 어댑터 탐색 및 현재 상태 UI 반영
//   2) [켜기/끄기] 버튼으로 블루투스 ON/OFF 전환
//   3) [🔍] 버튼으로 Row 2 탐색 패널을 접고 펼침 (위젯 높이 자동 조절)
//   4) 탐색 패널 내부 [검색/중지] 버튼으로 DeviceWatcher 직접 제어
//
// 탐색 패널 통합:
//   기존 BluetoothScanWindow(별도 창) 방식을 제거하고
//   위젯 자체를 확장하는 방식으로 변경하였다.
//   - [🔍] 클릭 시: scanPanel.Visibility = Visible + SizeToContent = Height
//   - [🔍] 재클릭 시: scanPanel.Visibility = Collapsed + Height = COLLAPSED_HEIGHT
//   SizeToContent.Height를 사용하므로 장치 수에 따라 위젯 높이가 자동 조절된다.
//   (단, MaxHeight="160"으로 장치 목록의 최대 높이를 제한함)
//
// 사용하는 Windows Runtime(WinRT) API:
//   Windows.Devices.Radios
//     - Radio           : 무선 하드웨어(BT, Wi-Fi 등) 제어
//     - RadioState      : On / Off / Disabled / Unknown
//     - RadioKind       : Bluetooth / WiFi 등 구분
//     - RadioAccessStatus: Allowed / DeniedByUser / DeniedBySystem
//   Windows.Devices.Enumeration
//     - DeviceWatcher       : 주변 BT 장치를 실시간 감시
//     - DeviceInformation   : 개별 BT 장치의 속성(이름, 연결/페어링 여부)
//     - DeviceInformationUpdate: 장치 속성 변경 내용
//     - DeviceInformationKind.AssociationEndpoint: 실제 BT 장치 탐색 타입
//
// 스레드 주의사항:
//   DeviceWatcher 콜백(Added, Removed, Updated 등)은 백그라운드 스레드에서 실행된다.
//   WPF UI 변경은 UI 스레드에서만 가능하므로 Dispatcher.InvokeAsync()를 경유한다.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Widget_base1
{
    public partial class BluetoothWidget : WidgetBase
    {
        // ── 상수 ─────────────────────────────────────────────────────────

        // 탐색 패널이 접혔을 때의 위젯 기본 높이
        private const double COLLAPSED_HEIGHT = 95;

        // ── 필드 ─────────────────────────────────────────────────────────

        // 시스템 블루투스 Radio 객체 (null이면 어댑터 없음 또는 권한 거부)
        private Radio? _bluetoothRadio;

        // 탐색 패널 현재 펼침 여부
        private bool _isPanelExpanded = false;

        // DeviceWatcher가 현재 실행 중인지 나타내는 플래그
        private bool _isScanning = false;

        // 주변 BT 장치를 실시간 감시하는 DeviceWatcher
        private DeviceWatcher? _deviceWatcher;

        // 발견된 장치의 DeviceInformation 보관 (Id → 객체) — 페어링 요청에 사용
        private readonly Dictionary<string, DeviceInformation> _deviceInfoMap = new();

        // 발견된 장치의 현재 연결·페어링 상태 보관 (Id → (IsConnected, IsPaired))
        private readonly Dictionary<string, (bool IsConnected, bool IsPaired)> _deviceStateMap = new();

        // ── 생성자 ───────────────────────────────────────────────────────

        public BluetoothWidget()
        {
            InitializeComponent();

            // 위젯이 닫힐 때(ControlPanel ✕ 포함) DeviceWatcher 정리
            this.Closed += (s, e) => StopDeviceWatcher();

            Loaded += async (s, e) =>
            {
                // ApplyStoredLayout()이 펼쳐진 높이를 복원했을 수 있으므로
                // 항상 접힌 상태(95px)로 시작
                this.SizeToContent = SizeToContent.Manual;
                this.Height = COLLAPSED_HEIGHT;

                await InitializeBluetoothAsync();
            };
        }

        // ══════════════════════════════════════════════════════════════════
        // 블루투스 Radio 초기화
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 시스템 BT 어댑터를 찾아 현재 상태를 UI에 반영한다.
        /// StateChanged 이벤트로 외부 상태 변경도 자동 감지한다.
        /// </summary>
        private async Task InitializeBluetoothAsync()
        {
            try
            {
                var access = await Radio.RequestAccessAsync();
                if (access != RadioAccessStatus.Allowed)
                {
                    UpdateUI(null);
                    return;
                }

                var radios = await Radio.GetRadiosAsync();
                _bluetoothRadio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);

                // 외부(시스템 설정 등)에서 BT 상태가 바뀌면 자동으로 UI 갱신
                if (_bluetoothRadio != null)
                    _bluetoothRadio.StateChanged += (radio, _) =>
                        Dispatcher.InvokeAsync(() => UpdateUI(radio.State));

                UpdateUI(_bluetoothRadio?.State);
            }
            catch
            {
                UpdateUI(null);
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // 켜기/끄기 상태 UI 갱신
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 블루투스 상태(RadioState)에 따라 인디케이터 색상과 버튼 텍스트를 갱신한다.
        ///   On  → 초록 인디케이터 / "켜짐"     / [끄기] 버튼 (빨강)
        ///   Off → 회색 인디케이터 / "꺼짐"     / [켜기] 버튼 (파랑)
        ///   null/기타 → 주황 인디케이터 / "사용 불가" / [–] 버튼 (비활성)
        /// </summary>
        private void UpdateUI(RadioState? state)
        {
            switch (state)
            {
                case RadioState.On:
                    ellipseStatus.Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                    txtStatus.Text = "켜짐";
                    txtStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                    btnToggle.Content = "끄기";
                    btnToggle.Background = new SolidColorBrush(Color.FromRgb(0x8B, 0x2D, 0x2D));
                    btnToggle.IsEnabled = true;
                    break;

                case RadioState.Off:
                    ellipseStatus.Fill = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77));
                    txtStatus.Text = "꺼짐";
                    txtStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
                    btnToggle.Content = "켜기";
                    btnToggle.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x5F, 0x8B));
                    btnToggle.IsEnabled = true;
                    break;

                default:
                    ellipseStatus.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0x00));
                    txtStatus.Text = "사용 불가";
                    txtStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0x00));
                    btnToggle.Content = "–";
                    btnToggle.Background = new SolidColorBrush(Color.FromRgb(0x3F, 0x3F, 0x3F));
                    btnToggle.IsEnabled = false;
                    break;
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // 이벤트 핸들러 — 켜기/끄기
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// [켜기/끄기] 버튼: 현재 BT 상태를 반전한다.
        /// 중복 클릭 방지를 위해 SetStateAsync 실행 중 버튼을 비활성화한다.
        /// </summary>
        private async void btnToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_bluetoothRadio == null) return;

            btnToggle.IsEnabled = false;
            try
            {
                var target = _bluetoothRadio.State == RadioState.On
                    ? RadioState.Off : RadioState.On;
                var result = await _bluetoothRadio.SetStateAsync(target);
                if (result != RadioAccessStatus.Allowed)
                    UpdateUI(_bluetoothRadio.State);
            }
            catch
            {
                UpdateUI(_bluetoothRadio.State);
            }
            finally
            {
                btnToggle.IsEnabled = (_bluetoothRadio != null);
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // 이벤트 핸들러 — 탐색 패널 토글
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// [🔍] 버튼: 탐색 패널을 접고 펼치는 토글 동작.
        ///
        /// 펼칠 때:
        ///   1) scanPanel.Visibility = Visible
        ///   2) SizeToContent = Height → 위젯이 컨텐츠에 맞게 자동으로 늘어남
        ///   3) DeviceWatcher 검색 자동 시작
        ///   4) 버튼 아이콘 🔍 → 🔼 (접힘 유도 시각 피드백)
        ///
        /// 접을 때:
        ///   1) DeviceWatcher 중지
        ///   2) scanPanel.Visibility = Collapsed
        ///   3) SizeToContent = Manual + Height = COLLAPSED_HEIGHT (95px)
        ///   4) 버튼 아이콘 🔼 → 🔍
        /// </summary>
        private async void btnScan_Click(object sender, RoutedEventArgs e)
        {
            if (_isPanelExpanded)
            {
                // ── 패널 접기 ─────────────────────────────────────────
                _isPanelExpanded = false;
                StopDeviceWatcher();
                scanPanel.Visibility = Visibility.Collapsed;
                this.SizeToContent = SizeToContent.Manual;
                this.Height = COLLAPSED_HEIGHT;
                btnScan.Content = "🔍";
            }
            else
            {
                // ── 패널 펼치기 ───────────────────────────────────────
                _isPanelExpanded = true;
                scanPanel.Visibility = Visibility.Visible;
                // 컨텐츠 높이에 맞게 위젯을 자동으로 늘린다
                this.SizeToContent = SizeToContent.Height;
                btnScan.Content = "🔼";
                await StartScanAsync();
            }
        }

        /// <summary>
        /// 탐색 패널 내부 [🔍 검색 / ■ 중지] 버튼:
        ///   _isScanning == false → StartScanAsync() 호출
        ///   _isScanning == true  → StopDeviceWatcher() 호출
        /// </summary>
        private async void btnScanToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning)
                StopDeviceWatcher();
            else
                await StartScanAsync();
        }

        // ══════════════════════════════════════════════════════════════════
        // DeviceWatcher 시작 / 중지
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// BT 상태를 확인한 후 DeviceWatcher를 생성·시작한다.
        ///
        /// AQS 필터(bluetoothProtocolGuid):
        ///   GUID {e0cbf06c-...}는 클래식 블루투스(BR/EDR) 프로토콜 식별자.
        ///   이 필터로 Wi-Fi·LTE 등을 제외하고 BT 장치만 탐색한다.
        ///
        /// DeviceInformationKind.AssociationEndpoint:
        ///   드라이버 인터페이스가 아닌 실제 BT 하드웨어 장치를 탐색한다.
        ///
        /// requestedProperties:
        ///   "System.Devices.Aep.IsConnected": 현재 연결 여부 (bool)
        ///   "System.Devices.Aep.IsPaired"   : 페어링(등록) 여부 (bool)
        /// </summary>
        private async Task StartScanAsync()
        {
            // BT 꺼짐 확인
            bool btOn = await IsBluetoothOnAsync();
            if (!btOn)
            {
                txtScanStatus.Text = "블루투스가 꺼져 있습니다";
                txtScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0x00));
                return;
            }

            // 기존 검색 중단 + 목록 초기화
            StopDeviceWatcher();
            deviceListPanel.Children.Clear();
            _deviceInfoMap.Clear();
            _deviceStateMap.Clear();
            UpdateEmptyState();

            // 검색 중 UI
            txtScanStatus.Text = "검색 중...";
            txtScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00));
            btnScanToggle.Content = "■ 중지";
            btnScanToggle.Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x2D, 0x2D));
            _isScanning = true;

            // DeviceWatcher 생성
            const string bluetoothProtocolGuid =
                "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"";
            string[] requestedProperties =
            {
                "System.Devices.Aep.IsConnected",
                "System.Devices.Aep.IsPaired"
            };

            _deviceWatcher = DeviceInformation.CreateWatcher(
                bluetoothProtocolGuid,
                requestedProperties,
                DeviceInformationKind.AssociationEndpoint
            );

            // 콜백은 모두 백그라운드 스레드 → Dispatcher.InvokeAsync로 UI 스레드 전환
            _deviceWatcher.Added             += (w, info)   => Dispatcher.InvokeAsync(() => AddDeviceToList(info));
            _deviceWatcher.Removed           += (w, upd)    => Dispatcher.InvokeAsync(() => RemoveDeviceFromList(upd.Id));
            _deviceWatcher.Updated           += (w, upd)    => Dispatcher.InvokeAsync(() => UpdateDeviceInList(upd));
            _deviceWatcher.EnumerationCompleted += (w, _)   => Dispatcher.InvokeAsync(OnEnumerationCompleted);
            _deviceWatcher.Stopped           += (w, _)      => Dispatcher.InvokeAsync(OnWatcherStopped);

            _deviceWatcher.Start();
        }

        /// <summary>
        /// DeviceWatcher를 안전하게 정지한다.
        /// Started / EnumerationCompleted 상태에서만 Stop() 호출 가능하므로
        /// 상태를 먼저 확인한다.
        /// _isScanning = false로 먼저 설정해 OnWatcherStopped의 중복 UI 갱신을 방지한다.
        /// </summary>
        private void StopDeviceWatcher()
        {
            if (_deviceWatcher == null) return;

            _isScanning = false; // 먼저 해제 (OnWatcherStopped 중복 UI 갱신 방지)

            if (_deviceWatcher.Status == DeviceWatcherStatus.Started ||
                _deviceWatcher.Status == DeviceWatcherStatus.EnumerationCompleted)
                _deviceWatcher.Stop();

            _deviceWatcher = null;
        }

        // ══════════════════════════════════════════════════════════════════
        // 장치 목록 UI 조작
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 새로운 BT 장치 발견 시 목록 패널에 행을 추가한다.
        ///
        /// 인디케이터 색상:
        ///   초록(#4CAF50) → 현재 연결 중
        ///   파랑(#429CE3) → 페어링됨 (현재 미연결)
        ///   회색(#777777) → 미페어링 장치
        ///
        /// row.Tag = deviceInfo.Id: RemoveDeviceFromList / UpdateDeviceInList에서
        ///   이 ID로 해당 행을 식별한다.
        /// </summary>
        private void AddDeviceToList(DeviceInformation deviceInfo)
        {
            bool isConnected = deviceInfo.Properties.TryGetValue(
                "System.Devices.Aep.IsConnected", out var c) && c is bool bc && bc;
            bool isPaired = deviceInfo.Properties.TryGetValue(
                "System.Devices.Aep.IsPaired", out var p) && p is bool bp && bp;

            // 상태·객체 보관
            _deviceInfoMap[deviceInfo.Id]  = deviceInfo;
            _deviceStateMap[deviceInfo.Id] = (isConnected, isPaired);

            string displayName = string.IsNullOrWhiteSpace(deviceInfo.Name)
                ? "(이름 없음)" : deviceInfo.Name;

            // 장치 행 컨테이너
            var row = new Border
            {
                Background   = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)),
                CornerRadius = new CornerRadius(6),
                Margin       = new Thickness(0, 2, 0, 2),
                Padding      = new Thickness(8, 5, 8, 5),
                Tag          = deviceInfo.Id
            };

            var rowContent = new Grid();
            rowContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 상태 인디케이터 원
            var dotColor = isConnected ? Color.FromRgb(0x4C, 0xAF, 0x50)
                         : isPaired   ? Color.FromRgb(0x42, 0x9C, 0xE3)
                                      : Color.FromRgb(0x77, 0x77, 0x77);
            var dot = new Ellipse
            {
                Width             = 7, Height = 7,
                Fill              = new SolidColorBrush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(dot, 0);

            // 장치 이름
            var nameText = new TextBlock
            {
                Text              = displayName,
                Foreground        = isConnected
                    ? new SolidColorBrush(Color.FromRgb(0x90, 0xEE, 0x90))
                    : Brushes.White,
                FontSize          = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming      = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(nameText, 1);

            // 액션 버튼 (연결 상태에 따라 페어링/연결/연결 해제)
            string deviceId = deviceInfo.Id;
            var actionBtn = CreateDeviceActionButton(isConnected, isPaired);
            actionBtn.Click += async (s, e) =>
            {
                _deviceStateMap.TryGetValue(deviceId, out var state);
                if (!state.IsPaired)
                {
                    if (_deviceInfoMap.TryGetValue(deviceId, out var di))
                        await PairDeviceAsync(di, actionBtn);
                }
                else
                {
                    OpenBluetoothSettings();
                }
            };
            Grid.SetColumn(actionBtn, 2);

            rowContent.Children.Add(dot);
            rowContent.Children.Add(nameText);
            rowContent.Children.Add(actionBtn);
            row.Child = rowContent;

            deviceListPanel.Children.Add(row);
            UpdateEmptyState();
        }

        // 장치 행 액션 버튼 생성 (공통 스타일 + 상태별 색·텍스트)
        private static Button CreateDeviceActionButton(bool isConnected, bool isPaired)
        {
            var btn = new Button
            {
                Width = 58, Height = 20, FontSize = 10,
                Foreground = Brushes.White, BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };

            // 둥근 모서리 템플릿
            var bdrFactory = new FrameworkElementFactory(typeof(Border));
            bdrFactory.SetBinding(Border.BackgroundProperty,
                new System.Windows.Data.Binding("Background")
                { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bdrFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            bdrFactory.SetValue(Border.PaddingProperty, new Thickness(4, 1, 4, 1));
            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bdrFactory.AppendChild(cpFactory);
            btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = bdrFactory };

            UpdateActionButton(btn, isConnected, isPaired);
            return btn;
        }

        // 버튼 텍스트·색상을 연결 상태에 맞게 갱신
        private static void UpdateActionButton(Button btn, bool isConnected, bool isPaired)
        {
            if (isConnected)
            {
                btn.Content    = "연결 해제";
                btn.Background = new SolidColorBrush(Color.FromRgb(0x8B, 0x2D, 0x2D));
                btn.ToolTip    = "Windows 블루투스 설정에서 연결 해제";
            }
            else if (isPaired)
            {
                btn.Content    = "연결";
                btn.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x5F, 0x8B));
                btn.ToolTip    = "Windows 블루투스 설정에서 연결";
            }
            else
            {
                btn.Content    = "페어링";
                btn.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x6B, 0x3A));
                btn.ToolTip    = "이 장치와 PC를 페어링";
            }
        }

        /// <summary>
        /// 장치가 범위를 벗어났을 때 목록에서 해당 행을 제거한다.
        /// 역방향 순회로 제거 도중 인덱스 변경 문제를 방지한다.
        /// </summary>
        private void RemoveDeviceFromList(string deviceId)
        {
            _deviceInfoMap.Remove(deviceId);
            _deviceStateMap.Remove(deviceId);

            for (int i = deviceListPanel.Children.Count - 1; i >= 0; i--)
            {
                if (deviceListPanel.Children[i] is FrameworkElement el &&
                    el.Tag?.ToString() == deviceId)
                {
                    deviceListPanel.Children.RemoveAt(i);
                    break;
                }
            }
            UpdateEmptyState();
        }

        /// <summary>
        /// 장치 속성(연결 상태 등) 변경 시 해당 행의 색상과 뱃지를 갱신한다.
        /// 전체 행을 재생성하지 않고 변경된 속성만 최소한으로 업데이트한다.
        /// </summary>
        private void UpdateDeviceInList(DeviceInformationUpdate infoUpdate)
        {
            // 상태 맵 업데이트
            _deviceStateMap.TryGetValue(infoUpdate.Id, out var current);
            bool isConnected = current.IsConnected;
            bool isPaired    = current.IsPaired;
            bool changed     = false;

            if (infoUpdate.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var cv) && cv is bool newConn)
            { isConnected = newConn; changed = true; }
            if (infoUpdate.Properties.TryGetValue("System.Devices.Aep.IsPaired", out var pv) && pv is bool newPaired)
            { isPaired = newPaired; changed = true; }

            if (!changed) return;
            _deviceStateMap[infoUpdate.Id] = (isConnected, isPaired);

            // 행 UI 갱신
            foreach (var child in deviceListPanel.Children)
            {
                if (child is Border row && row.Tag?.ToString() == infoUpdate.Id)
                {
                    if (row.Child is not Grid rowContent) break;

                    var dotColor = isConnected ? Color.FromRgb(0x4C, 0xAF, 0x50)
                                 : isPaired   ? Color.FromRgb(0x42, 0x9C, 0xE3)
                                              : Color.FromRgb(0x77, 0x77, 0x77);

                    if (rowContent.Children[0] is Ellipse dot)
                        dot.Fill = new SolidColorBrush(dotColor);

                    if (rowContent.Children[1] is TextBlock nameText)
                        nameText.Foreground = isConnected
                            ? new SolidColorBrush(Color.FromRgb(0x90, 0xEE, 0x90))
                            : Brushes.White;

                    if (rowContent.Children[2] is Button actionBtn)
                        UpdateActionButton(actionBtn, isConnected, isPaired);

                    break;
                }
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // DeviceWatcher 콜백
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 초기 열거 완료 후 결과 요약을 상태 텍스트에 표시한다.
        /// 이후에도 Added / Removed / Updated 이벤트는 계속 발생한다.
        /// </summary>
        private void OnEnumerationCompleted()
        {
            int count = deviceListPanel.Children.Count;
            txtScanStatus.Text = count > 0 ? $"{count}개 장치 발견" : "주변 장치 없음";
            txtScanStatus.Foreground = count > 0
                ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50))
                : new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
        }

        /// <summary>
        /// DeviceWatcher가 완전히 정지한 후 UI를 "검색 시작" 상태로 복원한다.
        /// _isScanning = true인 경우(재시작 흐름)에는 UI를 복원하지 않는다.
        /// </summary>
        private void OnWatcherStopped()
        {
            if (_isScanning) return; // StartScanAsync()가 즉시 재시작하는 경우 무시

            btnScanToggle.Content = "🔍 검색";
            btnScanToggle.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x5F, 0x8B));
            txtScanStatus.Text = "검색이 중지되었습니다";
            txtScanStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
        }

        // ══════════════════════════════════════════════════════════════════
        // 페어링 / 설정 창 열기
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 미페어링 장치와 PC를 페어링한다.
        /// PairAsync()는 Windows가 자체 확인 UI를 표시하므로 추가 다이얼로그 불필요.
        /// 페어링 성공 시 DeviceWatcher가 Updated 이벤트를 발생시켜 버튼이 "연결"로 변경된다.
        /// </summary>
        private async Task PairDeviceAsync(DeviceInformation deviceInfo, Button btn)
        {
            btn.IsEnabled = false;
            var prevContent = btn.Content;
            btn.Content = "...";
            try
            {
                var result = await deviceInfo.Pairing.PairAsync();

                if (result.Status != DevicePairingResultStatus.Paired &&
                    result.Status != DevicePairingResultStatus.AlreadyPaired)
                {
                    // 실패 시 버튼 복원
                    _deviceStateMap.TryGetValue(deviceInfo.Id, out var s);
                    UpdateActionButton(btn, s.IsConnected, s.IsPaired);
                }
                // 성공 시 DeviceWatcher Updated 이벤트가 버튼 상태를 자동 갱신
            }
            catch
            {
                _deviceStateMap.TryGetValue(deviceInfo.Id, out var s);
                UpdateActionButton(btn, s.IsConnected, s.IsPaired);
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }

        /// <summary>Windows 블루투스 설정 창 열기 (연결/해제는 설정 창에서 수행).</summary>
        private static void OpenBluetoothSettings()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName        = "ms-settings:bluetooth",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void btnOpenSettings_Click(object sender, RoutedEventArgs e)
            => OpenBluetoothSettings();

        // ══════════════════════════════════════════════════════════════════
        // 보조 메서드
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// 장치 목록이 비어 있을 때 "발견된 장치가 없습니다" 텍스트를 표시하고
        /// 항목이 있으면 숨긴다.
        /// </summary>
        private void UpdateEmptyState()
        {
            txtEmpty.Visibility = deviceListPanel.Children.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// 시스템 BT Radio가 켜져 있는지 확인한다.
        /// 어댑터 없거나 권한 거부 시 false를 반환한다.
        /// </summary>
        private static async Task<bool> IsBluetoothOnAsync()
        {
            try
            {
                var access = await Radio.RequestAccessAsync();
                if (access != RadioAccessStatus.Allowed) return false;
                var radios = await Radio.GetRadiosAsync();
                var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
                return bt?.State == RadioState.On;
            }
            catch { return false; }
        }
    }
}
