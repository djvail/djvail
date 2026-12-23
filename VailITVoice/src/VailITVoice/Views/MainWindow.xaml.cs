using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VailITVoice.Capture;
using VailITVoice.Export;
using VailITVoice.Models;
using VailITVoice.Storage;
using VailITVoice.Summaries;
using VailITVoice.Transcription;

namespace VailITVoice.Views
{
    public partial class MainWindow : Window
    {
        static readonly string[] Colors = { "#3B82F6", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6", "#EC4899", "#14B8A6", "#F97316", "#6366F1", "#84CC16" };

        readonly Database _db;
        readonly AppSettings _s;
        readonly ObservableCollection<ConversationItem> _conversations = new ObservableCollection<ConversationItem>();
        readonly ObservableCollection<TranscriptRow> _rows = new ObservableCollection<TranscriptRow>();
        readonly DispatcherTimer _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        ConversationData? _current;               // conversation shown in the middle
        RecordingSession? _session;               // live recording, if any
        WhisperEngine? _engine;
        HotkeyManager? _hotkeys;
        System.Windows.Forms.NotifyIcon? _tray;
        DateTime _lastIntervalSummary = DateTime.MinValue;
        TimeSpan _lastCpu; DateTime _lastCpuAt = DateTime.UtcNow;
        bool _busy, _closing;

        public MainWindow(Database db, AppSettings settings)
        {
            InitializeComponent();
            _db = db; _s = settings;
            ConversationList.ItemsSource = _conversations;
            TranscriptList.ItemsSource = _rows;
            MicToggle.IsChecked = _s.CaptureMicrophone;
            SysToggle.IsChecked = _s.CaptureSystem;
            Timeline.TimeClicked += JumpTo;
            _clock.Tick += (s, e) => UpdateStatus();
            _clock.Start();
            _searchDelay.Tick += (s, e) => { _searchDelay.Stop(); RunSearch(); };
            AiButton.IsEnabled = true;
            UpdateModelStatus();
            LoadConversationList();
            if (_conversations.Count > 0) ConversationList.SelectedIndex = 0;
            SetupTray();
            Closing += OnClosing;
            StateChanged += (s, e) => { if (WindowState == WindowState.Minimized && _s.MinimizeToTray) Hide(); };
        }

        // =====================================================================================
        //  Start-up: hotkeys need a window handle
        // =====================================================================================
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hotkeys = new HotkeyManager(new WindowInteropHelper(this).Handle);
            RegisterHotkeys();
        }

        void RegisterHotkeys()
        {
            if (_hotkeys == null) return;
            _hotkeys.UnregisterAll();
            var failed = new List<string>();
            void Reg(string combo, Action a) { if (!string.IsNullOrWhiteSpace(combo) && !_hotkeys.Register(combo, a)) failed.Add(combo); }
            Reg(_s.HotkeyRegion, () => _ = CaptureAsync("Region"));
            Reg(_s.HotkeyWindow, () => _ = CaptureAsync("ActiveWindow"));
            Reg(_s.HotkeyScreen, () => _ = CaptureAsync("Screen"));
            Reg(_s.HotkeyStartStop, () => Record_Click(this, new RoutedEventArgs()));
            if (failed.Count > 0) Message("Hotkey not available (used by another app?): " + string.Join(", ", failed));
        }

        // =====================================================================================
        //  Tray icon
        // =====================================================================================
        void SetupTray()
        {
            try
            {
                var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/VailITVoice.ico"))!.Stream;
                _tray = new System.Windows.Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream), Text = "VailITVoice", Visible = true };
                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Show VailITVoice", null, (s, e) => ShowFromTray());
                menu.Items.Add("Start / stop recording", null, (s, e) => Dispatcher.Invoke(() => Record_Click(this, new RoutedEventArgs())));
                menu.Items.Add("Clip a region", null, (s, e) => Dispatcher.Invoke(() => _ = CaptureAsync("Region")));
                menu.Items.Add("-");
                menu.Items.Add("Exit", null, (s, e) => Dispatcher.Invoke(Close));
                _tray.ContextMenuStrip = menu;
                _tray.DoubleClick += (s, e) => ShowFromTray();
            }
            catch { _tray = null; }
        }

        void ShowFromTray() => Dispatcher.Invoke(() => { Show(); WindowState = WindowState.Normal; Activate(); });

        // =====================================================================================
        //  Conversation list
        // =====================================================================================
        void LoadConversationList()
        {
            long? sel = (ConversationList.SelectedItem as ConversationItem)?.Conversation.Id;
            _conversations.Clear();
            foreach (var c in _db.ListConversations())
                _conversations.Add(new ConversationItem { Conversation = c, IsLive = _session != null && _session.Conversation.Id == c.Id });
            if (sel != null) ConversationList.SelectedItem = _conversations.FirstOrDefault(i => i.Conversation.Id == sel);
            EmptyHint.Visibility = _conversations.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ConversationList.SelectedItem is ConversationItem item) ShowConversation(item.Conversation.Id);
        }

        void ShowConversation(long id, long? scrollToSegment = null)
        {
            SaveHeader();
            _current = _db.Load(id);
            HeaderPanel.IsEnabled = true;
            TitleBox.Text = _current.Conversation.Title;
            TagsBox.Text = _current.Conversation.Tags;
            AllowCloudBox.IsChecked = _current.Conversation.AllowCloud;
            KeepAudioBox.IsChecked = _current.Conversation.KeepAudio;
            ColorButton.Background = Ui.Brush(_current.Conversation.Color);
            BuildRows();
            RefreshSpeakers();
            Timeline.SetData(_current, _s.IntervalMinutes);
            RefreshSummaries();
            EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (scrollToSegment != null)
            {
                var row = _rows.OfType<LineRow>().FirstOrDefault(r => r.Segment.Id == scrollToSegment);
                if (row != null) { TranscriptList.SelectedItem = row; TranscriptList.ScrollIntoView(row); }
            }
            else if (_rows.Count > 0 && IsLive) TranscriptList.ScrollIntoView(_rows[_rows.Count - 1]);
            UpdateStatus();
        }

        bool IsLive => _session != null && _current != null && _session.Conversation.Id == _current.Conversation.Id;

        void BuildRows()
        {
            _rows.Clear();
            if (_current == null) return;
            var items = _current.Segments.Select(s => (t: s.StartUtc, row: (TranscriptRow)MakeLine(s)))
                .Concat(_current.Captures.Select(c => (t: c.TakenUtc, row: (TranscriptRow)MakeCapture(c))))
                .OrderBy(x => x.t);
            DateTime? lastInterval = null;
            foreach (var it in items)
            {
                var iv = Intervals.Floor(it.t, _s.IntervalMinutes);
                if (lastInterval != iv) { _rows.Add(MakeInterval(iv)); lastInterval = iv; }
                _rows.Add(it.row);
            }
        }

        IntervalRow MakeInterval(DateTime ivUtc) => new IntervalRow
        {
            TimeUtc = ivUtc,
            Label = ivUtc.ToLocalTime().ToString("dddd, yyyy-MM-dd  HH:mm") + " – " + ivUtc.AddMinutes(_s.IntervalMinutes).ToLocalTime().ToString("HH:mm")
        };

        LineRow MakeLine(Segment s)
        {
            var sp = _current?.SpeakerFor(s);
            return new LineRow
            {
                Segment = s, TimeUtc = s.StartUtc, Text = s.Text,
                Speaker = sp?.Label ?? (s.Source == AudioSource.Microphone ? "Me" : "Others"),
                SpeakerBrush = Ui.Brush(sp?.Color ?? "#64748B")
            };
        }

        CaptureRow MakeCapture(CaptureImage c) => new CaptureRow
        {
            Capture = c, TimeUtc = c.TakenUtc, Caption = c.Caption,
            Thumb = c.Png.Length > 0 ? ScreenCapture.FromPng(c.Png, Math.Min(c.Width, 840)) : null
        };

        /// <summary>Adds a row in time order, inserting the interval stamp when a new interval begins.</summary>
        void AppendRow(TranscriptRow row)
        {
            var iv = Intervals.Floor(row.TimeUtc, _s.IntervalMinutes);
            bool atEnd = IsScrolledToEnd();
            int idx = _rows.Count;
            while (idx > 0 && _rows[idx - 1].TimeUtc > row.TimeUtc && !(_rows[idx - 1] is IntervalRow)) idx--;
            var lastIv = _rows.Take(idx).OfType<IntervalRow>().LastOrDefault();
            if (lastIv == null || lastIv.TimeUtc != iv) { _rows.Insert(idx, MakeInterval(iv)); idx++; }
            _rows.Insert(idx, row);
            EmptyHint.Visibility = Visibility.Collapsed;
            if (atEnd) TranscriptList.ScrollIntoView(row);
        }

        bool IsScrolledToEnd()
        {
            var sv = FindScroll(TranscriptList);
            return sv == null || sv.VerticalOffset >= sv.ScrollableHeight - 40;
        }

        static ScrollViewer? FindScroll(DependencyObject d)
        {
            if (d is ScrollViewer sv) return sv;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var r = FindScroll(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
                if (r != null) return r;
            }
            return null;
        }

        void RefreshSpeakers()
        {
            if (_current == null) { SpeakerChips.ItemsSource = null; return; }
            SpeakerChips.ItemsSource = _current.Speakers
                .Where(sp => _current.Segments.Any(s => s.SpeakerId == sp.Id))
                .Select(sp => new SpeakerChip { Speaker = sp }).ToList();
        }

        void JumpTo(DateTime utc)
        {
            var row = _rows.Where(r => !(r is IntervalRow)).OrderBy(r => Math.Abs((r.TimeUtc - utc).TotalSeconds)).FirstOrDefault();
            if (row != null) { TranscriptList.SelectedItem = row; TranscriptList.ScrollIntoView(row); }
        }

        // =====================================================================================
        //  Header (title, colour, tags, cloud / audio flags, speakers)
        // =====================================================================================
        void Header_LostFocus(object sender, RoutedEventArgs e) => SaveHeader();
        void Header_Changed(object sender, RoutedEventArgs e) => SaveHeader();

        void SaveHeader()
        {
            if (_current == null) return;
            var c = _current.Conversation;
            string title = TitleBox.Text.Trim(), tags = TagsBox.Text.Trim();
            bool cloud = AllowCloudBox.IsChecked == true;
            if (title.Length == 0) title = c.Title;
            if (title == c.Title && tags == c.Tags && cloud == c.AllowCloud) return;
            c.Title = title; c.Tags = tags; c.AllowCloud = cloud;
            _db.UpdateConversation(c);
            if (_session != null && _session.Conversation.Id == c.Id) { _session.Conversation.Title = title; _session.Conversation.Tags = tags; _session.Conversation.AllowCloud = cloud; }
            var item = _conversations.FirstOrDefault(i => i.Conversation.Id == c.Id);
            if (item != null) { item.Conversation = c; item.Changed(); }
        }

        void Color_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            var c = _current.Conversation;
            int i = Array.IndexOf(Colors, c.Color);
            c.Color = Colors[(i + 1) % Colors.Length];
            _db.UpdateConversation(c);
            ColorButton.Background = Ui.Brush(c.Color);
            var item = _conversations.FirstOrDefault(x => x.Conversation.Id == c.Id);
            if (item != null) { item.Conversation = c; item.Changed(); }
        }

        void KeepAudio_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            var c = _current.Conversation;
            bool keep = KeepAudioBox.IsChecked == true;
            if (!keep && MessageBox.Show(this, "Delete the saved audio for this conversation now? The transcript is kept, " +
                    "but it can no longer be re-transcribed.", "Delete audio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            { KeepAudioBox.IsChecked = true; return; }
            c.KeepAudio = keep;
            _db.UpdateConversation(c);
            if (_session != null && _session.Conversation.Id == c.Id) _session.Conversation.KeepAudio = keep;
            if (!keep) { _db.DeleteAudioForConversation(c.Id); Message("Audio deleted for this conversation."); }
        }

        void SpeakerChip_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is SpeakerChip chip) || _current == null) return;
            var name = Ui.Ask(this, "Rename speaker", $"New name for \"{chip.Speaker.Label}\" in this conversation:", chip.Speaker.Label);
            if (string.IsNullOrWhiteSpace(name)) return;
            chip.Speaker.Label = name!.Trim();
            _db.SaveSpeaker(chip.Speaker);
            foreach (var r in _rows.OfType<LineRow>().Where(r => r.Segment.SpeakerId == chip.Speaker.Id)) r.Speaker = chip.Speaker.Label;
            RefreshSpeakers(); Timeline.Refresh(); RefreshSummaries();
        }

        void DeleteConversation_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (IsLive) { MessageBox.Show(this, "Stop recording first."); return; }
            if (MessageBox.Show(this, $"Permanently delete \"{_current.Conversation.Title}\" with its transcript, audio, captures and summaries?",
                    "Delete conversation", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            _db.DeleteConversation(_current.Conversation.Id);
            _current = null; _rows.Clear(); HeaderPanel.IsEnabled = false; Timeline.SetData(null, _s.IntervalMinutes);
            OfflineSummaries.ItemsSource = null; AiSummaries.ItemsSource = null; SpeakerChips.ItemsSource = null;
            TitleBox.Text = ""; TagsBox.Text = "";
            LoadConversationList();
            if (_conversations.Count > 0) ConversationList.SelectedIndex = 0;
        }

        // =====================================================================================
        //  Recording
        // =====================================================================================
        void Sources_Click(object sender, RoutedEventArgs e)
        {
            _s.CaptureMicrophone = MicToggle.IsChecked == true;
            _s.CaptureSystem = SysToggle.IsChecked == true;
            _s.Save();
            if (_session != null) Message("Source change takes effect the next time you start recording.");
        }

        async void Record_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = true; RecordButton.IsEnabled = false;
            try
            {
                if (_session == null) await StartRecordingAsync();
                else await StopRecordingAsync();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "VailITVoice", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { _busy = false; RecordButton.IsEnabled = true; UpdateRecordUi(); }
        }

        async Task<WhisperEngine> GetEngineAsync(string size, string language)
        {
            bool english = language == "en";
            string path = await ModelManager.EnsureAsync(_s.ModelsFolder, size, english, new Progress<string>(Message), CancellationToken.None);
            if (_engine != null && _engine.ModelPath == path && _engine.Language == language) return _engine;
            Message("Loading speech model…");
            var old = _engine; _engine = null; old?.Dispose();
            _engine = await Task.Run(() => new WhisperEngine(path, language, _s.Threads));
            UpdateModelStatus();
            Message("Speech model loaded.");
            return _engine;
        }

        async Task StartRecordingAsync()
        {
            if (!_s.CaptureMicrophone && !_s.CaptureSystem) throw new InvalidOperationException("Turn on 🎤 Mic and/or 🔊 System first.");
            bool informed = false;
            if (_s.ConsentReminder && !Dialogs.Consent(this, _s, out informed)) return;

            var engine = await GetEngineAsync(_s.ModelSize, _s.Language);
            var conv = CreateConversation();
            if (informed) { conv.ConsentUtc = DateTime.UtcNow; _db.UpdateConversation(conv); }

            var session = new RecordingSession(_db, _s, engine, conv, () =>
            {
                var c = Dispatcher.Invoke(() => CreateConversation());
                if (informed) { c.ConsentUtc = DateTime.UtcNow; _db.UpdateConversation(c); }
                return c;
            });
            session.SegmentAdded += (seg, sp) => Dispatcher.BeginInvoke(new Action(() => OnSegment(seg, sp)));
            session.SegmentRemoved += id => Dispatcher.BeginInvoke(new Action(() => OnSegmentRemoved(id)));
            session.ConversationChanged += c => Dispatcher.BeginInvoke(new Action(() => OnLiveConversationChanged(c)));
            session.Error += msg => Dispatcher.BeginInvoke(new Action(() => Message(msg)));
            session.Start();
            _session = session;
            _lastIntervalSummary = DateTime.UtcNow;
            LoadConversationList();
            ConversationList.SelectedItem = _conversations.FirstOrDefault(i => i.Conversation.Id == conv.Id);
            Message("Listening on: " + string.Join(" + ", session.Recorders.Select(r => r.DeviceName)));
        }

        Conversation CreateConversation()
        {
            var now = DateTime.Now;
            string color = Colors[_db.ListConversations().Count % Colors.Length];
            return _db.CreateConversation("Conversation " + now.ToString("yyyy-MM-dd HH:mm"), color, _s.Language, _s.KeepAudio);
        }

        async Task StopRecordingAsync()
        {
            var session = _session!;
            Message("Finishing transcription…");
            await session.StopAsync();
            session.Dispose();
            _session = null;
            var conv = _db.GetConversation(session.Conversation.Id);
            if (conv != null) { conv.EndedUtc = DateTime.UtcNow; _db.UpdateConversation(conv); SaveOfflineSummary(conv.Id); }
            LoadConversationList();
            if (_current != null) ShowConversation(_current.Conversation.Id);
            Message("Recording stopped. Offline summary updated.");
        }

        void OnSegment(Segment seg, Speaker sp)
        {
            if (_current == null || seg.ConversationId != _current.Conversation.Id) return;
            var existing = _current.Speakers.FirstOrDefault(x => x.Id == sp.Id);
            if (existing == null) _current.Speakers.Add(sp);
            else if (existing != sp) { existing.Label = sp.Label; existing.Centroid = sp.Centroid; }
            _current.Segments.Add(seg);
            AppendRow(MakeLine(seg));
            if (_current.Segments.Count(s => s.SpeakerId == sp.Id) == 1) RefreshSpeakers();
            Timeline.Refresh();
        }

        void OnSegmentRemoved(long id)
        {
            if (_current == null) return;
            _current.Segments.RemoveAll(s => s.Id == id);
            var row = _rows.OfType<LineRow>().FirstOrDefault(r => r.Segment.Id == id);
            if (row != null) _rows.Remove(row);
            Timeline.Refresh();
        }

        void OnLiveConversationChanged(Conversation c)
        {
            LoadConversationList();
            ConversationList.SelectedItem = _conversations.FirstOrDefault(i => i.Conversation.Id == c.Id);
            Message("Long silence: started a new conversation.");
        }

        void NewConversation_Click(object sender, RoutedEventArgs e)
        {
            if (_session == null) { Record_Click(sender, e); return; }
            var old = _db.GetConversation(_session.Conversation.Id);
            if (old != null) { old.EndedUtc = DateTime.UtcNow; _db.UpdateConversation(old); SaveOfflineSummary(old.Id); }
            var c = CreateConversation();
            if (old?.ConsentUtc != null) { c.ConsentUtc = DateTime.UtcNow; _db.UpdateConversation(c); }
            _session.SwitchTo(c);
            LoadConversationList();
            ConversationList.SelectedItem = _conversations.FirstOrDefault(i => i.Conversation.Id == c.Id);
        }

        void UpdateRecordUi()
        {
            bool rec = _session != null;
            RecordButton.Content = rec ? "■  Stop" : "●  Start";
            RecordButton.Background = Ui.Brush(rec ? "#DC2626" : "#185AA0");
            Title = rec ? "● REC — VailITVoice" : "VailITVoice";
            if (_tray != null) _tray.Text = rec ? "VailITVoice — recording" : "VailITVoice";
            foreach (var i in _conversations) i.IsLive = rec && _session!.Conversation.Id == i.Conversation.Id;
        }

        // =====================================================================================
        //  Status bar (1 s)
        // =====================================================================================
        void UpdateStatus()
        {
            var rec = _session;
            StatusRec.Text = rec != null ? "● REC" : "○ Idle";
            StatusRec.Foreground = rec != null ? System.Windows.Media.Brushes.Crimson : System.Windows.Media.Brushes.DimGray;
            MicLevel.Value = rec?.Recorders.FirstOrDefault(r => r.Source == AudioSource.Microphone)?.Level ?? 0;
            SysLevel.Value = rec?.Recorders.FirstOrDefault(r => r.Source == AudioSource.System)?.Level ?? 0;
            StatusQueue.Text = rec == null ? "" : $"Queue {rec.QueueLength}{(rec.Busy ? " · transcribing…" : "")}";

            if (_current != null)
            {
                var c = _current.Conversation;
                var end = c.EndedUtc ?? (IsLive ? DateTime.UtcNow : (_current.Segments.Count > 0 ? _current.Segments.Max(s => s.EndUtc) : c.StartedUtc));
                var dur = end - c.StartedUtc;
                StatusElapsed.Text = $"⏱ {(int)dur.TotalHours:00}:{dur.Minutes:00}:{dur.Seconds:00}";
                var ivNow = Intervals.Floor(IsLive ? DateTime.UtcNow : end, _s.IntervalMinutes);
                int ivCount = Intervals.Split(_current, _s.IntervalMinutes).Count;
                StatusInterval.Text = $"Interval {ivNow.ToLocalTime():HH:mm}–{ivNow.AddMinutes(_s.IntervalMinutes).ToLocalTime():HH:mm} ({ivCount} × {_s.IntervalMinutes} min)";
                int words = _current.Segments.Sum(s => s.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length);
                StatusCounts.Text = $"{_current.Segments.Count} lines · {words} words · {_current.Captures.Count} captures";
                if (IsLive) Timeline.Refresh();
            }
            else { StatusElapsed.Text = ""; StatusInterval.Text = ""; StatusCounts.Text = ""; }

            // Regenerate the offline summary at every interval boundary while recording.
            if (rec != null && Intervals.Floor(DateTime.UtcNow, _s.IntervalMinutes) > Intervals.Floor(_lastIntervalSummary, _s.IntervalMinutes))
            {
                _lastIntervalSummary = DateTime.UtcNow;
                SaveOfflineSummary(rec.Conversation.Id);
                if (IsLive) RefreshSummaries();
            }

            var p = Process.GetCurrentProcess();
            var cpu = p.TotalProcessorTime; var now = DateTime.UtcNow;
            double pct = (cpu - _lastCpu).TotalMilliseconds / Math.Max(1, (now - _lastCpuAt).TotalMilliseconds) / Environment.ProcessorCount * 100;
            _lastCpu = cpu; _lastCpuAt = now;
            StatusResources.Text = $"CPU {pct:0}% · RAM {p.PrivateMemorySize64 / 1048576} MB";
        }

        void UpdateModelStatus()
        {
            string lang = _s.Language == "auto" ? "auto-detect" : _s.Language;
            StatusModel.Text = $"Whisper {_s.ModelSize} · {lang}" + (_s.AiEnabled ? " · AI on" : " · offline");
        }

        void Message(string text) => StatusMessage.Text = DateTime.Now.ToString("HH:mm:ss  ") + text;

        // =====================================================================================
        //  Screen captures
        // =====================================================================================
        void CaptureRegion_Click(object sender, RoutedEventArgs e) => _ = CaptureAsync("Region");
        void CaptureWindow_Click(object sender, RoutedEventArgs e) => _ = CaptureAsync("Window");
        void CaptureScreen_Click(object sender, RoutedEventArgs e) => _ = CaptureAsync("Screen");

        async Task CaptureAsync(string mode)
        {
            try
            {
                BitmapSource? shot = null; string kind = mode, caption = "";
                bool wasVisible = IsVisible && WindowState != WindowState.Minimized;
                IntPtr self = new WindowInteropHelper(this).Handle;

                if (mode == "ActiveWindow")
                {
                    var h = ScreenCapture.ForegroundWindow();
                    if (h == self) { mode = "Window"; }
                    else { shot = ScreenCapture.CaptureWindow(h); kind = "Window"; caption = ScreenCapture.TitleOf(h); }
                }
                if (mode == "Window")
                {
                    var win = Dialogs.PickWindow(this, self);
                    if (win == null) return;
                    if (_s.HideWhileCapturing && wasVisible) { Hide(); await Task.Delay(250); }
                    shot = ScreenCapture.CaptureWindow(win.Handle); kind = "Window"; caption = win.Title;
                }
                else if (mode == "Screen" || mode == "Region")
                {
                    if (_s.HideWhileCapturing && wasVisible) { Hide(); await Task.Delay(250); }
                    var full = ScreenCapture.CaptureFullScreen();
                    if (mode == "Screen") { shot = full; kind = "Screen"; }
                    else
                    {
                        var sel = new RegionSelectorWindow(full, ScreenCapture.VirtualScreen());
                        if (sel.ShowDialog() == true) shot = sel.Result;
                        kind = "Region";
                    }
                }
                if (_s.HideWhileCapturing && wasVisible && !IsVisible) { Show(); Activate(); }
                if (shot == null) return;

                long convId = TargetConversationForCapture();
                var cap = new CaptureImage
                {
                    ConversationId = convId, TakenUtc = DateTime.UtcNow, Kind = kind, Caption = caption,
                    Width = shot.PixelWidth, Height = shot.PixelHeight, Png = ScreenCapture.ToPng(shot)
                };
                _db.AddCapture(cap);
                if (_current == null || _current.Conversation.Id != convId) { LoadConversationList(); ConversationList.SelectedItem = _conversations.FirstOrDefault(i => i.Conversation.Id == convId); }
                else { _current.Captures.Add(cap); AppendRow(MakeCapture(cap)); Timeline.Refresh(); }
                Message($"Captured {kind.ToLowerInvariant()} ({cap.Width}×{cap.Height}).");
            }
            catch (Exception ex) { if (!IsVisible) Show(); Message("Capture failed: " + ex.Message); }
        }

        /// <summary>Captures go to the live conversation, else the selected one, else a new one.</summary>
        long TargetConversationForCapture()
        {
            if (_session != null) return _session.Conversation.Id;
            if (_current != null) return _current.Conversation.Id;
            var c = CreateConversation();
            c.EndedUtc = DateTime.UtcNow; _db.UpdateConversation(c);
            return c.Id;
        }

        // =====================================================================================
        //  Transcript context menu
        // =====================================================================================
        void TranscriptMenu_Opened(object sender, RoutedEventArgs e)
        {
            var item = TranscriptList.SelectedItem;
            bool line = item is LineRow, cap = item is CaptureRow;
            MenuCopy.IsEnabled = line || cap; MenuEdit.IsEnabled = line || cap; MenuDelete.IsEnabled = line || cap;
            MenuSpeaker.IsEnabled = line; MenuOpen.IsEnabled = cap;
        }

        void MenuCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (TranscriptList.SelectedItem is LineRow l) Clipboard.SetText($"[{l.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}] {l.Speaker}: {l.Text}");
                else if (TranscriptList.SelectedItem is CaptureRow c) Clipboard.SetImage(ScreenCapture.FromPng(c.Capture.Png));
            }
            catch { }
        }

        void TranscriptList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (TranscriptList.SelectedItem is CaptureRow) MenuOpen_Click(sender, e); else MenuEdit_Click(sender, e);
        }

        void MenuEdit_Click(object sender, RoutedEventArgs e)
        {
            if (TranscriptList.SelectedItem is LineRow l)
            {
                var t = Ui.Ask(this, "Edit line", $"{l.Time}  {l.Speaker}", l.Text);
                if (t == null) return;
                _db.UpdateSegmentText(l.Segment.Id, t, l.Segment.Language);
                l.Segment.Text = t; l.Text = t;
            }
            else if (TranscriptList.SelectedItem is CaptureRow c)
            {
                var t = Ui.Ask(this, "Caption", "Caption for this capture (used in summaries and the PDF):", c.Caption);
                if (t == null) return;
                _db.UpdateCaptureCaption(c.Capture.Id, t);
                c.Capture.Caption = t; c.Caption = t;
            }
        }

        void MenuSpeaker_Click(object sender, RoutedEventArgs e)
        {
            if (!(TranscriptList.SelectedItem is LineRow l) || _current == null) return;
            var names = _current.Speakers.Where(s => s.Source == l.Segment.Source).Select(s => s.Label).ToList();
            var t = Ui.Ask(this, "Change speaker", "Type an existing speaker (" + string.Join(", ", names) + ") or a new name:", l.Speaker);
            if (string.IsNullOrWhiteSpace(t)) return;
            var sp = _current.Speakers.FirstOrDefault(s => s.Source == l.Segment.Source && s.Label.Equals(t!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (sp == null)
            {
                sp = new Speaker
                {
                    ConversationId = _current.Conversation.Id, Source = l.Segment.Source,
                    ClusterIndex = _current.Speakers.Where(s => s.Source == l.Segment.Source).Select(s => s.ClusterIndex).DefaultIfEmpty(-1).Max() + 1,
                    Label = t!.Trim(), Color = Colors[_current.Speakers.Count % Colors.Length]
                };
                _db.SaveSpeaker(sp); _current.Speakers.Add(sp);
            }
            _db.UpdateSegmentSpeaker(l.Segment.Id, sp.Id);
            l.Segment.SpeakerId = sp.Id; l.Speaker = sp.Label; l.SpeakerBrush = Ui.Brush(sp.Color);
            RefreshSpeakers(); Timeline.Refresh();
        }

        void MenuOpen_Click(object sender, RoutedEventArgs e)
        {
            if (!(TranscriptList.SelectedItem is CaptureRow c)) return;
            var img = ScreenCapture.FromPng(c.Capture.Png);
            var w = new Window
            {
                Title = c.Header, Owner = this, Width = Math.Min(1400, img.PixelWidth + 40), Height = Math.Min(900, img.PixelHeight + 60),
                Content = new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new System.Windows.Controls.Image { Source = img, Stretch = System.Windows.Media.Stretch.None }
                },
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            w.Show();
        }

        void MenuDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (TranscriptList.SelectedItem is LineRow l)
            {
                _db.DeleteSegment(l.Segment.Id); _current.Segments.Remove(l.Segment); _rows.Remove(l);
            }
            else if (TranscriptList.SelectedItem is CaptureRow c)
            {
                if (MessageBox.Show(this, "Delete this screen capture?", "Delete", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                _db.DeleteCapture(c.Capture.Id); _current.Captures.Remove(c.Capture); _rows.Remove(c);
            }
            Timeline.Refresh();
        }

        // =====================================================================================
        //  Search
        // =====================================================================================
        void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _searchDelay.Stop(); _searchDelay.Start();
        }

        void ScopeBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) RunSearch(); }

        void RunSearch()
        {
            string q = SearchBox.Text.Trim();
            if (q.Length == 0)
            {
                SearchResults.Visibility = Visibility.Collapsed; ConversationList.Visibility = Visibility.Visible;
                ListHeader.Text = "CONVERSATIONS";
                return;
            }
            var scope = (Database.SearchScope)Math.Max(0, ScopeBox.SelectedIndex);
            List<SearchHit> hits;
            try { hits = _db.Search(q, scope); }
            catch (Exception ex) { Message("Search: " + ex.Message); return; }
            SearchResults.ItemsSource = hits;
            SearchResults.Visibility = Visibility.Visible; ConversationList.Visibility = Visibility.Collapsed;
            ListHeader.Text = $"{hits.Count} RESULT{(hits.Count == 1 ? "" : "S")} · in {hits.Select(h => h.ConversationId).Distinct().Count()} conversation(s)";
        }

        void SearchResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(SearchResults.SelectedItem is SearchHit hit)) return;
            ShowConversation(hit.ConversationId, hit.SegmentId);
            if (hit.SegmentId == null) SummaryTabs.SelectedIndex = hit.Where == "AI summary" ? 1 : 0;
        }

        // =====================================================================================
        //  Summaries
        // =====================================================================================
        void SaveOfflineSummary(long conversationId)
        {
            try
            {
                var d = _db.Load(conversationId);
                _db.ReplaceSummaries(conversationId, SummaryKind.Offline, OfflineSummarizer.Summarize(d, _s.IntervalMinutes));
            }
            catch (Exception ex) { Message("Summary: " + ex.Message); }
        }

        void RefreshSummaries()
        {
            if (_current == null) return;
            var slices = Intervals.Split(_current, _s.IntervalMinutes);
            // Offline summary is always computed fresh (it is instant), so it reflects edits and renames.
            var offline = OfflineSummarizer.Summarize(_current, _s.IntervalMinutes);
            OfflineSummaries.ItemsSource = ToBlocks(offline, slices);
            var ai = _db.ListSummaries(_current.Conversation.Id).Where(s => s.Kind == SummaryKind.AI).ToList();
            _current.Summaries = _db.ListSummaries(_current.Conversation.Id);
            AiSummaries.ItemsSource = ai.Count > 0 ? ToBlocks(ai, slices) : new List<SummaryBlock>
            {
                new SummaryBlock { Header = "No AI summary yet", Text = "Click ✨ AI summary for a detailed summary that also reads the screen captures. " +
                                                                        "Requires an API key (Settings → AI) and 'Allow cloud AI' on this conversation." }
            };
        }

        List<SummaryBlock> ToBlocks(List<Summary> list, List<IntervalSlice> slices)
        {
            var blocks = new List<SummaryBlock>();
            foreach (var s in list.OrderBy(x => x.IntervalStartUtc ?? DateTime.MinValue))
            {
                var b = new SummaryBlock { Text = s.Text, TimeUtc = s.IntervalStartUtc };
                if (s.IntervalStartUtc == null)
                    b.Header = s.Kind == SummaryKind.AI ? $"Overall · {s.Model} · {s.CreatedUtc.ToLocalTime():g}" : "Overall";
                else
                {
                    var slice = slices.FirstOrDefault(x => x.StartUtc == s.IntervalStartUtc);
                    b.Header = slice?.Label ?? s.IntervalStartUtc.Value.ToLocalTime().ToString("HH:mm");
                    if (slice != null) b.Thumbs = slice.Captures.Where(c => c.Png.Length > 0).Select(c => ScreenCapture.FromPng(c.Png, 192)).ToList();
                }
                blocks.Add(b);
            }
            return blocks;
        }

        void Summarize_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            SaveOfflineSummary(_current.Conversation.Id);
            RefreshSummaries();
            SummaryTabs.SelectedIndex = 0;
            Message("Offline summary updated.");
        }

        async void AiSummary_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (!_s.AiEnabled)
            {
                MessageBox.Show(this, "AI summaries are off. Turn them on in Settings → AI (optional) and add your API key.", "AI summary");
                return;
            }
            string? key = _db.GetSecret(SettingsWindow.ApiKeySecret);
            if (string.IsNullOrWhiteSpace(key)) { MessageBox.Show(this, "Add your Anthropic API key in Settings → AI (optional).", "AI summary"); return; }
            if (!_current.Conversation.AllowCloud)
            {
                if (MessageBox.Show(this, "This conversation is not marked 'Allow cloud AI'. Allow it now?", "AI summary", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                AllowCloudBox.IsChecked = true; SaveHeader();
            }
            var data = _db.Load(_current.Conversation.Id);
            if (!Dialogs.ConfirmCloud(this, _s, data.Segments.Count, data.Captures.Count)) return;

            AiButton.IsEnabled = false;
            try
            {
                var summarizer = new ClaudeSummarizer(key!, _s);
                var result = await Task.Run(() => summarizer.SummarizeAsync(data, _s.IntervalMinutes, new Progress<string>(Message), CancellationToken.None));
                _db.ReplaceSummaries(data.Conversation.Id, SummaryKind.AI, result);
                if (_current != null && _current.Conversation.Id == data.Conversation.Id) { RefreshSummaries(); SummaryTabs.SelectedIndex = 1; }
                Message("AI summary saved (encrypted).");
            }
            catch (Exception ex) { MessageBox.Show(this, "AI summary failed: " + ex.Message, "AI summary", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { AiButton.IsEnabled = true; }
        }

        async void Retranscribe_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (IsLive) { MessageBox.Show(this, "Stop recording first."); return; }
            var withAudio = _current.Segments.Where(s => s.HasAudio).ToList();
            if (withAudio.Count == 0)
            {
                MessageBox.Show(this, "This conversation has no saved audio (it was not kept, or was deleted by the retention setting).", "Re-transcribe");
                return;
            }
            var choice = Dialogs.Retranscribe(this, _s);
            if (choice == null) return;
            try
            {
                var engine = await GetEngineAsync(choice.Value.size, choice.Value.language);
                int done = 0, changed = 0;
                foreach (var seg in withAudio)
                {
                    var audio = _db.GetAudio(seg.Id);
                    if (audio == null) continue;
                    var r = await Task.Run(() => engine.TranscribeAsync(audio, CancellationToken.None));
                    done++;
                    Message($"Re-transcribing… {done}/{withAudio.Count}");
                    if (r.Text.Length > 0 && r.Text != seg.Text) { _db.UpdateSegmentText(seg.Id, r.Text, r.Language); changed++; }
                }
                SaveOfflineSummary(_current.Conversation.Id);
                ShowConversation(_current.Conversation.Id);
                Message($"Re-transcribed {done} lines with '{choice.Value.size}' ({changed} changed).");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Re-transcribe"); }
        }

        // =====================================================================================
        //  Export, settings, closing
        // =====================================================================================
        async void Export_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) { MessageBox.Show(this, "Select a conversation first."); return; }
            SaveOfflineSummary(_current.Conversation.Id);
            var data = _db.Load(_current.Conversation.Id);
            var opts = Dialogs.Export(this, data.Summaries.Any(s => s.Kind == SummaryKind.AI));
            if (opts == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PDF document|*.pdf",
                FileName = string.Concat(data.Conversation.Title.Split(Path.GetInvalidFileNameChars())) + ".pdf"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                Message("Creating PDF…");
                string path = dlg.FileName;
                int interval = _s.IntervalMinutes;
                await Task.Run(() => PdfExporter.Export(data, interval, path, opts));
                Message("PDF saved: " + path);
                if (MessageBox.Show(this, "PDF saved. Open it now?", "Export PDF", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, "Export failed: " + ex.Message, "Export PDF"); }
        }

        void Settings_Click(object sender, RoutedEventArgs e)
        {
            var w = new SettingsWindow(this, _s, _db);
            if (w.ShowDialog() != true) return;
            MicToggle.IsChecked = _s.CaptureMicrophone; SysToggle.IsChecked = _s.CaptureSystem;
            RegisterHotkeys();
            UpdateModelStatus();
            if (_current != null) ShowConversation(_current.Conversation.Id);
            Message(_session != null ? "Settings saved. Audio and model changes apply the next time you start recording." : "Settings saved.");
        }

        async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closing) return;
            SaveHeader();
            if (_session != null)
            {
                e.Cancel = true;
                _closing = true;
                try { await StopRecordingAsync(); } catch { }
                Close();
                return;
            }
            _clock.Stop();
            _hotkeys?.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _engine?.Dispose();
            _db.Dispose();
        }
    }
}
