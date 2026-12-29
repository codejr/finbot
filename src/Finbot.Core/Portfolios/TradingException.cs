namespace Finbot.Core.Portfolios;
using System;

// Only these messages are safe to show directly in Discord.
public sealed class TradingException(string message) : Exception(message);
