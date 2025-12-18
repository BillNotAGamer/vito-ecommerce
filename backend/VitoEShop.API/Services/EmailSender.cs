using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;

namespace VitoEShop.API.Services;

public interface IEmailSender
{
    Task SendPasswordResetAsync(string email, string resetLink, CancellationToken cancellationToken = default);
}

public class ConsoleEmailSender : IEmailSender
{
    private readonly ILogger<ConsoleEmailSender> _logger;

    public ConsoleEmailSender(ILogger<ConsoleEmailSender> logger)
    {
        _logger = logger;
    }

    public Task SendPasswordResetAsync(string email, string resetLink, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Password reset link for {Email}: {ResetLink}", email, resetLink);
        return Task.CompletedTask;
    }
}
