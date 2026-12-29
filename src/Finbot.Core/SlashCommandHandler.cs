namespace Finbot.Core;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Discord.Rest;
using Finbot.Core.Modules;
using Finbot.Core.Portfolios;
using Microsoft.Extensions.Logging;

public sealed partial class SlashCommandHandler(InteractionService commands, IServiceProvider services,
    ILogger<SlashCommandHandler> logger)
{
    private const int MaxConcurrentCommands = 8;
    private int registered;
    private int activeCommands;

    public static InteractionService CreateService(DiscordRestClient client) =>
        new(client, new InteractionServiceConfig
        {
            // The gateway hands work off to HandleAsync. Await the real result there.
            DefaultRunMode = RunMode.Sync,
            ThrowOnError = false
        });

    public Task LoadAsync() => commands.AddModuleAsync<SlashModule>(services);

    public async Task RegisterAsync(ulong? guildId, IEnumerable<ulong> connectedGuilds)
    {
        // Ready can fire again after a gateway reconnect.
        if (Interlocked.Exchange(ref this.registered, 1) != 0)
        {
            return;
        }

        try
        {
            await SlashCommandRegistration.ReplaceAsync(commands, guildId);
            Registered(logger, commands.SlashCommands.Count,
                guildId.HasValue ? "the test guild" : "global scope");

            if (!guildId.HasValue && !await this.ClearGuildOverridesAsync(connectedGuilds))
            {
                // Retry incomplete cleanup on the next Ready event.
                Interlocked.Exchange(ref this.registered, 0);
            }
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref this.registered, 0);
            RegistrationFailed(logger, ex);
        }
    }

    private async Task<bool> ClearGuildOverridesAsync(IEnumerable<ulong> connectedGuilds)
    {
        var complete = true;
        var removed = 0;
        foreach (var server in connectedGuilds)
        {
            try
            {
                removed += await SlashCommandRegistration.ClearGuildAsync(commands.RestClient, server);
            }
            catch (Exception ex)
            {
                complete = false;
                CleanupFailed(logger, server, ex);
            }
        }

        GuildCommandsRemoved(logger, removed);
        return complete;
    }

    public async Task HandleAsync(IInteractionContext context)
    {
        try
        {
            if (context.Interaction is IAutocompleteInteraction autocomplete)
            {
                var completion = await commands.ExecuteCommandAsync(context, services);
                if (!completion.IsSuccess)
                {
                    InteractionFailed(logger, autocomplete.Id, completion.Error.ToString());
                }
                return;
            }

            if (context.Interaction is not ISlashCommandInteraction slash)
            {
                return;
            }

            // Show Discord's loading indicator before any validation, pricing or database work.
            // Every result edits this response. A failed acknowledgement must never trigger a trade.
            await slash.DeferAsync(ephemeral: slash.Data.Name is not ("price" or "pricecrypto"));
            try
            {
                if (Interlocked.Increment(ref this.activeCommands) > MaxConcurrentCommands)
                {
                    await EditResponseAsync(slash, "Finbot is busy. Please try again in a moment.");
                    return;
                }

                var result = await this.ExecuteAsync(context);
                if (!result.IsSuccess)
                {
                    var error = result is ExecuteResult execution ? execution.Exception?.GetBaseException() : null;
                    var text = result.Error switch
                    {
                        _ when error is TradingException rejection => rejection.Message,
                        InteractionCommandError.UnmetPrecondition => "Only the bot owner can use this command.",
                        InteractionCommandError.ParseFailed or InteractionCommandError.ConvertFailed or
                            InteractionCommandError.BadArgs => "Check the command options and try again.",
                        InteractionCommandError.UnknownCommand => "This command is unavailable. Try /help.",
                        _ => "Unable to complete the command. Check /portfolio before retrying a trade."
                    };
                    if (error != null && error is not TradingException)
                    {
                        InteractionFailed(logger, slash.Id, error.GetType().Name);
                    }

                    await EditResponseAsync(slash, text);
                }
            }
            finally
            {
                Interlocked.Decrement(ref this.activeCommands);
            }
        }
        catch (Exception ex)
        {
            // Discord may reject a reply after a fill has committed. Never replay the command.
            InteractionFailed(logger, context.Interaction.Id, ex.GetType().Name);
        }
    }

    private async Task<IResult> ExecuteAsync(IInteractionContext context)
    {
        try
        {
            return await commands.ExecuteCommandAsync(context, services);
        }
        catch (Exception ex)
        {
            // Dispatch or a precondition can throw before Discord.Net returns a result.
            // Resolve the pending response through the same error path as command failures.
            return ExecuteResult.FromError(ex);
        }
    }

    internal static Task<IUserMessage> EditResponseAsync(IDiscordInteraction command, string text) =>
        command.ModifyOriginalResponseAsync(reply =>
        {
            reply.Content = text;
            reply.AllowedMentions = AllowedMentions.None;
        });

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered {Count} slash commands in {Scope}")]
    private static partial void Registered(ILogger logger, int count, string scope);

    [LoggerMessage(Level = LogLevel.Error, Message = "Slash command registration failed. Check the Discord installation and guild ID")]
    private static partial void RegistrationFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed {Count} server-specific slash commands")]
    private static partial void GuildCommandsRemoved(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not remove old Finbot slash commands for guild {GuildId}")]
    private static partial void CleanupFailed(ILogger logger, ulong guildId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Discord interaction {Id} failed with {Error}")]
    private static partial void InteractionFailed(ILogger logger, ulong id, string error);
}
