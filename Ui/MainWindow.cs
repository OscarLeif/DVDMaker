using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DVDMaker.Core.Platform;
using DVDMaker.Core.DvdAuthor;

namespace DVDMaker.Ui;

public sealed class MainWindow : Window
{
    // Inputs
    private readonly TextBox _txtVideo = new() { Watermark = "Video file (drag & drop works too)" };
    private readonly TextBox _txtSub = new() { Watermark = "Subtitles — optional (.srt, .ass…)" };
    private readonly TextBox _txtOut = new() { Watermark = "Output .iso" };

    // Stream pickers (populated after the video is probed)
    private readonly ComboBox _cmbAudio = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _cmbSub = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _btnPickAudio = new() { Content = "Choose tracks…", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _btnPickSub = new() { Content = "Choose subtitles…", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _cmbDefaultAudio = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _cmbDefaultSub = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _txtSceneInterval = new() { Text = "5", Width = 64 };
    private readonly StackPanel _sceneRows = new() { Spacing = 2 };
    private readonly ScrollViewer _sceneScroll = new() { Height = 110 };
    private readonly Button _btnGenerateScenes = new() { Content = "Generate scenes" };
    private readonly TextBlock _lblSceneSummary = new() { Text = "Select a video to see its duration." };
    private double _durationSec;
    private bool _updatingSceneList;
    private readonly Button _btnBrowseSub = new() { Content = "Browse…", Margin = new Thickness(8, 3, 0, 3) };
    private Grid _customSubRow = null!;
    private bool _audioSelectable;
    private CancellationTokenSource? _probeCts;

    // Options
    private readonly RadioButton _rbPal = new() { Content = "PAL (Europe)", GroupName = "tv" };
    private readonly RadioButton _rbNtsc = new() { Content = "NTSC (US/Japan)", IsChecked = true, GroupName = "tv" };
    private readonly RadioButton _rbAspAuto = new() { Content = "Auto", IsChecked = true, GroupName = "asp" };
    private readonly RadioButton _rbAsp43 = new() { Content = "4:3", GroupName = "asp" };
    private readonly RadioButton _rbAsp169 = new() { Content = "16:9", GroupName = "asp" };

    // Actions / feedback
    private readonly Button _btnBuild = new() { Content = "Create DVD ISO", IsEnabled = false };
    private readonly Button _btnResetJob = new() { Content = "Reset job" };
    private readonly Button _btnOpenOutputFolder = new() { Content = "Open output folder", IsEnabled = false };
    private readonly Button _btnCancel = new() { Content = "Cancel", IsEnabled = false };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Height = 18 };
    private readonly TextBlock _lblStatus = new() { Text = "Ready." };
    private readonly TextBlock _lblElapsed = new() { Text = "Elapsed work time: 00:00:00", Opacity = 0.75 };
    private readonly System.Diagnostics.Stopwatch _workStopwatch = new();
    private readonly DispatcherTimer _elapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBox _txtLog = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Cascadia Mono,Consolas,DejaVu Sans Mono,monospace"), FontSize = 12,
    };

    // FFmpeg banner
    private readonly Border _ffBanner;
    private readonly TextBlock _ffText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _btnInstallFf = new() { Content = "Install FFmpeg" };

    private FfmpegPaths _ffmpeg = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _resettingJob;
    private string _lastVideoPath = "";

    private static readonly string[] VideoExts =
        { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".m4v", ".mpg", ".mpeg", ".ts", ".webm", ".flv" };
    private static readonly string[] SubExts = { ".srt", ".ass", ".ssa", ".sub" };

    public MainWindow()
    {
        LoadSettings();
        Title = "DVDMaker";
        Width = 760; Height = 700;
        MinWidth = 640; MinHeight = 560;

        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://DVDMaker/Assets/dvdmaker.ico"))); }
        catch { /* icon is a nicety */ }

        _ffBanner = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xC0, 0x60)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            IsVisible = false,
            Child = BuildBannerContent(),
        };

        Content = BuildLayout();
        WireEvents();
        _elapsedTimer.Tick += (_, _) => UpdateElapsedLabel();
        ResetStreamCombos();
        RefreshFfmpeg();
    }

    // ------------------------------------------------------------------ layout

    private Control BuildBannerContent()
    {
        var panel = new DockPanel { LastChildFill = true };
        if (OperatingSystem.IsWindows())
        {
            DockPanel.SetDock(_btnInstallFf, Dock.Right);
            _btnInstallFf.Margin = new Thickness(10, 0, 0, 0);
            panel.Children.Add(_btnInstallFf);
        }
        panel.Children.Add(_ffText);
        return panel;
    }

    private Control BuildLayout()
    {
        var root = new DockPanel { Margin = new Thickness(14), LastChildFill = true };

        _ffBanner.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(_ffBanner, Dock.Top);
        root.Children.Add(_ffBanner);

        // File + stream pickers, in a column-aligned grid.
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var r = 0;
        AddFileRow(form, r++, "Video", _txtVideo, BrowseVideo);
        AddComboRow(form, r++, "Audio", _btnPickAudio);
        AddComboRow(form, r++, "Subtitles", _btnPickSub);
        AddComboRow(form, r++, "Default audio", _cmbDefaultAudio);
        AddComboRow(form, r++, "Default subtitle", _cmbDefaultSub);

        _customSubRow = BuildCustomSubRow();
        Grid.SetRow(_customSubRow, r); Grid.SetColumnSpan(_customSubRow, 3);
        form.Children.Add(_customSubRow);
        r++;

        AddFileRow(form, r++, "Save ISO as", _txtOut, BrowseOut);
        var scenePanel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 8, 0, 0) };
        var sceneHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        sceneHeader.Children.Add(new TextBlock { Text = "Make a scene every", VerticalAlignment = VerticalAlignment.Center });
        sceneHeader.Children.Add(_txtSceneInterval);
        sceneHeader.Children.Add(new TextBlock { Text = "minutes", VerticalAlignment = VerticalAlignment.Center });
        sceneHeader.Children.Add(_btnGenerateScenes);
        scenePanel.Children.Add(sceneHeader);
        scenePanel.Children.Add(_lblSceneSummary);
        _sceneScroll.Content = _sceneRows;
        scenePanel.Children.Add(_sceneScroll);
        Grid.SetRow(scenePanel, r); Grid.SetColumnSpan(scenePanel, 3); form.Children.Add(scenePanel); r++;
        form.RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", r)));
        DockPanel.SetDock(form, Dock.Top);
        root.Children.Add(form);

        // TV standard + aspect
        var opts = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 14,
            Margin = new Thickness(0, 8, 0, 2),
        };
        opts.Children.Add(new TextBlock { Text = "TV system:", VerticalAlignment = VerticalAlignment.Center });
        opts.Children.Add(_rbNtsc);
        opts.Children.Add(_rbPal);
        opts.Children.Add(new TextBlock { Text = "    Aspect:", VerticalAlignment = VerticalAlignment.Center });
        opts.Children.Add(_rbAspAuto);
        opts.Children.Add(_rbAsp43);
        opts.Children.Add(_rbAsp169);
        DockPanel.SetDock(opts, Dock.Top);
        root.Children.Add(opts);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Margin = new Thickness(0, 10, 0, 10),
        };
        _btnBuild.Padding = new Thickness(18, 8, 18, 8);
        _btnBuild.FontWeight = FontWeight.SemiBold;
        buttons.Children.Add(_btnBuild);
        buttons.Children.Add(_btnOpenOutputFolder);
        buttons.Children.Add(_btnCancel);
        buttons.Children.Add(_btnResetJob);
        DockPanel.SetDock(buttons, Dock.Top);
        root.Children.Add(buttons);

        DockPanel.SetDock(_bar, Dock.Top);
        root.Children.Add(_bar);

        _lblElapsed.Margin = new Thickness(0, 3, 0, 0);
        DockPanel.SetDock(_lblElapsed, Dock.Top);
        root.Children.Add(_lblElapsed);

        _lblStatus.Margin = new Thickness(0, 6, 0, 6);
        DockPanel.SetDock(_lblStatus, Dock.Top);
        root.Children.Add(_lblStatus);

        var logExp = new Expander
        {
            Header = "Log",
            IsExpanded = false,
            Content = _txtLog,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _txtLog.MinHeight = 160;
        root.Children.Add(logExp);   // last child fills the remaining space

        // drag & drop
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);

        return root;
    }

    private void AddFileRow(Grid root, int row, string label, TextBox box, Func<Task> browse)
    {
        root.Children.Add(RowLabel(label, row));

        box.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetRow(box, row); Grid.SetColumn(box, 1);
        root.Children.Add(box);

        var btn = new Button { Content = "Browse…", Margin = new Thickness(8, 3, 0, 3) };
        btn.Click += async (_, _) => await browse();
        Grid.SetRow(btn, row); Grid.SetColumn(btn, 2);
        root.Children.Add(btn);
    }

    private static void AddComboRow(Grid root, int row, string label, Control combo)
    {
        root.Children.Add(RowLabel(label, row));
        combo.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetRow(combo, row); Grid.SetColumn(combo, 1); Grid.SetColumnSpan(combo, 2);
        root.Children.Add(combo);
    }

    // The external-subtitle file box lives in its own nested row so it can be shown/hidden as a
    // unit when the user picks "Custom file…" (the whole Auto row then collapses).
    private Grid BuildCustomSubRow()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), IsVisible = false };
        g.Children.Add(RowLabel("Subtitle file", 0));

        _txtSub.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetColumn(_txtSub, 1); g.Children.Add(_txtSub);

        _btnBrowseSub.Click += async (_, _) => await BrowseSub();
        Grid.SetColumn(_btnBrowseSub, 2); g.Children.Add(_btnBrowseSub);
        return g;
    }

    private static TextBlock RowLabel(string label, int row)
    {
        var lbl = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            MinWidth = 90,
        };
        Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
        return lbl;
    }

    // ------------------------------------------------------------------ events

    private void WireEvents()
    {
        _btnBuild.Click += async (_, _) => await OnBuild();
        _btnResetJob.Click += async (_, _) =>
        {
            if (_busy) return;
            if (await Dialogs.Confirm(this, "Do you really want to reset the current job?")) ResetJob();
        };
        _btnCancel.Click += (_, _) => _cts?.Cancel();
        _btnInstallFf.Click += async (_, _) => await OnInstallFfmpeg();
        _txtVideo.TextChanged += (_, _) =>
        {
            var currentPath = _txtVideo.Text?.Trim() ?? "";
            if (!_resettingJob && _lastVideoPath.Length > 0 && currentPath.Length > 0
                && !string.Equals(_lastVideoPath, currentPath, StringComparison.OrdinalIgnoreCase))
            {
                _resettingJob = true;
                _txtSub.Text = "";
                _txtOut.Text = "";
                _txtSceneInterval.Text = "5";
                _rbAspAuto.IsChecked = true;
                _audioSelected.Clear();
                _subSelected.Clear();
                ResetStreamCombos();
                _resettingJob = false;
            }
            _lastVideoPath = currentPath;
            SuggestOutput(); UpdateBuildEnabled();
            _durationSec = 0; _lblSceneSummary.Text = "Analyzing video duration…"; _sceneRows.Children.Clear();
            _ = ProbeVideoAsync();
        };
        _txtOut.TextChanged += (_, _) => UpdateBuildEnabled();
        _btnOpenOutputFolder.Click += async (_, _) => await OpenOutputFolder();
        _btnPickAudio.Click += async (_, _) => await ShowTrackPicker("Select audio tracks", (_cmbAudio.ItemsSource as IEnumerable<AudioChoice>) ?? Array.Empty<AudioChoice>(), _audioSelected, x =>
        {
            _audioSelected = x;
            _btnPickAudio.Content = SelectedLabels(x, "Choose tracks…");
            UpdateDefaultChoices();
        });
        _btnPickSub.Click += async (_, _) => await PickSubtitles();
        _cmbDefaultAudio.SelectionChanged += (_, _) => UpdateDefaultAudioLabel();
        _cmbDefaultSub.SelectionChanged += (_, _) => UpdateDefaultSubLabel();
        _rbNtsc.Checked += (_, _) => SaveSettings();
        _rbPal.Checked += (_, _) => SaveSettings();
        _btnGenerateScenes.Click += (_, _) => GenerateScenePreview();
    }

    private List<AudioChoice> _audioSelected = new();
    private List<SubChoice> _subSelected = new();
    private readonly TextBlock _defaultAudioValue = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _defaultSubValue = new() { VerticalAlignment = VerticalAlignment.Center };

    private async Task ShowTrackPicker<T>(string title, IEnumerable<T> source, List<T> current, Action<List<T>> update) where T : TrackChoice
    {
        var choices = source.ToList();
        var checks = choices.Select(item => new CheckBox { Content = item!.ToString(), IsChecked = current.Contains(item), Margin = new Thickness(4) }).ToList();
        var panel = new StackPanel { Spacing = 3, Margin = new Thickness(10) };
        panel.Children.Add(new TextBlock { Text = "Language: en / eng, es / spa, etc. Blank = unknown.\nType labels are displayed according to your DVD player.", TextWrapping = TextWrapping.Wrap });
        var languages = new List<TextBox>();
        var types = new List<ComboBox>();
        var audio = typeof(T) == typeof(AudioChoice);
        var typeLabels = audio
            ? new[] { "Unspecified", "Main audio", "Audio description", "Commentary", "Commentary 2" }
            : new[] { "Unspecified", "Normal", "Large", "Children", "", "Closed captions", "Large captions", "Children captions", "", "Forced", "", "", "", "Commentary", "Large commentary", "Children commentary" };
        var typeCodes = Enumerable.Range(0, typeLabels.Length).Where(i => typeLabels[i].Length > 0).ToArray();
        for (int i = 0; i < choices.Count; i++)
        {
            panel.Children.Add(checks[i]);
            var language = new TextBox { Text = choices[i].Metadata.Language, Watermark = "Language code", Width = 130 };
            var type = new ComboBox { ItemsSource = typeCodes.Select(c => typeLabels[c]).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(typeCodes, choices[i].Metadata.Content)), Width = 210 };
            languages.Add(language); types.Add(type);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { language, type } });
        }
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.OrangeRed };
        panel.Children.Add(error);
        var ok = new Button { Content = "Done", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4) };
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(ok, Dock.Bottom); body.Children.Add(ok); body.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 360, MinWidth = 360 });
        var dialog = new Window { Title = title, Width = 440, Height = Math.Min(560, 200 + choices.Count * 85), WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body };
        ok.Click += (_, _) =>
        {
            for (int i = 0; i < choices.Count; i++)
            {
                var raw = languages[i].Text?.Trim() ?? "";
                if (checks[i].IsChecked == true && raw.Length > 0 && TrackMetadata.NormalizeLanguage(raw).Length == 0)
                {
                    error.Text = "Use a two-letter language code, or a recognized three-letter code.";
                    return;
                }
            }
            for (int i = 0; i < choices.Count; i++)
            {
                choices[i].Metadata.Language = TrackMetadata.NormalizeLanguage(languages[i].Text);
                choices[i].Metadata.Content = typeCodes[types[i].SelectedIndex];
            }
            dialog.Close();
        };
        await dialog.ShowDialog(this);
        update(choices.Where((_, i) => checks[i].IsChecked == true).ToList());
    }

    private async Task PickSubtitles()
    {
        var all = (_cmbSub.ItemsSource as IEnumerable<SubChoice>)?.ToList() ?? new List<SubChoice>();
        var options = all.Where(x => x.Mode != SubChoice.Kind.None).ToList();
        await ShowTrackPicker("Select subtitle tracks", options, _subSelected.Where(x => x.Mode != SubChoice.Kind.None).ToList(), x =>
        {
            _subSelected = x.Count == 0
                ? new List<SubChoice> { all.First(c => c.Mode == SubChoice.Kind.None) }
                : x;
            UpdateSubRow();
            _btnPickSub.Content = SelectedLabels(x, "Choose subtitles…");
            UpdateDefaultChoices();
        });
    }

    private static string SelectedLabels<T>(IEnumerable<T> selected, string empty) where T : class
    {
        var labels = selected.Select(x => x!.ToString()).ToList();
        return labels.Count == 0 ? empty : labels.Count == 1 ? labels[0]! : $"{labels.Count} tracks selected";
    }

    private void UpdateDefaultChoices()
    {
        var previousAudio = (_cmbDefaultAudio.SelectedItem as AudioChoice)?.MapIndex;
        var audio = _audioSelected.Where(x => x.MapIndex >= 0).ToList();
        _cmbDefaultAudio.ItemsSource = audio;
        _cmbDefaultAudio.SelectedItem = audio.FirstOrDefault(x => x.MapIndex == previousAudio)
            ?? audio.FirstOrDefault(x => x.Default) ?? audio.FirstOrDefault();

        var previousSub = (_cmbDefaultSub.SelectedItem as DefaultSubChoice)?.Sub;
        var subs = new List<DefaultSubChoice> { new(null, "Off") };
        subs.AddRange(_subSelected.Where(x => x.Mode is SubChoice.Kind.Embedded or SubChoice.Kind.Custom)
            .Select((x, i) => new DefaultSubChoice(i, x.ToString()!)));
        _cmbDefaultSub.ItemsSource = subs;
        _cmbDefaultSub.SelectedItem = subs.FirstOrDefault(x => x.Sub == previousSub) ?? subs[0];
        UpdateDefaultAudioLabel();
        UpdateDefaultSubLabel();
    }

    private void UpdateDefaultAudioLabel() => _defaultAudioValue.Text = _cmbDefaultAudio.SelectedItem?.ToString() ?? "No audio";
    private void UpdateDefaultSubLabel() => _defaultSubValue.Text = _cmbDefaultSub.SelectedItem?.ToString() ?? "Off";

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DVDMaker", "settings.txt");

    private void LoadSettings()
    {
        try
        {
            var setting = File.ReadAllText(SettingsPath).Trim();
            if (setting.Equals("TV=PAL", StringComparison.OrdinalIgnoreCase))
            {
                _rbPal.IsChecked = true;
                _rbNtsc.IsChecked = false;
            }
        }
        catch { /* missing settings means the default, NTSC */ }
    }

    private void SaveSettings()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(SettingsPath, _rbPal.IsChecked == true ? "TV=PAL" : "TV=NTSC");
        }
        catch { /* settings are optional */ }
    }

    private sealed record DefaultSubChoice(int? Sub, string Label)
    {
        public override string ToString() => Label;
    }

    private void GenerateScenePreview()
    {
        if (!double.TryParse(_txtSceneInterval.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minutes) || minutes <= 0)
        {
            _lblSceneSummary.Text = "Enter a positive number of minutes.";
            return;
        }
        if (_durationSec <= 0)
        {
            _lblSceneSummary.Text = "Select a readable video before generating scene points.";
            return;
        }
        _updatingSceneList = true;
        var scenes = DVDMaker.Ui.DvdBuilder.GenerateScenes(_durationSec, minutes);
        _sceneRows.Children.Clear();
        foreach (var seconds in scenes)
        {
            var isStart = seconds == 0;
            var check = new CheckBox { Content = TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss"), IsChecked = true, IsEnabled = !isStart, Tag = seconds, Margin = new Thickness(4, 1) };
            check.IsEnabled = !isStart;
            check.Checked += (_, _) => UpdateSceneSummary();
            check.Unchecked += (_, _) => UpdateSceneSummary();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(check);
            if (isStart) row.Children.Add(new TextBlock { Text = "(required start)", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65 });
            _sceneRows.Children.Add(row);
        }
        _updatingSceneList = false;
        UpdateSceneSummary();
    }

    private void UpdateSceneSummary()
    {
        if (_updatingSceneList) return;
        var selected = _sceneRows.Children.OfType<StackPanel>().Count(row => row.Children.OfType<CheckBox>().FirstOrDefault()?.IsChecked == true);
        _lblSceneSummary.Text = $"{selected} scene points selected.";
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.Data.GetFiles();
        if (files == null) return;
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        var videoPath = paths.FirstOrDefault(path => VideoExts.Contains(Path.GetExtension(path).ToLowerInvariant()));
        if (videoPath != null) _txtVideo.Text = videoPath;
        foreach (var path in paths)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (SubExts.Contains(ext) && string.IsNullOrWhiteSpace(_txtSub.Text)) { _txtSub.Text = path; SelectCustomSub(); }
        }
    }

    private void ResetJob()
    {
        if (_busy) return;
        _resettingJob = true;
        _probeCts?.Cancel();
        _lastVideoPath = "";
        _txtVideo.Text = "";
        _txtSub.Text = "";
        _txtOut.Text = "";
        _txtSceneInterval.Text = "5";
        _rbAspAuto.IsChecked = true;
        _sceneRows.Children.Clear();
        _durationSec = 0;
        _lblSceneSummary.Text = "Select a video to see its duration.";
        _audioSelected.Clear();
        _subSelected.Clear();
        ResetStreamCombos();
        _txtLog.Clear();
        _lblStatus.Text = "Ready.";
        _bar.Value = 0;
        _bar.IsIndeterminate = false;
        _workStopwatch.Reset();
        UpdateElapsedLabel();
        _resettingJob = false;
        UpdateBuildEnabled();
    }

    private async Task BrowseVideo()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a video",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Video files")
                {
                    Patterns = VideoExts.Select(x => "*" + x).ToArray(),
                    MimeTypes = new[] { "video/*" },
                },
                FilePickerFileTypes.All,
            },
        });
        var p = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (p != null) _txtVideo.Text = p;
    }

    private async Task BrowseSub()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a subtitle file",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Subtitles") { Patterns = SubExts.Select(x => "*" + x).ToArray() },
                FilePickerFileTypes.All,
            },
        });
        var p = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (p != null) _txtSub.Text = p;
    }

    private async Task BrowseOut()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save DVD ISO as",
            SuggestedFileName = SuggestedIsoName(),
            DefaultExtension = "iso",
            FileTypeChoices = new[] { new FilePickerFileType("DVD image") { Patterns = new[] { "*.iso" } } },
        });
        var p = file?.TryGetLocalPath();
        if (p != null) _txtOut.Text = p;
    }

    private string SuggestedIsoName()
    {
        var v = _txtVideo.Text?.Trim() ?? "";
        return v.Length > 0 ? Path.GetFileNameWithoutExtension(v) + ".iso" : "dvd.iso";
    }

    private void SuggestOutput()
    {
        var v = _txtVideo.Text?.Trim() ?? "";
        if (v.Length == 0 || !string.IsNullOrWhiteSpace(_txtOut.Text)) return;
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DVDMaker");
            _txtOut.Text = Path.Combine(dir, Path.GetFileNameWithoutExtension(v) + ".iso");
        }
        catch { /* invalid path chars */ }
    }

    // ------------------------------------------------------------------ build

    private async Task OnBuild()
    {
        if (_busy) return;
        var video = _txtVideo.Text?.Trim() ?? "";
        var output = _txtOut.Text?.Trim() ?? "";
        var sub = _txtSub.Text?.Trim() ?? "";

        if (video.Length == 0 || !File.Exists(video))
        {
            await Dialogs.Info(this, "Please choose a valid video file.");
            return;
        }
        if (output.Length == 0)
        {
            await Dialogs.Info(this, "Please choose where to save the ISO.");
            return;
        }
        if (!output.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) output += ".iso";
        if (!_ffmpeg.Found)
        {
            await Dialogs.Info(this, FfmpegLocator.InstallInstructions());
            return;
        }

        var subChoices = _subSelected.ToList();
        var customSubSelected = subChoices.Any(c => c.Mode == SubChoice.Kind.Custom);
        if (customSubSelected && (sub.Length == 0 || !File.Exists(sub)))
        {
            await Dialogs.Info(this, "Please choose a subtitle file, or pick a different subtitle option.");
            return;
        }
        if (subChoices.Any(c => c.Mode == SubChoice.Kind.Embedded && !c.TextBased))
        {
            await Dialogs.Info(this,
                "That embedded subtitle track is image-based (e.g. PGS or VobSub) and can't be turned " +
                "into DVD text subtitles.\n\nPick a text-based track, or supply an .srt/.ass file.");
            return;
        }

        var audioIndexes = _audioSelected.Select(c => c.MapIndex).Where(i => i >= 0).ToArray();
        var defaultAudioIndex = (_cmbDefaultAudio.SelectedItem as AudioChoice)?.MapIndex ?? -1;
        var defaultAudioTrack = Array.IndexOf(audioIndexes, defaultAudioIndex);
        if (defaultAudioTrack < 0 && audioIndexes.Length > 0) defaultAudioTrack = 0;
        var defaultSubtitleTrack = (_cmbDefaultSub.SelectedItem as DefaultSubChoice)?.Sub ?? -1;
        var sceneSeconds = _sceneRows.Children.OfType<StackPanel>()
            .Select(row => row.Children.OfType<CheckBox>().FirstOrDefault())
            .Where(check => check?.IsChecked == true)
            .Select(check => (double)check!.Tag!)
            .Order().ToArray();

        var opts = new DvdOptions
        {
            VideoPath = video,
            SubtitlePath = customSubSelected && sub.Length > 0 ? sub : null,
            EmbeddedSubIndexes = subChoices.Where(c => c.Mode == SubChoice.Kind.Embedded).Select(c => c.TypeIndex).ToArray(),
            AudioMetadata = _audioSelected.Where(c => c.MapIndex >= 0).ToDictionary(c => c.MapIndex, c => c.Metadata),
            SubtitleMetadata = subChoices.Where(c => c.Mode == SubChoice.Kind.Embedded).ToDictionary(c => c.TypeIndex, c => c.Metadata),
            ExternalSubtitleMetadata = subChoices.FirstOrDefault(c => c.Mode == SubChoice.Kind.Custom)?.Metadata ?? new(),
            AudioStreamIndexes = audioIndexes,
            DefaultAudioTrack = defaultAudioTrack,
            DefaultSubtitleTrack = defaultSubtitleTrack,
            SceneIntervalMinutes = double.TryParse(_txtSceneInterval.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var interval) ? interval : 5,
            SceneSeconds = sceneSeconds.Length > 0 ? sceneSeconds : null,
            OutputIso = output,
            Standard = _rbNtsc.IsChecked == true ? TvStandard.Ntsc : TvStandard.Pal,
            Aspect = _rbAsp43.IsChecked == true ? AspectMode.Standard43
                   : _rbAsp169.IsChecked == true ? AspectMode.Wide169
                   : AspectMode.Auto,
        };

        _cts = new CancellationTokenSource();
        _workStopwatch.Restart();
        UpdateElapsedLabel();
        _elapsedTimer.Start();
        SetBusy(true);
        _txtLog.Text = "";

        var builder = new DvdBuilder(_ffmpeg);
        builder.Log += line => Ui(() => AppendLog(line));
        builder.Stage += (stage, frac) => Ui(() =>
        {
            _lblStatus.Text = frac >= 0 ? $"{stage}… {frac * 100:0}%" : $"{stage}…";
            _bar.IsIndeterminate = frac < 0;
            if (frac >= 0) _bar.Value = Math.Clamp(frac * 100, 0, 100);
        });

        try
        {
            await builder.BuildAsync(opts, _cts.Token);
            _lblStatus.Text = "Done.";
            FinishSound.Play();
        }
        catch (OperationCanceledException)
        {
            _lblStatus.Text = "Cancelled.";
            AppendLog("Cancelled by user.");
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "Failed.";
            AppendLog("ERROR: " + ex.Message);
            await Dialogs.Error(this, ex.Message);
        }
        finally
        {
            _elapsedTimer.Stop();
            _workStopwatch.Stop();
            UpdateElapsedLabel();
            SetBusy(false);
            _cts.Dispose();
            _cts = null;
        }
    }

    private async Task OnInstallFfmpeg()
    {
        SetBusy(true);
        try
        {
            AppendLog("Checking for winget…");
            if (!await Winget.IsAvailableAsync(CancellationToken.None))
            {
                await Dialogs.Info(this,
                    "winget is not available on this PC.\n\nInstall 'App Installer' from the Microsoft Store and try again, " +
                    "or download FFmpeg from gyan.dev and put ffmpeg.exe + ffprobe.exe next to DVDMaker.");
                return;
            }
            AppendLog("Installing FFmpeg via winget (Gyan.FFmpeg)…");
            var r = await Winget.InstallFFmpegAsync(line => Ui(() => AppendLog(line)), CancellationToken.None);
            AppendLog(r.ExitCode == 0 ? "FFmpeg installed." : $"winget exited with code {r.ExitCode}.");
        }
        catch (Exception ex)
        {
            AppendLog("FFmpeg install failed: " + ex.Message);
            await Dialogs.Error(this, ex.Message);
        }
        finally
        {
            SetBusy(false);
            RefreshFfmpeg();
        }
    }

    // ------------------------------------------------------------------ helpers

    private void RefreshFfmpeg()
    {
        _ffmpeg = FfmpegLocator.Locate();
        _ffBanner.IsVisible = !_ffmpeg.Found;
        if (!_ffmpeg.Found)
            _ffText.Text = FfmpegLocator.InstallInstructions();
        UpdateBuildEnabled();
    }

    // ------------------------------------------------------------------ stream probing

    private async Task ProbeVideoAsync()
    {
        _probeCts?.Cancel();
        var path = _txtVideo.Text?.Trim() ?? "";
        if (path.Length == 0 || !File.Exists(path) || !_ffmpeg.Found)
        {
            ResetStreamCombos();
            return;
        }

        var cts = new CancellationTokenSource();
        _probeCts = cts;
        _cmbAudio.IsEnabled = false;
        _cmbSub.IsEnabled = false;
        try
        {
            var info = await MediaProbe.ProbeAsync(_ffmpeg.FFprobe!, path, cts.Token);
            if (cts != _probeCts) return;   // a newer probe superseded this one
            PopulateAudio(info);
            PopulateSub(info);
            _durationSec = info.DurationSec;
            _lblSceneSummary.Text = _durationSec > 0
                ? $"Video duration: {TimeSpan.FromSeconds(_durationSec):hh\\:mm\\:ss}."
                : "Video duration could not be read.";
            if (_durationSec > 0) GenerateScenePreview();
        }
        catch (OperationCanceledException) { /* superseded */ }
        catch (Exception ex)
        {
            if (cts == _probeCts) { AppendLog("Could not analyze the video: " + ex.Message); ResetStreamCombos(); }
        }
    }

    private void PopulateAudio(MediaInfo info)
    {
        var choices = new List<AudioChoice>();
        if (info.Audio.Count == 0)
        {
            choices.Add(new AudioChoice { MapIndex = -1, Label = "No audio track" });
            _audioSelectable = false;
        }
        else if (info.Audio.Count == 1)
        {
            choices.Add(new AudioChoice { MapIndex = 0, Label = "Default — " + info.Audio[0].Describe(), Metadata = { Language = TrackMetadata.NormalizeLanguage(info.Audio[0].Language) } });
            _audioSelectable = false;
        }
        else
        {
            foreach (var a in info.Audio)
                choices.Add(new AudioChoice { MapIndex = a.TypeIndex, Label = a.Describe(), Default = a.Default, Metadata = { Language = TrackMetadata.NormalizeLanguage(a.Language) } });
            _audioSelectable = true;
        }

        _cmbAudio.ItemsSource = choices;
        var def = info.Audio.FindIndex(a => a.Default);
        _audioSelected = new List<AudioChoice>();
        if (choices.Count > 0)
        {
            if (_audioSelectable) _audioSelected.AddRange(choices.Where(c => c.MapIndex >= 0));
            else if (def >= 0) _audioSelected.Add(choices[Math.Min(def, choices.Count - 1)]);
            else if (info.Audio.Count == 1) _audioSelected.Add(choices[0]);
        }
        UpdateDefaultChoices();
        _btnPickAudio.Content = SelectedLabels(_audioSelected, "Choose tracks…");
        _cmbAudio.IsEnabled = _audioSelectable && !_busy;
    }

    private void PopulateSub(MediaInfo info)
    {
        var choices = new List<SubChoice> { new() { Mode = SubChoice.Kind.None, Label = "None" } };
        foreach (var s in info.Subtitles)
            choices.Add(new SubChoice
            {
                Mode = SubChoice.Kind.Embedded,
                TypeIndex = s.TypeIndex,
                TextBased = s.IsTextBased,
                Label = "Embedded: " + s.Describe(),
                Metadata = { Language = TrackMetadata.NormalizeLanguage(s.Language) },
            });
        choices.Add(new SubChoice { Mode = SubChoice.Kind.Custom, Label = "Custom file…" });

        _cmbSub.ItemsSource = choices;
        // Keep a custom file the user already chose; otherwise default to the first text track,
        // or "None" when there are no usable embedded subtitles.
        _subSelected.Clear();
        _subSelected.AddRange(choices.Where(c => c.Mode == SubChoice.Kind.Embedded && c.TextBased));
        if (!string.IsNullOrWhiteSpace(_txtSub.Text)) _subSelected.Add(choices[^1]);
        if (_subSelected.Count == 0) _subSelected.Add(choices[0]);
        UpdateDefaultChoices();
        _btnPickSub.Content = SelectedLabels(_subSelected, "Choose subtitles…");
        _cmbSub.IsEnabled = !_busy;
        UpdateSubRow();
    }

    // No probe available (no video yet, or FFmpeg missing): fall back to a plain None/Custom picker
    // so subtitles still work via an external file.
    private void ResetStreamCombos()
    {
        _audioSelectable = false;
        var audioDefault = new AudioChoice { MapIndex = -1, Label = "Default" };
        _cmbAudio.ItemsSource = new List<AudioChoice> { audioDefault };
        _audioSelected = new List<AudioChoice> { audioDefault };
        UpdateDefaultChoices();
        _btnPickAudio.Content = SelectedLabels(_audioSelected, "Choose tracks…");
        _cmbAudio.IsEnabled = false;

        var subs = new List<SubChoice>
        {
            new() { Mode = SubChoice.Kind.None, Label = "None" },
            new() { Mode = SubChoice.Kind.Custom, Label = "Custom file…" },
        };
        _cmbSub.ItemsSource = subs;
        _subSelected = !string.IsNullOrWhiteSpace(_txtSub.Text) ? new List<SubChoice> { subs[1] } : new List<SubChoice> { subs[0] };
        UpdateDefaultChoices();
        _btnPickSub.Content = SelectedLabels(_subSelected, "Choose subtitles…");
        _cmbSub.IsEnabled = !_busy;
        UpdateSubRow();
    }

    private void UpdateSubRow()
    {
        var custom = _subSelected.Any(c => c.Mode == SubChoice.Kind.Custom);
        if (_customSubRow != null) _customSubRow.IsVisible = custom;
    }

    private void SelectCustomSub()
    {
        if (_cmbSub.ItemsSource is not IEnumerable<SubChoice> items) return;
        var item = items.FirstOrDefault(c => c.Mode == SubChoice.Kind.Custom);
        if (item != null && !_subSelected.Contains(item)) _subSelected.Add(item);
        _btnPickSub.Content = SelectedLabels(_subSelected, "Choose subtitles…");
    }

    private void UpdateBuildEnabled()
    {
        var ready = !string.IsNullOrWhiteSpace(_txtVideo.Text) && !string.IsNullOrWhiteSpace(_txtOut.Text);
        _btnBuild.IsEnabled = ready && !_busy;
        try
        {
            var output = _txtOut.Text?.Trim() ?? "";
            var folder = output.Length > 0 ? Path.GetDirectoryName(Path.GetFullPath(output)) : null;
            _btnOpenOutputFolder.IsEnabled = !_busy && folder != null && Directory.Exists(folder);
        }
        catch { _btnOpenOutputFolder.IsEnabled = false; }
    }

    private async Task OpenOutputFolder()
    {
        try
        {
            var output = _txtOut.Text?.Trim() ?? "";
            var folder = Path.GetDirectoryName(Path.GetFullPath(output));
            if (folder == null || !Directory.Exists(folder))
            {
                await Dialogs.Info(this, "The output folder does not exist yet.");
                return;
            }
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open",
                UseShellExecute = false,
            };
            start.ArgumentList.Add(folder);
            System.Diagnostics.Process.Start(start);
        }
        catch (Exception ex) { await Dialogs.Error(this, "Could not open the output folder: " + ex.Message); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _btnCancel.IsEnabled = busy;
        _btnResetJob.IsEnabled = !busy;
        _btnInstallFf.IsEnabled = !busy;
        foreach (var c in new Control[] { _txtVideo, _txtOut, _rbPal, _rbNtsc, _rbAspAuto, _rbAsp43, _rbAsp169, _cmbDefaultAudio, _cmbDefaultSub, _btnPickAudio, _btnPickSub })
            c.IsEnabled = !busy;
        _customSubRow.IsEnabled = !busy;
        _cmbSub.IsEnabled = !busy;
        _cmbAudio.IsEnabled = _audioSelectable && !busy;
        if (!busy) _bar.IsIndeterminate = false;
        UpdateBuildEnabled();
    }

    private void AppendLog(string line)
    {
        _txtLog.Text += line + Environment.NewLine;
        _txtLog.CaretIndex = _txtLog.Text?.Length ?? 0;
    }

    private void UpdateElapsedLabel()
    {
        var elapsed = _workStopwatch.Elapsed;
        _lblElapsed.Text = $"Elapsed work time: {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private static void Ui(Action a) => Dispatcher.UIThread.Post(a);

    // ------------------------------------------------------------------ combo item models

    private abstract class TrackChoice
    {
        public TrackMetadata Metadata { get; } = new();
    }

    private sealed class AudioChoice : TrackChoice
    {
        public int MapIndex;   // -1 => ffmpeg default; else 0-based audio index
        public bool Default;
        public string Label = "";
        public override string ToString() => Label;
    }

    private sealed class SubChoice : TrackChoice
    {
        public enum Kind { None, Embedded, Custom }
        public Kind Mode;
        public int TypeIndex = -1;
        public bool TextBased = true;
        public string Label = "";
        public override string ToString() => Label;
    }
}
