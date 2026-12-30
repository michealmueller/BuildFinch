using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace BuildFinch;

// Only fixed labels and timings cross the report boundary. Never include the target or raw exceptions.
record NetworkResult(bool? Connected, bool? Proxy, bool? Resolved, long DnsMs, ServiceReading Response)
{
    public string Link => Connected switch { true => "Interface available", false => "No active interface", _ => "Unknown" };
    public string Route => Proxy switch { true => "Proxy configured", false => "Direct", _ => "Unknown" };
    public string Dns => Resolved switch { true => $"Resolved in {DnsMs} ms", false => "Lookup failed", _ => "IP supplied" };
    public string Https
    {
        get
        {
            string status = Response.Status is int code ? $"HTTP {code}" : Response.Result switch
            {
                "DNS failure" or "Connection failed" or "Timeout" or "TLS failure" => Response.Result,
                _ => "Request failed"
            };
            return $"{status} · {Response.Milliseconds} ms";
        }
    }
    public string Advice => Response.Status != null
        ? Resolved == false ? "HTTPS responded despite a local DNS failure. A proxy may be resolving the host."
            : Response.Up ? "HTTPS responded successfully. This check covers the selected site only."
            : "The site responded over HTTPS. Check the HTTP status. Redirects are not followed."
        : Connected == false ? "No active network interface detected. Check Wi-Fi or Ethernet and try again."
        : Resolved == false ? "Check the hostname, DNS settings and any required VPN."
        : Response.Result == "TLS failure" ? "Check the device clock and the site's certificate."
        : Proxy == true ? "Check your proxy or VPN connection, then retry."
        : "Check the host and your connection. A timeout alone cannot confirm an outage.";
    public string Report => string.Join(Environment.NewLine, "BuildFinch · Network Diagnostics",
        $"Network: {Link}", $"DNS: {Dns}", $"Proxy: {Route}", $"HTTPS: {Https}", Advice);
}

static class NetworkProbe
{
    public static Uri? Target(string input)
    {
        var text = input.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace) || text.StartsWith('/')) return null;
        var target = ServiceProbe.Endpoint(text.Contains("://") ? text : "https://" + text);
        return target is { Scheme: "https", Port: 443 } ? target : null;
    }

    public static bool? Connected()
    {
        try { return NetworkInterface.GetIsNetworkAvailable(); }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { return null; }
    }

    public static async Task<NetworkResult> Run(Uri target, CancellationToken stop)
    {
        bool? connected = Connected(), proxy = null, resolved = null;
        var timer = Stopwatch.StartNew();
        if (!IPAddress.TryParse(target.DnsSafeHost, out _))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try { resolved = (await Dns.GetHostAddressesAsync(target.IdnHost, deadline.Token)).Length > 0; }
            catch (SocketException) { resolved = false; }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { resolved = false; }
        }
        timer.Stop();
        stop.ThrowIfCancellationRequested();
        try
        {
            proxy = await Task.Run(() =>
            {
                var route = HttpClient.DefaultProxy;
                return !route.IsBypassed(target) && route.GetProxy(target) is { } address && address != target;
            }, stop).WaitAsync(TimeSpan.FromSeconds(3), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* Proxy lookup is optional. */ }
        var response = await ServiceProbe.Check(target, stop);
        return new(connected, proxy, resolved, timer.ElapsedMilliseconds, response);
    }
}

partial class MainWindow
{
    static ProgressBar LoadingStrip() => new() { Height = 4, Foreground = Color(Palette.Mint),
        Background = Color("#EFF2F6"), IsIndeterminate = true, IsVisible = false };

    Control NetworkDiagnostics(Action home)
    {
        localGuide = "Network-Diagnostics";
        sessionLog.History.Record(DiagnosticCode.NetworkOpened);
        var back = ActionButton(BackToHub);
        back.Click += (_, _) => home();
        var target = new TextBox { Text = "github.com", Watermark = "Hostname or HTTPS address", MaxLength = 512 };
        AutomationProperties.SetName(target, "Site to check");
        var run = ActionButton("Run checks", primary: true);
        var cancel = ActionButton("Cancel");
        cancel.IsVisible = false;
        var copy = ActionButton("Copy report");
        copy.IsEnabled = false;
        var progress = LoadingStrip();
        var feedback = Description("Ready to check. Nothing runs in the background.");
        var results = Stack(false, 12);
        NetworkResult? result = null;
        CancellationTokenSource? active = null;
        void Display(NetworkResult? data)
        {
            result = data;
            copy.IsEnabled = data != null;
            results.Children.Clear();
            void Row(string title, string hint, string? value, bool? ok)
            {
                var text = Label(value ?? "Not checked", 14, ok switch
                    { true => "#087253", false => "#AC3041", _ => Muted }, true);
                results.Children.Add(Box(LineUp("*,Auto", Stack(false, 3, Label(title, 16, Ink, true),
                    Description(hint)), text), "White", new(18, 12), 10));
            }
            Row("Network", "Local connection reported by this device", data?.Link, data?.Connected);
            Row("DNS", "Resolve the hostname on this device", data?.Dns, data?.Resolved);
            Row("Proxy", "System route for this address", data?.Route, null);
            Row("HTTPS", "Secure request and time to response headers", data?.Https, data?.Response.Up);
        }
        Display(null);
        target.TextChanged += (_, _) =>
        {
            if (active != null) return;
            if (result != null) Display(null);
            feedback.Foreground = Color(Muted);
            feedback.Text = "Run checks to test this address.";
        };
        cancel.Click += (_, _) => active?.Cancel();
        run.Click += async (_, _) =>
        {
            if (active != null) return;
            if (NetworkProbe.Target(target.Text ?? "") is not { } uri)
            {
                feedback.Foreground = Color("#AC3041");
                feedback.Text = "Enter a hostname or HTTPS address on port 443 without credentials, queries or fragments.";
                return;
            }
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            active = stop;
            target.IsEnabled = run.IsEnabled = false;
            progress.IsVisible = cancel.IsVisible = true;
            Display(null);
            feedback.Foreground = Color(Muted);
            feedback.Text = "Checking network, DNS, proxy and HTTPS…";
            try
            {
                var data = await NetworkProbe.Run(uri, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                Display(data);
                sessionLog.History.Record(data.Response.Up ? DiagnosticCode.NetworkCheck : DiagnosticCode.NetworkCheckFailed);
                feedback.Foreground = Color(data.Response.Up ? "#087253" : "#98362D");
                feedback.Text = data.Advice;
            }
            catch (OperationCanceledException) { feedback.Text = "Checks canceled."; }
            catch (Exception)
            {
                sessionLog.History.Record(DiagnosticCode.NetworkCheckFailed);
                feedback.Text = "Checks could not finish. Check the address and try again.";
            }
            finally
            {
                active = null;
                target.IsEnabled = run.IsEnabled = true;
                progress.IsVisible = cancel.IsVisible = false;
            }
        };
        copy.Click += async (_, _) =>
        {
            if (result is not { } snapshot) return;
            bool copied = await CopyText(snapshot.Report);
            if (snapshot != result) return;
            feedback.Foreground = Color(copied ? "#087253" : "#AC3041");
            feedback.Text = copied ? "Report copied without addresses or hostnames." : "Clipboard unavailable.";
        };
        var panel = Stack(false, 16, back, Label("Network Diagnostics", 29, Ink, true),
            Box(Stack(false, 10, Label("Test a connection", 17, Ink, true),
                Description("Enter a hostname or HTTPS URL. This device contacts the site directly using a GET request. Leave out secrets."),
                LineUp("*,Auto,Auto", target, cancel, run), progress, feedback), "#E1F7EE", new(20), 12),
            results, LineUp("*,Auto", Description("Results stay in this view. The report omits the site, IP addresses and proxy details."), copy));
        panel.Margin = new(32);
        panel.MaxWidth = 840;
        panel.VerticalAlignment = VerticalAlignment.Top;
        var view = new ScrollViewer { Content = panel };
        view.DetachedFromVisualTree += (_, _) => active?.Cancel();
        return view;
    }
}
