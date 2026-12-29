namespace Finbot.Core;
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Discord.WebSocket;
using Finbot.Core.IEX;
using Finbot.Core.Portfolios;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SocketInteractionContext = Discord.Interactions.SocketInteractionContext;

public class FinbotBrain : IFinbotBrain
{
    private readonly DiscordSocketClient client;

    private readonly CommandService commands;

    private readonly SlashCommandHandler slash;
    private readonly ulong? guildId;

    private readonly ILogger<FinbotBrain> logger;

    private readonly IServiceProvider services;

    private readonly string token;

    public FinbotBrain(string token, IServiceProvider services, ulong? guildId = null)
    {
        this.token = token;
        this.services = services;
        this.logger = services.GetRequiredService<ILogger<FinbotBrain>>();
        this.client = services.GetRequiredService<DiscordSocketClient>();
        this.commands = services.GetRequiredService<CommandService>();
        this.slash = services.GetRequiredService<SlashCommandHandler>();
        this.guildId = guildId;
    }

    public async Task StartAsync()
    {
        this.client.Log += this.LogAsync;
        this.client.Ready += this.ReadyAsync;
        this.client.MessageReceived += this.MessageReceivedAsync;
        this.client.InteractionCreated += this.InteractionCreatedAsync;

        this.commands.CommandExecuted += this.CommandExecutedAsync;

        await this.commands.AddModulesAsync(typeof(FinbotBrain).Assembly, this.services);
        await this.slash.LoadAsync();

        await this.client.LoginAsync(TokenType.Bot, this.token);
        await this.client.StartAsync();
    }

    public async Task StopAsync()
    {
        this.client.MessageReceived -= this.MessageReceivedAsync;
        this.client.InteractionCreated -= this.InteractionCreatedAsync;
        this.client.Ready -= this.ReadyAsync;
        this.commands.CommandExecuted -= this.CommandExecutedAsync;
        await this.client.StopAsync();
        await this.client.LogoutAsync();
        this.client.Log -= this.LogAsync;
    }

    private Task LogAsync(LogMessage log)
    {
        switch (log.Severity)
        {
            case LogSeverity.Critical:
                this.logger.LogCritical(log.ToString());
                break;

            case LogSeverity.Error:
                this.logger.LogError(log.ToString());
                break;

            case LogSeverity.Warning:
                this.logger.LogWarning(log.ToString());
                break;

            case LogSeverity.Info:
                this.logger.LogInformation(log.ToString());
                break;
            case LogSeverity.Verbose:
            case LogSeverity.Debug:
            default:
                this.logger.LogDebug(log.ToString());
                break;
        }

        return Task.CompletedTask;
    }

    private Task ReadyAsync()
    {
        this.logger.LogInformation($"{this.client.CurrentUser} is connected!");
        _ = this.slash.RegisterAsync(this.guildId, this.client.Guilds.Select(guild => guild.Id));

        return this.services.GetRequiredService<IFinDataClient>() is SampleFinDataClient
            ? this.client.SetGameAsync("Finbot demo | Fixed prices")
            : Task.CompletedTask;
    }

    private Task InteractionCreatedAsync(SocketInteraction interaction)
    {
        // HandleAsync observes its own failures. Keep the gateway free for the next interaction.
        _ = this.slash.HandleAsync(new SocketInteractionContext(this.client, interaction));
        return Task.CompletedTask;
    }

    private string GetUsage(CommandInfo command)
    {
        var usage = new StringBuilder();
        usage.Append($"!{command.Name}");

        foreach (var param in command.Parameters)
        {
            usage.Append($" [{param.Name}");
            if (param.IsOptional)
            {
                usage.Append(":optional");
            }

            usage.Append(']');
        }

        return usage.ToString();
    }

    public async Task CommandExecutedAsync(Optional<CommandInfo> command, ICommandContext context, IResult result)
    {
        if (!command.IsSpecified)
        {
            return;
        }

        if (result.IsSuccess)
        {
            return;
        }

        if (result.Error != null)
        {
            switch (result.Error)
            {
                case CommandError.ParseFailed:
                    await context.Channel.SendMessageAsync(
                        $"Cannot parse command. Possible improper usage.\r\nUsage: `{this.GetUsage(command.Value)}`");
                    break;

                case CommandError.BadArgCount:
                    await context.Channel.SendMessageAsync(
                        $"Missing command arguments.\r\nUsage: `{this.GetUsage(command.Value)}`");
                    break;
                case CommandError.UnknownCommand:
                    break;
                case CommandError.ObjectNotFound:
                    break;
                case CommandError.MultipleMatches:
                    break;
                case CommandError.UnmetPrecondition:
                    break;
                case CommandError.Exception:
                    if (result is ExecuteResult { Exception: { } error } && error.GetBaseException() is TradingException failure)
                    {
                        await context.Channel.SendMessageAsync(failure.Message, allowedMentions: AllowedMentions.None);
                        return;
                    }
                    break;
                case CommandError.Unsuccessful:
                    break;
                default:
                    await context.Channel.SendMessageAsync($"Error: {result.ErrorReason}");
                    break;
            }
        }

        if (result is ExecuteResult { Exception: { } exception })
        {
            this.logger.LogError(exception, "Command {Command} failed", command.Value.Name);
        }
    }

    private async Task MessageReceivedAsync(SocketMessage rawMessage)
    {
        var argPos = 0;

        // Ignore non-user messages
        if (rawMessage is not SocketUserMessage message ||
            message.Source != MessageSource.User ||
            !message.HasCharPrefix('!', ref argPos))
        {
            return;
        }

        var context = new SocketCommandContext(this.client, message);
        await this.commands.ExecuteAsync(context, argPos, this.services);
    }
}
