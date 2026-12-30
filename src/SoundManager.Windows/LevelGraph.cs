using System.Windows;
using System.Windows.Media;

namespace SoundManager.Windows;

internal readonly record struct Level(float Peak, float Rms);
internal sealed record EndpointStatus(bool Ready, long Callbacks, long Underruns, long Skipped);
internal sealed record MonitorFrame(Level[] Levels, EndpointStatus[] Devices);

internal sealed class OutputHealth
{
    private long lastCallback, lastProgress, lastLoss, warnUntil;
    public bool Running { get; private set; }

    public string Update(EndpointStatus status, long now)
    {
        if (status.Callbacks != lastCallback)
        {
            lastCallback = status.Callbacks;
            lastProgress = now;
        }
        long loss = status.Underruns + status.Skipped;
        if (loss > lastLoss) warnUntil = now + 2000;
        lastLoss = loss;
        Running = status.Ready && lastCallback > 0 && now - lastProgress < 600;
        if (!status.Ready) return "연결 대기";
        if (!Running) return "출력 응답 대기";
        return now < warnUntil ? $"버퍼 끊김 · 누적 {loss}회" : "출력 중";
    }
}

internal sealed class LevelGraph : FrameworkElement
{
    // Each point represents a complete 10 ms stereo block after EQ and limiting.
    private const int Capacity = 500;
    private readonly Queue<Level> levels = new(Capacity);
    private static readonly Pen GridPen = Line(0x36, 0x4B, 0x64, 1);
    private static readonly Pen PeakPen = Line(0x6E, 0xE7, 0xD0, 1.5);
    private static readonly Pen RmsPen = Line(0x78, 0xAF, 0xFF, 1.8);

    public string Reading { get; private set; } = "";
    public bool HasSignal { get; private set; }

    private static Pen Line(byte r, byte g, byte b, double thickness)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(r,g,b)), thickness);
        pen.Freeze();
        return pen;
    }

    public void Clear()
    {
        levels.Clear();
        Reading = "";
        HasSignal = false;
        InvalidateVisual();
    }

    public void Append(Level[] batch)
    {
        if (batch.Length == 0) return;
        foreach (var level in batch)
        {
            if (levels.Count == Capacity) levels.Dequeue();
            levels.Enqueue(level);
        }
        var recent = levels.TakeLast(25);
        double peak = recent.Max(v => v.Peak);
        double rms = Math.Sqrt(recent.Average(v => (double)v.Rms * v.Rms));
        HasSignal = peak > 0;
        Reading = $"Peak {Db(peak)}   RMS {Db(rms)} dBFS";
        InvalidateVisual();
    }

    private static string Db(double value) => value <= 0 ? "−∞" : (20 * Math.Log10(value)).ToString("F1");
    internal static double HeightRatio(double value) => Math.Clamp(1 + Math.Log10(Math.Max(value, 0.001)) / 3, 0, 1);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight - 2;
        for (int i = 0; i <= 4; i++)
        {
            double y = 1 + i * h / 4;
            dc.DrawLine(GridPen, new Point(0, y), new Point(w, y));
        }
        for (int i = 0; i <= 5; i++)
            dc.DrawLine(GridPen, new Point(w * i / 5, 1), new Point(w * i / 5, h + 1));
        DrawTrace(PeakPen, true);
        DrawTrace(RmsPen, false);

        void DrawTrace(Pen pen, bool peak)
        {
            var trace = new StreamGeometry();
            using (var context = trace.Open())
            {
                int index = Capacity - levels.Count;
                bool first = true;
                foreach (var sample in levels)
                {
                    var point = new Point(w * index++ / (Capacity - 1),
                        1 + h * (1 - HeightRatio(peak ? sample.Peak : sample.Rms)));
                    if (first) context.BeginFigure(point, false, false);
                    else context.LineTo(point, true, false);
                    first = false;
                }
            }
            trace.Freeze();
            dc.DrawGeometry(null, pen, trace);
        }
    }
}
