using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;

namespace BuildFinch.Tests;

static class TestProject
{
    public const string Id = "11111111-2222-4333-8444-555555555555";
    public const string Key = "projects/" + Id + "/builds";
}

public partial class WindowTests
{
    const string Secret = "test.Expo_token-456";
    const string BuildId = "12345678-1234-1234-1234-123456789abc";
    const string PrivateUrl = "https://expo.dev/artifacts/real.apk?signature=private";

    sealed class Vault : ICredentialStore
    {
        public string? Value;
        public bool FailSave, FailRead, FailDelete;
        public int Writes;
        public string? Read() => FailRead ? throw new IOException(Secret) : Value;
        public void Save(string token)
        {
            if (FailSave) throw new IOException(Secret);
            Writes++;
            Value = token;
        }
        public void Forget()
        {
            if (FailDelete) throw new IOException(Secret);
            Value = null;
        }
    }

    static HttpResponseMessage Data(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    static object ExpoRow(string url = PrivateUrl, string id = BuildId, string project = TestProject.Id) =>
        new { id, platform = "ANDROID", status = "FINISHED", createdAt = "2026-01-01T00:00:00Z",
            buildProfile = "production", appVersion = "1.2", appBuildVersion = "7",
            project = new { id = project, slug = "sample-mobile", ownerAccount = new { name = "team" } },
            artifacts = new { applicationArchiveUrl = url }, initiatingActor = new { displayName = "Dev" } };
    static HttpResponseMessage ExpoPage() => Data(new { data = new { app = new { byId = new
        { id = TestProject.Id, slug = "sample-mobile", ownerAccount = new { name = "team" }, builds = new[] { ExpoRow() } } } } });
    static ExpoClient Direct(Func<HttpRequestMessage, HttpResponseMessage>? graph = null,
        Func<HttpRequestMessage, HttpResponseMessage>? files = null) =>
        new(new Handler(graph ?? (r => r.Headers.Authorization?.Parameter == Secret ?
            (r.Content!.ReadAsStringAsync().Result.Contains("meActor") ?
                DirectoryPage(Account("team", TestProject.Id, "sample-mobile")) : ExpoPage()) :
            Data(new { errors = new[] { new { message = Secret } } }))),
            new Handler(files ?? (_ => throw new Exception("Unexpected file request"))));

    static void EnableHome(DirectoryInfo dir)
    {
        var settings = new AppPreferences(Path.Combine(dir.FullName, "settings.json"));
        settings.Save(settings.Value with { ShowHome = true });
    }

    static MainWindow Launch(Vault vault, DirectoryInfo dir, bool enableTray = false, bool openExpo = true)
    {
        if (!openExpo) EnableHome(dir);
        var w = new MainWindow(Direct(), store: new Favorites(dir.FullName),
            historyFile: Path.Combine(dir.FullName, "downloads.json"),
            settings: new AlertPreferences(Path.Combine(dir.FullName, "notifications.json")), vault: vault, enableTray: enableTray);
        w.Show();
        return w;
    }

    [AvaloniaFact]
    public async Task ForgetTokenExitsEvenWithTrayEnabled()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = Secret };
        var w = Launch(vault, dir, enableTray: true);
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        try
        {
            await Until(() => Has(w, "sample-mobile") && Has(w, "Latest available builds"));
            Click(Assert.Single(Buttons(w, "Settings")));
            Find<CheckBox>(w).Single(c => Equals(c.Content, "Keep running when I close the window")).IsChecked = true;
            Assert.True(new AppPreferences(Path.Combine(dir.FullName, "settings.json")).Value.CloseToTray);
            w.Close();
            Press(w, "Keep running");
            w.RestoreFromTray();
            Click(Assert.Single(Buttons(w, "Forget token")));
            await Until(() => closed);
            Assert.Null(vault.Value);
            Assert.False(w.RefreshTimer.IsEnabled);
        }
        finally { if (!closed) w.Quit(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ConnectOnceRestoreAndForget()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault();
        var w = Launch(vault, dir);
        try
        {
            await Until(() => Has(w, "Use a personal token"));
            var token = Assert.Single(Find<TextBox>(w));
            Assert.NotEqual('\0', token.PasswordChar);
            Assert.False(token.IsUndoEnabled);
            token.Text = "wrong-token";
            Click(Assert.Single(Buttons(w, "Connect to Expo")));
            await Until(() => Has(w, "Check your token"));
            Assert.False(Has(w, Secret));
            Assert.True(string.IsNullOrEmpty(token.Text));
            Assert.Null(vault.Value);
            token.Text = Secret;
            Click(Assert.Single(Buttons(w, "Connect to Expo")));
            await Until(() => Has(w, "Latest available builds"));
            Assert.Equal(Secret, vault.Value);
            Assert.Empty(token.Text ?? "");
            Assert.Equal(TimeSpan.FromMinutes(5), w.RefreshTimer.Interval);
            w.Close();
            w = Launch(vault, dir);
            await Until(() => Has(w, "sample-mobile") && Has(w, "Latest available builds"));
            Assert.Equal(1, vault.Writes);
            Click(Assert.Single(Buttons(w, "Settings")));
            Click(Assert.Single(Buttons(w, "Run diagnostics")));
            await Until(() => Has(w, "Expo connected"));
            Click(Assert.Single(Buttons(w, "Copy report")));
            await Until(() => Has(w, "Report copied"));
            var report = await w.Clipboard!.TryGetTextAsync();
            Assert.DoesNotContain(Secret, report);
            Assert.DoesNotContain(PrivateUrl, report);
            vault.FailDelete = true;
            Click(Assert.Single(Buttons(w, "Forget token")));
            await Until(() => Has(w, "Could not remove"));
            Assert.Equal(Secret, vault.Value);
            vault.FailDelete = false;
            Click(Assert.Single(Buttons(w, "Forget token")));
            await Until(() => !w.IsVisible);
            Assert.Null(vault.Value);
            w = Launch(vault, dir);
            await Until(() => Has(w, "Use a personal token"));
            Assert.False(w.RefreshTimer.IsEnabled);
        }
        finally { w.Close(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task NoPlaintextFallbackIfVaultIsLocked()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { FailRead = true, FailSave = true };
        var w = Launch(vault, dir);
        try
        {
            await Until(() => Has(w, "Could not open"));
            Assert.False(Has(w, Secret));
            Assert.Single(Find<TextBox>(w)).Text = Secret;
            Click(Assert.Single(Buttons(w, "Connect to Expo")));
            await Until(() => Has(w, "Session only"));
            Click(Assert.Single(Buttons(w, "Settings")));
            Assert.True(Has(w, "Unable to save"));
            Find<ComboBox>(w).Single(c => c.Items.Contains("Dark")).SelectedItem = "Dark";
            Assert.Null(vault.Value);
            Assert.All(dir.GetFiles(), f => Assert.DoesNotContain(Secret, File.ReadAllText(f.FullName)));
        }
        finally { w.Close(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task StaleCredentialCanBeRemovedBeforeOpeningDashboard()
    {
        var dir = Directory.CreateTempSubdirectory();
        var vault = new Vault { Value = "revoked" };
        var w = Launch(vault, dir);
        try
        {
            await Until(() => Has(w, "Check your token"));
            Assert.False(w.RefreshTimer.IsEnabled);
            Assert.False(Has(w, Secret));
            Click(Assert.Single(Buttons(w, "Forget token")));
            await Until(() => Has(w, "Saved token removed"));
            Assert.Null(vault.Value);
        }
        finally { w.Close(); dir.Delete(true); }
    }

    [Fact]
    public void NativeVaultRoundTripWithIsolatedDummyCredential()
    {
        if (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("BUILDFINCH_TEST_VAULT") != "1") return;
        var key = "BuildFinch.Tests." + Guid.NewGuid().ToString("N");
        var vault = new CredentialStore(key);
        try
        {
            Assert.Null(vault.Read());
            vault.Save(Secret);
            Assert.Equal(Secret, new CredentialStore(key).Read());
            vault.Save("updated");
            Assert.Equal("updated", vault.Read());
        }
        finally { vault.Forget(); }
        Assert.Null(vault.Read());
        vault.Forget();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("hello world")]
    [InlineData("abc\r\nattack")]
    public async Task RejectsBadInputBeforeSending(string value)
    {
        using var client = Direct(_ => throw new Exception());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.Connect(value, TestContext.Current.CancellationToken, TestProject.Id));
    }

    [Fact]
    public async Task CatalogFavoriteAndFileUseSeparateConnections()
    {
        var token = TestContext.Current.CancellationToken;
        var offsets = new List<int>();
        byte[] bytes = [80, 75, 3, 4, 88];
        using var client = Direct(req =>
        {
            Assert.Equal("https://api.expo.dev/graphql", req.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer " + Secret, req.Headers.Authorization!.ToString());
            using var body = JsonDocument.Parse(req.Content!.ReadAsStringAsync().Result);
            var variables = body.RootElement.GetProperty("variables");
            if (variables.TryGetProperty("offset", out var offset))
            {
                offsets.Add(offset.GetInt32());
                Assert.Equal(20, variables.GetProperty("limit").GetInt32());
                Assert.Equal(TestProject.Id, variables.GetProperty("appId").GetString());
                return ExpoPage();
            }
            Assert.Equal(BuildId, variables.GetProperty("id").GetString());
            return Data(new { data = new { builds = new { byId = ExpoRow() } } });
        }, req =>
        {
            Assert.Null(req.Headers.Authorization);
            Assert.Equal(PrivateUrl, req.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        });
        var page = await client.Connect(Secret, token, TestProject.Id);
        var row = Assert.Single(page.Builds);
        var path = await client.ProjectPath(token);
        Assert.Equal("Dev", row.InitiatedBy);
        Assert.Equal("apk", row.FileType);
        Assert.Equal($"https://expo.dev/accounts/team/projects/sample-mobile/builds/{BuildId}", row.PageUrl);
        Assert.DoesNotContain("signature", JsonSerializer.Serialize(page));
        await client.List(path, 20, token);
        Assert.Equal(new[] { 0, 20 }, offsets);
        Assert.Equal(row, await client.Favorite(path, BuildId, token));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, row.FileName);
            var result = await client.Download(path, row, file, new Progress<TransferProgress>(), token);
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), result.Sha256);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("https://other.test/build.apk")]
    [InlineData("https://foo@expo.dev/build.apk")]
    [InlineData("http://expo.dev/build.apk")]
    [InlineData("https://expo.dev/build.ipa")]
    [InlineData("project")]
    [InlineData("build")]
    public async Task RejectsUntrustedOrMismatchedFile(string scenario)
    {
        int requests = 0;
        var row = scenario switch
        {
            "project" => ExpoRow(project: BuildId),
            "build" => ExpoRow(id: TestProject.Id),
            _ => ExpoRow(scenario)
        };
        using var client = Direct(_ => ++requests == 1 ? ExpoPage() : Data(new { data = new { builds = new { byId = row } } }));
        var page = await client.Connect(Secret, TestContext.Current.CancellationToken, TestProject.Id);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.Download(TestProject.Key, page.Builds.Single(), "ignored.apk",
                new Progress<TransferProgress>(), TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Gone, ex.StatusCode);
    }
}
