using System.Reflection;
using System.Text.RegularExpressions;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Common;
using ScooterRental.Infrastructure.Security;
using Xunit;

namespace ScooterRental.Tests;

public class PasswordHasherTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new(iterations: 1_000);

    [Fact]
    public void Same_Password_Gives_Different_Hashes_Because_Of_Salt()
        => Assert.NotEqual(_hasher.Hash("correct-horse-battery"), _hasher.Hash("correct-horse-battery"));

    [Fact]
    public void Verify_Accepts_Right_And_Rejects_Wrong()
    {
        var hash = _hasher.Hash("correct-horse-battery");
        Assert.True(_hasher.Verify("correct-horse-battery", hash));
        Assert.False(_hasher.Verify("correct-horse-batterY", hash));
        Assert.False(_hasher.Verify("", hash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain-text-password")]
    [InlineData("pbkdf2-sha256$abc$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1000$!!!$!!!")]
    [InlineData("pbkdf2-sha256$99999999999$AAAA$AAAA")]
    [InlineData("md5$1$2$3")]
    public void Malformed_Stored_Hash_Never_Verifies_And_Never_Throws(string stored)
        => Assert.False(_hasher.Verify("whatever-password", stored));

    [Fact]
    public void Hash_Contains_Parameters_And_Never_The_Password()
    {
        var hash = _hasher.Hash("correct-horse-battery");
        Assert.StartsWith("pbkdf2-sha256$1000$", hash);
        Assert.DoesNotContain("correct-horse-battery", hash);
    }

    [Fact]
    public void Production_Default_Meets_Owasp_Minimum()
    {
        var hash = new Pbkdf2PasswordHasher().Hash("correct-horse-battery");
        Assert.StartsWith("pbkdf2-sha256$600000$", hash);
    }
}

public class RateLimiterTests
{
    private readonly ManualTimeProvider _clock = new();

    [Fact]
    public void Allows_Up_To_Max_Then_Blocks_Then_Recovers()
    {
        var limiter = new SlidingWindowRateLimiter(_clock);
        for (var i = 0; i < 3; i++) Assert.True(limiter.TryAcquire("k", 3, TimeSpan.FromMinutes(1)));
        Assert.False(limiter.TryAcquire("k", 3, TimeSpan.FromMinutes(1)));

        _clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(limiter.TryAcquire("k", 3, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Keys_Are_Independent()
    {
        var limiter = new SlidingWindowRateLimiter(_clock);
        Assert.True(limiter.TryAcquire("a", 1, TimeSpan.FromMinutes(1)));
        Assert.False(limiter.TryAcquire("a", 1, TimeSpan.FromMinutes(1)));
        Assert.True(limiter.TryAcquire("b", 1, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Window_Slides_Instead_Of_Resetting_At_Once()
    {
        var limiter = new SlidingWindowRateLimiter(_clock);
        Assert.True(limiter.TryAcquire("k", 2, TimeSpan.FromMinutes(1)));     // t = 0
        _clock.Advance(TimeSpan.FromSeconds(40));
        Assert.True(limiter.TryAcquire("k", 2, TimeSpan.FromMinutes(1)));     // t = 40
        _clock.Advance(TimeSpan.FromSeconds(30));                             // t = 70: первое событие устарело
        Assert.True(limiter.TryAcquire("k", 2, TimeSpan.FromMinutes(1)));
        Assert.False(limiter.TryAcquire("k", 2, TimeSpan.FromMinutes(1)));    // осталось 40 и 70
    }
}

public class CaptchaTests
{
    private readonly ManualTimeProvider _clock = new();

    [Fact]
    public void Image_Is_A_Raster_Png_Without_Vector_Structure()
    {
        // регрессия QA-01: в SVG координаты клеток цифр читались из разметки, и капча решалась без распознавания
        var c = new ImageCaptchaService(_clock).Issue();
        Assert.StartsWith("data:image/png;base64,", c.ImageDataUri);
        var png = Convert.FromBase64String(c.ImageDataUri["data:image/png;base64,".Length..]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        Assert.True(width >= 200, "картинка достаточно крупная, чтобы её прочитал человек");
    }

    [Fact]
    public void Two_Images_Of_The_Same_Code_Differ()
    {
        // искажения случайны: одинаковый ответ не даёт одинаковую картинку, сравнение с эталоном бесполезно
        Assert.NotEqual(Convert.ToBase64String(ImageCaptchaService.Render("12345")),
            Convert.ToBase64String(ImageCaptchaService.Render("12345")));
    }

    [Fact]
    public void Wrong_And_Empty_Answers_Fail_And_Burn_The_Challenge()
    {
        var captcha = new ImageCaptchaService(_clock);
        var c = captcha.Issue();
        Assert.False(captcha.Verify(c.Id, "00000x"));
        Assert.False(captcha.Verify(c.Id, null));
        Assert.False(captcha.Verify(Guid.NewGuid(), "12345"));
    }

    [Fact]
    public void Right_Answer_Is_Accepted_Once()
    {
        var captcha = new ImageCaptchaService(_clock);
        var c = captcha.Issue();
        var answer = captcha.AnswerOf(c.Id)!;
        Assert.True(captcha.Verify(c.Id, " " + answer + " "));               // пробелы по краям прощаются
        Assert.False(captcha.Verify(c.Id, answer));                           // повторно — нет
    }

    [Fact]
    public void Challenge_Survives_Slow_Form_Filling_But_Expires_After_Ten_Minutes()
    {
        var captcha = new ImageCaptchaService(_clock);
        var slow = captcha.Issue();
        var late = captcha.Issue();
        _clock.Advance(TimeSpan.FromMinutes(9));                              // человек долго заполнял форму
        Assert.True(captcha.Verify(slow.Id, captcha.AnswerOf(slow.Id)));

        _clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Assert.False(captcha.Verify(late.Id, captcha.AnswerOf(late.Id)));    // правильный, но просроченный
    }

    [Fact]
    public void Store_Is_Capped_Against_Memory_Exhaustion()
    {
        var captcha = new ImageCaptchaService(_clock, maxStored: 50);
        for (var i = 0; i < 50; i++) captcha.Issue();
        Assert.Throws<TooManyRequestsException>(() => captcha.Issue());
    }

    [Fact]
    public void Expired_Challenges_Free_The_Store()
    {
        var captcha = new ImageCaptchaService(_clock, maxStored: 50);
        for (var i = 0; i < 50; i++) captcha.Issue();
        _clock.Advance(TimeSpan.FromMinutes(11));                  // все задачи просрочены
        captcha.Issue();                                           // место освобождается, отказа нет
    }

    [Fact]
    public void Default_Capacity_Withstands_A_Distributed_Flood()
    {
        // 100 адресов × 60 запросов в минуту × 10 минут жизни = 60 000 задач: потолок по умолчанию выше
        var captcha = new ImageCaptchaService(_clock);
        var field = typeof(ImageCaptchaService).GetField("_maxStored",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.True((int)field.GetValue(captcha)! >= 60_000);
    }
}

public class DependencyRuleTests
{
    private static readonly string[] DomainOnly = { "ScooterRental.Domain" };

    private static IEnumerable<string> References(Assembly a)
        => a.GetReferencedAssemblies().Select(n => n.Name!).Where(n => n.StartsWith("ScooterRental", StringComparison.Ordinal) || n.Contains("EntityFramework", StringComparison.Ordinal)
                                                                         || n.Contains("Npgsql", StringComparison.Ordinal) || n.Contains("AspNetCore", StringComparison.Ordinal));

    [Fact]
    public void Domain_Depends_On_Nothing_Of_Ours()
        => Assert.Empty(References(typeof(Money).Assembly));

    [Fact]
    public void Application_Depends_Only_On_Domain()
        => Assert.Equal(DomainOnly, References(typeof(IRepository<>).Assembly).OrderBy(x => x));

    [Fact]
    public void Infrastructure_Does_Not_Reference_The_Web_Layer()
        => Assert.DoesNotContain(References(typeof(Pbkdf2PasswordHasher).Assembly), n => n.Contains("AspNetCore") || n == "ScooterRental.Api");
}

public class MigrationTests
{
    [Fact]
    public void Migrations_Match_The_Current_Model()
    {
        // если поменяли модель и забыли «dotnet ef migrations add», тест упадёт раньше, чем база
        using var db = new ScooterRental.Infrastructure.Persistence.DesignTimeDbContextFactory().CreateDbContext([]);
        Assert.False(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.HasPendingModelChanges(db.Database));
    }
}
