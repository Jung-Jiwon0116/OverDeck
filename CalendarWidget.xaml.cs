// CalendarWidget.xaml.cs — 캘린더 위젯

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Widget_base1
{
    public partial class CalendarWidget : WidgetBase
    {
        protected override bool UseWallpaperBackground => true;

        // ── 상태 필드 ─────────────────────────────────────────────────

        private int currentYear;
        private int currentMonth;
        private DateTime? selectedDate = null;
        private readonly List<Reminder> reminders = new();
        private readonly DispatcherTimer reminderTimer;
        private bool isPanelExpanded = true;
        private Reminder? _editingReminder = null;

        // ── 토스트 관리 ───────────────────────────────────────────────

        private readonly List<Window> _activeToasts = new();
        private const double TOAST_W   = 320;
        private const double TOAST_H   = 90;
        private const double TOAST_GAP = 10;
        private const double TOAST_SEC = 5;

        // ── Reminder 모델 ─────────────────────────────────────────────

        private class Reminder
        {
            public Guid     Id         { get; set; } = Guid.NewGuid();
            public DateTime Date       { get; set; }
            public string   Title      { get; set; } = string.Empty;
            public string   Note       { get; set; } = string.Empty;
            public DateTime EventTime  { get; set; }
            public DateTime AlertTime  { get; set; }
            public bool     IsNotified { get; set; } = false;
        }

        // ── 생성자 ────────────────────────────────────────────────────

        public CalendarWidget()
        {
            InitializeComponent();

            currentYear  = DateTime.Now.Year;
            currentMonth = DateTime.Now.Month;

            reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            reminderTimer.Tick += ReminderTimer_Tick;
            reminderTimer.Start();

            this.Closed += (_, _) =>
            {
                reminderTimer.Stop();
                foreach (var t in _activeToasts.ToList())
                    try { t.Close(); } catch { }
                _activeToasts.Clear();
            };

            SetPlaceholder(txtReminderTitle);
            SetPlaceholder(txtReminderNote);
            RefreshDials();
            LoadReminders();

            // ── 투두 연동 ─────────────────────────────────────────────
            if (TodoCalendarBridge.Items.Count == 0)
            {
                try
                {
                    string savePath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "Widget_base1", "todos.json");
                    if (File.Exists(savePath))
                    {
                        string json = File.ReadAllText(savePath);
                        var loaded = JsonSerializer
                            .Deserialize<ObservableCollection<TodoItem>>(json);
                        if (loaded != null) TodoCalendarBridge.Items = loaded;
                    }
                }
                catch { }
            }

            TodoCalendarBridge.TodosChanged += () =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    UpdateCalendar();
                    if (selectedDate.HasValue) UpdateReminderList();
                }));

            UpdateCalendar();
        }

        // ── 달력 렌더링 ───────────────────────────────────────────────

        private void UpdateCalendar()
        {
            calendarGrid.Children.Clear();
            txtMonthYear.Text = $"{currentYear}년 {currentMonth}월";

            DateTime firstDay    = new(currentYear, currentMonth, 1);
            int      startCol    = (int)firstDay.DayOfWeek;
            int      daysInMonth = DateTime.DaysInMonth(currentYear, currentMonth);
            DateTime today       = DateTime.Now.Date;

            for (int i = 0; i < startCol; i++)
                calendarGrid.Children.Add(new TextBlock());

            for (int day = 1; day <= daysInMonth; day++)
            {
                int      col         = (startCol + day - 1) % 7;
                DateTime cellDate    = new(currentYear, currentMonth, day);
                bool     isToday     = cellDate == today;
                bool     isSelected  = selectedDate.HasValue && cellDate == selectedDate.Value;
                bool     isPast      = cellDate < today;
                bool     hasReminder = reminders.Any(r => r.Date == cellDate);

                Brush textColor = col == 0
                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B))
                    : col == 6
                        ? new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF))
                        : Brushes.White;

                if (isPast && !isToday)
                    textColor = new SolidColorBrush(Color.FromArgb(0x55,
                        ((SolidColorBrush)textColor).Color.R,
                        ((SolidColorBrush)textColor).Color.G,
                        ((SolidColorBrush)textColor).Color.B));

                Brush bgBrush = isSelected && !isToday
                    ? new SolidColorBrush(Color.FromRgb(0x1A, 0x3A, 0x5C))
                    : isToday
                        ? new SolidColorBrush(Color.FromRgb(0x2D, 0x5F, 0x8B))
                        : Brushes.Transparent;

                var cellStack = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment   = VerticalAlignment.Center
                };
                cellStack.Children.Add(new TextBlock
                {
                    Text                = day.ToString(),
                    Foreground          = isToday || isSelected ? Brushes.White : textColor,
                    FontWeight          = isToday ? FontWeights.Bold : FontWeights.Normal,
                    FontSize            = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin              = new Thickness(0, 2, 0, 0)
                });

                if (hasReminder)
                    cellStack.Children.Add(new TextBlock
                    {
                        Text                = "●",
                        FontSize            = 6,
                        Foreground          = isToday
                            ? Brushes.LightCyan
                            : new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin              = new Thickness(0, 0, 0, 2)
                    });

                // 투두 연동: 해당 날짜 투두 목록 점 표시
                var todosOnDate = TodoCalendarBridge.Items
                    .Where(t => t.DueDate.HasValue && t.DueDate.Value.Date == cellDate).ToList();
                bool hasTodo = todosOnDate.Any();
                bool allCompleted = hasTodo && todosOnDate.All(t => t.IsCompleted);
                if (hasTodo)
                    cellStack.Children.Add(new TextBlock
                    {
                        Text                = "●",
                        FontSize            = 6,
                        Foreground          = allCompleted
                            ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50))  // 초록 (완료)
                            : new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x00)),  // 노란색 (미완료)
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin              = new Thickness(0, 0, 0, 1)
                    });

                var border = new Border
                {
                    Margin       = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Background   = bgBrush,
                    Child        = cellStack
                };
                var button = new Button
                {
                    Content         = border,
                    Background      = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding         = new Thickness(0),
                    Tag             = cellDate,
                    Cursor          = Cursors.Hand
                };
                button.Click += DateButton_Click;
                calendarGrid.Children.Add(button);
            }
        }

        // ── 날짜 클릭 ─────────────────────────────────────────────────

        private void DateButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not DateTime date) return;

            selectedDate = date;
            UpdateCalendar();

            txtSelectedDate.Text =
                $"{date.Month}월 {date.Day}일 ({GetDayOfWeekKor(date.DayOfWeek)})";

            if (!isPanelExpanded) TogglePanel();

            bool isPast = date < DateTime.Now.Date;

            txtPastDateNotice.Visibility = isPast ? Visibility.Visible   : Visibility.Collapsed;
            btnShowAddForm.Visibility    = isPast ? Visibility.Collapsed : Visibility.Visible;
            btnShowAddForm.Content       = "＋ 일정 추가";
            panelAddForm.Visibility      = Visibility.Collapsed;

            if (_editingReminder != null)
            {
                _editingReminder = null;
                btnAddReminder.Content = "저장";
                ResetForm();
            }

            UpdateReminderList();
        }

        // ── 추가 폼 토글 ──────────────────────────────────────────────

        private void btnShowAddForm_Click(object sender, RoutedEventArgs e)
        {
            bool isOpen = panelAddForm.Visibility == Visibility.Visible;
            panelAddForm.Visibility = isOpen ? Visibility.Collapsed : Visibility.Visible;
            btnShowAddForm.Content  = isOpen ? "＋ 일정 추가" : "▲ 접기";
        }

        private void btnCancelAdd_Click(object sender, RoutedEventArgs e)
        {
            panelAddForm.Visibility = Visibility.Collapsed;
            btnShowAddForm.Content  = "＋ 일정 추가";
            btnAddReminder.Content  = "저장";
            _editingReminder = null;
            ResetForm();
        }

        // ── 미리알림 목록 렌더링 ──────────────────────────────────────

        private void UpdateReminderList()
        {
            stackReminders.Children.Clear();
            if (!selectedDate.HasValue) return;

            var list = reminders
                .Where(r => r.Date == selectedDate.Value)
                .OrderBy(r => r.EventTime)
                .ToList();

            var todoList = TodoCalendarBridge.Items
                .Where(t => t.DueDate.HasValue && t.DueDate.Value.Date == selectedDate.Value.Date)
                .ToList();

            if (list.Count == 0 && todoList.Count == 0)
            {
                stackReminders.Children.Add(new TextBlock
                {
                    Text       = "등록된 일정이 없습니다.",
                    FontSize   = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                    Margin     = new Thickness(0, 2, 0, 2)
                });
                return;
            }

            foreach (var r in list)
            {
                var card = new Border
                {
                    Background      = new SolidColorBrush(Color.FromRgb(0x13, 0x26, 0x3A)),
                    CornerRadius    = new CornerRadius(5),
                    BorderBrush     = new SolidColorBrush(Color.FromRgb(0x2D, 0x3F, 0x52)),
                    BorderThickness = new Thickness(1),
                    Margin          = new Thickness(0, 0, 0, 4),
                    Padding         = new Thickness(8, 5, 8, 5)
                };

                var cardGrid = new Grid();
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var infoStack = new StackPanel();

                var titleBlock = new TextBlock
                {
                    Text       = r.Title,
                    FontSize   = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = r.IsNotified
                        ? new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88))
                        : Brushes.White
                };
                if (r.IsNotified) titleBlock.TextDecorations = TextDecorations.Strikethrough;
                infoStack.Children.Add(titleBlock);

                infoStack.Children.Add(new TextBlock
                {
                    Text       = $"🕐 {r.EventTime:HH:mm}  🔔 {r.AlertTime:HH:mm} 알림",
                    FontSize   = 10,
                    Foreground = r.IsNotified
                        ? new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66))
                        : new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF)),
                    Margin     = new Thickness(0, 1, 0, 0)
                });

                if (!string.IsNullOrWhiteSpace(r.Note))
                    infoStack.Children.Add(new TextBlock
                    {
                        Text         = r.Note,
                        FontSize     = 10,
                        Foreground   = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
                        TextWrapping = TextWrapping.Wrap,
                        Margin       = new Thickness(0, 2, 0, 0)
                    });

                Grid.SetColumn(infoStack, 0);
                cardGrid.Children.Add(infoStack);

                var btnPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

                var btnEdit = new Button
                {
                    Content         = "✎",
                    FontSize        = 11,
                    Foreground      = new SolidColorBrush(Color.FromRgb(0x6B, 0x9D, 0xFF)),
                    Background      = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Cursor          = Cursors.Hand,
                    Padding         = new Thickness(2, 0, 0, 0),
                    Tag             = r.Id
                };
                btnEdit.Click += BtnEdit_Click;
                btnPanel.Children.Add(btnEdit);

                var btnDel = new Button
                {
                    Content         = "✕",
                    FontSize        = 10,
                    Foreground      = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
                    Background      = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Cursor          = Cursors.Hand,
                    Padding         = new Thickness(2, 0, 0, 0),
                    Tag             = r.Id
                };
                btnDel.Click += BtnDelete_Click;
                btnPanel.Children.Add(btnDel);

                Grid.SetColumn(btnPanel, 1);
                cardGrid.Children.Add(btnPanel);

                card.Child = cardGrid;
                stackReminders.Children.Add(card);
            }

            // ── 투두 항목 표시 ────────────────────────────────────────
            foreach (var todo in todoList)
            {
                var todoCard = new Border
                {
                    Background      = new SolidColorBrush(Color.FromRgb(0x0D, 0x26, 0x18)),
                    CornerRadius    = new CornerRadius(5),
                    BorderBrush     = todo.IsCompleted
                        ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7C, 0x3A))
                        : new SolidColorBrush(Color.FromRgb(0x7A, 0x6A, 0x10)),
                    BorderThickness = new Thickness(1),
                    Margin          = new Thickness(0, 0, 0, 4),
                    Padding         = new Thickness(8, 5, 8, 5)
                };

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var icon = new TextBlock
                {
                    Text = "📝", FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                Grid.SetColumn(icon, 0);
                row.Children.Add(icon);

                var titleBlock = new TextBlock
                {
                    Text       = todo.Title,
                    FontSize   = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = todo.IsCompleted
                        ? new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88))
                        : new SolidColorBrush(Color.FromRgb(0x90, 0xEE, 0x90)),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                if (todo.IsCompleted)
                    titleBlock.TextDecorations = TextDecorations.Strikethrough;
                Grid.SetColumn(titleBlock, 1);
                row.Children.Add(titleBlock);

                todoCard.Child = row;
                stackReminders.Children.Add(todoCard);
            }
        }

        // ── 일정 수정 ─────────────────────────────────────────────────

        private void BtnEdit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not Guid id) return;
            var r = reminders.FirstOrDefault(x => x.Id == id);
            if (r == null) return;

            _editingReminder = r;

            txtReminderTitle.Text       = r.Title;
            txtReminderTitle.Foreground = Brushes.White;

            if (string.IsNullOrEmpty(r.Note))
                SetPlaceholder(txtReminderNote);
            else
            {
                txtReminderNote.Text       = r.Note;
                txtReminderNote.Foreground = Brushes.White;
            }

            _eventHour = r.EventTime.Hour;
            _eventMin  = r.EventTime.Minute;
            RefreshDials();

            int diffMin = (int)(r.EventTime - r.AlertTime).TotalMinutes;
            if (diffMin == 5)
                rbAlert5.IsChecked = true;
            else if (diffMin == 10)
                rbAlert10.IsChecked = true;
            else
            {
                rbAlertCustom.IsChecked = true;
                _alertHour = r.AlertTime.Hour;
                _alertMin  = r.AlertTime.Minute;
                RefreshAlertDials();
                panelAlertDial.Visibility = Visibility.Visible;
            }

            panelAddForm.Visibility = Visibility.Visible;
            btnShowAddForm.Content  = "▲ 접기";
            btnAddReminder.Content  = "수정";

            if (!isPanelExpanded) TogglePanel();
        }

        // ── 일정 삭제 ─────────────────────────────────────────────────

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is Guid id)
            {
                reminders.RemoveAll(r => r.Id == id);
                SaveReminders();
                UpdateCalendar();
                UpdateReminderList();
            }
        }

        // ── 일정 저장 ─────────────────────────────────────────────────

        private void btnAddReminder_Click(object sender, RoutedEventArgs e)
        {
            if (!selectedDate.HasValue) return;

            string title = txtReminderTitle.Text.Trim();
            if (string.IsNullOrEmpty(title) || title == (string)txtReminderTitle.Tag)
            {
                txtReminderTitle.Focus();
                HighlightBorder(txtReminderTitle);
                return;
            }

            if (int.TryParse(txtEventHour.Text, out int h))
                _eventHour = Math.Clamp(h, 0, 23);
            if (int.TryParse(txtEventMin.Text, out int m))
                _eventMin = Math.Clamp(m, 0, 59);

            DateTime eventTime = new(
                selectedDate.Value.Year, selectedDate.Value.Month, selectedDate.Value.Day,
                _eventHour, _eventMin, 0);

            DateTime alertTime;
            if (rbAlert5.IsChecked == true)
                alertTime = eventTime - TimeSpan.FromMinutes(5);
            else if (rbAlert10.IsChecked == true)
                alertTime = eventTime - TimeSpan.FromMinutes(10);
            else
            {
                if (int.TryParse(txtAlertHour.Text, out int ah))
                    _alertHour = Math.Clamp(ah, 0, 23);
                if (int.TryParse(txtAlertMin.Text, out int am))
                    _alertMin = Math.Clamp(am, 0, 59);
                alertTime = new DateTime(
                    selectedDate.Value.Year, selectedDate.Value.Month, selectedDate.Value.Day,
                    _alertHour, _alertMin, 0);
            }

            string note = txtReminderNote.Text.Trim();
            if (note == (string)txtReminderNote.Tag) note = string.Empty;

            if (_editingReminder != null)
            {
                _editingReminder.Title     = title;
                _editingReminder.Note      = note;
                _editingReminder.EventTime = eventTime;
                _editingReminder.AlertTime = alertTime;
                if (alertTime > DateTime.Now) _editingReminder.IsNotified = false;
                _editingReminder = null;
                btnAddReminder.Content = "저장";
            }
            else
            {
                reminders.Add(new Reminder
                {
                    Date      = selectedDate.Value,
                    Title     = title,
                    Note      = note,
                    EventTime = eventTime,
                    AlertTime = alertTime
                });
            }

            panelAddForm.Visibility = Visibility.Collapsed;
            btnShowAddForm.Content  = "＋ 일정 추가";

            ResetForm();
            SaveReminders();
            UpdateCalendar();
            UpdateReminderList();
        }

        // ── 알림 타이머 ───────────────────────────────────────────────

        private void ReminderTimer_Tick(object? sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            bool needRefresh = false;

            foreach (var reminder in reminders)
            {
                if (!reminder.IsNotified
                    && reminder.AlertTime != DateTime.MinValue
                    && now >= reminder.AlertTime)
                {
                    reminder.IsNotified = true;
                    needRefresh = true;

                    string body = string.IsNullOrEmpty(reminder.Note)
                        ? $"{reminder.Date:M월 d일} {reminder.EventTime:HH:mm}"
                        : $"{reminder.Date:M월 d일} {reminder.EventTime:HH:mm}\n{reminder.Note}";

                    try { SystemSounds.Exclamation.Play(); } catch { }
                    ShowToast($"🔔 {reminder.Title}", body);
                }
            }

            if (needRefresh)
            {
                SaveReminders();
                UpdateReminderList();
            }
        }

        // ── 토스트 재배치 ─────────────────────────────────────────────

        private void RepositionToasts()
        {
            var work = SystemParameters.WorkArea;
            double y = work.Bottom - TOAST_GAP;
            for (int i = 0; i < _activeToasts.Count; i++)
            {
                y -= TOAST_H;
                double target = y;
                var w = _activeToasts[i];
                w.BeginAnimation(Window.TopProperty,
                    new DoubleAnimation(w.Top, target,
                        new Duration(TimeSpan.FromMilliseconds(220)))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                y -= TOAST_GAP;
            }
        }

        // ── 카카오톡 스타일 토스트 팝업 ──────────────────────────────

        private void ShowToast(string title, string body)
        {
            var work    = SystemParameters.WorkArea;
            double endL = work.Right - TOAST_W - TOAST_GAP;
            double iniL = work.Right + 10;
            double topPos = work.Bottom - TOAST_H - TOAST_GAP
                          - _activeToasts.Count * (TOAST_H + TOAST_GAP);

            var toast = new Window
            {
                Width              = TOAST_W,
                Height             = TOAST_H,
                WindowStyle        = WindowStyle.None,
                AllowsTransparency = true,
                Background         = Brushes.Transparent,
                Topmost            = true,
                ShowInTaskbar      = false,
                Left               = iniL,
                Top                = topPos
            };

            var outer = new Border
            {
                CornerRadius    = new CornerRadius(10),
                Background      = new SolidColorBrush(Color.FromRgb(0x18, 0x28, 0x38)),
                BorderBrush     = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                BorderThickness = new Thickness(1, 1, 1, 0),
                Effect          = new DropShadowEffect
                {
                    Color = Colors.Black, Opacity = 0.55, BlurRadius = 14,
                    Direction = 270, ShadowDepth = 5
                }
            };

            var inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var contentGrid = new Grid { Margin = new Thickness(12, 10, 10, 8) };
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new TextBlock
            {
                Text = "🔔", FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(icon, 0);
            contentGrid.Children.Add(icon);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = title, FontSize = 13, FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x88, 0x88)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textStack.Children.Add(new TextBlock
            {
                Text = body, FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0xCC)),
                Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 34
            });
            Grid.SetColumn(textStack, 1);
            contentGrid.Children.Add(textStack);

            var btnX = new Button
            {
                Content = "✕", FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand,
                Padding = new Thickness(2, 0, 0, 0)
            };
            Grid.SetColumn(btnX, 2);
            contentGrid.Children.Add(btnX);
            Grid.SetRow(contentGrid, 0);
            inner.Children.Add(contentGrid);

            var progressBg   = new Border { Height = 3, Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x3F, 0x52)), CornerRadius = new CornerRadius(0, 0, 9, 9) };
            var progressFill = new Border { Height = 3, Background = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(0, 0, 0, 9), Width = TOAST_W - 2 };
            var progressLayer = new Grid();
            progressLayer.Children.Add(progressBg);
            progressLayer.Children.Add(progressFill);
            Grid.SetRow(progressLayer, 1);
            inner.Children.Add(progressLayer);

            outer.Child = inner;
            toast.Content = outer;

            void Dismiss()
            {
                if (!_activeToasts.Contains(toast)) return;
                _activeToasts.Remove(toast);
                var slideOut = new DoubleAnimation(toast.Left, work.Right + 10,
                    new Duration(TimeSpan.FromMilliseconds(250)))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
                slideOut.Completed += (_, _) =>
                {
                    try { toast.Close(); } catch { }
                    RepositionToasts();
                };
                toast.BeginAnimation(Window.LeftProperty, slideOut);
            }

            btnX.Click += (_, _) => Dismiss();
            outer.MouseLeftButtonDown += (_, _) => Dismiss();

            _activeToasts.Add(toast);
            RepositionToasts();
            toast.Show();

            toast.BeginAnimation(Window.LeftProperty,
                new DoubleAnimation(iniL, endL, new Duration(TimeSpan.FromMilliseconds(350)))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

            progressFill.BeginAnimation(FrameworkElement.WidthProperty,
                new DoubleAnimation(TOAST_W - 2, 0, new Duration(TimeSpan.FromSeconds(TOAST_SEC))));

            var autoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(TOAST_SEC) };
            autoTimer.Tick += (_, _) => { autoTimer.Stop(); Dismiss(); };
            autoTimer.Start();
        }

        // ── 패널 접기/펼치기 ──────────────────────────────────────────

        private void btnTogglePanel_Click(object sender, RoutedEventArgs e) => TogglePanel();

        private void TogglePanel()
        {
            isPanelExpanded = !isPanelExpanded;
            panelReminderBody.Visibility = isPanelExpanded ? Visibility.Visible : Visibility.Collapsed;
            btnTogglePanel.Content       = isPanelExpanded ? "▲" : "▼";
        }

        // ── 네비게이션 ────────────────────────────────────────────────

        private void btnPrev_Click(object sender, RoutedEventArgs e)
        {
            if (--currentMonth < 1) { currentMonth = 12; currentYear--; }
            UpdateCalendar();
        }

        private void btnNext_Click(object sender, RoutedEventArgs e)
        {
            if (++currentMonth > 12) { currentMonth = 1; currentYear++; }
            UpdateCalendar();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e) => this.Close();

        // ── 시간 다이얼 + 직접 입력 ──────────────────────────────────

        private int _eventHour = 9, _eventMin = 0;
        private int _alertHour = 9, _alertMin = 0;

        private void RefreshDials()
        {
            txtEventHour.Text = _eventHour.ToString("D2");
            txtEventMin.Text  = _eventMin.ToString("D2");
        }

        private void RefreshAlertDials()
        {
            txtAlertHour.Text = _alertHour.ToString("D2");
            txtAlertMin.Text  = _alertMin.ToString("D2");
        }

        private void btnEventHourUp_Click(object s, RoutedEventArgs e)
        { _eventHour = (_eventHour + 1) % 24; RefreshDials(); }
        private void btnEventHourDown_Click(object s, RoutedEventArgs e)
        { _eventHour = (_eventHour + 23) % 24; RefreshDials(); }
        private void btnEventMinUp_Click(object s, RoutedEventArgs e)
        { _eventMin = (_eventMin + 1) % 60; RefreshDials(); }
        private void btnEventMinDown_Click(object s, RoutedEventArgs e)
        { _eventMin = (_eventMin + 59) % 60; RefreshDials(); }

        private void btnAlertHourUp_Click(object s, RoutedEventArgs e)
        { _alertHour = (_alertHour + 1) % 24; RefreshAlertDials(); }
        private void btnAlertHourDown_Click(object s, RoutedEventArgs e)
        { _alertHour = (_alertHour + 23) % 24; RefreshAlertDials(); }
        private void btnAlertMinUp_Click(object s, RoutedEventArgs e)
        { _alertMin = (_alertMin + 1) % 60; RefreshAlertDials(); }
        private void btnAlertMinDown_Click(object s, RoutedEventArgs e)
        { _alertMin = (_alertMin + 59) % 60; RefreshAlertDials(); }

        private void AlertHour_LostFocus(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtAlertHour.Text, out int h))
                _alertHour = Math.Clamp(h, 0, 23);
            txtAlertHour.Text = _alertHour.ToString("D2");
        }

        private void AlertMin_LostFocus(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtAlertMin.Text, out int m))
                _alertMin = Math.Clamp(m, 0, 59);
            txtAlertMin.Text = _alertMin.ToString("D2");
        }

        private void AlertMode_Changed(object sender, RoutedEventArgs e)
        {
            if (panelAlertDial == null) return;
            panelAlertDial.Visibility = rbAlertCustom?.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
        }

        // 숫자만 입력 허용
        private void TimeBox_PreviewInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsDigit);
        }

        // 시(0~23) 검증 — 포커스 이탈 시 범위 정규화
        private void TimeHour_LostFocus(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtEventHour.Text, out int h))
                _eventHour = Math.Clamp(h, 0, 23);
            txtEventHour.Text = _eventHour.ToString("D2");
        }

        // 분(0~59) 검증 — 포커스 이탈 시 범위 정규화
        private void TimeMin_LostFocus(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(txtEventMin.Text, out int m))
                _eventMin = Math.Clamp(m, 0, 59);
            txtEventMin.Text = _eventMin.ToString("D2");
        }

        // ── 플레이스홀더 ──────────────────────────────────────────────

        private void SetPlaceholder(TextBox tb)
        {
            tb.Text       = (string)tb.Tag;
            tb.Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        }

        private void TextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && tb.Text == (string)tb.Tag)
            {
                tb.Text       = string.Empty;
                tb.Foreground = Brushes.White;
            }
        }

        private void TextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && string.IsNullOrEmpty(tb.Text))
                SetPlaceholder(tb);
        }

        private void ResetForm()
        {
            SetPlaceholder(txtReminderTitle);
            SetPlaceholder(txtReminderNote);
            _eventHour = 9; _eventMin = 0;
            RefreshDials();
            _alertHour = 9; _alertMin = 0;
            rbAlert5.IsChecked = true;
            panelAlertDial.Visibility = Visibility.Collapsed;
        }

        // ── 일정 영속성 ───────────────────────────────────────────────

        private static readonly string _remindersFile =
            WidgetStorage.GetAppDataPath("calendar_reminders.json");

        private void SaveReminders()
        {
            try
            {
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(_remindersFile, JsonSerializer.Serialize(reminders, opts));
            }
            catch { }
        }

        private void LoadReminders()
        {
            try
            {
                if (!File.Exists(_remindersFile)) return;
                var loaded = JsonSerializer.Deserialize<List<Reminder>>(
                    File.ReadAllText(_remindersFile));
                if (loaded != null)
                {
                    reminders.Clear();
                    reminders.AddRange(loaded);
                }
            }
            catch { }
        }

        // ── 유틸리티 ──────────────────────────────────────────────────

        private static string GetDayOfWeekKor(DayOfWeek dow)
        {
            string[] names = { "일", "월", "화", "수", "목", "금", "토" };
            return names[(int)dow];
        }

        private void HighlightBorder(TextBox tb)
        {
            if (tb.Parent is not Border parent) return;
            var original = parent.BorderBrush;
            parent.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (s, e) => { t.Stop(); parent.BorderBrush = original; };
            t.Start();
        }
    }
}
