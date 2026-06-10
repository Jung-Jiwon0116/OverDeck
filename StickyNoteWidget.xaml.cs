using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widget_base1
{
    // ════════════════════════════════════════════════════════
    // 메모 데이터 모델
    // ════════════════════════════════════════════════════════

    public class StickyNoteData
    {
        public string Id { get; set; } = "";
        public string Content { get; set; } = "";
        public string Title { get; set; } = "새 메모";
        public string Preview { get; set; } = "";
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public double Width { get; set; } = 250;
        public double Height { get; set; } = 250;
        public bool IsOpen { get; set; } = false;
        public string ColorHex { get; set; } = "#CCFDF9E3";
    }

    // ════════════════════════════════════════════════════════
    // 색상 팔레트 — 알파 0xCC (약 80% 불투명)
    // ════════════════════════════════════════════════════════

    public static class StickyNoteColors
    {
        public static readonly List<(string Name, string Hex)> Palette = new()
        {
            ("노란색",  "#CCFDF9E3"),
            ("하늘색",  "#CCE3F4FD"),
            ("초록색",  "#CCE3FDE9"),
            ("분홍색",  "#CCFDE3EF"),
            ("보라색",  "#CCF0E3FD"),
            ("주황색",  "#CCFDF0E3"),
            ("흰색",    "#CCF8F8F8"),
            ("진회색",  "#CC2D2D2D"),
        };
    }

    // ════════════════════════════════════════════════════════
    // 메모 저장소 (static)
    // ════════════════════════════════════════════════════════

    public static class StickyNoteStore
    {
        private static readonly string SavePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OverDeck", "stickynotes.json");

        public static List<StickyNoteData> Notes { get; private set; } = new();
        public static Dictionary<string, StickyNoteWidget> OpenWindows { get; } = new();
        public static StickyNoteListWindow? ListWindow { get; set; }
        public static event Action? NotesChanged;

        // 전체 메모에 공통 적용되는 글로벌 색상
        public static string GlobalColorHex { get; private set; } = "#CCFDF9E3";

        static StickyNoteStore() { Load(); }

        public static void Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                string json = File.ReadAllText(SavePath);
                Notes = JsonSerializer.Deserialize<List<StickyNoteData>>(json) ?? new();
                // 가장 최근 수정 메모의 색상으로 글로벌 색상 초기화
                var latest = Notes.OrderByDescending(n => n.UpdatedAt).FirstOrDefault();
                if (latest != null && !string.IsNullOrEmpty(latest.ColorHex))
                    GlobalColorHex = latest.ColorHex;
            }
            catch { Notes = new(); }
        }

        public static void Save()
        {
            try
            {
                string? dir = Path.GetDirectoryName(SavePath);
                if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(Notes,
                    new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SavePath, json);
                NotesChanged?.Invoke();
            }
            catch { }
        }

        public static StickyNoteData CreateNote(double left = double.NaN, double top = double.NaN)
        {
            var note = new StickyNoteData
            {
                Id = Guid.NewGuid().ToString(),
                Content = "",
                Title = "새 메모",
                UpdatedAt = DateTime.Now,
                Left = left,
                Top = top,
                Width = 250,
                Height = 250,
                IsOpen = true,
                ColorHex = GlobalColorHex   // 현재 글로벌 색상 적용
            };
            Notes.Insert(0, note);
            Save();
            return note;
        }

        public static void UpdateNote(string id, string content)
        {
            var note = Notes.FirstOrDefault(n => n.Id == id);
            if (note == null) return;
            note.Content = content;
            note.UpdatedAt = DateTime.Now;
            string firstLine = content.Split('\n')[0].Trim();
            note.Title = string.IsNullOrWhiteSpace(firstLine) ? "빈 메모"
                       : firstLine.Length > 20 ? firstLine.Substring(0, 20) + ".."
                       : firstLine;
            var lines = content.Split('\n');
            string preview = lines.Length > 1 ? string.Join(" ", lines.Skip(1)).Trim() : "";
            note.Preview = preview.Length > 30 ? preview.Substring(0, 30) + ".." : preview;
            Save();
        }

        public static void UpdateLayout(string id, double left, double top, double width, double height)
        {
            var note = Notes.FirstOrDefault(n => n.Id == id);
            if (note == null) return;
            note.Left = left; note.Top = top; note.Width = width; note.Height = height;
            Save();
        }

        // 색상 변경 — 글로벌 색상 업데이트 + 모든 열린 창에 즉시 반영
        public static void UpdateColor(string id, string colorHex)
        {
            GlobalColorHex = colorHex;

            // 모든 메모의 색상을 동기화
            foreach (var note in Notes)
                note.ColorHex = colorHex;
            Save();

            // 현재 열려 있는 모든 스티커 메모 창에 적용
            foreach (var win in OpenWindows.Values)
                win.ApplyColor(colorHex);

            // 목록 창 배경도 업데이트
            ListWindow?.ApplyNoteColor(colorHex);
        }

        public static void SetOpen(string id, bool isOpen)
        {
            var note = Notes.FirstOrDefault(n => n.Id == id);
            if (note == null) return;
            note.IsOpen = isOpen;
            Save();
        }

        public static void DeleteNote(string id)
        {
            Notes.RemoveAll(n => n.Id == id);
            Save();
        }

        public static void OnWindowClosed(string noteId)
        {
            if (!OpenWindows.ContainsKey(noteId)) return;
            OpenWindows.Remove(noteId);
            if (OpenWindows.Count == 0)
            {
                var listWin = ListWindow;
                ListWindow = null;
                listWin?.Close();
            }
        }

        public static StickyNoteWidget ShowNote(string noteId, double opacity = 1.0)
        {
            if (OpenWindows.TryGetValue(noteId, out var existing))
            {
                existing.Activate();
                return existing;
            }
            var mainWindow = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            var widget = new StickyNoteWidget(noteId);
            widget.Opacity = opacity;
            OpenWindows[noteId] = widget;
            widget.Closed += (s, e) => OnWindowClosed(noteId);
            if (mainWindow != null) mainWindow.widgets.Add(widget);
            widget.Show();
            return widget;
        }

        public static void RestoreOpenNotes()
        {
            foreach (var note in Notes.Where(n => n.IsOpen).ToList())
            {
                if (OpenWindows.ContainsKey(note.Id)) continue;
                ShowNote(note.Id);
            }
        }

        // 전체 메뉴 바 버튼 전용 — 마지막 수정 메모를 열거나 앞으로 가져옴 (새 메모 생성 안 함)
        public static StickyNoteWidget ShowOrActivateLastNote(List<WidgetBase> widgets)
        {
            // 내용이 있는 메모 중 최근 수정순, 없으면 전체 중 첫 번째, 없으면 새로 생성
            var note = Notes.Where(n => !string.IsNullOrWhiteSpace(n.Content))
                            .OrderByDescending(n => n.UpdatedAt)
                            .FirstOrDefault()
                        ?? Notes.FirstOrDefault()
                        ?? CreateNote();

            if (OpenWindows.TryGetValue(note.Id, out var existing))
            {
                existing.Activate();
                return existing;
            }

            var widget = ShowNote(note.Id);
            if (!widgets.Contains(widget)) widgets.Add(widget);
            return widget;
        }

        // + 버튼 전용 — 현재 열린 메모 근처에 새 메모 생성
        public static StickyNoteWidget AddNewNote(double left, double top, double opacity)
        {
            var note = CreateNote(left, top);
            return ShowNote(note.Id, opacity);
        }

        public static StickyNoteWidget OpenOrCreateNote(List<WidgetBase> widgets)
        {
            StickyNoteData note;
            if (OpenWindows.Count > 0)
                note = CreateNote();
            else
                note = Notes.Where(n => !string.IsNullOrWhiteSpace(n.Content))
                    .OrderByDescending(n => n.UpdatedAt).FirstOrDefault() ?? CreateNote();
            var widget = ShowNote(note.Id);
            if (!widgets.Contains(widget)) widgets.Add(widget);
            return widget;
        }

        public static StickyNoteWidget OpenNote(StickyNoteData note, double opacity = 1.0, bool topmost = false)
            => ShowNote(note.Id, opacity);
    }

    // ════════════════════════════════════════════════════════
    // 스티커 메모 위젯
    // ════════════════════════════════════════════════════════

    public partial class StickyNoteWidget : WidgetBase
    {
        // 배경화면 그라데이션 비적용 + 전체 테마 색상 적용 제외
        protected override bool UseWallpaperBackground => false;
        protected override bool SupportsTheme => false;

        public string NoteId => _noteId;

        private readonly string _noteId;
        private readonly DispatcherTimer _saveTimer;
        private bool _isLoading = false;
        private bool _isDeleting = false;
        private Border _rootBorder = null;

        public StickyNoteWidget() : this(
            StickyNoteStore.Notes
                .Where(n => !string.IsNullOrWhiteSpace(n.Content))
                .OrderByDescending(n => n.UpdatedAt)
                .FirstOrDefault()?.Id ?? StickyNoteStore.CreateNote().Id)
        { }

        public StickyNoteWidget(string noteId)
        {
            InitializeComponent();
            SetIndividualTopmost(true);
            _noteId = noteId;

            var note = StickyNoteStore.Notes.FirstOrDefault(n => n.Id == noteId);
            if (note != null)
            {
                if (!double.IsNaN(note.Left)) this.Left = note.Left;
                if (!double.IsNaN(note.Top)) this.Top = note.Top;
                if (note.Width > 0) this.Width = note.Width;
                if (note.Height > 0) this.Height = note.Height;
            }

            this.Loaded += (s, e) =>
            {
                _rootBorder = FindRootBorder();
                // 글로벌 색상 적용 (개별 메모 ColorHex 대신 GlobalColorHex 사용)
                ApplyColor(StickyNoteStore.GlobalColorHex);
            };

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _saveTimer.Tick += (s, e) =>
            {
                _saveTimer.Stop();
                SaveContent();
                // "저장됨" 표시 후 2초 뒤 자동 숨김
                txtSaveStatus.Text = "저장됨";
                var hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                hideTimer.Tick += (ts, te) => { ((DispatcherTimer)ts).Stop(); txtSaveStatus.Text = ""; };
                hideTimer.Start();
            };

            this.Closing += (s, e) =>
            {
                _saveTimer.Stop();
                SaveContent();
                if (_isDeleting) return;
                var n = StickyNoteStore.Notes.FirstOrDefault(x => x.Id == _noteId);
                if (n != null && string.IsNullOrWhiteSpace(n.Content))
                    StickyNoteStore.DeleteNote(_noteId);
                else
                {
                    StickyNoteStore.UpdateLayout(_noteId, this.Left, this.Top, this.Width, this.Height);
                    var app = Application.Current as App;
                    if (app == null || !app.IsShuttingDown)
                        StickyNoteStore.SetOpen(_noteId, false);
                }
            };

            // Closed 이벤트는 ShowNote()에서만 등록 (중복 방지)

            LoadContent();
            StickyNoteStore.SetOpen(_noteId, true);
            this.LocationChanged += SaveLayout;
            this.SizeChanged += SaveLayout;
            this.PreviewMouseDown += (s, e) => this.Activate();
        }

        private Border FindRootBorder()
        {
            if (this.Content is Border b) return b;
            if (this.Content is Grid g)
            {
                foreach (var child in g.Children)
                {
                    if (child is Grid inner)
                        foreach (var ic in inner.Children)
                            if (ic is Border rb) return rb;
                    if (child is Border sb && sb.IsHitTestVisible) return sb;
                }
            }
            return null;
        }

        public void ApplyColor(string colorHex)
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(colorHex);
                // 알파를 0xF0으로 고정하여 일관된 반투명 효과 유지
                color = Color.FromArgb(0xF0, color.R, color.G, color.B);

                var border = _rootBorder ?? FindRootBorder();
                if (border == null) return;
                _rootBorder = border;

                border.Background = new SolidColorBrush(color);

                bool isDark = color.R < 100 && color.G < 100 && color.B < 100;
                txtContent.Foreground = isDark
                    ? new SolidColorBrush(Colors.White)
                    : new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x00));
                txtSaveStatus.Foreground = isDark
                    ? new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF))
                    : new SolidColorBrush(Color.FromRgb(0xAA, 0xA9, 0x66));

                // 헤더 배경만 약간 어둡게, 버튼 색도 명시적으로 고정
                if (border.Child is Grid grid && grid.Children.Count > 0 &&
                    grid.Children[0] is Grid header)
                {
                    var hColor = Color.FromArgb(0xCC,
                        (byte)Math.Max(0, (int)color.R - 20),
                        (byte)Math.Max(0, (int)color.G - 20),
                        (byte)Math.Max(0, (int)color.B - 20));
                    header.Background = new SolidColorBrush(hColor);

                    var btnColor = isDark
                        ? new SolidColorBrush(Colors.White)
                        : new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x3A));

                    foreach (var child in header.Children)
                    {
                        if (child is Button btn)
                        {
                            btn.Foreground = btnColor;

                            // string Content → TextBlock으로 교체해서 색 강제 적용
                            if (btn.Content is string strContent)
                            {
                                btn.Content = new TextBlock
                                {
                                    Text = strContent,
                                    Foreground = btnColor,
                                    FontSize = btn.FontSize
                                };
                            }
                            else if (btn.Content is TextBlock tb)
                            {
                                tb.Foreground = btnColor;
                            }

                            // Path 아이콘(SVG 휴지통)도 같이 변경
                            if (btn.Content is Viewbox vb && vb.Child is Canvas canvas)
                                foreach (var el in canvas.Children)
                                    if (el is System.Windows.Shapes.Path p)
                                        p.Stroke = btnColor;
                        }
                    }
                }
            }
            catch { }
        }

        private void SaveContent() => StickyNoteStore.UpdateNote(_noteId, txtContent.Text);

        private void SaveLayout(object? sender, EventArgs e)
        {
            if (!this.IsLoaded) return;
            StickyNoteStore.UpdateLayout(_noteId, this.Left, this.Top, this.Width, this.Height);
        }

        private void LoadContent()
        {
            var note = StickyNoteStore.Notes.FirstOrDefault(n => n.Id == _noteId);
            if (note == null) return;
            _isLoading = true;
            txtContent.Text = note.Content;
            _isLoading = false;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, this);
        }

        private void txtContent_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void btnNewNote_Click(object sender, RoutedEventArgs e)
            => StickyNoteStore.AddNewNote(this.Left - 30, this.Top - 30, this.Opacity);

        private void btnList_Click(object sender, RoutedEventArgs e)
        {
            if (StickyNoteStore.ListWindow == null || !StickyNoteStore.ListWindow.IsVisible)
            {
                var listWin = new StickyNoteListWindow();
                StickyNoteStore.ListWindow = listWin;
                listWin.Left = this.Left - listWin.Width - 10;
                listWin.Top = this.Top;
                listWin.Show();
            }
            else StickyNoteStore.ListWindow.Activate();
        }

        private void btnColor_Click(object sender, RoutedEventArgs e)
        {
            var popup = new ColorPickerPopup(_noteId, this);
            popup.Owner = this;
            popup.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            popup.Show();
        }

        private void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show("이 메모를 삭제할까요?", "메모 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;
            _saveTimer.Stop();
            _isDeleting = true;
            StickyNoteStore.DeleteNote(_noteId);
            this.Close();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e) => this.Close();
    }

    // ════════════════════════════════════════════════════════
    // 색상 선택 팝업
    // ════════════════════════════════════════════════════════

    public class ColorPickerPopup : Window
    {
        private readonly string _noteId;
        private readonly StickyNoteWidget _owner;
        private bool _isClosed = false;

        public ColorPickerPopup(string noteId, StickyNoteWidget owner)
        {
            _noteId = noteId;
            _owner = owner;

            Title = "";
            Width = 220;
            Height = 80;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;

            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x2D, 0x2D, 0x2D)),
                CornerRadius = new CornerRadius(10),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8)
            };

            var panel = new WrapPanel { Orientation = Orientation.Horizontal };

            foreach (var (name, hex) in StickyNoteColors.Palette)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                var btn = new Button
                {
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(3),
                    Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
                    ToolTip = name,
                    Cursor = Cursors.Hand
                };
                btn.Template = RoundButtonTemplate();
                var capturedHex = hex;
                btn.Click += (s, e) =>
                {
                    _isClosed = true;
                    // GlobalColorHex 업데이트 + 모든 열린 창 동기화
                    StickyNoteStore.UpdateColor(_noteId, capturedHex);
                    this.Close();
                };
                panel.Children.Add(btn);
            }

            border.Child = panel;
            Content = border;

            this.Deactivated += (s, e) =>
            {
                if (this.IsLoaded && !_isClosed) { _isClosed = true; this.Close(); }
            };
        }

        private static ControlTemplate RoundButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var factory = new FrameworkElementFactory(typeof(Border));
            factory.SetBinding(Border.BackgroundProperty,
                new System.Windows.Data.Binding("Background")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            factory.SetBinding(Border.BorderBrushProperty,
                new System.Windows.Data.Binding("BorderBrush")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            factory.SetBinding(Border.BorderThicknessProperty,
                new System.Windows.Data.Binding("BorderThickness")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent)
                });
            template.VisualTree = factory;
            return template;
        }
    }

    // ════════════════════════════════════════════════════════
    // 스티커 메모 목록 창
    // ════════════════════════════════════════════════════════

    public partial class StickyNoteListWindow : WidgetBase
    {
        // 전체 테마/배경화면 색상 적용 제외
        protected override bool UseWallpaperBackground => false;
        protected override bool SupportsTheme => false;

        private ListBox _listBox = null!;
        private Border _border = null!;   // 색상 동기화용 참조

        public StickyNoteListWindow()
        {
            this.Title = "스티커 메모 목록";
            this.Width = 240;
            this.Height = 400;
            SetIndividualTopmost(true);

            BuildUI();

            // 생성 시점의 글로벌 색상 적용
            ApplyNoteColor(StickyNoteStore.GlobalColorHex);

            StickyNoteStore.NotesChanged += RefreshList;
            this.Closed += (s, e) =>
            {
                StickyNoteStore.NotesChanged -= RefreshList;
                if (StickyNoteStore.ListWindow == this)
                    StickyNoteStore.ListWindow = null;
            };

            RefreshList();
        }

        // 색상 변경 시 StickyNoteStore.UpdateColor에서 호출
        public void ApplyNoteColor(string colorHex)
        {
            try
            {
                if (_border == null) return;
                var color = (Color)ColorConverter.ConvertFromString(colorHex);
                color = Color.FromArgb(0xF0, color.R, color.G, color.B);
                _border.Background = new SolidColorBrush(color);

                var listBgColor = Color.FromArgb(0x88, color.R, color.G, color.B);
                _listBox.Background = new SolidColorBrush(listBgColor);
            }
            catch { }
        }

        private void BuildUI()
        {
            _border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF0, 0xFD, 0xF9, 0xE3)),
                CornerRadius = new CornerRadius(12),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xD8, 0x7A)),
                BorderThickness = new Thickness(1)
            };

            var grid = new Grid { Margin = new Thickness(10) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = new TextBlock
            {
                Text = "🗒️ 메모 목록",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x00)),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(title, 0);
            grid.Children.Add(title);

            _listBox = new ListBox
            {
                Background = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xF0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xD8, 0x7A)),
                BorderThickness = new Thickness(1)
            };

            // 항목 템플릿: 제목/미리보기 + 삭제 버튼
            var factory = new FrameworkElementFactory(typeof(Grid));
            var col1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var col2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            factory.AppendChild(col1);
            factory.AppendChild(col2);

            var infoStack = new FrameworkElementFactory(typeof(StackPanel));
            infoStack.SetValue(StackPanel.MarginProperty, new Thickness(4));
            infoStack.SetValue(Grid.ColumnProperty, 0);

            var titleFactory = new FrameworkElementFactory(typeof(TextBlock));
            titleFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title"));
            titleFactory.SetValue(TextBlock.FontSizeProperty, 12.0);
            titleFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            titleFactory.SetValue(TextBlock.ForegroundProperty,
                new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x00)));

            var previewFactory = new FrameworkElementFactory(typeof(TextBlock));
            previewFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Preview"));
            previewFactory.SetValue(TextBlock.FontSizeProperty, 10.0);
            previewFactory.SetValue(TextBlock.ForegroundProperty,
                new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x55)));
            previewFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

            infoStack.AppendChild(titleFactory);
            infoStack.AppendChild(previewFactory);

            var delBtn = new FrameworkElementFactory(typeof(Button));
            delBtn.SetValue(Button.ContentProperty, "✕");
            delBtn.SetValue(Button.WidthProperty, 20.0);
            delBtn.SetValue(Button.HeightProperty, 20.0);
            delBtn.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            delBtn.SetValue(Button.ForegroundProperty,
                new SolidColorBrush(Color.FromRgb(0xCC, 0x44, 0x44)));
            delBtn.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            delBtn.SetValue(Button.FontSizeProperty, 10.0);
            delBtn.SetValue(Button.CursorProperty, Cursors.Hand);
            delBtn.SetValue(Button.VerticalAlignmentProperty, VerticalAlignment.Center);
            delBtn.SetValue(Button.MarginProperty, new Thickness(4, 0, 4, 0));
            delBtn.SetValue(Grid.ColumnProperty, 1);
            delBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(DeleteItem_Click));

            factory.AppendChild(infoStack);
            factory.AppendChild(delBtn);

            _listBox.ItemTemplate = new DataTemplate { VisualTree = factory };
            _listBox.MouseDoubleClick += ListBox_DoubleClick;

            Grid.SetRow(_listBox, 1);
            grid.Children.Add(_listBox);

            var btnNew = new Button
            {
                Content = "+ 새 메모",
                Height = 30,
                Margin = new Thickness(0, 8, 0, 0),
                Background = new SolidColorBrush(Color.FromRgb(0xED, 0xE8, 0xB0)),
                Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x00)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD4, 0xCC, 0x66)),
                BorderThickness = new Thickness(1),
                FontSize = 12,
                Cursor = Cursors.Hand
            };
            btnNew.Click += (s, e) => { var note = StickyNoteStore.CreateNote(); StickyNoteStore.ShowNote(note.Id); };
            Grid.SetRow(btnNew, 2);
            grid.Children.Add(btnNew);

            _border.Child = grid;
            this.Content = _border;
        }

        private void DeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            var item = (btn.DataContext as StickyNoteData)
                    ?? ((btn.TemplatedParent as FrameworkElement)?.DataContext as StickyNoteData);
            if (item == null) return;

            var res = MessageBox.Show($"'{item.Title}' 메모를 삭제할까요?", "메모 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            if (StickyNoteStore.OpenWindows.TryGetValue(item.Id, out var win))
            {
                StickyNoteStore.OpenWindows.Remove(item.Id);
                win.Close();
            }
            StickyNoteStore.DeleteNote(item.Id);
        }

        private void RefreshList()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(RefreshList); return; }
            _listBox.ItemsSource = StickyNoteStore.Notes
                .Where(n => !string.IsNullOrWhiteSpace(n.Content))
                .OrderByDescending(n => n.UpdatedAt).ToList();
        }

        private void ListBox_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_listBox.SelectedItem is StickyNoteData note)
                StickyNoteStore.ShowNote(note.Id);
        }
    }
}
