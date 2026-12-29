namespace Finbot.Service;
using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Discord.WebSocket;
using Finbot.Core;
using Finbot.Core.IEX;
using Finbot.Core.Portfolios;
using Finbot.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RestSharp;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var migrateOnly = args is ["--migrate", ..];
        var builder = Host.CreateApplicationBuilder(migrateOnly ? args[1..] : args);
        var config = builder.Configuration;
        var database = config["database:name"];
        if (string.IsNullOrWhiteSpace(database))
        {
            return ConfigurationError("Set database__name to a writable SQLite file path.");
        }

        var services = builder.Services;
        var connectionString = new SqliteConnectionStringBuilder { DataSource = database }.ToString();
        services.AddDbContextFactory<FinbotDataContext>(options => options.UseSqlite(connectionString));
        if (migrateOnly)
        {
            using var migrationHost = builder.Build();
            await using var db = await migrationHost.Services.GetRequiredService<IDbContextFactory<FinbotDataContext>>().CreateDbContextAsync();
            var pending = (await db.Database.GetPendingMigrationsAsync()).Count();
            await db.Database.MigrateAsync();
            Console.WriteLine($"SQLite ready. Applied {pending} migration(s).");
            return 0;
        }

        var token = config["discord:token"];
        if (string.IsNullOrWhiteSpace(token))
        {
            return ConfigurationError("Set discord__token to connect a bot, or use --migrate for SQLite only.");
        }

        services.AddSingleton<IPortfolioService, PortfolioService>();
        services.AddSingleton(_ => new DiscordSocketClient(new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMessages |
                GatewayIntents.DirectMessages | GatewayIntents.MessageContent
        }));
        services.AddSingleton<CommandService>();
        ulong? guildId = null;
        if (!string.IsNullOrWhiteSpace(config["discord:guildId"]))
        {
            if (!ulong.TryParse(config["discord:guildId"], out var id) || id == 0)
            {
                return ConfigurationError("Set discord__guildId to a valid Discord server ID or leave it empty.");
            }
            guildId = id;
        }

        services.AddSingleton(provider => SlashCommandHandler.CreateService(provider.GetRequiredService<DiscordSocketClient>().Rest));
        services.AddSingleton<SlashCommandHandler>();
        services.AddSingleton<IFinbotBrain>(provider => new FinbotBrain(token, provider, guildId));
        services.AddHostedService<FinbotService>();

        switch (config["marketdata:mode"]?.ToLowerInvariant() ?? "iex")
        {
            case "sample":
                Console.WriteLine("Using fixed sample prices for development.");
                services.AddSingleton<IFinDataClient, SampleFinDataClient>();
                break;
            case "iex":
                var uri = config["iex:uri"];
                var apiKey = config["iex:token"];
                if (!Uri.TryCreate(uri, UriKind.Absolute, out var endpoint) ||
                    endpoint.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(apiKey))
                {
                    return ConfigurationError("Set iex__uri and iex__token for a compatible feed, or set marketdata__mode=sample.");
                }

                services.AddSingleton<IRestClient>(_ => new RestClient(new RestClientOptions(uri)
                {
                    Authenticator = new TokenAuthenticator(apiKey)
                }));
                services.AddSingleton<IFinDataClient>(provider => new FinDataClient(
                    provider.GetRequiredService<IRestClient>(),
                    provider.GetRequiredService<ILogger<FinDataClient>>()));
                break;
            default:
                return ConfigurationError("Set marketdata__mode to sample or iex.");
        }

        var host = builder.Build();
        await using (var db = await host.Services.GetRequiredService<IDbContextFactory<FinbotDataContext>>().CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
        }

        await host.RunAsync();
        return 0;
    }

    private static int ConfigurationError(string message)
    {
        Console.Error.WriteLine($"{message} See docs/development.md.");
        return 1;
    }
}
