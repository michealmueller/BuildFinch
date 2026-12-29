using System.Globalization;
using System.Text;
using SkiaSharp;

namespace BuildFinch;

record AvailabilityRow(string Service, string Period, long Checks, long Successes, double? UptimePercent, double? MeanMs)
{
    public static AvailabilityRow[] Create(IEnumerable<MonitoredService> services, DateTimeOffset now, int days)
    {
        if (days is not (7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        var rows = new List<AvailabilityRow>();
        foreach (var s in services)
        {
            var samples = ServiceHour.Period(s.Hours, now, days * 24);
            var split = ServiceHour.Index(now) - days * 12;
            void Add(string period, IEnumerable<ServiceHour> selected)
            {
                long count = selected.Sum(h => (long)h.Count), responses = selected.Sum(h => (long)h.Responses);
                long successes = selected.Sum(h => (long)h.Success);
                rows.Add(new(s.Name, period, count, successes, count == 0 ? null : Math.Round(100d * successes / count, 2),
                    responses == 0 ? null : Math.Round(selected.Sum(h => (double)h.TotalMs) / responses, 1)));
            }
            Add($"{days} days", samples);
            Add("First half", samples.Where(h => h.Hour <= split));
            Add("Second half", samples.Where(h => h.Hour > split));
        }
        return rows.ToArray();
    }

    public static string Csv(AvailabilityRow[] rows, DateTimeOffset now, int days)
    {
        var csv = new StringBuilder("As of UTC,Days,Service,Period,Checks,Successes,Uptime percent,Mean ms\r\n");
        foreach (var r in rows)
            csv.Append(CultureInfo.InvariantCulture, $"{now.UtcDateTime:O},{days},{CostCsv.Cell(r.Service)},{r.Period},{r.Checks},{r.Successes},{r.UptimePercent},{r.MeanMs}\r\n");
        return csv.ToString();
    }

    public string Summary => Checks == 0 ? $"{Period} · no checks" :
        $"{Period} · {Successes}/{Checks} up · {UptimePercent}% · " + (MeanMs == null ? "no HTTP responses" : $"{MeanMs} ms mean");

    public static byte[] Pdf(string title, DateTimeOffset at, IEnumerable<(string Label, string Value)> lines)
    {
        using var output = new MemoryStream();
        using var doc = SKDocument.CreatePdf(output);
        using var paint = new SKPaint { IsAntialias = true };
        SKCanvas canvas = null!;
        int page = 0;
        float y = 0;
        void Text(string value, float x, float top, float size, string color)
        {
            paint.Color = SKColor.Parse(color);
            paint.TextSize = size;
            if (paint.MeasureText(value) > 518)
                paint.TextSize *= 518 / paint.MeasureText(value);
            canvas.DrawText(value, x, top, paint);
        }
        void Page()
        {
            if (page > 0) doc.EndPage();
            canvas = doc.BeginPage(612, 792);
            page++;
            paint.Color = SKColor.Parse("#14273B");
            canvas.DrawRect(0, 0, 612, 100, paint);
            Text("BUILDFINCH     /     OPERATIONS", 42, 34, 11, "#79E4C7");
            Text(title, 42, 73, 23, "#FFFFFF");
            Text($"Generated {at:u}     /     Page {page}", 42, 763, 10, "#516578");
            y = 132;
        }
        Page();
        foreach (var (label, value) in lines)
        {
            if (y > 704) Page();
            Text(label, 44, y, 13, "#067457");
            Text(value, 44, y + 19, 11, "#14273B");
            y += 48;
        }
        doc.EndPage();
        doc.Close();
        return output.ToArray();
    }
}
