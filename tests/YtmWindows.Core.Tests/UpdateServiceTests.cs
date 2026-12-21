using YtmWindows.Core.Updates;

namespace YtmWindows.Core.Tests;

public class UpdateServiceTests
{
    private sealed class FakeClient : IUpdateClient
    {
        public bool IsInstalled { get; set; } = true;
        public string? Newer { get; set; }
        public Exception? Error { get; set; }
        public int Checks { get; private set; }
        public int Restarts { get; private set; }
        public int ExitApplies { get; private set; }

        public Task<string?> DownloadNewerAsync(CancellationToken ct)
        {
            Checks++;
            return Error is null ? Task.FromResult(Newer) : Task.FromException<string?>(Error);
        }

        public void ApplyAndRestart() => Restarts++;
        public void ApplyOnExit() => ExitApplies++;
    }

    /// <summary>Records the waits and cancels the run after <paramref name="stopAfter"/> of them.</summary>
    private sealed class FakeDelay(int stopAfter)
    {
        public List<TimeSpan> Waits { get; } = [];
        public readonly CancellationTokenSource Cts = new();

        public Task Delay(TimeSpan span, CancellationToken ct)
        {
            Waits.Add(span);
            if (Waits.Count >= stopAfter) Cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Run_waits_first_then_checks_at_the_interval()
    {
        var client = new FakeClient();
        var delay = new FakeDelay(stopAfter: 3);
        var service = new UpdateService(client, () => true, delay.Delay);

        await service.RunAsync(delay.Cts.Token);

        Assert.Equal([UpdateService.FirstCheckDelay, UpdateService.CheckInterval, UpdateService.CheckInterval], delay.Waits);
        Assert.Equal(2, client.Checks);
    }

    [Fact]
    public async Task Run_skips_checks_while_turned_off()
    {
        var client = new FakeClient();
        var delay = new FakeDelay(stopAfter: 3);
        var service = new UpdateService(client, () => false, delay.Delay);

        await service.RunAsync(delay.Cts.Token);

        Assert.Equal(0, client.Checks);
    }

    [Fact]
    public async Task Nothing_runs_when_not_installed()
    {
        var client = new FakeClient { IsInstalled = false, Newer = "9.9.9" };
        var delay = new FakeDelay(stopAfter: 3);
        var service = new UpdateService(client, () => true, delay.Delay);

        await service.RunAsync(delay.Cts.Token);
        var result = await service.CheckNowAsync();

        Assert.Empty(delay.Waits);
        Assert.Equal(UpdateCheckResult.NotInstalled, result);
        Assert.Equal(0, client.Checks);
    }

    [Fact]
    public async Task Up_to_date_raises_nothing()
    {
        var service = new UpdateService(new FakeClient(), () => true);
        var raised = false;
        service.UpdateReady += (_, _) => raised = true;

        var result = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckResult.UpToDate, result);
        Assert.False(raised);
        Assert.Null(service.ReadyVersion);
    }

    [Fact]
    public async Task Downloaded_update_is_reported_once_and_not_downloaded_again()
    {
        var client = new FakeClient { Newer = "0.2.0" };
        var service = new UpdateService(client, () => true);
        var raised = new List<string>();
        service.UpdateReady += (_, v) => raised.Add(v);

        var first = await service.CheckNowAsync();
        var second = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckResult.Ready, first);
        Assert.Equal(UpdateCheckResult.Ready, second);
        Assert.Equal(["0.2.0"], raised);
        Assert.Equal("0.2.0", service.ReadyVersion);
        Assert.Equal(1, client.Checks);
    }

    [Fact]
    public async Task Errors_are_swallowed()
    {
        var client = new FakeClient { Error = new HttpRequestException("offline") };
        var service = new UpdateService(client, () => true);

        var result = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckResult.Failed, result);
        Assert.Null(service.ReadyVersion);
    }

    [Fact]
    public async Task Errors_do_not_stop_the_periodic_checks()
    {
        var client = new FakeClient { Error = new HttpRequestException("offline") };
        var delay = new FakeDelay(stopAfter: 4);
        var service = new UpdateService(client, () => true, delay.Delay);

        await service.RunAsync(delay.Cts.Token);

        Assert.Equal(3, client.Checks);
    }

    [Fact]
    public async Task Apply_does_nothing_without_a_downloaded_update()
    {
        var client = new FakeClient();
        var service = new UpdateService(client, () => true);

        service.ApplyAndRestart();
        service.ApplyOnExit();
        await service.CheckNowAsync();
        service.ApplyOnExit();

        Assert.Equal(0, client.Restarts);
        Assert.Equal(0, client.ExitApplies);
    }

    [Fact]
    public async Task Apply_uses_the_downloaded_update()
    {
        var client = new FakeClient { Newer = "0.2.0" };
        var service = new UpdateService(client, () => true);
        await service.CheckNowAsync();

        service.ApplyOnExit();
        service.ApplyAndRestart();

        Assert.Equal(1, client.ExitApplies);
        Assert.Equal(1, client.Restarts);
    }
}
