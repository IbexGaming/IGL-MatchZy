using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy;

/// <summary>
/// Counters of one player in one round that CS2 does not track itself.
/// </summary>
public class RoundStatsCounters
{
    public int EnemyKills { get; set; }
    public int FirstKillsT { get; set; }
    public int FirstKillsCT { get; set; }
    public int FirstDeathsT { get; set; }
    public int FirstDeathsCT { get; set; }
    public int TeamKills { get; set; }
    public int Suicides { get; set; }
    public int KnifeKills { get; set; }
    public int FlashAssists { get; set; }
    public int FriendliesFlashed { get; set; }
}

/// <summary>
/// Tracks per-round player counters (first kills/deaths, team kills, suicides, knife kills,
/// flash assists, friendlies flashed, single-kill rounds), the planted bomb site and the round time.
/// </summary>
public partial class MatchZy
{
    private int currentRoundStatsRound = 0;
    private bool roundStatsFirstKillTaken = false;
    private float roundStatsFreezeEndTime = -1f;

    // steamid -> round index -> counters of that round
    private Dictionary<ulong, Dictionary<int, RoundStatsCounters>> roundStats = new();

    // round index -> "a" or "b"
    private Dictionary<int, string> bombSiteByRound = new();

    private void OnRoundStatsRoundStart()
    {
        currentRoundStatsRound = GetGameRules().TotalRoundsPlayed;
        roundStatsFirstKillTaken = false;
        roundStatsFreezeEndTime = -1f;

        // Rewinds the counters when a round backup is restored.
        foreach (var rounds in roundStats.Values)
        {
            foreach (
                int round in rounds.Keys.Where(round => round >= currentRoundStatsRound).ToList()
            )
                rounds.Remove(round);
        }
        foreach (
            int round in bombSiteByRound
                .Keys.Where(round => round >= currentRoundStatsRound)
                .ToList()
        )
            bombSiteByRound.Remove(round);
    }

    private void OnRoundStatsFreezeEnd()
    {
        roundStatsFreezeEndTime = Server.CurrentTime;
    }

    private void OnRoundStatsPlayerDeath(EventPlayerDeath @event)
    {
        if (!isMatchLive)
            return;

        // Bomb explosion deaths are neither kills nor suicides.
        if (@event.Weapon == "planted_c4")
            return;

        CCSPlayerController? victim = @event.Userid;
        if (!IsPlayerValid(victim))
            return;

        CCSPlayerController? attacker = @event.Attacker;
        if (!IsPlayerValid(attacker) || attacker == victim)
        {
            IncrementRoundStats(victim!, counters => counters.Suicides++);
            return;
        }

        if (attacker!.TeamNum == victim!.TeamNum)
        {
            IncrementRoundStats(attacker, counters => counters.TeamKills++);
            return;
        }

        bool isKnifeKill = @event.Weapon.Contains("knife") || @event.Weapon.Contains("bayonet");
        IncrementRoundStats(
            attacker,
            counters =>
            {
                counters.EnemyKills++;
                if (isKnifeKill)
                    counters.KnifeKills++;
            }
        );

        if (!roundStatsFirstKillTaken)
        {
            roundStatsFirstKillTaken = true;
            bool attackerIsT = attacker.TeamNum == (int)CsTeam.Terrorist;
            IncrementRoundStats(
                attacker,
                counters =>
                {
                    if (attackerIsT)
                        counters.FirstKillsT++;
                    else
                        counters.FirstKillsCT++;
                }
            );
            IncrementRoundStats(
                victim,
                counters =>
                {
                    if (attackerIsT)
                        counters.FirstDeathsCT++;
                    else
                        counters.FirstDeathsT++;
                }
            );
        }

        CCSPlayerController? assister = @event.Assister;
        if (@event.Assistedflash && IsPlayerValid(assister) && assister!.TeamNum != victim.TeamNum)
            IncrementRoundStats(assister, counters => counters.FlashAssists++);
    }

    private void OnRoundStatsPlayerBlind(EventPlayerBlind @event)
    {
        if (!isMatchLive)
            return;

        CCSPlayerController? player = @event.Userid;
        CCSPlayerController? attacker = @event.Attacker;
        if (
            !IsPlayerValid(player)
            || !IsPlayerValid(attacker)
            || attacker == player
            || attacker!.TeamNum != player!.TeamNum
        )
            return;

        if (@event.BlindDuration < friendlyFlashMinDurationSeconds.Value)
            return;

        IncrementRoundStats(attacker, counters => counters.FriendliesFlashed++);
    }

    private void OnRoundStatsBombPlanted(EventBombPlanted @event)
    {
        if (!isMatchLive)
            return;

        bombSiteByRound[currentRoundStatsRound] = GetPlantedBombSite(@event.Site);
    }

    // The event's site is the entity index of the site's func_bomb_target, not A/B.
    // The planted C4 entity is the fallback if that index does not resolve to a bomb target.
    private string GetPlantedBombSite(int siteEntityIndex)
    {
        string siteFromTarget = "";
        var target = Utilities.GetEntityFromIndex<CBombTarget>(siteEntityIndex);
        if (target != null && target.IsValid && target.DesignerName == "func_bomb_target")
            siteFromTarget = target.IsBombSiteB ? "b" : "a";

        string siteFromPlantedC4 = "";
        var plantedC4 = Utilities
            .FindAllEntitiesByDesignerName<CPlantedC4>("planted_c4")
            .FirstOrDefault();
        if (plantedC4 != null && plantedC4.IsValid)
            siteFromPlantedC4 = plantedC4.BombSite == 1 ? "b" : "a";

        // Both sources are logged so a disagreement between them shows up in the server log.
        Log(
            $"[GetPlantedBombSite] site index: {siteEntityIndex}, bomb target: {siteFromTarget}, planted C4: {siteFromPlantedC4}"
        );

        return siteFromTarget != "" ? siteFromTarget : siteFromPlantedC4;
    }

    private void IncrementRoundStats(
        CCSPlayerController player,
        Action<RoundStatsCounters> increment
    )
    {
        if (player.IsBot)
            return;

        if (!roundStats.TryGetValue(player.SteamID, out var rounds))
            roundStats[player.SteamID] = rounds = new();
        if (!rounds.TryGetValue(currentRoundStatsRound, out var counters))
            rounds[currentRoundStatsRound] = counters = new();
        increment(counters);
    }

    private int SumRoundStats(ulong steamId, Func<RoundStatsCounters, int> selector) =>
        roundStats.TryGetValue(steamId, out var rounds) ? rounds.Values.Sum(selector) : 0;

    private int GetSingleKillRounds(ulong steamId) =>
        roundStats.TryGetValue(steamId, out var rounds)
            ? rounds.Values.Count(counters => counters.EnemyKills == 1)
            : 0;

    private string GetCurrentRoundBombSite() =>
        bombSiteByRound.GetValueOrDefault(currentRoundStatsRound, "");

    private int GetCurrentRoundTimeMilliseconds() =>
        roundStatsFreezeEndTime < 0
            ? 0
            : (int)Math.Round((Server.CurrentTime - roundStatsFreezeEndTime) * 1000);

    private void ResetRoundStats()
    {
        currentRoundStatsRound = 0;
        roundStatsFirstKillTaken = false;
        roundStatsFreezeEndTime = -1f;
        roundStats.Clear();
        bombSiteByRound.Clear();
    }
}
