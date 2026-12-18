using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MicCheck;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "Mic Check");
        Application.Run(new Dashboard());
    }
}

sealed class SignalBar : Control
{
    public double Peak = -120, Rms = -120;
    public SignalBar() { DoubleBuffered = true; Height = 22; }
    protected override void OnPaint(PaintEventArgs e)
    {
        int X(double db) => (int)(Math.Clamp((db + 60) / 60, 0, 1) * (Width - 3));
        e.Graphics.Clear(Color.FromArgb(46, 62, 77));
        e.Graphics.FillRectangle(Brushes.MediumTurquoise, 0, 0, X(Rms), Height);
        if (Peak > -60) e.Graphics.FillRectangle(Peak > -3 ? Brushes.Salmon : Brushes.White, X(Peak), 0, 3, Height);
    }
}

sealed class Dashboard : Form
{
    record Input(string Id, string Title)
    {
        public override string ToString() => Title;
    }
    record Snapshot(float Scalar, bool Muted);
    readonly Dictionary<string, Snapshot> original = new();
    readonly ComboBox devices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 465 };
    readonly Label format = TextLine(), stats = TextLine(), volume = TextLine(), cue = TextLine(16), result = TextLine();
    readonly Label breakdown = TextLine(10);
    readonly ProgressBar progress = new() { Height = 6, Maximum = 500, Dock = DockStyle.Top };
    readonly Button apply = ActionButton("Apply"), mute = ActionButton("Mute"), restore = ActionButton("Restore"),
        check = ActionButton("Start voice check"), monitor = ActionButton("Stop meter");
    readonly TrackBar slider = new() { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Width = 290 };
    readonly SignalBar bar = new() { Dock = DockStyle.Top };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    readonly List<Level>[] runs = [[], [], [], []];
    readonly string[] prompts = ["Stay quiet", "Speak at your usual distance", "Lean closer and keep talking", "Move back and emphasize a few words"];
    readonly int[] durations = [4, 8, 6, 7];
    MMDevice? device;
    AudioEndpointVolume? endpoint;
    WasapiCapture? capture;
    ConcurrentQueue<Level> queue = new();
    long lastData;
    int stage = -1;
    double baseline, maximum = -120;
    long hot;
    double? target;
    bool loading;
    static readonly Color Accent = Color.FromArgb(112, 231, 206);
    static Label TextLine(int size = 11) => new() { AutoSize = true, Font = new("Segoe UI", size),
        Margin = new(3, 6, 3, 6), UseMnemonic = false };
    static Button ActionButton(string title) => new() { Text = title, AutoSize = true, FlatStyle = FlatStyle.Flat,
        Padding = new(6, 3, 6, 3), BackColor = Color.FromArgb(37, 56, 75), Cursor = Cursors.Hand };
    static Control Row(params Control[] items)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty };
        row.Controls.AddRange(items);
        return row;
    }

    public Dashboard()
    {
        Text = "Mic Check";
        Font = new("Segoe UI", 11);
        BackColor = Color.FromArgb(16, 25, 35);
        ForeColor = Color.WhiteSmoke;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new(670, 645);
        MinimumSize = new(440, 430);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new(22) };
        body.ColumnStyles.Add(new(SizeType.Percent, 100));
        Controls.Add(body);
        var title = TextLine(21);
        title.Text = "Mic Check";
        cue.ForeColor = check.ForeColor = Accent;
        breakdown.ForeColor = Color.FromArgb(178, 199, 218);
        slider.AccessibleName = "Windows input volume";
        devices.AccessibleName = "Recording device";
        bar.AccessibleName = "RMS and peak level";
        progress.AccessibleName = "Voice check progress";
        devices.DropDownWidth = 600;
        apply.FlatAppearance.BorderColor = Color.FromArgb(65, 88, 108);
        apply.ForeColor = Accent;
        var refresh = ActionButton("Refresh");
        var reset = ActionButton("Reset peaks");
        var sound = ActionButton("Windows sound");
        body.Controls.AddRange([title, Row(devices, refresh), format, bar, stats, Row(monitor, reset, sound),
            volume, Row(slider, mute, restore), cue, progress, result, breakdown, Row(check, apply)]);
        refresh.Click += (_, _) => RefreshInputs();
        devices.SelectedIndexChanged += (_, _) => { if (!loading) Connect(); };
        monitor.Click += (_, _) => { if (capture == null) Connect(); else Disconnect("Meter stopped."); };
        reset.Click += (_, _) => Reset();
        sound.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        slider.Scroll += (_, _) => Change(v => v.MasterVolumeLevelScalar = slider.Value / 100f);
        mute.Click += (_, _) => Change(v => v.Mute = !v.Mute);
        restore.Click += (_, _) => Change(v => {
            var start = original[device!.ID];
            if (start.Muted) v.Mute = true;
            v.MasterVolumeLevelScalar = start.Scalar;
            v.Mute = start.Muted;
        });
        apply.Click += (_, _) => {
            if (target is double db && Stable()) Change(v => v.MasterVolumeLevel = (float)db);
            else Finish("Input changed. Please repeat the check.");
        };
        check.Click += (_, _) => {
            if (stage >= 0) { Finish("Check cancelled."); return; }
            if (endpoint?.Mute == true) { Finish("Unmute your microphone first."); return; }
            baseline = endpoint?.MasterVolumeLevel ?? double.NaN;
            foreach (var run in runs) run.Clear();
            queue.Clear();
            Reset();
            Finish("");
            stage = 0;
            check.Text = "Cancel";
            Prompt();
        };
        timer.Tick += (_, _) => {
            try { UpdateMeter(); }
            catch (Exception e) { Disconnect("Input unavailable. Refresh and retry. " + e.Message); }
        };
        FormClosed += (_, _) => { Disconnect(""); timer.Dispose(); };
        Shown += (_, _) => RefreshInputs();
    }

    void RefreshInputs()
    {
        string? previous = (devices.SelectedItem as Input)?.Id;
        Disconnect("Choose a microphone.");
        loading = true;
        devices.Items.Clear();
        try
        {
            using var api = new MMDeviceEnumerator();
            string? main = null;
            try { using var d = api.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia); main = d.ID; }
            catch (COMException) { }
            var list = new List<Input>();
            foreach (var d in api.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (d) list.Add(new(d.ID, d.FriendlyName));
            }
            foreach (var item in list)
            {
                string suffix = list.Count(x => x.Title == item.Title) > 1 ? $" · {item.Id[^7..^1]}" : "";
                devices.Items.Add(new Input(item.Id, item.Title + suffix + (item.Id == main ? "  (default)" : "")));
            }
            int index = list.FindIndex(d => d.Id == (previous ?? main));
            devices.SelectedIndex = index < 0 && previous == null && list.Count > 0 ? 0 : index;
            if (list.Count == 0) Finish("No active recording devices. Connect a microphone and refresh.");
        }
        catch (Exception e) { Finish(e.Message); }
        finally { loading = false; }
        if (devices.SelectedIndex >= 0) Connect();
    }

    void Connect()
    {
        Disconnect("Select an available input.");
        if (devices.SelectedItem is not Input input) return;
        try
        {
            using var api = new MMDeviceEnumerator();
            device = api.GetDevice(input.Id);
            var stream = capture = new WasapiCapture(device, false, 50);
            var f = stream.WaveFormat;
            if (f.Encoding != WaveFormatEncoding.IeeeFloat || f.BitsPerSample != 32)
                stream.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(f.SampleRate, f.Channels);
            format.Text = $"WASAPI shared   /   {f.SampleRate:N0} Hz   /   {f.Channels} ch   /   32-bit float stream";
            var meter = new Levels(f.SampleRate, f.Channels);
            var pending = queue = new();
            stream.DataAvailable += (_, e) => meter.Read(MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)), pending.Enqueue);
            stream.RecordingStopped += (_, e) => {
                if (capture == stream) Disconnect(e.Exception?.Message ?? "Input stopped. Refresh to reconnect.");
            };
            try
            {
                endpoint = device.AudioEndpointVolume;
                original.TryAdd(input.Id, new(endpoint.MasterVolumeLevelScalar, endpoint.Mute));
                _ = endpoint.MasterVolumeLevel;
                _ = endpoint.VolumeRange;
            }
            catch { endpoint = null; }
            slider.Enabled = mute.Enabled = restore.Enabled = endpoint != null;
            restore.Text = endpoint != null ? $"Restore {original[input.Id].Scalar:P0}" : "Restore";
            volume.Text = "Meter only. Use your device controls.";
            Reset();
            stream.StartRecording();
            lastData = Environment.TickCount64;
            timer.Start();
            monitor.Text = "Stop meter";
            check.Enabled = true;
            Finish("Follow four prompts for 25 seconds. No audio is saved.");
        }
        catch (Exception e) { Disconnect("Check microphone permissions and close exclusive audio apps. " + e.Message); }
    }

    void Disconnect(string reason)
    {
        timer.Stop();
        var stream = capture;
        capture = null;
        stream?.Dispose();
        device?.Dispose();
        endpoint = null;
        device = null;
        monitor.Text = "Start meter";
        check.Enabled = slider.Enabled = mute.Enabled = restore.Enabled = false;
        stats.Text = format.Text = volume.Text = "";
        bar.Peak = bar.Rms = -120;
        bar.Invalidate();
        Finish(reason);
    }

    void Change(Action<AudioEndpointVolume> action)
    {
        if (endpoint == null) return;
        try { action(endpoint); Finish("Windows input updated. Run a voice check to verify."); }
        catch (Exception e) { Finish("Device rejected the change. " + e.Message); }
    }

    void Reset() { maximum = -120; hot = 0; }
    bool Stable() => endpoint == null || (!endpoint.Mute && Math.Abs(endpoint.MasterVolumeLevel - baseline) < .15);

    void Finish(string message, double? suggestion = null)
    {
        stage = -1;
        cue.Text = "Voice check";
        result.Text = message;
        progress.Value = 0;
        breakdown.Text = "";
        check.Text = "Start voice check";
        target = suggestion;
        apply.Enabled = target != null;
        apply.Text = target is double db ? $"Apply {db:F1} dB" : "Apply";
    }

    void Prompt()
    {
        progress.Value = runs.Sum(r => r.Count);
        cue.Text = $"{prompts[stage]}   ·   {durations[stage] - runs[stage].Count / 20} s";
        result.Text = stage == 0 ? "Measuring your room. Wait for the next prompt."
            : "Describe your day out loud. Keep speaking as the prompts change.";
    }

    void UpdateMeter()
    {
        if (endpoint is { } v)
        {
            if ((stage >= 0 || target != null) && !Stable()) Finish("Level or mute changed. Please repeat the check.");
            int pct = Math.Clamp((int)Math.Round(v.MasterVolumeLevelScalar * 100), 0, 100);
            if (!slider.Capture) slider.Value = pct;
            mute.Text = v.Mute ? "Unmute" : "Mute";
            var range = v.VolumeRange;
            volume.Text = $"Windows input   {pct}%   /   {v.MasterVolumeLevel:F1} dB   /   Range {range.MinDecibels:G4} to {range.MaxDecibels:G4} dB";
        }
        if (queue.Count > 20 && stage >= 0) Finish("Timing was interrupted. Repeat the voice check.");
        if (Environment.TickCount64 - lastData > 3000) { Disconnect("No audio frames. Check the device and refresh."); return; }
        while (queue.TryDequeue(out var level))
        {
            lastData = Environment.TickCount64;
            maximum = Math.Max(maximum, level.Peak);
            hot += level.Hot;
            bar.Peak = level.Peak;
            bar.Rms = level.Rms;
            if (stage < 0) continue;
            runs[stage].Add(level);
            if (runs[stage].Count == durations[stage] * 20 && ++stage == runs.Length)
            {
                var r = endpoint?.VolumeRange;
                var advice = Calibration.Evaluate(runs, baseline, r?.MinDecibels ?? 0, r?.MaxDecibels ?? 0, r?.IncrementDecibels ?? 0);
                Finish(advice.Message, advice.Target);
                progress.Value = progress.Maximum;
                breakdown.Text = $"Peaks    Normal {runs[1].Max(x => x.Peak):F1}    /    Close {runs[2].Max(x => x.Peak):F1}    /    Emphasis {runs[3].Max(x => x.Peak):F1} dBFS";
                cue.Text = "Done. You can stop speaking.";
            }
            else Prompt();
        }
        stats.Text = $"RMS {bar.Rms:F1}   /   Peak {bar.Peak:F1}   /   Max {maximum:F1} dBFS   /   Near-clip samples {hot}";
        bar.Invalidate();
    }
}
