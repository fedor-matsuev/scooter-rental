using ScooterRental.Api.Health;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>QA-08: проверка готовности отвечает в срок, даже если база «зависла» и не реагирует на отмену.</summary>
public class ReadinessProbeTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromMilliseconds(200);

    [Fact]
    public async Task Hung_Check_That_Ignores_Cancellation_Still_Answers_Not_Ready_In_Time()
    {
        var never = new TaskCompletionSource<bool>();                  // как замороженный сервер: отмена не помогает
        var probe = new ReadinessProbe(_ => never.Task, Deadline, TimeProvider.System);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(await probe.IsReadyAsync(CancellationToken.None));
        Assert.InRange(sw.ElapsedMilliseconds, 150, 2000);
    }

    [Fact]
    public async Task Repeated_Probes_Do_Not_Pile_Up_Hung_Checks()
    {
        var calls = 0;
        var gate = new TaskCompletionSource<bool>();
        var probe = new ReadinessProbe(_ => { Interlocked.Increment(ref calls); return gate.Task; }, Deadline, TimeProvider.System);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => probe.IsReadyAsync(CancellationToken.None)));
        Assert.False(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(1, calls);                                        // шесть опросов — одна зависшая проверка

        gate.SetResult(true);                                          // база ожила
        await Task.Delay(50);
        Assert.True(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Failing_Check_Means_Not_Ready()
    {
        var probe = new ReadinessProbe(_ => throw new InvalidOperationException("нет связи"), Deadline, TimeProvider.System);
        Assert.False(await probe.IsReadyAsync(CancellationToken.None));
    }
}
