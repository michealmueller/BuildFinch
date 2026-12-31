using Avalonia.Controls;
using Avalonia.Threading;
using SkiaSharp;
using Tmds.DBus.Protocol;
using V = Tmds.DBus.Protocol.VariantValue;
using Pixmaps = Tmds.DBus.Protocol.Array<Tmds.DBus.Protocol.Struct<int, int, Tmds.DBus.Protocol.Array<byte>>>;

namespace BuildFinch;

// Avalonia 11 requests a process-specific bus name outside the Flatpak namespace.
// Register by object path instead. The watcher uses the sender's unique bus name.
sealed class FlatpakTrayHost(WindowIcon icon) : ITrayHost
{
    const string Watcher = "org.kde.StatusNotifierWatcher", Item = "/StatusNotifierItem";
    const string MenuPath = "/Menu", MenuInterface = "com.canonical.dbusmenu";
    Connection? connection;
    IDisposable? subscription;
    bool registered, pending, disposed;
    internal bool Connecting => pending && !registered;
    NativeMenu? menu;
    Action? activate;
    string title = "BuildFinch";
    uint revision;
    readonly Dictionary<int, NativeMenuItemBase> entries = [];
    int nextId;
    Pixmaps? pixels;
    public bool NativeWindows => false;
    public event Action? Restarted;

    public bool Register(NativeMenu menu, Action restore, string tooltip)
    {
        if (disposed) return false;
        this.menu = menu;
        activate = restore;
        title = tooltip;
        if (!pending && !registered) _ = Connect();
        return registered;
    }

    async Task Connect()
    {
        pending = true;
        try
        {
            var bus = connection = new Connection(Address.Session!);
            await bus.ConnectAsync();
            if (disposed) return;
            bus.AddMethodHandler(new Endpoint(Item, Handle));
            bus.AddMethodHandler(new Endpoint(MenuPath, Handle));
            var match = await bus.AddMatchAsync(new MatchRule {
                Type = MessageType.Signal, Sender = "org.freedesktop.DBus", Interface = "org.freedesktop.DBus",
                Member = "NameOwnerChanged", Arg0 = Watcher
            }, static (message, _) => message.GetBodyReader().ReadString(), (error, name, _, _) => Dispatcher.UIThread.Post(() =>
            {
                if (connection != bus || error != null || name != Watcher) return;
                Reset();
                Restarted?.Invoke();
            }), ObserverFlags.None, emitOnCapturedContext: false);
            if (connection != bus) { match.Dispose(); return; }
            subscription = match;
            await bus.CallMethodAsync(Registration(bus)).WaitAsync(TimeSpan.FromSeconds(5));
            if (connection != bus) return;
            registered = true;
            Restarted?.Invoke();
        }
        catch (Exception) { Reset(); } // Missing or restarting watcher. TrayRegistration retries.
        finally { pending = false; }
    }

    static MessageBuffer Registration(Connection bus)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(Watcher, "/StatusNotifierWatcher", Watcher, "RegisterStatusNotifierItem", "s");
        writer.WriteString(Item);
        return writer.CreateMessage();
    }

    public bool Check(string tooltip)
    {
        title = tooltip;
        if (registered && connection!.DisconnectedAsync().IsCompleted) Reset();
        return registered;
    }

    public void MenuChanged()
    {
        entries.Clear();
        revision++;
        if (!registered) return;
        try
        {
            using var writer = connection!.GetMessageWriter();
            writer.WriteSignalHeader(null, MenuPath, MenuInterface, "LayoutUpdated", "ui");
            writer.WriteUInt32(revision);
            writer.WriteInt32(0);
            connection.TrySendMessage(writer.CreateMessage());
        }
        catch (DisconnectedException) { Reset(); }
    }

    void Reset()
    {
        registered = false;
        subscription?.Dispose();
        subscription = null;
        connection?.Dispose();
        connection = null;
    }

    public void Dispose()
    {
        disposed = true;
        Reset();
    }

    sealed class Endpoint(string path, Action<MethodContext> handle) : IMethodHandler
    {
        public string Path => path;
        public bool RunMethodHandlerSynchronously(Message message) => false;
        public async ValueTask HandleMethodAsync(MethodContext context) =>
            await Dispatcher.UIThread.InvokeAsync(() => handle(context));
    }

    // StatusNotifierItem pixmaps are ARGB in network byte order.
    static Pixmaps IconPixels(WindowIcon icon)
    {
        using var stream = new MemoryStream();
        icon.Save(stream);
        using var bitmap = SKBitmap.Decode(stream.ToArray());
        if (bitmap == null) return new();
        var bytes = new Tmds.DBus.Protocol.Array<byte>();
        foreach (var color in bitmap.Pixels)
        {
            bytes.Add(color.Alpha);
            bytes.Add(color.Red);
            bytes.Add(color.Green);
            bytes.Add(color.Blue);
        }
        return new() { Struct.Create(bitmap.Width, bitmap.Height, bytes) };
    }

    Dictionary<string, V> Properties(bool item) => item ? new()
    {
        ["Category"] = "ApplicationStatus", ["Id"] = "BuildFinch", ["Title"] = title,
        ["Status"] = "Active", ["WindowId"] = 0u, ["IconName"] = "",
        ["IconPixmap"] = pixels ??= IconPixels(icon), ["OverlayIconName"] = "",
        ["OverlayIconPixmap"] = new Pixmaps(), ["AttentionIconName"] = "",
        ["AttentionIconPixmap"] = new Pixmaps(), ["AttentionMovieName"] = "",
        ["ToolTip"] = Struct.Create("", new Pixmaps(), title, "").AsVariantValue(),
        ["ItemIsMenu"] = false, ["Menu"] = new ObjectPath(MenuPath)
    } : new() { ["Version"] = 3u, ["TextDirection"] = "ltr", ["Status"] = "normal",
        ["IconThemePath"] = V.Array(System.Array.Empty<string>()) };

    void Handle(MethodContext context)
    {
        if (disposed) return;
        var request = context.Request;
        var reader = request.GetBodyReader();
        bool item = request.PathAsString == Item;
        switch (request.InterfaceAsString, request.MemberAsString, request.SignatureAsString)
        {
            case ("org.freedesktop.DBus.Properties", "GetAll", "s"):
                var all = context.CreateReplyWriter("a{sv}");
                all.WriteDictionary(Properties(item));
                context.Reply(all.CreateMessage());
                return;
            case ("org.freedesktop.DBus.Properties", "Get", "ss"):
                reader.ReadString();
                if (!Properties(item).TryGetValue(reader.ReadString(), out var value)) break;
                var property = context.CreateReplyWriter("v");
                property.WriteVariant(value);
                context.Reply(property.CreateMessage());
                return;
            case ("org.kde.StatusNotifierItem", "Activate" or "SecondaryActivate", "ii") when item:
                context.Reply(context.CreateReplyWriter(null).CreateMessage());
                activate?.Invoke();
                return;
            case (MenuInterface, "GetLayout", "iias") when !item:
                int parent = reader.ReadInt32(), depth = reader.ReadInt32();
                if (parent != 0 && !entries.ContainsKey(parent)) break;
                var layout = context.CreateReplyWriter("u(ia{sv}av)");
                layout.WriteUInt32(revision);
                Layout(ref layout, parent, depth);
                context.Reply(layout.CreateMessage());
                return;
            case (MenuInterface, "AboutToShow", "i") when !item:
                var show = context.CreateReplyWriter("b");
                show.WriteBool(false);
                context.Reply(show.CreateMessage());
                return;
            case (MenuInterface, "AboutToShowGroup", "ai") when !item:
                var about = context.CreateReplyWriter("aiai");
                about.WriteArray(System.Array.Empty<int>());
                about.WriteArray(System.Array.Empty<int>());
                context.Reply(about.CreateMessage());
                return;
            case (MenuInterface, "GetGroupProperties", "aias") when !item:
                var ids = reader.ReadArrayOfInt32();
                var group = context.CreateReplyWriter("a(ia{sv})");
                var rows = group.WriteArrayStart(DBusType.Struct);
                foreach (var key in ids.Length == 0 ? entries.Keys.ToArray() : ids)
                {
                    if (key != 0 && !entries.ContainsKey(key)) continue;
                    group.WriteStructureStart();
                    group.WriteInt32(key);
                    group.WriteDictionary(MenuProperties(key));
                }
                group.WriteArrayEnd(rows);
                context.Reply(group.CreateMessage());
                return;
            case (MenuInterface, "Event", "isvu") when !item:
                int id = reader.ReadInt32();
                var action = reader.ReadString();
                context.Reply(context.CreateReplyWriter(null).CreateMessage());
                if (action == "clicked") Click(id);
                return;
            case (MenuInterface, "EventGroup", "a(isvu)") when !item:
                var events = reader.ReadArrayStart(DBusType.Struct);
                var clicks = new List<int>();
                while (reader.HasNext(events))
                {
                    reader.AlignStruct();
                    int keyId = reader.ReadInt32();
                    if (reader.ReadString() == "clicked") clicks.Add(keyId);
                    reader.ReadVariantValue();
                    reader.ReadUInt32();
                }
                var ack = context.CreateReplyWriter("ai");
                ack.WriteArray(System.Array.Empty<int>());
                context.Reply(ack.CreateMessage());
                foreach (var click in clicks) Click(click);
                return;
        }
        context.ReplyError("org.freedesktop.DBus.Error.UnknownMethod", "Unsupported tray request");
    }

    void Click(int id)
    {
        if (!disposed && entries.GetValueOrDefault(id) is NativeMenuItem { IsEnabled: true } entry)
            ((INativeMenuItemExporterEventsImplBridge)entry).RaiseClicked();
    }

    NativeMenu? Children(int id) => id == 0 ? menu : (entries.GetValueOrDefault(id) as NativeMenuItem)?.Menu;

    Dictionary<string, V> MenuProperties(int id)
    {
        var node = entries.GetValueOrDefault(id);
        var entry = node as NativeMenuItem;
        var properties = new Dictionary<string, V>();
        if (node is NativeMenuItemSeparator) properties["type"] = "separator";
        if (entry != null)
        {
            properties["label"] = entry.Header ?? "";
            properties["enabled"] = entry.IsEnabled;
        }
        if (Children(id) != null) properties["children-display"] = "submenu";
        return properties;
    }

    void Layout(ref MessageWriter writer, int id, int depth)
    {
        writer.WriteStructureStart();
        writer.WriteInt32(id);
        writer.WriteDictionary(MenuProperties(id));
        var array = writer.WriteArrayStart(DBusType.Variant);
        if (depth != 0 && Children(id) is { } children)
            foreach (var child in children.Items)
            {
                int childId = entries.FirstOrDefault(e => e.Value == child).Key;
                if (childId == 0) entries.Add(childId = ++nextId, child);
                writer.WriteSignature("(ia{sv}av)");
                Layout(ref writer, childId, depth - 1);
            }
        writer.WriteArrayEnd(array);
    }
}
