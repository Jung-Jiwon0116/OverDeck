using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Widget_base1
{
    public partial class SmartFileWidget : WidgetBase
    {
        private List<FileItem> _allFiles    = new();
        private List<string>   _selectedTags = new();

        public SmartFileWidget()
        {
            InitializeComponent();
            LoadFiles();
        }

        // ── 파일 로드 ─────────────────────────────────────────────────

        private void LoadFiles()
        {
            string downloadsPath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");

            txtFolderPath.Text = downloadsPath;
            txtStatus.Text     = "불러오는 중...";

            var indexer    = new FileIndexer();
            var tagService = new TagService();

            _allFiles = indexer.Scan(downloadsPath);
            foreach (var file in _allFiles)
                file.Tags = tagService.GenerateTags(file);

            _selectedTags.Clear();
            BuildTagButtons();
            RefreshFileList();
        }

        // ── 태그 버튼 생성 ────────────────────────────────────────────

        private Button _activeTagBtn = null;

        private void BuildTagButtons()
        {
            tagPanel.Children.Clear();
            _activeTagBtn = null;

            var allTags = _allFiles
                .Where(f => f.Tags != null)
                .SelectMany(f => f.Tags)
                .GroupBy(t => t)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .ToList();

            foreach (var tag in allTags)
            {
                var btn = new Button
                {
                    Content         = "#" + tag,
                    Margin          = new Thickness(3, 2, 3, 2),
                    Padding         = new Thickness(9, 5, 9, 5),
                    FontSize        = 10,
                    FontWeight      = FontWeights.Medium,
                    Background      = new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x2D)),
                    Foreground      = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
                    BorderThickness = new Thickness(1),
                    BorderBrush     = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                    Cursor          = System.Windows.Input.Cursors.Hand
                };

                var capturedTag = tag;
                btn.Click += (s, e) =>
                {
                    if (_activeTagBtn == btn)
                    {
                        DeactivateBtn(btn);
                        _activeTagBtn = null;
                        _selectedTags.Clear();
                    }
                    else
                    {
                        if (_activeTagBtn != null)
                            DeactivateBtn(_activeTagBtn);

                        ActivateBtn(btn);
                        _activeTagBtn = btn;
                        _selectedTags.Clear();
                        _selectedTags.Add(capturedTag);
                    }
                    RefreshFileList();
                };

                tagPanel.Children.Add(btn);
            }
        }

        private static void ActivateBtn(Button btn)
        {
            btn.Background  = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC));
            btn.Foreground  = new SolidColorBrush(Colors.White);
            btn.BorderBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x9A, 0xFF));
        }

        private static void DeactivateBtn(Button btn)
        {
            btn.Background  = new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x2D));
            btn.Foreground  = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
            btn.BorderBrush = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));
        }

        // ── 파일 목록 갱신 ────────────────────────────────────────────

        private void RefreshFileList()
        {
            IEnumerable<FileItem> filtered = _allFiles;

            string keyword = txtSearch?.Text ?? "";
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string lower = keyword.ToLower();
                filtered = filtered.Where(f => f.Name.ToLower().Contains(lower));
            }

            foreach (var tag in _selectedTags)
                filtered = filtered.Where(f => f.Tags != null && f.Tags.Contains(tag));

            var result = filtered.ToList();
            fileList.ItemsSource = result;
            txtStatus.Text       = $"{result.Count}개 파일  |  업데이트: {DateTime.Now:HH:mm}";

            // ItemsSource 교체 시 DataTemplate이 새 TextBlock을 생성하면서
            // XAML 하드코딩 색상으로 초기화된다. 레이아웃 완료 후 현재 테마를 재적용한다.
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() =>
                {
                    var app = System.Windows.Application.Current as App;
                    if (app != null) ApplyTheme(app.CurrentTheme);
                }));
        }

        // ── 이벤트 핸들러 ─────────────────────────────────────────────

        private void txtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            RefreshFileList();
        }

        private void FileCard_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && sender is FrameworkElement fe && fe.DataContext is FileItem file)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = file.FilePath,
                        UseShellExecute = true
                    });
                }
                catch { }
            }
        }

        private void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadFiles();
        }
    }
}
