using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using Xunit;

namespace ScooterRental.Tests;

public class PasswordResetTests
{
    private readonly Env _env = new();
    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");

    private async Task<string> FullResetAsync(string identifier, string newPassword)
    {
        var challenge = await _env.Accounts.RequestPasswordResetAsync(identifier, Cap(), TestClients.Default);
        var token = _env.Accounts.ConfirmPasswordReset(challenge, _env.Sms.LastCode());
        await _env.Accounts.ResetPasswordAsync(token, newPassword);
        return token;
    }

    [Fact]
    public async Task Reset_By_Login_Works_And_Old_Password_Dies()
    {
        await _env.RegisterCustomerAsync();
        await FullResetAsync("ivan_petrov", "brand-new-passphrase-1");

        var ok = await _env.Accounts.LoginAsync("ivan_petrov", "brand-new-passphrase-1", TestClients.C1);
        Assert.Equal(LoginStatus.Success, ok.Status);
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));
    }

    [Fact]
    public async Task Reset_By_Phone_In_Any_Notation_Works()
    {
        await _env.RegisterCustomerAsync();
        await FullResetAsync("8 (916) 123-45-67", "brand-new-passphrase-1");
        Assert.Equal(LoginStatus.Success,
            (await _env.Accounts.LoginAsync("ivan_petrov", "brand-new-passphrase-1", TestClients.C1)).Status);
    }

    [Fact]
    public async Task Reset_Kills_All_Existing_Sessions()
    {
        await _env.RegisterCustomerAsync();
        var session = (await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1)).Session!;
        _env.Clock.Advance(TimeSpan.FromSeconds(61));

        await FullResetAsync("ivan_petrov", "brand-new-passphrase-1");

        Assert.Null(await _env.Get<SessionService>().ValidateAsync(session.Token));
    }

    [Fact]
    public async Task Reset_Token_Is_Single_Use()
    {
        await _env.RegisterCustomerAsync();
        var token = await FullResetAsync("ivan_petrov", "brand-new-passphrase-1");
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.ResetPasswordAsync(token, "another-new-passphrase-2"));
    }

    [Fact]
    public async Task Reset_Token_Expires_After_Fifteen_Minutes()
    {
        await _env.RegisterCustomerAsync();
        var challenge = await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", Cap(), TestClients.Default);
        var token = _env.Accounts.ConfirmPasswordReset(challenge, _env.Sms.LastCode());
        _env.Clock.Advance(TimeSpan.FromMinutes(16));
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.ResetPasswordAsync(token, "brand-new-passphrase-1"));
    }

    [Fact]
    public async Task Weak_New_Password_Is_Rejected_But_Token_Survives_For_A_Retry()
    {
        await _env.RegisterCustomerAsync();
        var challenge = await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", Cap(), TestClients.Default);
        var token = _env.Accounts.ConfirmPasswordReset(challenge, _env.Sms.LastCode());

        await Assert.ThrowsAsync<ValidationException>(() => _env.Accounts.ResetPasswordAsync(token, "short"));
        await _env.Accounts.ResetPasswordAsync(token, "brand-new-passphrase-1");      // повторная попытка проходит
    }

    [Fact]
    public async Task Request_For_Unknown_Account_Looks_The_Same_But_Sends_Nothing()
    {
        await _env.RegisterCustomerAsync();
        var smsBefore = _env.Sms.Sent.Count;

        var challenge = await _env.Accounts.RequestPasswordResetAsync("no_such_user", Cap(), TestClients.Default);

        Assert.NotEqual(Guid.Empty, challenge);                                       // тот же тип ответа
        Assert.Equal(smsBefore, _env.Sms.Sent.Count);                                 // но SMS не ушла
        Assert.Throws<AuthenticationFailedException>(                                 // и код подобрать нельзя
            () => _env.Accounts.ConfirmPasswordReset(challenge, "123456"));
    }

    [Fact]
    public async Task Limits_Cannot_Be_Bypassed_By_Changing_Phone_Notation()
    {
        await _env.RegisterCustomerAsync();
        await _env.Accounts.RequestPasswordResetAsync("+7 916 123-45-67", Cap(), TestClients.Default);
        await Assert.ThrowsAsync<TooManyRequestsException>(
            () => _env.Accounts.RequestPasswordResetAsync("89161234567", Cap(), TestClients.Default));
        await Assert.ThrowsAsync<TooManyRequestsException>(
            () => _env.Accounts.RequestPasswordResetAsync("9161234567", Cap(), TestClients.Default));
    }

    [Fact]
    public async Task Reset_Requires_Captcha()
    {
        await _env.RegisterCustomerAsync();
        await Assert.ThrowsAsync<CaptchaRequiredException>(
            () => _env.Accounts.RequestPasswordResetAsync("ivan_petrov", null, TestClients.Default));
    }

    [Fact]
    public async Task Garbage_Reset_Token_Is_Rejected()
    {
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ResetPasswordAsync(null, "brand-new-passphrase-1"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ResetPasswordAsync("abc", "brand-new-passphrase-1"));
    }

    [Fact]
    public async Task User_Gets_An_Sms_Notification_About_Password_Change()
    {
        await _env.RegisterCustomerAsync();
        await FullResetAsync("ivan_petrov", "brand-new-passphrase-1");
        Assert.Contains("изменён", _env.Sms.Sent.Last().Text);
    }
}

public class LoginReminderAndSettingsTests
{
    private readonly Env _env = new();
    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");

    [Fact]
    public async Task Login_Reminder_Is_Sent_Only_To_The_Real_Owner_Number()
    {
        await _env.RegisterCustomerAsync();
        var before = _env.Sms.Sent.Count;

        await _env.Accounts.RemindLoginAsync("+7 925 999-88-77", Cap(), TestClients.Default);              // чужой номер
        Assert.Equal(before, _env.Sms.Sent.Count);

        await _env.Accounts.RemindLoginAsync("8 916 123 45 67", Cap(), TestClients.Default);               // номер владельца
        Assert.Equal(before + 1, _env.Sms.Sent.Count);
        Assert.Contains("ivan_petrov", _env.Sms.Sent.Last().Text);
    }

    [Fact]
    public async Task Change_Login_Needs_The_Current_Password()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");

        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.ChangeLoginAsync(user, "new_login", "wrong-password-123"));

        await _env.Accounts.ChangeLoginAsync(user, "New_Login", "correct-horse-battery");
        Assert.Equal(LoginStatus.Success,
            (await _env.Accounts.LoginAsync("new_login", "correct-horse-battery", TestClients.C1)).Status);
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));
    }

    [Fact]
    public async Task Change_Login_To_Taken_One_Is_Rejected()
    {
        await _env.RegisterCustomerAsync();
        await _env.RegisterCustomerAsync("anna_k", "+7 925 000-11-22", "another-long-password");
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await Assert.ThrowsAsync<ConflictException>(
            () => _env.Accounts.ChangeLoginAsync(user, "anna_k", "correct-horse-battery"));
    }

    [Fact]
    public async Task Change_Password_Logs_Out_Other_Devices_But_Not_This_One()
    {
        await _env.RegisterCustomerAsync();
        var phone = (await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1)).Session!;
        var laptop = (await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1)).Session!;
        var ctx = new UserContext(laptop.AccountId, laptop.Role, laptop.CustomerId, laptop.SessionId);

        await _env.Accounts.ChangePasswordAsync(ctx, "correct-horse-battery", "brand-new-passphrase-1");

        var sessions = _env.Get<SessionService>();
        Assert.Null(await sessions.ValidateAsync(phone.Token));
        Assert.NotNull(await sessions.ValidateAsync(laptop.Token));
    }

    [Fact]
    public async Task Reauthentication_Attempts_Are_Rate_Limited()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.ChangePasswordAsync(user, "wrong-password-123", "brand-new-passphrase-1"));
        await Assert.ThrowsAsync<TooManyRequestsException>(
            () => _env.Accounts.ChangePasswordAsync(user, "correct-horse-battery", "brand-new-passphrase-1"));
    }

    [Fact]
    public async Task Two_Factor_Login_Requires_Sms_Code()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await _env.Accounts.SetTwoFactorAsync(user, true, "correct-horse-battery");

        var first = await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1);
        Assert.Equal(LoginStatus.NeedSecondFactor, first.Status);
        Assert.Null(first.Session);                                                   // сессии ещё нет

        var session = await _env.Accounts.CompleteSecondFactorAsync(first.ChallengeId!.Value, _env.Sms.LastCode());
        Assert.NotNull(await _env.Get<SessionService>().ValidateAsync(session.Token));
    }

    [Fact]
    public async Task Two_Factor_With_Wrong_Code_Gives_No_Session()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await _env.Accounts.SetTwoFactorAsync(user, true, "correct-horse-battery");
        var first = await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1);

        var right = _env.Sms.LastCode();
        var wrong = right == "000000" ? "111111" : "000000";
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.CompleteSecondFactorAsync(first.ChallengeId!.Value, wrong));
    }

    [Fact]
    public async Task Audit_Log_Never_Contains_Secrets()
    {
        await _env.RegisterCustomerAsync();
        await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1);
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.C1));

        var admin = await _env.CreateAdminAsync();
        var log = await _env.Get<ScooterRental.Application.Admin.AdminService>().AuditAsync(admin, 100);
        var text = string.Join("\n", log.Select(e => $"{e.Action} {e.Details}"));

        Assert.Contains("login-failed", text);
        Assert.DoesNotContain("correct-horse-battery", text);
        Assert.DoesNotContain("wrong-password-123", text);
        Assert.DoesNotContain(_env.Sms.Sent.First().Text, text);
    }
}
