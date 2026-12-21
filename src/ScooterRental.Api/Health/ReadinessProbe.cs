namespace ScooterRental.Api.Health;

/// <summary>
/// Проверка готовности с жёстким сроком ответа (QA-08).
/// Отмену через CancellationToken драйвер PostgreSQL выполняет запросом отмены к самому серверу,
/// и «зависший» сервер на него не отвечает: замер показал 30 с вместо 3. Поэтому срок соблюдается
/// на уровне задачи (WhenAny с таймером), а проверка выполняется не чаще одной одновременно:
/// частые опросы оркестратора не накапливают зависшие соединения.
/// </summary>
public sealed class ReadinessProbe
{
    private readonly Func<CancellationToken, Task<bool>> _check;
    private readonly TimeSpan _deadline;
    private readonly TimeProvider _clock;
    private readonly object _lock = new();
    private Task<bool>? _inFlight;

    public ReadinessProbe(Func<CancellationToken, Task<bool>> check, TimeSpan deadline, TimeProvider clock)
    {
        _check = check;
        _deadline = deadline;
        _clock = clock;
    }

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        Task<bool> probe;
        lock (_lock)
        {
            if (_inFlight is null)
            {
                probe = _inFlight = RunAsync();
                _ = probe.ContinueWith(t => { lock (_lock) if (ReferenceEquals(_inFlight, t)) _inFlight = null; },
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else probe = _inFlight;                       // предыдущая проверка ещё идёт — ждём её же
        }

        var finished = await Task.WhenAny(probe, Task.Delay(_deadline, _clock, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return finished == probe && probe.Result;          // RunAsync не бросает исключений
    }

    private async Task<bool> RunAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30), _clock);
            return await _check(cts.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // любая ошибка проверки означает «не готов», подробности здесь не нужны
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
