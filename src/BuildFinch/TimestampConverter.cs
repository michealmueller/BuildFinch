using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;

namespace BuildFinch;

partial class MainWindow
{
    internal static DateTimeOffset? ParseTimestamp(string value, string mode, out string detected)
    {
        detected = mode;
        if (mode == "Date & time" || (mode == "Auto" && value.Length >= 10 && value[4] == '-' && value[7] == '-'))
        {
            detected = "Date & time";
            return DateTimeOffset.TryParseExact(value.Replace('T', ' '),
                ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mmK", "yyyy-MM-dd HH:mm:ssK",
                 "yyyy-MM-dd HH:mm:ss.FFFFFFFK"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var date) ? date : null;
        }
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return null;
        if (mode == "Auto")
            detected = value.TrimStart('-', '+').Length > 10 ? "Milliseconds" : "Seconds";
        try
        {
            return detected == "Seconds" ? DateTimeOffset.FromUnixTimeSeconds(number) :
                DateTimeOffset.FromUnixTimeMilliseconds(number);
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    Control TimestampConverter(Action home)
    {
        localGuide = "Developer-Tools";
        sessionLog.History.Record(DiagnosticCode.ConverterOpened);
        var back = ActionButton(BackToHub);
        back.Click += (_, _) => home();
        var input = new TextBox { MaxLength = 48, Watermark = "Unix timestamp or ISO date" };
        AutomationProperties.SetName(input, "Unix timestamp");
        var units = Filter(160, "Seconds", "Milliseconds", "Auto", "Date & time");
        units.SelectedItem = "Auto";
        AutomationProperties.SetName(units, "Timestamp units");
        ToolTip.SetTip(units, "Auto treats up to 10 digits as seconds. Choose a unit for ambiguous values.");
        var now = ActionButton("Use current time");
        var result = new SelectableTextBlock { FontSize = 16, Foreground = Color(Ink), LineHeight = 29,
            FontFamily = new Avalonia.Media.FontFamily("Consolas, Menlo, DejaVu Sans Mono") };
        var hint = Description("");
        var feedback = Description("");
        var actions = Stack(true, 8);
        string[] values = new string[4];
        foreach (var (index, label) in new[] { "UTC", "local", "seconds", "milliseconds" }.Index())
        {
            var copy = ActionButton("Copy " + label);
            copy.Click += async (_, _) =>
            {
                var value = values[index];
                var copied = await CopyText(value);
                if (value == values[index]) feedback.Text = copied ? $"Copied {label}." : "Clipboard unavailable.";
            };
            actions.Children.Add(copy);
        }
        void ConvertTime()
        {
            feedback.Text = "";
            var parsed = ParseTimestamp(input.Text?.Trim() ?? "", units.SelectedItem as string ?? "Auto", out var detected);
            actions.IsVisible = parsed.HasValue;
            if (parsed is not { } date)
            {
                hint.Text = "Check your input";
                result.Text = detected == "Date & time" ? "Use a date like 2026-01-01 12:30:00Z." :
                    "Enter a whole Unix timestamp or choose Auto for a date.";
                return;
            }
            var utc = date.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            var local = date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
            var seconds = date.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            var ms = date.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            values = [utc, local, seconds, ms];
            hint.Text = $"Input   ·   {detected}";
            result.Text = $"UTC            {utc}\nLocal          {local}\nSeconds        {seconds}\nMilliseconds   {ms}";
        }
        void Current()
        {
            var time = DateTimeOffset.UtcNow;
            input.Text = units.SelectedItem switch
            {
                "Milliseconds" => time.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
                "Date & time" => time.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                _ => time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
            };
            ConvertTime();
        }
        input.TextChanged += (_, _) => ConvertTime();
        units.SelectionChanged += (_, _) => ConvertTime();
        now.Click += (_, _) => Current();
        Current();
        var body = Stack(false, 18, back, Label("Timestamp converter", 28, Ink, true),
            Description("Paste a Unix timestamp or an ISO date such as 2026-01-01T12:30:00Z. Dates without an offset use UTC."),
            LineUp("*,Auto,Auto", input, units, now),
            Box(Stack(false, 14, hint, result, actions, feedback), "White", new(24), 12),
            Description("Auto reads up to 10 digits as seconds and longer values as milliseconds. Choose a unit to override it. Conversion runs locally."));
        body.MaxWidth = 840;
        body.Margin = new(36);
        return new ScrollViewer { Content = body };
    }
}
