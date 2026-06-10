using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Widget_base1
{
    // ════════════════════════════════════════════════════════
    // 투두 ↔ 캘린더 공유 브릿지 (static)
    // ════════════════════════════════════════════════════════
    public static class TodoCalendarBridge
    {
        public static ObservableCollection<TodoItem> Items { get; set; } = new();
        public static event Action? TodosChanged;
        public static void NotifyChanged() => TodosChanged?.Invoke();
    }

    // ════════════════════════════════════════════════════════
    // TodoItem 모델
    // ════════════════════════════════════════════════════════
    public class TodoItem : INotifyPropertyChanged
    {
        private bool _isCompleted;
        private DateTime? _dueDate;

        public string Title { get; set; } = "";

        public DateTime? DueDate
        {
            get => _dueDate;
            set
            {
                _dueDate = value;
                OnPropertyChanged(nameof(DueDate));
                OnPropertyChanged(nameof(DueDateText));
            }
        }

        public string DueDateText => DueDate.HasValue ? DueDate.Value.ToString("M/d") : "";

        public bool IsCompleted
        {
            get => _isCompleted;
            set
            {
                _isCompleted = value;
                OnPropertyChanged(nameof(IsCompleted));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ════════════════════════════════════════════════════════
    // TodoWidget
    // ════════════════════════════════════════════════════════
    public partial class TodoWidget : WidgetBase
    {
        private static readonly string SavePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Widget_base1", "todos.json");

        private ObservableCollection<TodoItem> _items = new();

        public TodoWidget()
        {
            InitializeComponent();

            var now = DateTime.Now;
            txtDate.Text = now.ToString("yyyy년 M월 d일");
            txtDayOfWeek.Text = now.ToString("dddd",
                new System.Globalization.CultureInfo("ko-KR"));

            LoadTodos();
            todoList.ItemsSource = _items;
            TodoCalendarBridge.Items = _items;

            _items.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null)
                    foreach (TodoItem item in e.NewItems)
                        item.PropertyChanged += OnItemPropertyChanged;
                SaveTodos();
                TodoCalendarBridge.NotifyChanged();
            };

            foreach (var item in _items)
                item.PropertyChanged += OnItemPropertyChanged;
        }

        private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            SaveTodos();
            if (e.PropertyName == nameof(TodoItem.IsCompleted) ||
                e.PropertyName == nameof(TodoItem.DueDate))
                TodoCalendarBridge.NotifyChanged();
        }

        private void btnAdd_Click(object sender, RoutedEventArgs e) => AddItem();

        private void txtInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) AddItem();
        }

        private void AddItem()
        {
            string text = txtInput.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;
            _items.Add(new TodoItem { Title = text, IsCompleted = false });
            txtInput.Clear();

            // 새 DataTemplate 컨테이너가 렌더링된 직후 현재 테마의 글꼴 색을 적용한다.
            // DataTrigger(Foreground="#FF333333")가 로컬 값보다 낮은 우선순위이므로
            // ApplyTheme가 로컬 값을 설정하면 DataTrigger를 덮어쓸 수 있다.
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() =>
                {
                    var app = System.Windows.Application.Current as App;
                    if (app != null) ApplyTheme(app.CurrentTheme);
                }));
        }

        private void CheckBox_Changed(object sender, RoutedEventArgs e) => SaveTodos();

        private void btnDeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is TodoItem item)
                _items.Remove(item);
        }

        private void btnSetDate_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not TodoItem item) return;
            var popup = new DatePickerPopup(item.DueDate);
            popup.Owner = this;
            popup.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (popup.ShowDialog() == true)
                item.DueDate = popup.SelectedDate;
        }

        private void btnClose_Click(object sender, RoutedEventArgs e) => this.Close();

        private void SaveTodos()
        {
            try
            {
                string? dir = Path.GetDirectoryName(SavePath);
                if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(_items,
                    new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SavePath, json);
            }
            catch { }
        }

        private void LoadTodos()
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                string json = File.ReadAllText(SavePath);
                var loaded = JsonSerializer.Deserialize<ObservableCollection<TodoItem>>(json);
                if (loaded != null) _items = loaded;
            }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════
    // 날짜 선택 팝업 창
    // ════════════════════════════════════════════════════════
    public class DatePickerPopup : Window
    {
        public DateTime? SelectedDate { get; private set; }

        private readonly ComboBox _cboYear, _cboMonth, _cboDay;

        public DatePickerPopup(DateTime? current)
        {
            Title = "날짜 설정";
            Width = 260;
            Height = 160;
            WindowStyle = WindowStyle.ToolWindow;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37));

            var grid = new Grid { Margin = new Thickness(14) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var dateRow = new StackPanel { Orientation = Orientation.Horizontal };

            _cboYear = MakeCombo(DateTime.Now.Year, DateTime.Now.Year + 3);
            _cboMonth = MakeCombo(1, 12);
            _cboDay = MakeCombo(1, 31);

            dateRow.Children.Add(_cboYear); dateRow.Children.Add(MakeSep("년"));
            dateRow.Children.Add(_cboMonth); dateRow.Children.Add(MakeSep("월"));
            dateRow.Children.Add(_cboDay); dateRow.Children.Add(MakeSep("일"));
            Grid.SetRow(dateRow, 0);
            grid.Children.Add(dateRow);

            var d = current ?? DateTime.Now;
            _cboYear.SelectedItem = d.Year;
            _cboMonth.SelectedItem = d.Month;
            _cboDay.SelectedItem = d.Day;

            var btnRow = new StackPanel
            { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var btnClear = new Button
            {
                Content = "날짜 제거",
                Width = 70,
                Height = 28,
                Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btnClear.Click += (s, e) => { SelectedDate = null; DialogResult = true; };

            var btnOk = new Button
            {
                Content = "확인",
                Width = 60,
                Height = 28,
                Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x5F, 0x8B)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btnOk.Click += (s, e) =>
            {
                try
                {
                    int year = (int)_cboYear.SelectedItem;
                    int month = (int)_cboMonth.SelectedItem;
                    int day = Math.Min((int)_cboDay.SelectedItem,
                                        DateTime.DaysInMonth(year, month));
                    SelectedDate = new DateTime(year, month, day);
                }
                catch { SelectedDate = null; }
                DialogResult = true;
            };

            btnRow.Children.Add(btnClear);
            btnRow.Children.Add(btnOk);
            Grid.SetRow(btnRow, 2);
            grid.Children.Add(btnRow);

            Content = grid;
        }

        private static ComboBox MakeCombo(int from, int to)
        {
            var cb = new ComboBox
            {
                Width = 60,
                Height = 28,
                Margin = new Thickness(0, 0, 2, 0),
                Background = Brushes.White,
                Foreground = Brushes.Black
            };
            for (int i = from; i <= to; i++) cb.Items.Add(i);
            return cb;
        }

        private static TextBlock MakeSep(string text) => new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 6, 0)
        };
    }
}
