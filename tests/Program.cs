using MicCheck;
using System.Reflection;

class Checks
{
    static void Expect(bool pass, string name)
    {
        if (!pass) throw new Exception(name);
        Console.WriteLine($"PASS {name}");
    }

    [STAThread]
    static void Main(string[] args)
    {
        List<Level> Run(double rms, double peak) => Enumerable.Repeat(new Level(rms, peak, 0), 100).ToList();
        var room = Run(-65, -53);
        var normal = Run(-24, -12);
        var close = Run(-21, -9);
        var quiet = Run(-40, -29);
        var hot = Run(-12, 0);
        Advice Test(List<Level> a, List<Level> b, List<Level> c, List<Level> d, double gain = -10) =>
            Calibration.Evaluate([a, b, c, d], gain, -24, 0, .5);
        Expect(Test(room,normal,close,normal).Target == null, "comfortable speech");
        Expect(Test(room,quiet,quiet,quiet).Target == -4, "limit increases");
        Expect(Test(room,quiet,quiet,quiet,-2).Target == 0, "respect maximum");
        Expect(Test(room,normal,hot,normal).Target <= -16, "clipping");
        Expect(Test(room,hot,hot,hot,-23).Target == -24, "respect minimum");
        Expect(Test(room,room,normal,normal).Target == null, "missing speech");
        Expect(Test(Run(-50,-42),quiet,quiet,quiet).Target == null, "noisy room");
        close[60] = new(-22,-5,0);
        Expect(Test(room,normal,close,normal).Target == null, "ignore isolated safe transient");
        foreach (int count in new[] {1,2,8})
        {
            var meter = new Levels(48000, count);
            var samples = new float[4800*count];
            for (int i = count-1; i<samples.Length; i+=count) samples[i] = -.5f;
            samples[^1] = 1;
            List<Level> output = [];
            meter.Read(samples.AsSpan(0,100*count), output.Add);
            meter.Read(samples.AsSpan(100*count), output.Add);
            Expect(output.Count == 2 && Math.Abs(output[0].Rms+6.02)<.01 && output[1].Hot == 1, $"{count} channel meter");
        }
        if (!args.Contains("--live")) return;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        using var form = (Form)Activator.CreateInstance(typeof(Level).Assembly.GetType("MicCheck.Dashboard"));
        T Field<T>(string name) => (T)form.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        void Wait(int ms)
        {
            long until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(15); }
        }
        form.Show();
        Wait(600);
        var devices = Field<ComboBox>("devices");
        Expect(devices.Items.Count > 0,"active microphone");
        int initial = devices.SelectedIndex;
        for (int i=0; i<devices.Items.Count; i++)
        {
            devices.SelectedIndex = i;
            Wait(1300);
            Console.WriteLine(devices.Text + " " + Field<Label>("stats").Text + " " + Field<Label>("result").Text);
            Expect(Field<Label>("stats").Text.Contains("RMS"), "live meter");
            Expect(!Field<Button>("apply").Enabled,"no stale recommendation");
            Field<Button>("check").PerformClick();
            Wait(250);
            Expect(Field<Label>("cue").Text.Contains("quiet"), "guided prompt");
        }
        devices.SelectedIndex = initial;
        Wait(400);
        if (args.Contains("--full"))
        {
            if (Field<Button>("check").Text != "Cancel") Field<Button>("check").PerformClick();
            Wait(26500);
            Expect(Field<Label>("cue").Text.StartsWith("Done"), "all four timed prompts");
            Expect(Field<Label>("breakdown").Text.Contains("Emphasis"), "peak breakdown");
        }
        if (args.Contains("--image"))
        {
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp,form.ClientRectangle with { Width=form.Width, Height=form.Height });
            bmp.Save(Path.Combine(Path.GetTempPath(),"mic-check.png"));
        }
        form.Close();
    }
}
