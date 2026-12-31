using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static Dictionary<string, string> InspectPackage(string type, params (string Name, byte[] Data)[] entries)
    {
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            foreach (var entry in entries)
            {
                using var file = zip.CreateEntry(entry.Name).Open();
                file.Write(entry.Data);
            }
        data.Position = 0;
        return MobilePackage.Inspect(data, "sample." + type, default).Fields;
    }

    [Fact]
    public void FileToolsInspectApkAndIgnoreNestedManifests()
    {
        var xml = """
            <manifest package="org.example.mobile" xmlns:android="http://schemas.android.com/apk/res/android"
                android:versionCode="42" android:versionName="1.2.3">
              <uses-sdk android:minSdkVersion="24" android:targetSdkVersion="35" />
              <uses-permission android:name="android.permission.CAMERA" />
              <application android:label="Example" />
            </manifest>
            """u8.ToArray();
        var fields = InspectPackage("APK", ("AndroidManifest.xml", xml), ("lib/arm64-v8a/libtest.so", [0]),
            ("other/AndroidManifest.xml", [0]));
        Assert.Equal("org.example.mobile", fields["Application ID"]);
        Assert.Equal("Example", fields["Application"]);
        Assert.Equal("1.2.3", fields["Version"]);
        Assert.Equal("24", fields["Minimum SDK"]);
        Assert.Equal("35", fields["Target SDK"]);
        Assert.Equal("android.permission.CAMERA", fields["Declared permissions"]);
        Assert.Equal("arm64-v8a", fields["Architectures"]);
        Assert.Throws<InvalidDataException>(() => InspectPackage("apk", ("AndroidManifest.xml", xml), ("AndroidManifest.xml", xml)));
        Assert.Throws<InvalidDataException>(() => InspectPackage("apk", ("AndroidManifest.xml", new byte[4194305])));
    }

    [Fact]
    public void FileToolsReadCompiledApkManifest()
    {
        // ResXMLTree with a UTF-8 pool, a package string and an integer versionCode.
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        void Header(ushort type, ushort header, int size)
        {
            writer.Write(type); writer.Write(header); writer.Write(size);
        }
        Header(3, 8, 0);
        long pool = data.Position;
        Header(1, 28, 0);
        writer.Write(4); writer.Write(0); writer.Write(256); writer.Write(44); writer.Write(0);
        string[] strings = ["manifest", "package", "org.example.app", "versionCode"];
        int offset = 0;
        foreach (var s in strings) { writer.Write(offset); offset += s.Length + 3; }
        foreach (var s in strings)
        {
            writer.Write((byte)s.Length); writer.Write(s); writer.Write((byte)0);
        }
        while (data.Position % 4 != 0) writer.Write((byte)0);
        long start = data.Position;
        Header(0x102, 16, 76);
        writer.Write(1); writer.Write(-1); writer.Write(-1); writer.Write(0);
        foreach (short n in new short[] { 20, 20, 2, 0, 0, 0 }) writer.Write(n);
        foreach (int n in new[] { -1, 1, -1, 0x03000008, 2, -1, 3, -1, 0x10000008, 42 }) writer.Write(n);
        Header(0x103, 16, 24);
        writer.Write(1); writer.Write(-1); writer.Write(-1); writer.Write(0);
        data.Position = 4; writer.Write((int)data.Length);
        data.Position = pool + 4; writer.Write((int)(start - pool));
        var fields = InspectPackage("apk", ("AndroidManifest.xml", data.ToArray()));
        Assert.Equal("org.example.app", fields["Application ID"]);
        Assert.Equal("42", fields["Build number"]);
    }

    [Fact]
    public void FileToolsReadBundleProtoAndCompiledSdk()
    {
        static byte[] Field(int id, byte[] value) => [(byte)(id * 8 + 2), checked((byte)value.Length), .. value];
        static byte[] Text(int id, string value) => Field(id, Encoding.UTF8.GetBytes(value));
        var sdk = Field(1, [.. Text(3, "uses-sdk"), .. Field(4, [.. Text(2, "targetSdkVersion"), .. Field(6, Field(7, [48, 35]))])]);
        var manifest = Field(1, [.. Text(3, "manifest"), .. Field(4, [.. Text(2, "package"), .. Text(3, "org.example.bundle")]), .. Field(5, sdk)]);
        var fields = InspectPackage("aab", ("base/manifest/AndroidManifest.xml", manifest), ("feature/lib/x86/libtest.so", [1]));
        Assert.Equal("org.example.bundle", fields["Application ID"]);
        Assert.Equal("35", fields["Target SDK"]);
        Assert.Equal("x86", fields["Architectures"]);
    }

    [Fact]
    public void FileToolsReadBinaryAndXmlPlists()
    {
        const string path = "Payload/Example.app/Info.plist";
        // Fictional dictionary encoded with Python plistlib in binary format.
        var plist = Convert.FromBase64String("YnBsaXN0MDDWAQIDBAUGBwcICQoLXxATQ0ZCdW5kbGVEaXNwbGF5TmFtZV8QEkNGQnVuZGxlRXhlY3V0YWJsZV8QEkNGQnVuZGxlSWRlbnRpZmllcl8QD0NGQnVuZGxlVmVyc2lvbl8QEE1pbmltdW1PU1ZlcnNpb25fEBhOU0NhbWVyYVVzYWdlRGVzY3JpcHRpb25XRXhhbXBsZV8QD29yZy5leGFtcGxlLmlvc1IyMlQxNi4wVHRlc3QIFStAVWd6lZ2vsrcAAAAAAAABAQAAAAAAAAAMAAAAAAAAAAAAAAAAAAAAvA==");
        var fields = InspectPackage("ipa", (path, plist), ("Payload/Example.app/Example", [207, 250, 237, 254, 12, 0, 0, 1]));
        Assert.Equal("arm64", fields["Architectures"]);
        Assert.Equal("NSCameraUsageDescription", fields["Privacy usage keys"]);
        Assert.Equal("org.example.ios", fields["Application ID"]);
        Assert.Equal("22", fields["Build number"]);
        Assert.Equal("16.0", fields["Minimum iOS"]);
        var xml = "<plist><dict><key>CFBundleIdentifier</key><string>org.example.xml</string></dict></plist>"u8.ToArray();
        Assert.Equal("org.example.xml", InspectPackage("ipa", (path, xml))["Application ID"]);
    }

    [Fact]
    public void FileToolsRejectAmbiguousListsWrongKeysAndModifiedSignatures()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var hash = SHA256.HashData("test"u8);
        var file = new FileDigest("test file", 4, Convert.ToHexString(hash));
        var line = file.Sha256.ToLowerInvariant() + "  test file\n";
        var list = Encoding.UTF8.GetBytes(line);
        var sig = key.SignData(list, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        string pem = key.ExportSubjectPublicKeyInfoPem();
        Assert.True(FileVerification.Matches(file, FileVerification.Checksum(list, file.Name)));
        Assert.False(FileVerification.Matches(file, new string('0', 64)));
        Assert.Throws<InvalidDataException>(() => FileVerification.Checksum([.. list, .. list], file.Name));
        Assert.Throws<InvalidDataException>(() => FileVerification.Checksum(list, "file"));
        Assert.Throws<InvalidDataException>(() => FileVerification.Matches(file, "short"));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())),
            FileVerification.VerifySignature(file, list, sig, pem));
        Assert.Throws<CryptographicException>(() => FileVerification.VerifySignature(file, list, sig, null));
        Assert.Throws<CryptographicException>(() => FileVerification.VerifySignature(file, [.. list, 10], sig, pem));
        sig[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => FileVerification.VerifySignature(file, list, sig, pem));
        var direct = key.SignHash(hash, DSASignatureFormat.Rfc3279DerSequence);
        Assert.NotEmpty(FileVerification.VerifySignature(file, null, direct, pem));
    }

    [AvaloniaFact]
    public async Task FileToolsComparePackagesWithoutExtractingThem()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            var files = new Queue<string>();
            foreach (var version in new[] { "1", "2" })
            {
                var path = Path.Combine(dir.FullName, version + ".apk");
                files.Enqueue(path);
                using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
                using var writer = new StreamWriter(archive.CreateEntry("AndroidManifest.xml").Open());
                writer.Write($"<manifest package='org.example.sample' versionCode='{version}'/>");
            }
            w.Content = w.FileTool(() => { }, true, _ => Task.FromResult<string?>(files.Dequeue()));
            Press(w, "Choose package");
            await Until(() => Has(w, "Application ID"));
            Press(w, "Compare package");
            await Until(() => Has(w, "SHA-256 differs"));
            Assert.True(Has(w, "Package comparison"));
            Assert.Contains(Find<SelectableTextBlock>(w), t => t.Text == "2");
            Assert.Equal(2, dir.GetFiles("*.apk").Length);
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FileToolsVerifySignedListWithSelectedPublicKey()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            var path = Path.Combine(dir.FullName, "sample.bin");
            var list = Path.Combine(dir.FullName, "SHA256SUMS.txt");
            var pem = Path.Combine(dir.FullName, "public.pem");
            using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(path, "test");
            File.WriteAllText(list, Convert.ToHexString(SHA256.HashData("test"u8)) + "  sample.bin\n");
            File.WriteAllText(pem, signer.ExportSubjectPublicKeyInfoPem());
            File.WriteAllBytes(list + ".sig", signer.SignData(File.ReadAllBytes(list), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence));
            var files = new Queue<string>([path, list, list + ".sig", pem]);
            w.Content = w.FileTool(() => { }, false, _ => Task.FromResult<string?>(files.Dequeue()));
            Press(w, "Choose file");
            await Until(() => Buttons(w, "Copy SHA-256").Length == 1);
            Press(w, "Checksum list");
            Press(w, "Signature");
            Press(w, "Verify");
            await Until(() => Has(w, "Verification failed"));
            Press(w, "Public key");
            Press(w, "Verify");
            await Until(() => Has(w, "List signature verified"));
            Assert.True(Has(w, Convert.ToHexString(SHA256.HashData(signer.ExportSubjectPublicKeyInfo()))));
            Press(w, "Clear checks");
            Assert.False(Has(w, "List signature verified"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FileToolsOpenOfflineAndDetectChangesAfterSelection()
    {
        var dir = Directory.CreateTempSubdirectory();
        var w = Launch(new Vault(), dir, openExpo: false);
        try
        {
            Press(w, "Open Artifact inspector");
            Assert.Single(Buttons(w, "Choose package"));
            Press(w, "Back to Home");
            Press(w, "Open File verification");
            Assert.Single(Buttons(w, "Choose file"));
            var path = Path.Combine(dir.FullName, "local.bin");
            File.WriteAllText(path, "test");
            w.Content = w.FileTool(() => { }, false, _ => Task.FromResult<string?>(path));
            Press(w, "Choose file");
            await Until(() => Buttons(w, "Copy SHA-256").Length == 1);
            Press(w, "Copy SHA-256");
            string hash = Convert.ToHexString(SHA256.HashData("test"u8));
            Assert.Equal(hash, await w.Clipboard!.TryGetTextAsync());
            Assert.Single(Find<TextBox>(w)).Text = hash;
            Press(w, "Verify");
            await Until(() => Has(w, "Checksum matches"));
            File.WriteAllText(path, "changed");
            Press(w, "Verify");
            await Until(() => Has(w, "file changed"));
        }
        finally { w.Quit(); dir.Delete(true); }
    }
}
