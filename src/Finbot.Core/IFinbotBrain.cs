namespace Finbot.Core;
using System.Threading.Tasks;

public interface IFinbotBrain
{
    Task StartAsync();

    Task StopAsync();
}
