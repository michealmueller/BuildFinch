using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;

namespace QuantumOps;

partial class MainWindow
{
    static Control TimestampConverter(Action home)
    {
        var back = ActionButton("Back to Home");
        back.Click += (_, _) => home();
        var input = new TextBox { MaxLength = 24, Watermark = "Unix timestamp" };
        AutomationProperties.SetName(input, "Unix timestamp");
        var units = new ComboBox { ItemsSource = new[] { "Seconds", "Milliseconds" }, SelectedIndex = 0 };
        AutomationProperties.SetName(units, "Timestamp units");
        var now = ActionButton("Use current time");
        var result = new SelectableTextBlock { FontSize = 16, Foreground = Color(Ink) };
        void ConvertTime()
        {
            if (long.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                try
                {
                    var date = units.SelectedIndex == 0 ? DateTimeOffset.FromUnixTimeSeconds(number) :
                        DateTimeOffset.FromUnixTimeMilliseconds(number);
                    result.Text = FormattableString.Invariant($"UTC     {date:yyyy-MM-dd HH:mm:ss.fff}Z\nLocal   {date.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz}");
                    return;
                }
                catch (ArgumentOutOfRangeException) { }
            }
            result.Text = "Enter a whole Unix timestamp in the selected unit within years 1–9999.";
        }
        void Current()
        {
            var time = DateTimeOffset.UtcNow;
            input.Text = (units.SelectedIndex == 0 ? time.ToUnixTimeSeconds() :
                time.ToUnixTimeMilliseconds()).ToString(CultureInfo.InvariantCulture);
            ConvertTime();
        }
        input.TextChanged += (_, _) => ConvertTime();
        units.SelectionChanged += (_, _) => ConvertTime();
        now.Click += (_, _) => Current();
        Current();
        var body = Stack(false, 20, back, Label("Timestamp converter", 28, Ink, true),
            Description("Enter a Unix timestamp. Conversion runs locally on this device."),
            LineUp("*,Auto,Auto", input, units, now), Box(result, "White", new(24), 12));
        body.MaxWidth = 840;
        body.Margin = new(36);
        return new ScrollViewer { Content = body };
    }
}
