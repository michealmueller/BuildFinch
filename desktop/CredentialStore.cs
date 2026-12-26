using System.Runtime.InteropServices;

namespace QuantumOps;

interface ICredentialStore
{
    string? Read();
    void Save(string token);
    void Forget();
}

// Call on a worker thread. Unlocking a keyring can involve a system dialog.
sealed class CredentialStore(string target = "org.quantumops.desktop.Expo") : ICredentialStore
{
    enum Action { Read, Save, Forget }
    public string? Read() => Access(Action.Read);
    public void Save(string token) => Access(Action.Save, token);
    public void Forget() => Access(Action.Forget);

    string? Access(Action operation, string? token = null)
    {
        if (OperatingSystem.IsWindows()) return Windows(operation, token);
        if (OperatingSystem.IsMacOS()) return Mac(operation, token);
        if (OperatingSystem.IsLinux()) return Linux(operation, token);
        throw new PlatformNotSupportedException();
    }

    const string Win = "advapi32.dll";
    const int Generic = 1, LocalMachine = 2, NotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public int Flags, Type;
        public string TargetName;
        public nint Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int Size;
        public nint Blob;
        public int Persist, AttributeCount;
        public nint Attributes, TargetAlias;
        public string Username;
    }

    [DllImport(Win, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredRead(string name, int type, int flags, out nint data);
    [DllImport(Win, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWrite(ref Credential data, int flags);
    [DllImport(Win, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredDelete(string name, int type, int flags);
    [DllImport(Win)] static extern void CredFree(nint data);

    string? Windows(Action action, string? token)
    {
        if (action == Action.Save)
        {
            var entry = new Credential { Type = Generic, TargetName = target, Username = "Expo",
                Persist = LocalMachine, Size = token!.Length * 2, Blob = Marshal.StringToCoTaskMemUni(token) };
            try { if (!CredWrite(ref entry, 0)) throw new IOException(); }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(entry.Blob); }
            return null;
        }
        if (action == Action.Forget)
        {
            if (!CredDelete(target, Generic, 0) && Marshal.GetLastPInvokeError() != NotFound) throw new IOException();
            return null;
        }
        if (!CredRead(target, Generic, 0, out var memory))
        {
            if (Marshal.GetLastPInvokeError() == NotFound) return null;
            throw new IOException();
        }
        try
        {
            var data = Marshal.PtrToStructure<Credential>(memory);
            return Marshal.PtrToStringUni(data.Blob, data.Size / 2);
        }
        finally { CredFree(memory); }
    }

    const string Sec = "/System/Library/Frameworks/Security.framework/Security";
    const string Core = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const int ItemNotFound = -25300;
    [DllImport(Sec)] static extern int SecItemCopyMatching(nint query, out nint result);
    [DllImport(Sec)] static extern int SecItemAdd(nint attributes, nint result);
    [DllImport(Sec)] static extern int SecItemUpdate(nint query, nint updates);
    [DllImport(Sec)] static extern int SecItemDelete(nint query);
    [DllImport(Core)] static extern nint CFDictionaryCreateMutable(nint allocator, nint capacity, nint keys, nint values);
    [DllImport(Core)] static extern void CFDictionarySetValue(nint dict, nint key, nint value);
    [DllImport(Core)] static extern nint CFStringCreateWithCString(nint allocator, string text, uint encoding);
    [DllImport(Core)] static extern nint CFDataCreate(nint allocator, byte[] bytes, nint length);
    [DllImport(Core)] static extern nint CFDataGetBytePtr(nint data);
    [DllImport(Core)] static extern nint CFDataGetLength(nint data);
    [DllImport(Core)] static extern void CFRelease(nint item);

    string? Mac(Action action, string? token)
    {
        var security = NativeLibrary.Load(Sec);
        var core = NativeLibrary.Load(Core);
        nint Key(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(security, name));
        nint StringValue(string text) => CFStringCreateWithCString(0, text, 0x08000100); // UTF-8
        var service = StringValue(target);
        var account = StringValue("Expo");
        var keys = NativeLibrary.GetExport(core, "kCFTypeDictionaryKeyCallBacks");
        var values = NativeLibrary.GetExport(core, "kCFTypeDictionaryValueCallBacks");
        var query = CFDictionaryCreateMutable(0, 0, keys, values);
        var changes = CFDictionaryCreateMutable(0, 0, keys, values);
        nint value = 0;
        try
        {
            CFDictionarySetValue(query, Key("kSecClass"), Key("kSecClassGenericPassword"));
            CFDictionarySetValue(query, Key("kSecAttrService"), service);
            CFDictionarySetValue(query, Key("kSecAttrAccount"), account);
            if (action == Action.Read)
            {
                CFDictionarySetValue(query, Key("kSecReturnData"), Marshal.ReadIntPtr(NativeLibrary.GetExport(core, "kCFBooleanTrue")));
                int result = SecItemCopyMatching(query, out value);
                if (result == ItemNotFound) return null;
                if (result != 0 || value == 0) throw new IOException();
                return Marshal.PtrToStringUTF8(CFDataGetBytePtr(value), checked((int)CFDataGetLength(value)));
            }
            if (action == Action.Forget)
            {
                if (SecItemDelete(query) is not (0 or ItemNotFound)) throw new IOException();
                return null;
            }
            var bytes = System.Text.Encoding.UTF8.GetBytes(token!);
            try { value = CFDataCreate(0, bytes, bytes.Length); }
            finally { Array.Clear(bytes); }
            CFDictionarySetValue(changes, Key("kSecValueData"), value);
            var status = SecItemUpdate(query, changes);
            if (status == ItemNotFound)
            {
                CFDictionarySetValue(query, Key("kSecValueData"), value);
                status = SecItemAdd(query, 0);
            }
            if (status != 0) throw new IOException();
            return null;
        }
        finally
        {
            CFRelease(changes);
            CFRelease(query);
            CFRelease(service);
            CFRelease(account);
            if (value != 0) CFRelease(value);
            NativeLibrary.Free(core);
            NativeLibrary.Free(security);
        }
    }

    const string KeyringLibrary = "libsecret-1.so.0", Glib = "libglib-2.0.so.0";
    [DllImport(Glib)] static extern nint g_hash_table_new(nint hash, nint equal);
    [DllImport(Glib)] static extern int g_hash_table_insert(nint table, nint key, nint value);
    [DllImport(Glib)] static extern void g_hash_table_unref(nint table);
    [DllImport(Glib)] static extern void g_error_free(nint error);
    [DllImport(KeyringLibrary)] static extern nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancel, out nint error);
    [DllImport(KeyringLibrary)] static extern int secret_password_storev_sync(nint schema, nint attributes, nint collection,
        string label, string token, nint cancel, out nint error);
    [DllImport(KeyringLibrary)] static extern int secret_password_clearv_sync(nint schema, nint attributes, nint cancel, out nint error);
    [DllImport(KeyringLibrary)] static extern void secret_password_free(nint password);

    string? Linux(Action action, string? token)
    {
        var glib = NativeLibrary.Load(Glib);
        var attributes = g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        var key = Marshal.StringToCoTaskMemUTF8("application");
        var value = Marshal.StringToCoTaskMemUTF8(target);
        nint error = 0, password = 0;
        try
        {
            g_hash_table_insert(attributes, key, value);
            if (action == Action.Save)
            {
                if (secret_password_storev_sync(0, attributes, 0, "QuantumOps Expo", token!, 0, out error) == 0 || error != 0)
                    throw new IOException();
                return null;
            }
            password = secret_password_lookupv_sync(0, attributes, 0, out error);
            if (error != 0) throw new IOException();
            if (password == 0) return null;
            if (action == Action.Read) return Marshal.PtrToStringUTF8(password);
            if (secret_password_clearv_sync(0, attributes, 0, out error) == 0 || error != 0) throw new IOException();
            return null;
        }
        finally
        {
            if (password != 0) secret_password_free(password);
            if (error != 0) g_error_free(error);
            g_hash_table_unref(attributes);
            Marshal.FreeCoTaskMem(key);
            Marshal.FreeCoTaskMem(value);
            NativeLibrary.Free(glib);
        }
    }
}
