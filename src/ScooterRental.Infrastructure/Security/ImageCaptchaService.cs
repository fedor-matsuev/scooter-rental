using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;

namespace ScooterRental.Infrastructure.Security;

/// <summary>
/// Капча-картинка: 5 цифр, растеризованных в PNG с поворотом, наклоном, волновым искажением,
/// касанием соседних цифр и шумом. Задача одноразовая и живёт 10 минут.
/// <para>
/// Почему растр, а не SVG: в векторной картинке каждая «клетка» цифры — отдельный элемент с координатами,
/// и ответ восстанавливается разбором разметки без всякого распознавания (дефект QA-01, найден при испытаниях).
/// </para>
/// Самодельная капча не заменяет специализированные сервисы (Yandex SmartCaptcha, Cloudflare Turnstile):
/// она поднимает стоимость автоматизации, а основную защиту дают лимиты и блокировки. Замена сервиса —
/// одна новая реализация <see cref="ICaptchaService"/>.
/// </summary>
public sealed class ImageCaptchaService : ICaptchaService
{
    private static readonly string[][] Font =
    {
        new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },  // 0
        new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },  // 1
        new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },  // 2
        new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },  // 3
        new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },  // 4
        new[] { "11111", "10000", "11110", "00001", "00001", "10001", "01110" },  // 5
        new[] { "00110", "01000", "10000", "11110", "10001", "10001", "01110" },  // 6
        new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },  // 7
        new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },  // 8
        new[] { "01110", "10001", "10001", "01111", "00001", "00010", "01100" },  // 9
    };

    private static readonly (byte R, byte G, byte B)[] Ink =
        { (31, 58, 95), (122, 31, 43), (29, 92, 63), (74, 52, 112), (138, 90, 0) };

    private const int Digits = 5;
    private const int Width = 260, Height = 80;
    // 10 минут: картинку выдают при открытии формы, а заполнение регистрации может занять несколько минут.
    // Риск не растёт: капча одноразовая, хранилище ограничено, а перебор режут лимиты.
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, (string Code, DateTimeOffset Expires)> _store = new();
    private readonly object _lock = new();
    private readonly TimeProvider _clock;
    private readonly int _maxStored;
    private DateTimeOffset _lastCleanup;

    /// <param name="maxStored">
    /// Потолок одновременно действующих задач. 100 000 записей — около 10 МБ памяти; при меньшем потолке
    /// злоумышленник с сотней адресов «выбрал» бы капчу за минуту, и она перестала бы выдаваться всем (QA-11).
    /// </param>
    public ImageCaptchaService(TimeProvider clock, int maxStored = 100_000)
    {
        _clock = clock;
        _maxStored = maxStored;
        _lastCleanup = clock.GetUtcNow();
    }

    public CaptchaChallenge Issue()
    {
        var code = new StringBuilder();
        for (var i = 0; i < Digits; i++) code.Append((char)('0' + RandomNumberGenerator.GetInt32(10)));

        var id = Guid.NewGuid();
        var now = _clock.GetUtcNow();
        lock (_lock)
        {
            // просроченные задачи вычищаются не чаще раза в минуту или при заполнении: полный просмотр
            // словаря на каждой выдаче давал квадратичную сложность (QA-11)
            if (now - _lastCleanup > TimeSpan.FromMinutes(1) || _store.Count >= _maxStored)
            {
                foreach (var k in _store.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToList()) _store.Remove(k);
                _lastCleanup = now;
            }
            if (_store.Count >= _maxStored) throw new TooManyRequestsException("Слишком много запросов капчи");
            _store[id] = (code.ToString(), now + Ttl);
        }
        return new CaptchaChallenge(id, "data:image/png;base64," + Convert.ToBase64String(Render(code.ToString())));
    }

    public bool Verify(Guid id, string? answer)
    {
        (string Code, DateTimeOffset Expires) entry;
        lock (_lock)
        {
            if (!_store.Remove(id, out entry)) return false;       // одноразовая: сгорает после первой попытки
        }
        if (entry.Expires <= _clock.GetUtcNow() || answer is null) return false;
        var given = answer.Trim();
        return given.Length == entry.Code.Length
               && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(entry.Code));
    }

    /// <summary>Только для тестов: правильный ответ, не расходуя задачу.</summary>
    internal string? AnswerOf(Guid id)
    {
        lock (_lock) return _store.TryGetValue(id, out var e) ? e.Code : null;
    }

    // ───────── рисование ─────────

    internal static byte[] Render(string code)
    {
        var rnd = Random.Shared;                       // внешний вид не секретен, секрет — сам код
        var px = new byte[Width * Height * 3];
        for (var i = 0; i < Width * Height; i++)       // фон с лёгким зерном
        {
            var v = (byte)(236 + rnd.Next(-10, 11));
            px[i * 3] = v; px[i * 3 + 1] = (byte)(v - 2); px[i * 3 + 2] = (byte)(v - 6);
        }

        // общее волновое искажение картинки
        double ax = 2.5 + rnd.NextDouble() * 2, ay = 2 + rnd.NextDouble() * 2;
        double lx = 14 + rnd.NextDouble() * 10, ly = 18 + rnd.NextDouble() * 12;
        double px0 = rnd.NextDouble() * 6.28, py0 = rnd.NextDouble() * 6.28;

        var digits = code.Select((c, i) => new
        {
            Glyph = Font[c - '0'],
            Cx = 32 + i * 49 + rnd.Next(-3, 4),
            Cy = Height / 2 + rnd.Next(-6, 7),
            Cell = 5.6 + rnd.NextDouble() * 1.2,
            Angle = (rnd.NextDouble() - 0.5) * 0.52,    // ±15°
            Shear = (rnd.NextDouble() - 0.5) * 0.4,
            Color = Ink[rnd.Next(Ink.Length)],
        }).ToArray();

        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var sx = x + ax * Math.Sin(y / lx + px0);    // обратное отображение с искажением
            var sy = y + ay * Math.Sin(x / ly + py0);
            foreach (var d in digits)
            {
                double dx = sx - d.Cx, dy = sy - d.Cy;
                if (Math.Abs(dx) > 34 || Math.Abs(dy) > 34) continue;
                double cos = Math.Cos(-d.Angle), sin = Math.Sin(-d.Angle);
                var u = (dx * cos - dy * sin) / d.Cell;
                var v = (dx * sin + dy * cos) / d.Cell;
                u -= d.Shear * v;
                u += 2.5; v += 3.5;
                if (u < 0 || v < 0 || u >= 5 || v >= 7) continue;
                if (d.Glyph[(int)v][(int)u] != '1') continue;
                var o = (y * Width + x) * 3;
                px[o] = d.Color.R; px[o + 1] = d.Color.G; px[o + 2] = d.Color.B;
            }
        }

        for (var i = 0; i < 6; i++)                    // шумовые линии цветом цифр
        {
            var c = Ink[rnd.Next(Ink.Length)];
            Line(px, rnd.Next(Width), rnd.Next(Height), rnd.Next(Width), rnd.Next(Height), 1 + rnd.Next(2), c);
        }
        for (var i = 0; i < 260; i++)                  // шумовые точки
        {
            var c = Ink[rnd.Next(Ink.Length)];
            var o = (rnd.Next(Height) * Width + rnd.Next(Width)) * 3;
            px[o] = c.R; px[o + 1] = c.G; px[o + 2] = c.B;
        }
        return Png(px);
    }

    private static void Line(byte[] px, int x0, int y0, int x1, int y1, int t, (byte R, byte G, byte B) c)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
        for (var s = 0; s <= steps; s++)
        {
            var x = x0 + (x1 - x0) * s / steps; var y = y0 + (y1 - y0) * s / steps;
            for (var k = 0; k < t; k++)
            {
                if (x < 0 || x >= Width || y + k < 0 || y + k >= Height) continue;
                var o = ((y + k) * Width + x) * 3;
                px[o] = c.R; px[o + 1] = c.G; px[o + 2] = c.B;
            }
        }
    }

    // ───────── минимальный кодировщик PNG (RGB, 8 бит) ─────────

    private static byte[] Png(byte[] rgb)
    {
        using var raw = new MemoryStream();
        for (var y = 0; y < Height; y++)
        {
            raw.WriteByte(0);                          // фильтр «нет»
            raw.Write(rgb, y * Width * 3, Width * 3);
        }
        using var z = new MemoryStream();
        using (var zl = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zl);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        WriteBe(ihdr, 0, Width); WriteBe(ihdr, 4, Height);
        ihdr[8] = 8; ihdr[9] = 2;                       // 8 бит, RGB
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; WriteBe(len, 0, data.Length); s.Write(len);
        var body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type).CopyTo(body, 0); data.CopyTo(body, 4);
        s.Write(body);
        var crc = new byte[4]; WriteBe(crc, 0, (int)Crc32(body)); s.Write(crc);
    }

    private static void WriteBe(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
