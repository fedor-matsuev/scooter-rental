using ScooterRental.Application.Abstractions;

namespace ScooterRental.Infrastructure.Security;

/// <summary>Ограничитель частоты «скользящее окно»: не более max событий за window по каждому ключу.</summary>
public sealed class SlidingWindowRateLimiter : IRateLimiter
{
    private readonly Dictionary<string, Queue<DateTimeOffset>> _events = new();
    private readonly object _lock = new();
    private readonly TimeProvider _clock;
    private DateTimeOffset _lastCleanup;

    public SlidingWindowRateLimiter(TimeProvider clock)
    {
        _clock = clock;
        _lastCleanup = clock.GetUtcNow();
    }

    public bool TryAcquire(string key, int max, TimeSpan window)
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            Cleanup(now);

            if (!_events.TryGetValue(key, out var queue)) _events[key] = queue = new Queue<DateTimeOffset>();
            while (queue.Count > 0 && now - queue.Peek() >= window) queue.Dequeue();
            if (queue.Count >= max) return false;

            queue.Enqueue(now);
            return true;
        }
    }

    public bool IsExhausted(string key, int max, TimeSpan window)
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            return _events.TryGetValue(key, out var queue) && queue.Count(t => now - t < window) >= max;
        }
    }

    // раз в 10 минут выбрасываем ключи без свежих событий, чтобы словарь не рос бесконечно
    private void Cleanup(DateTimeOffset now)
    {
        if (now - _lastCleanup < TimeSpan.FromMinutes(10)) return;
        _lastCleanup = now;
        foreach (var key in _events.Where(p => p.Value.Count == 0 || now - p.Value.Peek() > TimeSpan.FromHours(2))
                     .Select(p => p.Key).ToList())
            _events.Remove(key);
    }
}
