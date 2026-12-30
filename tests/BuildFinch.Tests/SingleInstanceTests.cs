using System.IO.Pipes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static BuildFinch.Tests.DesktopTests;

namespace BuildFinch.Tests;

public partial class WindowTests
{
    static string InstanceName() => $"QTest-{Guid.NewGuid():N}"[..22];

    [AvaloniaTheory]
    [InlineData("tray")]
    [InlineData("minimized")]
    [InlineData("visible")]
    public async Task RelaunchRestoresExistingWindowAndKeepsItsState(string state)
    {
        var name = InstanceName();
        using var owner = SingleInstance.StartOrActivate(name);
        Assert.NotNull(owner);
        int loads = 0, requests = 0;
        var window = Open(_ => { loads++; return new("expo", "mobile", [Item()]); }, enableTray: true);
        try
        {
            owner.Listen(() =>
            {
                window.RequestActivation();
                Interlocked.Increment(ref requests);
            });
            await Until(() => Has(window, "1 of 1 loaded"));
            Click(Assert.Single(Buttons(window, "Settings")));
            if (state == "tray")
            {
                Find<CheckBox>(window).Single(c => Equals(c.Content, "Keep running when I close the window")).IsChecked = true;
                window.Close();
                Press(window, "Keep running");
                Assert.True(!window.IsVisible || window.WindowState == WindowState.Minimized);
            }
            if (state == "minimized") window.WindowState = WindowState.Minimized;

            using var second = await Task.Run(() => SingleInstance.StartOrActivate(name));
            Assert.Null(second);
            await Until(() => Volatile.Read(ref requests) == 1 && window.IsVisible &&
                window.WindowState == WindowState.Normal);
            Assert.True(Has(window, "Preferences"));
            Assert.True(window.RefreshTimer.IsEnabled);
            Assert.Equal(1, loads);
        }
        finally { window.Quit(); }
    }

    [Fact]
    public async Task ConcurrentLaunchesChooseOneOwnerAndForwardEveryRequest()
    {
        var name = InstanceName();
        int received = 0;
        var launches = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
        {
            var instance = SingleInstance.StartOrActivate(name);
            instance?.Listen(() => Interlocked.Increment(ref received));
            return instance;
        })));
        using var owner = Assert.Single(launches.OfType<SingleInstance>());
        await Until(() => Volatile.Read(ref received) == launches.Length - 1);
    }

    [Fact]
    public async Task LaunchBeforeWindowSetupIsDeliveredAndQuitAllowsFreshStart()
    {
        var name = InstanceName();
        using (var owner = SingleInstance.StartOrActivate(name))
        {
            Assert.NotNull(owner);
            var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var launching = Task.Run(() => SingleInstance.StartOrActivate(name));
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.False(launching.IsCompleted);
            owner.Listen(() => received.SetResult());
            using var second = await launching;
            Assert.Null(second);
            await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        using var next = SingleInstance.StartOrActivate(name);
        Assert.NotNull(next);
    }

    [Fact]
    public void UnresponsiveOwnerNeverAllowsADuplicate()
    {
        var name = InstanceName();
        using var owner = SingleInstance.StartOrActivate(name);
        Assert.NotNull(owner);
        Assert.Throws<TimeoutException>(() => SingleInstance.StartOrActivate(name, timeoutMs: 100));
    }

    [Fact]
    public async Task DisconnectedAndInvalidClientsDoNotPreventNextLaunch()
    {
        var name = InstanceName();
        using var owner = SingleInstance.StartOrActivate(name);
        Assert.NotNull(owner);
        int requests = 0;
        owner.Listen(() => Interlocked.Increment(ref requests));
        foreach (var sendInvalid in new[] { false, true })
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            Assert.Equal(1, pipe.ReadByte());
            if (sendInvalid) pipe.WriteByte(99);
        }
        using var second = SingleInstance.StartOrActivate(name);
        Assert.Null(second);
        await Until(() => Volatile.Read(ref requests) == 1);
    }
}
