namespace Finbot.Core;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Discord.Rest;

internal static class SlashCommandRegistration
{
    // Server-specific slash commands can shadow global ones, even with identical names.
    public static async Task<int> ClearGuildAsync(DiscordRestClient client, ulong guildId)
    {
        var local = await client.GetGuildApplicationCommands(guildId);
        var removed = 0;
        foreach (var command in local.Where(c => c.Type == ApplicationCommandType.Slash))
        {
            await command.DeleteAsync();
            removed++;
        }
        return removed;
    }

    public static async Task ReplaceAsync(InteractionService commands, ulong? guildId)
    {
        var client = commands.RestClient;
        IReadOnlyCollection<RestApplicationCommand> existing = guildId.HasValue
            ? await client.GetGuildApplicationCommands(guildId.Value)
            : await client.GetGlobalApplicationCommands();

        if (existing.All(command => command.Type == ApplicationCommandType.Slash))
        {
            if (guildId.HasValue)
            {
                await commands.RegisterCommandsToGuildAsync(guildId.Value, deleteMissing: true);
            }
            else
            {
                await commands.RegisterCommandsGloballyAsync(deleteMissing: true);
            }
            return;
        }

        // Discord's bulk overwrite also deletes message and user context menus.
        // In a mixed scope, upsert slash commands by name before pruning retired ones.
        foreach (var command in commands.SlashCommands)
        {
            var builder = new SlashCommandBuilder().WithName(command.Name).WithDescription(command.Description);
            foreach (var option in command.Parameters)
            {
                builder.AddOption(option.Name, option.DiscordOptionType.Value, option.Description,
                    isRequired: option.IsRequired, isAutocomplete: option.IsAutocomplete,
                    minValue: option.MinValue, maxValue: option.MaxValue,
                    minLength: option.MinLength, maxLength: option.MaxLength);
            }

            if (guildId.HasValue)
            {
                await client.CreateGuildCommand(builder.Build(), guildId.Value);
            }
            else
            {
                await client.CreateGlobalCommand(builder.Build());
            }
        }

        var current = commands.SlashCommands.Select(c => c.Name).ToHashSet();
        foreach (var command in existing.Where(c => c.Type == ApplicationCommandType.Slash && !current.Contains(c.Name)))
        {
            await command.DeleteAsync();
        }
    }
}
