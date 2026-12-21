namespace ScooterRental.Application.Security;

/// <summary>
/// Счётчик неудачных входов по ЛОГИНУ (то, что ввёл пользователь), а не по аккаунту:
/// для несуществующих логинов всё работает так же, поэтому по поведению нельзя узнать, есть ли такой логин.
/// Каждая N-я неудача блокирует вход на заданное время; счётчик забывается через resetAfter без неудач.
/// </summary>
public sealed class LoginThrottle
{
    private readonly Dictionary<string, (int Fails, DateTimeOffset LastFail, DateTimeOffset? LockedUntil)> _state = new();
    private readonly object _lock = new();
    private readonly TimeProvider _clock;
    private readonly int _lockAfter;
    private readonly TimeSpan _lockFor;
    private readonly TimeSpan _resetAfter;

    public LoginThrottle(TimeProvider clock, int lockAfter, TimeSpan lockFor, TimeSpan? resetAfter = null)
    {
        _clock = clock;
        _lockAfter = lockAfter;
        _lockFor = lockFor;
        _resetAfter = resetAfter ?? TimeSpan.FromHours(1);
    }

    public int Failures(string key)
    {
        lock (_lock)
        {
            if (!_state.TryGetValue(key, out var s)) return 0;
            return _clock.GetUtcNow() - s.LastFail > _resetAfter ? 0 : s.Fails;
        }
    }

    public bool IsLocked(string key)
    {
        lock (_lock)
            return _state.TryGetValue(key, out var s) && s.LockedUntil > _clock.GetUtcNow();
    }

    public void Fail(string key)
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            Prune(now);
            var fails = 0;
            DateTimeOffset? lockedUntil = null;
            if (_state.TryGetValue(key, out var s))
            {
                fails = now - s.LastFail > _resetAfter ? 0 : s.Fails;
                lockedUntil = s.LockedUntil;
            }
            fails++;
            if (fails % _lockAfter == 0) lockedUntil = now + _lockFor;
            _state[key] = (fails, now, lockedUntil);
        }
    }

    // забываем логины, по которым давно не было неудач и нет активной блокировки:
    // иначе перебор случайных логинов раздувал бы словарь без предела
    private void Prune(DateTimeOffset now)
    {
        if (_state.Count < 1000) return;
        foreach (var key in _state
                     .Where(p => now - p.Value.LastFail > _resetAfter && !(p.Value.LockedUntil > now))
                     .Select(p => p.Key).ToList())
            _state.Remove(key);
    }

    public void Reset(string key)
    {
        lock (_lock) _state.Remove(key);
    }
}
