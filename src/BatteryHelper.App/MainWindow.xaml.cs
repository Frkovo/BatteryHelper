using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BatteryHelper.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BatteryHelper.App;

internal sealed partial class MainWindow : Window
{
    private static readonly (DisplayMode Mode, string Label)[] ModeOptions = [
        (DisplayMode.Power, "功率"), (DisplayMode.Temperature, "温度"), (DisplayMode.PowerTemperature, "功率 + 温度"),
        (DisplayMode.Load, "负载"), (DisplayMode.Custom, "自定义"),
    ];
    private static readonly (DisplayLayout Layout, string Label)[] LayoutOptions = [
        (DisplayLayout.TwoLine, "双行"), (DisplayLayout.OneLine, "单行"),
    ];
    private static readonly (DisplayDensity Density, string Label)[] DensityOptions = [
        (DisplayDensity.Standard, "标准"), (DisplayDensity.Compact, "紧凑"),
    ];
    private static readonly (TemperatureUnit Unit, string Label)[] TemperatureOptions = [
        (TemperatureUnit.Celsius, "°C"), (TemperatureUnit.Fahrenheit, "°F"),
    ];
    private readonly MainViewModel _viewModel = new();
    private readonly Action<AppSettings> _save;
    private readonly Dictionary<string, MetricCard> _cards = new(StringComparer.Ordinal);
    private AppSettings _settings;
    private List<string> _line1 = [];
    private List<string> _line2 = [];
    private bool _loading;
    public event Action? ReconnectRequested;
    public event Action? RemountRequested;

    public MainWindow(AppSettings settings, Action<AppSettings> save)
    {
        _settings = settings.Normalize();
        _save = save;
        InitializeComponent();
        DataContext = _viewModel;
        var work = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(_settings.WindowWidth, work.Width - 28));
        Height = Math.Max(MinHeight, Math.Min(_settings.WindowHeight, work.Height - 28));
        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
        BuildCards();
        BuildModePanel();
        BuildSelections();
        BuildCycleModePanel();
        SetSettings(_settings);
        FooterText.Text = $"BatteryHelper {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}  ·  本地采集  ·  每秒刷新  ·  数据不离开本机";
        Closing += OnClosing;
        SourceInitialized += (_, _) => ApplyChrome();
        SizeChanged += OnWindowSizeChanged;
        OnWindowSizeChanged(null, null);
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs? e)
    {
        if (CardGrid is null || NavColumn is null) return;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        CardGrid.Columns = width < 940 ? 2 : 3;
        NavColumn.Width = new GridLength(width < 760 ? 146 : 184);
    }

    public void SetSettings(AppSettings settings)
    {
        _loading = true;
        _settings = settings.Normalize();
        _line1 = EffectiveLine(_settings, first: true);
        _line2 = EffectiveLine(_settings, first: false);
        CornerBox.SelectedIndex = _settings.Corner == Corner.Left ? 0 : 1;
        MonitorBox.SelectedItem = MonitorBox.Items.Cast<MonitorChoice>().FirstOrDefault(item => item.Device == _settings.MonitorDevice) ?? MonitorBox.Items[0];
        VisibleCheck.IsChecked = _settings.Visible;
        FullscreenCheck.IsChecked = _settings.HideOnFullscreen;
        StartupCheck.IsChecked = _settings.AutoStart;
        LayoutBox.SelectedIndex = _settings.Layout == DisplayLayout.OneLine ? 1 : 0;
        DensityBox.SelectedIndex = _settings.Density == DisplayDensity.Compact ? 1 : 0;
        TemperatureBox.SelectedIndex = _settings.Temperature == TemperatureUnit.Fahrenheit ? 1 : 0;
        ShowIconCheck.IsChecked = _settings.ShowIcon;
        AutoShrinkCheck.IsChecked = _settings.AutoShrink;
        ColorizeCheck.IsChecked = _settings.ColorizeSeverity;
        CycleCheck.IsChecked = _settings.CycleEnabled;
        if (!CycleSecondsBox.Items.Contains(_settings.CycleSeconds)) CycleSecondsBox.Items.Add(_settings.CycleSeconds);
        CycleSecondsBox.SelectedItem = _settings.CycleSeconds;
        SetModeChecks();
        foreach (var check in CycleModesPanel.Children.OfType<CheckBox>())
            check.IsChecked = check.Tag is DisplayMode mode && _settings.CycleModes.Contains(mode);
        BuildLineEditor();
        _loading = false;
        UpdatePreview(_viewModel.Frame);
    }

    public void SelectSettings() => Nav.SelectedIndex = 2;
    public void SelectSensors() => Nav.SelectedIndex = 1;
    public void SelectDiagnostics() => Nav.SelectedIndex = 3;

    public void Update(PowerSnapshot snapshot, MetricSet metrics, AppSettings settings, DisplayFrame frame, AppDiagnostics diagnostics)
    {
        _viewModel.Update(snapshot, metrics, _settings, frame, diagnostics);
        UpdateHeader(snapshot, metrics, diagnostics);
        ApplyChrome();
        UpdateHero(snapshot, metrics);
        UpdateCards(snapshot, metrics);
        UpdatePreview(frame);
        SensorCountText.Text = $"{snapshot.Sensors?.Length ?? 0} 个传感器 · {snapshot.Hardware?.Length ?? 0} 个硬件";
        if (Nav.SelectedIndex == 3) UpdateDiagnostics(diagnostics);
        else DiagnosticsText.Text = "切换到诊断页可查看实时摆放、采集和日志信息。";
    }

    private void BuildCards()
    {
        AddCard("cpu", "CPU", zeroBased: true);
        AddCard("gpu", "GPU", zeroBased: true);
        AddCard("battery", "电池", zeroBased: true);
        AddCard("memory", "内存", zeroBased: true);
        AddCard("storage", "存储");
        AddCard("fan", "风扇");
    }

    private void AddCard(string key, string title, bool zeroBased = false)
    {
        var card = new MetricCard(title, zeroBased);
        _cards[key] = card;
        CardGrid.Children.Add(card);
    }

    private void BuildModePanel()
    {
        foreach (var (mode, label) in ModeOptions) {
            var radio = new RadioButton {
                Content = label, GroupName = "DisplayMode", Margin = new Thickness(0, 0, 16, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            radio.SetResourceReference(ForegroundProperty, "TextBrush");
            radio.Checked += (_, _) => OnModeChecked(mode);
            ModePanel.Children.Add(radio);
        }
    }

    private void BuildSelections()
    {
        CornerBox.Items.Add("左下角"); CornerBox.Items.Add("右下角");
        MonitorBox.Items.Add(new MonitorChoice(null, "主显示器（自动跟随）"));
        foreach (var screen in Forms.Screen.AllScreens)
            MonitorBox.Items.Add(new MonitorChoice(screen.DeviceName, $"{screen.DeviceName} · {screen.Bounds.Width}×{screen.Bounds.Height}"));
        foreach (var (_, label) in LayoutOptions) LayoutBox.Items.Add(label);
        foreach (var (_, label) in DensityOptions) DensityBox.Items.Add(label);
        foreach (var (_, label) in TemperatureOptions) TemperatureBox.Items.Add(label);
        foreach (var seconds in new[] { 2, 3, 5, 10, 15, 30, 60 }) CycleSecondsBox.Items.Add(seconds);
    }

    private void BuildCycleModePanel()
    {
        foreach (var (mode, label) in ModeOptions) {
            var check = new CheckBox { Content = label, Tag = mode, Margin = new Thickness(0, 0, 14, 8) };
            check.Checked += (_, _) => OnCycleModesChanged();
            check.Unchecked += (_, _) => OnCycleModesChanged();
            CycleModesPanel.Children.Add(check);
        }
    }

    private void SetModeChecks()
    {
        for (var index = 0; index < ModePanel.Children.Count && index < ModeOptions.Length; index++)
            if (ModePanel.Children[index] is RadioButton radio) radio.IsChecked = ModeOptions[index].Mode == _settings.Mode;
    }

    private void BuildLineEditor()
    {
        LineEditor.Children.Clear();
        LineEditor.Children.Add(BuildLineSection("第一行", _line1, 1));
        LineEditor.Children.Add(BuildLineSection("第二行", _line2, 2));
    }

    private FrameworkElement BuildLineSection(string title, List<string> ids, int line)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        header.Children.Add(label);
        var add = new Button { Content = "+ 添加指标", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 8) };
        add.IsEnabled = ids.Count < 3;
        add.Click += (_, _) => {
            var candidate = _viewModel.Metrics.FirstOrDefault(choice => choice.IsAvailable && !ids.Contains(choice.Id))?.Id
                ?? MetricIds.PowerCpu;
            if (ids.Count >= 3 || string.IsNullOrWhiteSpace(candidate)) return;
            ids.Add(candidate);
            CommitLineEdits();
        };
        Grid.SetColumn(add, 1); header.Children.Add(add);
        panel.Children.Add(header);
        var slots = new WrapPanel();
        for (var index = 0; index < ids.Count; index++) {
            var id = ids[index];
            _viewModel.EnsureMetricChoice(id);
            var slot = new Border {
                Background = (Brush)FindResource("PanelBrush"), BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 8, 8),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var combo = new ComboBox {
                ItemsSource = _viewModel.Metrics, DisplayMemberPath = nameof(MetricChoiceViewModel.Display),
                Width = 300, MaxDropDownHeight = 420, Margin = new Thickness(0, 0, 6, 0),
            };
            combo.SelectedItem = _viewModel.Metrics.FirstOrDefault(choice => choice.Id == id);
            var capturedIndex = index;
            combo.SelectionChanged += (_, _) => {
                if (_loading || combo.SelectedItem is not MetricChoiceViewModel choice) return;
                ids[capturedIndex] = choice.Id;
                CommitLineEdits();
            };
            row.Children.Add(combo);
            var remove = new Button { Content = "×", Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0), ToolTip = "移除这一项" };
            remove.Click += (_, _) => {
                if (ids.Count <= 1) return;
                ids.RemoveAt(capturedIndex);
                CommitLineEdits();
            };
            row.Children.Add(remove);
            slot.Child = row;
            slots.Children.Add(slot);
        }
        panel.Children.Add(slots);
        return panel;
    }

    private void CommitLineEdits()
    {
        if (_loading) return;
        _settings = _settings with { Mode = DisplayMode.Custom, Line1 = _line1.Take(3).ToArray(), Line2 = _line2.Take(3).ToArray() };
        _loading = true; SetModeChecks(); BuildLineEditor(); _loading = false;
        _save(_settings);
    }

    private static List<string> EffectiveLine(AppSettings settings, bool first)
    {
        if (settings.Mode == DisplayMode.Custom) {
            var custom = first ? settings.Line1 : settings.Line2;
            if (custom.Length > 0) return custom.Take(3).ToList();
            return (first ? DisplayPresets.Line1(DisplayMode.Power) : DisplayPresets.Line2(DisplayMode.Power)).ToList();
        }
        return (first ? DisplayPresets.Line1(settings.Mode) : DisplayPresets.Line2(settings.Mode)).ToList();
    }

    private void OnModeChecked(DisplayMode mode)
    {
        if (_loading || _settings.Mode == mode) return;
        _settings = _settings with { Mode = mode, CycleEnabled = false };
        _line1 = EffectiveLine(_settings, true); _line2 = EffectiveLine(_settings, false);
        _loading = true; SetModeChecks(); BuildLineEditor(); CycleCheck.IsChecked = false; _loading = false;
        _save(_settings);
        UpdatePreview(_viewModel.Frame);
    }

    private void OnCycleChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with { CycleEnabled = CycleCheck.IsChecked == true };
        _save(_settings);
    }

    private void OnCycleSecondsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CycleSecondsBox.SelectedItem is not int seconds) return;
        _settings = _settings with { CycleSeconds = seconds };
        _save(_settings);
    }

    private void OnCycleModesChanged()
    {
        if (_loading) return;
        var modes = CycleModesPanel.Children.OfType<CheckBox>()
            .Where(check => check.IsChecked == true && check.Tag is DisplayMode)
            .Select(check => (DisplayMode)check.Tag!).Distinct().Take(4).ToArray();
        if (modes.Length == 0) {
            _loading = true;
            foreach (var check in CycleModesPanel.Children.OfType<CheckBox>())
                check.IsChecked = check.Tag is DisplayMode mode && mode == _settings.Mode;
            _loading = false;
            return;
        }
        _settings = _settings with { CycleModes = modes };
        _save(_settings);
    }

    private void OnPositionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with {
            Corner = CornerBox.SelectedIndex == 1 ? Corner.Right : Corner.Left,
            MonitorDevice = (MonitorBox.SelectedItem as MonitorChoice)?.Device,
        };
        _save(_settings);
    }

    private void OnBehaviorChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with {
            Visible = VisibleCheck.IsChecked == true,
            HideOnFullscreen = FullscreenCheck.IsChecked == true,
            AutoStart = StartupCheck.IsChecked == true,
        };
        _save(_settings);
    }

    private void OnAppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with {
            ShowIcon = ShowIconCheck.IsChecked == true,
            AutoShrink = AutoShrinkCheck.IsChecked == true,
            ColorizeSeverity = ColorizeCheck.IsChecked == true,
        };
        _save(_settings);
    }

    private void OnLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with { Layout = LayoutBox.SelectedIndex == 1 ? DisplayLayout.OneLine : DisplayLayout.TwoLine };
        _save(_settings);
    }

    private void OnDensityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with { Density = DensityBox.SelectedIndex == 1 ? DisplayDensity.Compact : DisplayDensity.Standard };
        _save(_settings);
    }

    private void OnTemperatureChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings = _settings with { Temperature = TemperatureBox.SelectedIndex == 1 ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius };
        _save(_settings);
    }

    private sealed record BreakdownItem(string Label, string Value, Brush Brush);

    private static string StateText(PowerSnapshot snapshot, MetricSet metrics) => snapshot.Supply switch {
        SupplyState.Charging when metrics.Get(MetricIds.PowerSupply)?.Label == "接电" => "已接电 · 未充电",
        SupplyState.Charging => "正在充电",
        SupplyState.Discharging => "电池供电",
        SupplyState.ExternalPowerIdle => "已接电 · 未充电",
        SupplyState.NoBattery => "外接电源（无电池）",
        _ => "供电状态未知",
    };

    private void UpdateHeader(PowerSnapshot snapshot, MetricSet metrics, AppDiagnostics diagnostics)
    {
        var supply = metrics.Get(MetricIds.PowerSupply);
        var state = StateText(snapshot, metrics);
        var age = Math.Max(0, (DateTimeOffset.UtcNow - snapshot.SampledAt).TotalSeconds);
        var percent = snapshot.BatteryPercent is { } battery ? $"电量 {battery:F0}%" : null;
        HeaderSubtitle.Text = string.Join(" · ", new[] { state, percent,
            diagnostics.ServiceConnected ? $"{age:F1}s 前更新" : "采集服务未连接",
            diagnostics.OldService ? "采集服务版本较旧" : null }.Where(part => part is not null));
        StatusPillText.Text = supply?.IsAvailable == true ? $"{supply.Label} {supply.Text}"
            : diagnostics.ServiceConnected ? supply?.Label ?? "—" : "等待采集";
        StatusPillText.ToolTip = $"{state} · 采集状态 {diagnostics.ConnectionState}" +
            (supply?.Reason is { Length: > 0 } reason ? $"\n{reason}" : "");
        StatusDot.SetResourceReference(Shape.FillProperty,
            diagnostics.ServiceConnected && age < 5 ? "GoodBrush" : "WarningBrush");
    }

    private static (string Number, string Unit) SplitValue(string text)
    {
        var trimmed = text.TrimStart('≈');
        var space = trimmed.LastIndexOf(' ');
        return space > 0 ? (trimmed[..space], trimmed[space..]) : (trimmed, "");
    }

    private void UpdateHero(PowerSnapshot snapshot, MetricSet metrics)
    {
        var now = DateTimeOffset.UtcNow;
        var sample = snapshot.Fresh(now);
        var total = TotalPowerAccounting.Total(sample, now);
        var metric = metrics.Get(MetricIds.PowerTotal);
        if (metric is null) return;
        var estimate = TotalPowerAccounting.IsEstimate(total);
        var measuredInput = total.Coverage == "电源整机输入";
        HeroTitle.Text = "整机功耗";
        HeroBadgeText.Text = metric.IsAvailable ? estimate ? "估算" : measuredInput ? "实测 · 电源输入" : "实测 · 电池放电" : "不可用";
        var (number, unit) = SplitValue(metric.Text);
        HeroValue.Text = number;
        HeroUnit.Text = unit;
        HeroValue.SetResourceReference(TextElement.ForegroundProperty, metric.IsAvailable ? "TextBrush" : "MutedBrush");

        var text = (Brush)FindResource("TextBrush");
        var muted = (Brush)FindResource("MutedBrush");
        static string Watts(double? watts) => watts is { } value && double.IsFinite(value) ? $"{value:F1} W" : "—";
        var items = TotalPowerAccounting.Breakdown(sample, now)
            .Select(part => new BreakdownItem(part.Label, Watts(part.Watts), part.Watts is null ? muted : text)).ToList();
        var model = TotalPowerAccounting.Model(sample);
        var charge = sample.Supply == SupplyState.Charging ? sample.BatteryPower : null;
        var charging = TotalPowerAccounting.IsUsable(charge) && charge!.Watts >= TotalPowerAccounting.TrickleChargeWatts
            ? $"另有 {charge.Watts:F1} W 正在充入电池。" : "";
        if (!metric.IsAvailable) {
            BreakdownTitle.Text = "组成";
            HeroNote.Text = metric.Reason ?? "";
        } else if (estimate) {
            BreakdownTitle.Text = "估算组成";
            HeroNote.Text = model.Describe() + "。" + charging;
        } else {
            BreakdownTitle.Text = "其中";
            HeroNote.Text = (measuredInput ? "来自电源输入传感器。" : "电池放电功率即整机功耗，并用于校准接电时的估算。") + charging;
        }
        Breakdown.ItemsSource = items;
        HeroSpark.Push(metric.Value);
        HeroDetail.Text = HeroSpark.Stats is { } stats
            ? $"近 2 分钟  平均 {stats.Average:F1} W · 峰值 {stats.Max:F1} W" : "";
    }

    private void UpdateCards(PowerSnapshot snapshot, MetricSet metrics)
    {
        string Text(string id) => metrics.Get(id)?.Text ?? "—";
        bool Has(string id) => metrics.Get(id)?.IsAvailable == true;
        string? Why(params string[] ids) => string.Join("\n", ids.Select(id => metrics.Get(id))
            .Where(metric => metric is { IsAvailable: false, Reason.Length: > 0 })
            .Select(metric => $"{metric!.Label}：{metric.Reason}")) is { Length: > 0 } text ? text : null;

        var cpuDetail = new List<string> { Text(MetricIds.TempCpu), $"占用 {Text(MetricIds.LoadCpu)}" };
        if (Has(MetricIds.PowerCpuPackage)) cpuDetail.Add($"封装 {Text(MetricIds.PowerCpuPackage)}");
        _cards["cpu"].Update(Text(MetricIds.PowerCpu), string.Join(" · ", cpuDetail), MetricSeverity.Normal,
            metrics.Get(MetricIds.PowerCpu)?.Value, tooltip: Why(MetricIds.PowerCpu, MetricIds.TempCpu));

        _cards["gpu"].Title = snapshot.GpuIsIntegrated switch { true => "核显", false => "独显", _ => "GPU" };
        var gpuTemp = metrics.Get(MetricIds.TempGpu);
        var gpuProxy = metrics.Get(MetricIds.TempGpuProxy);
        var gpuTempText = gpuTemp is { IsAvailable: true } ? gpuTemp.Text
            : gpuProxy is { IsAvailable: true } ? $"封装 {gpuProxy.Text}" : "温度 —";
        _cards["gpu"].Update(Text(MetricIds.PowerGpu), $"{gpuTempText} · 占用 {Text(MetricIds.LoadGpu)}", MetricSeverity.Normal,
            metrics.Get(MetricIds.PowerGpu)?.Value, tooltip: gpuTemp is { IsAvailable: true } ? null
                : "此 GPU 没有独立温度传感器；显示的是 CPU 封装温度。");

        var supply = metrics.Get(MetricIds.PowerSupply);
        var batteryState = snapshot.Supply switch {
            SupplyState.Discharging => $"放电 {Text(MetricIds.PowerBattery)}" +
                (Has(MetricIds.BatteryRuntime) ? $" · 剩余 {Text(MetricIds.BatteryRuntime)}" : ""),
            SupplyState.Charging when supply?.Label != "接电" => $"充电 {Text(MetricIds.PowerBattery)}",
            SupplyState.Charging or SupplyState.ExternalPowerIdle => "已接电 · 未充电",
            SupplyState.NoBattery => "无电池",
            _ => "状态未知",
        };
        _cards["battery"].Update(Text(MetricIds.BatteryPercent),
            Has(MetricIds.BatteryHealth) ? $"{batteryState} · 健康 {Text(MetricIds.BatteryHealth)}" : batteryState,
            MetricSeverity.Normal, metrics.Get(MetricIds.BatteryPercent)?.Value);

        _cards["memory"].Update(Text(MetricIds.LoadMemory),
            Has(MetricIds.MemoryAvailable) ? $"已用 {Text(MetricIds.MemoryUsed)} · 可用 {Text(MetricIds.MemoryAvailable)}" : $"已用 {Text(MetricIds.MemoryUsed)}",
            metrics.Get(MetricIds.LoadMemory)?.Severity ?? MetricSeverity.Normal, metrics.Get(MetricIds.LoadMemory)?.Value);

        _cards["storage"].Update(Text(MetricIds.TempStorage),
            $"活动 {Text(MetricIds.LoadStorage)} · 读 {Text(MetricIds.StorageRead)} · 写 {Text(MetricIds.StorageWrite)}",
            metrics.Get(MetricIds.TempStorage)?.Severity ?? MetricSeverity.Normal, metrics.Get(MetricIds.TempStorage)?.Value);

        var fans = Has(MetricIds.FanMax);
        _cards["fan"].Update(Text(MetricIds.FanMax),
            fans ? $"CPU {Text(MetricIds.FanCpu)} · GPU {Text(MetricIds.FanGpu)}" : "此设备未公开风扇转速传感器",
            MetricSeverity.Normal, metrics.Get(MetricIds.FanMax)?.Value, tooltip: Why(MetricIds.FanMax));
    }

    private bool? _darkChrome;
    private void ApplyChrome()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || TryFindResource("BackgroundBrush") is not SolidColorBrush background) return;
        var color = background.Color;
        var dark = color.R * 0.299 + color.G * 0.587 + color.B * 0.114 < 128;
        if (_darkChrome == dark) return;
        _darkChrome = dark;
        var on = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));                 // DWMWA_USE_IMMERSIVE_DARK_MODE
        var caption = color.R | color.G << 8 | color.B << 16;                   // COLORREF 0x00BBGGRR
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));            // DWMWA_CAPTION_COLOR (Windows 11)
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void UpdatePreview(DisplayFrame? frame)
    {
        if (frame is null) return;
        Preview.SetFrame(frame, _settings);
        try {
            var sizes = TaskbarRenderer.Measure(frame, _settings);
            PreviewDetail.Text = sizes.Count > 0
                ? $"{frame.Title} · {frame.Text} · 首选 {sizes[0].Width}×{sizes[0].Height} DIP（空间不足时自动缩小）"
                : $"{frame.Title} · {frame.Text}";
        } catch {
            PreviewDetail.Text = $"{frame.Title} · {frame.Text}";
        }
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OverviewPanel is null) return;
        var index = Nav.SelectedIndex;
        OverviewPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        SensorsPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        DisplayPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 3) {
            UpdateDiagnostics(_viewModel.Diagnostics);
            RefreshLogs();
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _viewModel.Search = SearchBox.Text;
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => _viewModel.AvailableOnly = AvailableOnly.IsChecked == true;

    private void OnResetMinMax(object sender, RoutedEventArgs e)
    {
        _viewModel.ResetMinMax();
        foreach (var card in _cards.Values) card.Trend.Clear();
        HeroSpark.Clear();
    }

    private void OnPinLine1(object sender, RoutedEventArgs e) => PinSelected(1);
    private void OnPinLine2(object sender, RoutedEventArgs e) => PinSelected(2);

    private void OnSensorRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(SensorList, e.OriginalSource as System.Windows.DependencyObject) is ListViewItem item)
            item.IsSelected = true;
    }

    private void PinSelected(int line)
    {
        if (SensorList.SelectedItem is not SensorRowViewModel row) return;
        var id = row.Id.StartsWith("metric:", StringComparison.Ordinal)
            ? row.Id["metric:".Length..]
            : MetricIds.RawPrefix + row.Id;
        var target = line == 1 ? _line1 : _line2;
        if (target.Count >= 3 || target.Contains(id)) return;
        target.Add(id);
        _settings = _settings with {
            Mode = DisplayMode.Custom,
            Line1 = _line1.Take(3).ToArray(),
            Line2 = _line2.Take(3).ToArray(),
        };
        _loading = true; SetModeChecks(); BuildLineEditor(); _loading = false;
        _save(_settings);
        Nav.SelectedIndex = 2;
    }

    private void OnReconnect(object sender, RoutedEventArgs e) => ReconnectRequested?.Invoke();

    private void OnRemount(object sender, RoutedEventArgs e) => RemountRequested?.Invoke();

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(DiagnosticsText.Text + Environment.NewLine + LogText.Text); }
        catch { }
    }

    private void OnExportSnapshot(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog {
            Filter = "JSON 文件 (*.json)|*.json", FileName = $"batteryhelper-snapshot-{DateTime.Now:yyyyMMdd-HHmmss}.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        var payload = new { Snapshot = _viewModel.Snapshot, Display = _viewModel.Frame, Settings = _settings, Diagnostics = _viewModel.Diagnostics };
        File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", AppSettings.DirectoryPath) { UseShellExecute = true }); }
        catch { }
    }

    private void OnRefreshLogs(object sender, RoutedEventArgs e) => RefreshLogs();

    private void RefreshLogs()
    {
        var servicePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BatteryHelper", "service.log");
        LogText.Text = "── UI lifecycle.log ──\r\n" + ReadTail(System.IO.Path.Combine(AppSettings.DirectoryPath, "lifecycle.log")) +
            "\r\n── Service service.log ──\r\n" + ReadTail(servicePath);
    }

    private static string ReadTail(string path)
    {
        try {
            if (!File.Exists(path)) return "（文件不存在）";
            return string.Join(Environment.NewLine, File.ReadLines(path).TakeLast(60));
        } catch (Exception error) {
            return $"（读取失败：{error.GetType().Name}）";
        }
    }

    private void UpdateDiagnostics(AppDiagnostics? diagnostics)
    {
        if (diagnostics is null) {
            DiagnosticsText.Text = "尚无诊断数据。";
            return;
        }
        var builder = new StringBuilder();
        builder.AppendLine($"采集服务    {(diagnostics.ServiceConnected ? "已连接" : "未连接")}  ·  状态 {diagnostics.ConnectionState}  ·  最近快照 {diagnostics.SampleAgeSeconds:F1}s 前");
        builder.AppendLine($"恢复        {diagnostics.Recoveries} 次  ·  旧版服务 {diagnostics.OldService}  ·  心跳 {diagnostics.LastHeartbeat:HH:mm:ss}");
        builder.AppendLine($"显示        {(diagnostics.Visible ? "可见" : "不可见")}  ·  档位 {diagnostics.Tier}  ·  原因 {diagnostics.DisplayReason ?? "无"}");
        builder.AppendLine($"保留/陈旧   {diagnostics.Retained} / {diagnostics.Stale}  ·  挂载代数 {diagnostics.Generation}  ·  父窗口 {diagnostics.ParentClass} ({diagnostics.ParentHandle})");
        builder.AppendLine($"窗口区域    {Describe(diagnostics.Bounds)}  ·  任务栏 {Describe(diagnostics.TaskbarRect)}  ·  DPI {diagnostics.Dpi}");
        builder.AppendLine($"摆放        pending {diagnostics.PendingQueries}  ·  查询重启 {diagnostics.QueryRestarts}  ·  成功 {diagnostics.Placements}  ·  上次位置 {diagnostics.LastGoodAgeSeconds:F1}s 前");
        builder.AppendLine($"传感器      {diagnostics.SensorCount} 个  ·  硬件 {diagnostics.HardwareCount} 个  ·  进程 {Environment.ProcessId}");
        builder.AppendLine($"版本        {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}  ·  Schema {_viewModel.Snapshot.SchemaVersion}");
        builder.AppendLine();
        builder.AppendLine("缺失原因摘要：");
        foreach (var metric in _viewModel.MetricsSet.All.Where(value => !value.IsAvailable && value.Reason is { Length: > 0 }).Take(12))
            builder.AppendLine($"  · {metric.Label}: {metric.Reason}");
        DiagnosticsText.Text = builder.ToString();
    }

    private static string Describe(PixelRect rect) => rect.Width <= 0 && rect.Height <= 0
        ? "—"
        : $"{rect.Left},{rect.Top} {rect.Width}×{rect.Height}";

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _save(_settings with {
            WindowWidth = WindowState == WindowState.Minimized ? _settings.WindowWidth : Math.Max(MinWidth, Width),
            WindowHeight = WindowState == WindowState.Minimized ? _settings.WindowHeight : Math.Max(MinHeight, Height),
            WindowMaximized = WindowState == WindowState.Maximized,
        });
    }

    private sealed record MonitorChoice(string? Device, string Label)
    {
        public override string ToString() => Label;
    }
}
