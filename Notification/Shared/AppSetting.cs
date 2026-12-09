using Zuhid.Base;

namespace Zuhid.Notification.Shared;

public class AppSetting(IConfiguration configuration) : SettingBase(configuration)
{
    public SmtpSetting Smtp { get; init; } = default!;
    public class SmtpSetting
    {
        public int Port { get; init; }
        public int RetryCount { get; init; } = 3;
        public string From { get; init; } = default!;
        public string Host { get; init; } = default!;
        public string? Password { get; init; }
        public string? Username { get; init; }
        public TimeSpan RetryInterval { get; init; } = TimeSpan.FromSeconds(90);
    }
}
