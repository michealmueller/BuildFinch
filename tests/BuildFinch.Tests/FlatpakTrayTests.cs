using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Tmds.DBus.Protocol;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    // Only run on a disposable dbus-run-session bus, never the user's tray.
    [AvaloniaFact]
    public async Task FlatpakTrayRegistersByPathAndDispatchesMenuClicks()
    {
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("BUILDFINCH_TEST_TRAY_BUS") != "1") return;
        using var bus = new Connection(Address.Session!);
        await bus.ConnectAsync();
        var watcher = new TestWatcher();
        bus.AddMethodHandler(watcher);
        var owner = await bus.CallMethodAsync(RequestWatcher(bus), (m, _) => m.GetBodyReader().ReadUInt32());
        Assert.Equal(1u, owner);
        using var stream = AssetLoader.Open(new Uri("avares://BuildFinch/BuildFinch.ico"));
        using var host = new FlatpakTrayHost(new WindowIcon(stream));
        var menu = new NativeMenu();
        var item = new NativeMenuItem("Settings");
        menu.Add(item);
        int clicks = 0;
        item.Click += (_, _) => clicks++;
        using var tray = new TrayRegistration(host, menu, () => { });
        tray.Start();
        await Until(() => tray.Available);
        Assert.Equal(0, tray.Recoveries);
        Assert.Equal("/StatusNotifierItem", watcher.Item);
        Assert.StartsWith(":", watcher.Sender);
        await bus.CallMethodAsync(MenuRequest(bus, watcher.Sender, true));
        await bus.CallMethodAsync(MenuRequest(bus, watcher.Sender, false));
        Assert.Equal(1, clicks);
        tray.MenuChanged();
        await bus.CallMethodAsync(MenuRequest(bus, watcher.Sender, false));
        Assert.Equal(1, clicks); // A stale ID must never trigger a different action.
    }

    static MessageBuffer RequestWatcher(Connection bus)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
            "org.freedesktop.DBus", "RequestName", "su");
        writer.WriteString("org.kde.StatusNotifierWatcher");
        writer.WriteUInt32(4); // Do not queue behind an existing desktop.
        return writer.CreateMessage();
    }

    static MessageBuffer MenuRequest(Connection bus, string sender, bool layout)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(sender, "/Menu", "com.canonical.dbusmenu",
            layout ? "GetLayout" : "Event", layout ? "iias" : "isvu");
        if (layout)
        {
            writer.WriteInt32(0);
            writer.WriteInt32(-1);
            writer.WriteArray(System.Array.Empty<string>());
        }
        else
        {
            writer.WriteInt32(1);
            writer.WriteString("clicked");
            writer.WriteVariant(VariantValue.Int32(0));
            writer.WriteUInt32(0);
        }
        return writer.CreateMessage();
    }

    sealed class TestWatcher : IMethodHandler
    {
        public string Path => "/StatusNotifierWatcher";
        public string Item = "", Sender = "";
        public bool RunMethodHandlerSynchronously(Message message) => true;
        public ValueTask HandleMethodAsync(MethodContext context)
        {
            Item = context.Request.GetBodyReader().ReadString();
            Sender = context.Request.SenderAsString!;
            context.Reply(context.CreateReplyWriter(null).CreateMessage());
            return ValueTask.CompletedTask;
        }
    }
}
