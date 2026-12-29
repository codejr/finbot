namespace Finbot.Service;
using System.Threading;
using System.Threading.Tasks;
using Finbot.Core;
using Microsoft.Extensions.Hosting;

public class FinbotService(IFinbotBrain bot) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => bot.StartAsync();

    public Task StopAsync(CancellationToken cancellationToken) => bot.StopAsync();
}
