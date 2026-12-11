using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Timers;
using Microsoft.Extensions.Logging;

namespace MatchZy;

public enum AdvertDurationMode
{
    Once,
    Timed,
    Persistent,
}

public sealed class AdvertOptions
{
    public AdvertDurationMode Mode { get; init; }
    public int DurationSeconds { get; init; }

    public static AdvertOptions Once => new() { Mode = AdvertDurationMode.Once };

    public static AdvertOptions Persistent => new() { Mode = AdvertDurationMode.Persistent };

    public static AdvertOptions Timed(int seconds) =>
        new() { Mode = AdvertDurationMode.Timed, DurationSeconds = seconds };
}

public sealed class AdvertHandle
{
    private CounterStrikeSharp.API.Modules.Timers.Timer? _timer;

    internal AdvertHandle(CounterStrikeSharp.API.Modules.Timers.Timer? timer)
    {
        _timer = timer;
    }

    public void Stop()
    {
        _timer?.Kill();
        _timer = null;
    }
}

public class AdvertMessageManager
{
    private readonly MatchZy _plugin;
    private readonly Dictionary<ulong, string> _persistentMessages = [];
    private readonly Dictionary<
        ulong,
        CounterStrikeSharp.API.Modules.Timers.Timer
    > _persistentTimers = [];

    public AdvertMessageManager(MatchZy plugin)
    {
        _plugin = plugin;
    }

    public AdvertHandle? Center(CCSPlayerController player, string key, params object[] args)
    {
        return Center(player, key, AdvertOptions.Once, args);
    }

    public AdvertHandle? Center(
        CCSPlayerController player,
        string key,
        AdvertOptions options,
        params object[] args
    )
    {
        if (!player.IsValid)
            return null;

        var message = _plugin.Localizer.ForPlayer(player, key, args);

        switch (options.Mode)
        {
            case AdvertDurationMode.Once:
            {
                player.PrintToCenter(message);
                return null;
            }

            case AdvertDurationMode.Timed:
            {
                var elapsed = 0;

                CounterStrikeSharp.API.Modules.Timers.Timer? timer = null;

                timer = _plugin.AddTimer(
                    1.0f,
                    () =>
                    {
                        if (!player.IsValid)
                        {
                            timer?.Kill();
                            return;
                        }

                        player.PrintToCenter(message);

                        elapsed++;

                        if (elapsed >= options.DurationSeconds)
                        {
                            timer?.Kill();
                        }
                    },
                    TimerFlags.REPEAT
                );

                return new AdvertHandle(timer);
            }

            case AdvertDurationMode.Persistent:
            {
                var steamId = player.SteamID;

                _persistentMessages[steamId] = message;

                if (_persistentTimers.TryGetValue(steamId, out var existingTimer))
                {
                    existingTimer.Kill();
                    _persistentTimers.Remove(steamId);
                }

                var timer = _plugin.AddTimer(
                    1.0f,
                    () =>
                    {
                        if (!player.IsValid)
                            return;

                        if (_persistentMessages.TryGetValue(steamId, out var currentMessage))
                        {
                            player.PrintToCenter(currentMessage);
                        }
                    },
                    TimerFlags.REPEAT
                );

                _persistentTimers[steamId] = timer;

                return new AdvertHandle(timer);
            }

            default:
                return null;
        }
    }

    public void CenterAll(string key, params object[] args)
    {
        CenterAll(key, AdvertOptions.Once, args);
    }

    public void CenterAll(string key, AdvertOptions options, params object[] args)
    {
        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.IsBot)
                continue;

            Center(player, key, options, args);
        }
    }

    public void Chat(CCSPlayerController player, string key, params object[] args)
    {
        if (!player.IsValid)
            return;

        player.PrintToChat(_plugin.Localizer.ForPlayer(player, key, args));
    }

    public void ChatAll(string key, params object[] args)
    {
        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.IsBot)
                continue;

            Chat(player, key, args);
        }
    }

    public void ClearPersistent(CCSPlayerController player)
    {
        var steamId = player.SteamID;

        if (_persistentTimers.TryGetValue(steamId, out var timer))
        {
            timer.Kill();
            _persistentTimers.Remove(steamId);
        }

        _persistentMessages.Remove(steamId);

        if (player.IsValid)
        {
            player.PrintToCenter(" ");
        }
    }
}
