using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Events;
using CounterStrikeSharp.API.Modules.Utils;
using MatchZy.Util;

namespace MatchZy
{
    [MinimumApiVersion(227)]
    public partial class MatchZy : BasePlugin
    {
        public override string ModuleName => "IGL - MatchZy";

        public override string ModuleVersion => "0.12.1";

        public override string ModuleAuthor =>
            "Ibex Gaming League & WD- (https://github.com/shobhit-pathak/)";

        public override string ModuleDescription =>
            "A plugin for running and managing CS2 practice/pugs/scrims/matches!";

        public string chatPrefix = $"[{ChatColors.DarkBlue}IGL-MatchZy{ChatColors.Default}]";
        public string adminChatPrefix = $"[{ChatColors.Red}ADMIN{ChatColors.Default}]";

        // Plugin start phase data
        public bool isPractice = false;
        public bool isSleep = false;
        public bool readyAvailable = false;
        public bool matchStarted = false;
        public bool isWarmup = false;
        public bool isKnifeRound = false;
        public bool isSideSelectionPhase = false;
        public bool isMatchLive = false;
        public long liveMatchId = -1;
        public int autoStartMode = 1;

        public bool mapReloadRequired = false;

        // Pause Data
        public bool isPaused = false;
        private DateTime _pauseStartTime = DateTime.Now;
        public Dictionary<string, object> unpauseData = new Dictionary<string, object>
        {
            { "ct", false },
            { "t", false },
            { "pauseTeam", "" },
        };

        bool isPauseCommandForTactical = false;

        // Knife Data
        public int knifeWinner = 0;
        public string knifeWinnerName = "";

        // Players Data (including admins)
        public int connectedPlayers = 0;
        private Dictionary<int, bool> playerReadyStatus = new Dictionary<int, bool>();
        private Dictionary<int, CCSPlayerController> playerData =
            new Dictionary<int, CCSPlayerController>();

        // Admin Data
        private Dictionary<string, string> loadedAdmins = new Dictionary<string, string>();

        // Timers
        public CounterStrikeSharp.API.Modules.Timers.Timer? unreadyPlayerMessageTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? sideSelectionMessageTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? pausedStateTimer = null;

        // Each message is kept in chat display for ~13 seconds, hence setting default chat timer to 13 seconds.
        // Configurable using matchzy_chat_messages_timer_delay <seconds>
        public int chatTimerDelay = 13;

        // Game Config
        public bool isKnifeRequired = true;
        public int minimumReadyRequired = 2; // Number of ready players required start the match. If set to 0, all connected players have to ready-up to start the match.
        public bool isWhitelistRequired = false;
        public bool isSaveNadesAsGlobalEnabled = false;

        public bool isPlayOutEnabled = false;

        public bool playerHasTakenDamage = false;

        // Integration Settings
        public string discordWebhookURL = "";

        // Bomb plants / defuses per SteamID on the current map, counted while the match is live
        public Dictionary<ulong, int> bombPlants = new();
        public Dictionary<ulong, int> bombDefuses = new();

        // User command - action map
        public Dictionary<string, Action<CCSPlayerController?, CommandInfo?>>? commandActions;

        // SQLite/MySQL Database
        private Database database = new();

        public AdvertMessageManager AdvertMessages { get; private set; } = null!;

        public override void Load(bool hotReload)
        {
            Task.Run(ProcessEventQueueAsync);

            LoadAdmins();
            AdvertMessages = new AdvertMessageManager(this);

            LoadAdmins();

            database.InitializeDatabase(ModuleDirectory);

            // This sets default config ConVars
            Server.ExecuteCommand("execifexists MatchZy/config.cfg");

            teamSides[matchzyTeam1] = "CT";
            teamSides[matchzyTeam2] = "TERRORIST";
            reverseTeamSides["CT"] = matchzyTeam1;
            reverseTeamSides["TERRORIST"] = matchzyTeam2;

            AddTimer(
                2.0f,
                () =>
                {
                    var hostname = ConVar.Find("hostname")?.StringValue ?? "Unknown Server";
                    SendDiscordEmbed("Server has started.", hostname, HexColors.Green);
                }
            );

            if (!hotReload)
            {
                AutoStart();
            }
            else
            {
                // Pluign should not be reloaded while a match is live (this would messup with the match flags which were set)
                // Only hot-reload the plugin if you are testing something and don't want to restart the server time and again.
                UpdatePlayersMap();
                AutoStart();
            }

            commandActions = new Dictionary<string, Action<CCSPlayerController?, CommandInfo?>>
            {
                { ".ready", OnPlayerReady },
                { ".r", OnPlayerReady },
                { ".forceready", OnForceReadyCommandCommand },
                { ".unready", OnPlayerUnReady },
                { ".notready", OnPlayerUnReady },
                { ".ur", OnPlayerUnReady },
                { ".captain", OnCaptainCommand },
                { ".stay", OnTeamStay },
                { ".switch", OnTeamSwitch },
                { ".swap", OnTeamSwitch },
                { ".tech", OnTechCommand },
                { ".p", OnPauseCommand },
                { ".pause", OnPauseCommand },
                { ".unpause", OnUnpauseCommand },
                { ".up", OnUnpauseCommand },
                { ".forcepause", OnForcePauseCommand },
                { ".fp", OnForcePauseCommand },
                { ".forceunpause", OnForceUnpauseCommand },
                { ".fup", OnForceUnpauseCommand },
                { ".tac", OnTacCommand },
                { ".roundknife", OnKnifeCommand },
                { ".rk", OnKnifeCommand },
                { ".playout", OnPlayoutCommand },
                { ".start", OnStartCommand },
                { ".force", OnStartCommand },
                { ".forcestart", OnStartCommand },
                { ".skipveto", OnSkipVetoCommand },
                { ".sv", OnSkipVetoCommand },
                { ".restart", OnRestartMatchCommand },
                { ".rr", OnRestartMatchCommand },
                { ".endmatch", OnEndMatchCommand },
                { ".forceend", OnEndMatchCommand },
                { ".reloadmap", OnMapReloadCommand },
                { ".settings", OnMatchSettingsCommand },
                { ".whitelist", OnWLCommand },
                { ".globalnades", OnSaveNadesAsGlobalCommand },
                { ".reload_admins", OnReloadAdmins },
                { ".tactics", OnPracCommand },
                { ".prac", OnPracCommand },
                { ".showspawns", OnShowSpawnsCommand },
                { ".hidespawns", OnHideSpawnsCommand },
                { ".dryrun", OnDryRunCommand },
                { ".dry", OnDryRunCommand },
                { ".noflash", OnNoFlashCommand },
                { ".noblind", OnNoFlashCommand },
                { ".break", OnBreakCommand },
                { ".bot", OnBotCommand },
                { ".cbot", OnCrouchBotCommand },
                { ".crouchbot", OnCrouchBotCommand },
                { ".boost", OnBoostBotCommand },
                { ".crouchboost", OnCrouchBoostBotCommand },
                { ".nobots", OnNoBotsCommand },
                { ".solid", OnSolidCommand },
                { ".impacts", OnImpactsCommand },
                { ".traj", OnTrajCommand },
                { ".pip", OnTrajCommand },
                { ".god", OnGodCommand },
                { ".ff", OnFastForwardCommand },
                { ".fastforward", OnFastForwardCommand },
                { ".clear", OnClearCommand },
                { ".match", OnMatchCommand },
                { ".uncoach", OnUnCoachCommand },
                { ".exitprac", OnMatchCommand },
                { ".stop", OnStopCommand },
                { ".help", OnHelpCommand },
                { ".t", OnTCommand },
                { ".ct", OnCTCommand },
                { ".spec", OnSpecCommand },
                { ".fas", OnFASCommand },
                { ".watchme", OnFASCommand },
                { ".last", OnLastCommand },
                { ".throw", OnRethrowCommand },
                { ".rethrow", OnRethrowCommand },
                { ".rt", OnRethrowCommand },
                { ".throwsmoke", OnRethrowSmokeCommand },
                { ".rethrowsmoke", OnRethrowSmokeCommand },
                { ".thrownade", OnRethrowGrenadeCommand },
                { ".rethrownade", OnRethrowGrenadeCommand },
                { ".rethrowgrenade", OnRethrowGrenadeCommand },
                { ".throwgrenade", OnRethrowGrenadeCommand },
                { ".rethrowflash", OnRethrowFlashCommand },
                { ".throwflash", OnRethrowFlashCommand },
                { ".rethrowdecoy", OnRethrowDecoyCommand },
                { ".throwdecoy", OnRethrowDecoyCommand },
                { ".throwmolotov", OnRethrowMolotovCommand },
                { ".rethrowmolotov", OnRethrowMolotovCommand },
                { ".timer", OnTimerCommand },
                { ".lastindex", OnLastIndexCommand },
                { ".bestspawn", OnBestSpawnCommand },
                { ".worstspawn", OnWorstSpawnCommand },
                { ".bestctspawn", OnBestCTSpawnCommand },
                { ".worstctspawn", OnWorstCTSpawnCommand },
                { ".besttspawn", OnBestTSpawnCommand },
                { ".worsttspawn", OnWorstTSpawnCommand },
                { ".savepos", OnSavePosCommand },
                { ".loadpos", OnLoadPosCommand },
            };

            RegisterEventHandler<EventPlayerConnectFull>(
                (@event, info) =>
                    EventPlayerConnectFullHandler(@event, info).GetAwaiter().GetResult()
            );
            RegisterEventHandler<EventPlayerDisconnect>(EventPlayerDisconnectHandler);
            RegisterEventHandler<EventCsWinPanelRound>(
                EventCsWinPanelRoundHandler,
                hookMode: HookMode.Pre
            );
            RegisterEventHandler<EventCsWinPanelMatch>(EventCsWinPanelMatchHandler);
            RegisterEventHandler<EventRoundStart>(EventRoundStartHandler);
            RegisterEventHandler<EventRoundFreezeEnd>(EventRoundFreezeEndHandler);
            RegisterEventHandler<EventPlayerGivenC4>(EventPlayerGivenC4);
            RegisterEventHandler<EventBombPlanted>(EventBombPlantedHandler);
            RegisterEventHandler<EventBombDefused>(EventBombDefusedHandler);
            RegisterEventHandler<EventPlayerDeath>(
                EventPlayerDeathPreHandler,
                hookMode: HookMode.Pre
            );
            RegisterListener<Listeners.OnClientDisconnectPost>(playerSlot =>
            {
                // May not be required, but just to be on safe side so that player data is properly updated in dictionaries
                // Update: Commenting the below function as it was being called multiple times on map change.
                // UpdatePlayersMap();
            });
            RegisterListener<Listeners.OnEntitySpawned>(OnEntitySpawnedHandler);
            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    CCSPlayerController? player = @event.Userid;
                    if (!IsPlayerValid(player))
                        return HookResult.Continue;

                    if (
                        matchzyTeam1.coach.Contains(player!) || matchzyTeam2.coach.Contains(player!)
                    )
                    {
                        @event.Silent = true;
                        return HookResult.Changed;
                    }
                    return HookResult.Continue;
                },
                HookMode.Pre
            );

            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    if (!isMatchSetup && !isVeto)
                        return HookResult.Continue;

                    CCSPlayerController? player = @event.Userid;

                    if (!IsPlayerValid(player))
                        return HookResult.Continue;

                    if (player!.IsHLTV || player.IsBot)
                    {
                        return HookResult.Continue;
                    }

                    CsTeam playerTeam = GetPlayerTeam(player);

                    SwitchPlayerTeam(player, playerTeam);

                    return HookResult.Continue;
                }
            );

            AddCommandListener(
                "jointeam",
                (player, info) =>
                {
                    if ((isMatchSetup || isVeto) && player != null && player.IsValid)
                    {
                        if (int.TryParse(info.ArgByIndex(1), out int joiningTeam))
                        {
                            int playerTeam = (int)GetPlayerTeam(player);
                            if (joiningTeam != playerTeam)
                            {
                                return HookResult.Stop;
                            }
                        }
                    }
                    return HookResult.Continue;
                }
            );

            AddCommandListener("noclip", OnConsoleNoClip); // Override noclip

            RegisterEventHandler<EventRoundEnd>(
                (@event, info) =>
                {
                    if (!isKnifeRound)
                        return HookResult.Continue;

                    DetermineKnifeWinner();
                    @event.Winner = knifeWinner;
                    int finalEvent = 10;
                    if (knifeWinner == 3)
                    {
                        finalEvent = 8;
                    }
                    else if (knifeWinner == 2)
                    {
                        finalEvent = 9;
                    }
                    @event.Reason = finalEvent;
                    isSideSelectionPhase = true;
                    isKnifeRound = false;
                    StartAfterKnifeWarmup();

                    return HookResult.Changed;
                },
                HookMode.Pre
            );

            RegisterEventHandler<EventRoundEnd>(
                (@event, info) =>
                {
                    try
                    {
                        if (isDryRun)
                        {
                            StartPracticeMode();
                            isDryRun = false;
                            return HookResult.Continue;
                        }
                        if (!isMatchLive)
                            return HookResult.Continue;
                        HandlePostRoundEndEvent(@event);
                        return HookResult.Continue;
                    }
                    catch (Exception e)
                    {
                        Log($"[EventRoundEnd FATAL] An error occurred: {e.Message}");
                        return HookResult.Continue;
                    }
                },
                HookMode.Post
            );

            // RegisterEventHandler<EventMapShutdown>((@event, info) => {
            //     Log($"[EventMapShutdown] Resetting match!");
            //     ResetMatch();
            //     return HookResult.Continue;
            // });

            RegisterListener<Listeners.OnMapStart>(mapName =>
            {
                AddTimer(
                    1.0f,
                    () =>
                    {
                        if (!isMatchSetup)
                        {
                            AutoStart();
                            return;
                        }
                        if (isWarmup)
                            StartWarmup();
                        if (isPractice)
                            StartPracticeMode();
                    }
                );
            });

            // RegisterListener<Listeners.OnMapEnd>(() => {
            //     Log($"[Listeners.OnMapEnd] Resetting match!");
            //     ResetMatch();
            // });

            RegisterEventHandler<EventPlayerDeath>(
                (@event, info) =>
                {
                    OnKastPlayerDeath(@event);

                    // Setting money back to 16000 when a player dies in warmup
                    var player = @event.Userid;
                    if (!isWarmup)
                        return HookResult.Continue;
                    if (!IsPlayerValid(player))
                        return HookResult.Continue;
                    if (player!.InGameMoneyServices != null)
                        player.InGameMoneyServices.Account = 16000;
                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerHurt>(
                (@event, info) =>
                {
                    CCSPlayerController? attacker = @event.Attacker;
                    CCSPlayerController? victim = @event.Userid;

                    if (!IsPlayerValid(attacker) || !IsPlayerValid(victim))
                        return HookResult.Continue;

                    if (isPractice && victim!.IsBot)
                    {
                        int damage = @event.DmgHealth;
                        int postDamageHealth = @event.Health;
                        PrintToPlayerChat(
                            attacker!,
                            Localizer[
                                "matchzy.pracc.damage",
                                damage,
                                victim.PlayerName,
                                postDamageHealth
                            ]
                        );
                        return HookResult.Continue;
                    }

                    if (
                        !attacker!.IsValid
                        || attacker.IsBot && !(@event.DmgHealth > 0 || @event.DmgArmor > 0)
                    )
                        return HookResult.Continue;
                    if (matchStarted && victim!.TeamNum != attacker.TeamNum)
                    {
                        int targetId = (int)victim.UserId!;
                        UpdatePlayerDamageInfo(@event, targetId);
                        if (attacker != victim)
                            playerHasTakenDamage = true;
                    }

                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerChat>(
                (@event, info) =>
                {
                    int currentVersion = Api.GetVersion();
                    int index = @event.Userid + 1;
                    var playerUserId = NativeAPI.GetUseridFromIndex(index);

                    var originalMessage = @event.Text.Trim();
                    var message = @event.Text.Trim().ToLower();

                    var parts = originalMessage.Split(' ');
                    var messageCommand = parts.Length > 0 ? parts[0] : string.Empty;
                    var command = messageCommand.ToLowerInvariant();
                    var messageCommandArg =
                        parts.Length > 1 ? string.Join(' ', parts.Skip(1)) : string.Empty;

                    CCSPlayerController? player = null;
                    if (playerData.TryGetValue(playerUserId, out CCSPlayerController? value))
                    {
                        player = value;
                    }

                    if (player == null)
                    {
                        // Somehow we did not had the player in playerData, hence updating the maps again before getting the player
                        UpdatePlayersMap();
                        player = playerData[playerUserId];
                    }

                    if (isMatchLive && player != null)
                    {
                        string chatSide =
                            player.TeamNum == 2 ? "t"
                            : player.TeamNum == 3 ? "ct"
                            : "spec";
                        string chatTeam =
                            player.TeamNum == 2
                                ? (
                                    reverseTeamSides["TERRORIST"] == matchzyTeam1
                                        ? "team1"
                                        : "team2"
                                )
                            : player.TeamNum == 3
                                ? (reverseTeamSides["CT"] == matchzyTeam1 ? "team1" : "team2")
                            : "spec";
                        var chatEvent = new MatchZyChatMessageEvent
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            SteamId = player.SteamID.ToString(),
                            PlayerName = player.PlayerName,
                            Team = chatTeam,
                            Side = chatSide,
                            Message = originalMessage,
                            TeamOnly = @event.Teamonly,
                        };
                        _ = SendEventAsync(chatEvent);
                    }

                    // Handling player commands
                    if (commandActions.ContainsKey(message))
                    {
                        commandActions[message](player, null);
                    }

                    if (command == ".map")
                    {
                        HandleMapChangeCommand(player, messageCommandArg);
                    }
                    if (command == ".readyrequired")
                    {
                        HandleReadyRequiredCommand(player, messageCommandArg);
                    }

                    if (command == ".restore")
                    {
                        HandleRestoreCommand(player, messageCommandArg);
                    }
                    if (command == ".admin")
                    {
                        HandleAdminCallCommand(player, messageCommandArg);
                    }
                    if (command == ".asay")
                    {
                        if (IsPlayerAdmin(player, "css_asay", "@css/chat"))
                        {
                            if (messageCommandArg != "")
                            {
                                Server.PrintToChatAll($"{adminChatPrefix} {messageCommandArg}");
                            }
                            else
                            {
                                // ReplyToUserCommand(player, "Usage: .asay <message>");
                                ReplyToUserCommand(
                                    player,
                                    Localizer["matchzy.cc.usage", ".asay <message>"]
                                );
                            }
                        }
                        else
                        {
                            SendPlayerNotAdminMessage(player);
                        }
                    }
                    if (command == ".savenade" || command == ".sn")
                    {
                        HandleSaveNadeCommand(player, messageCommandArg);
                    }
                    if (command == ".delnade" || command == ".dn")
                    {
                        HandleDeleteNadeCommand(player, messageCommandArg);
                    }
                    if (command == ".deletenade")
                    {
                        HandleDeleteNadeCommand(player, messageCommandArg);
                    }
                    if (command == ".importnade" || command == ".in")
                    {
                        HandleImportNadeCommand(player, messageCommandArg);
                    }
                    if (command == ".listnades" || command == ".lin")
                    {
                        HandleListNadesCommand(player, messageCommandArg);
                    }
                    if (command == ".loadnade" || command == ".ln")
                    {
                        HandleLoadNadeCommand(player, messageCommandArg);
                    }
                    if (command == ".spawn")
                    {
                        HandleSpawnCommand(player, messageCommandArg, player.TeamNum, "spawn");
                    }
                    if (command == ".ctspawn" || command == ".cts")
                    {
                        HandleSpawnCommand(
                            player,
                            messageCommandArg,
                            (byte)CsTeam.CounterTerrorist,
                            "ctspawn"
                        );
                    }
                    if (command == ".tspawn" || command == ".ts")
                    {
                        HandleSpawnCommand(
                            player,
                            messageCommandArg,
                            (byte)CsTeam.Terrorist,
                            "tspawn"
                        );
                    }
                    if (command == ".team1")
                    {
                        HandleTeamNameChangeCommand(player, messageCommandArg, 1);
                    }
                    if (command == ".team2")
                    {
                        HandleTeamNameChangeCommand(player, messageCommandArg, 2);
                    }
                    if (command == ".rcon")
                    {
                        if (IsPlayerAdmin(player, "css_rcon", "@css/rcon"))
                        {
                            Server.ExecuteCommand(messageCommandArg);
                            ReplyToUserCommand(player, "Command sent successfully!");
                        }
                        else
                        {
                            SendPlayerNotAdminMessage(player);
                        }
                    }
                    if (command == ".coach")
                    {
                        HandleCoachCommand(player, messageCommandArg);
                    }
                    if (command == ".ban")
                    {
                        HandeMapBanCommand(player, messageCommandArg);
                    }
                    if (command == ".pick")
                    {
                        HandeMapPickCommand(player, messageCommandArg);
                    }
                    if (command == ".back")
                    {
                        HandleBackCommand(player, messageCommandArg);
                    }
                    if (command == ".delay")
                    {
                        HandleDelayCommand(player, messageCommandArg);
                    }
                    if (command == ".throwindex")
                    {
                        HandleThrowIndexCommand(player, messageCommandArg);
                    }
                    if (command == ".throwidx")
                    {
                        HandleThrowIndexCommand(player, messageCommandArg);
                    }

                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerBlind>(
                (@event, info) =>
                {
                    CCSPlayerController? player = @event.Userid;
                    CCSPlayerController? attacker = @event.Attacker;
                    if (!isPractice)
                        return HookResult.Continue;

                    if (!IsPlayerValid(player) || !IsPlayerValid(attacker))
                        return HookResult.Continue;

                    if (attacker!.IsValid)
                    {
                        double roundedBlindDuration = Math.Round(@event.BlindDuration, 2);
                        PrintToPlayerChat(
                            attacker,
                            Localizer[
                                "matchzy.pracc.blind",
                                player!.PlayerName,
                                roundedBlindDuration
                            ]
                        );
                    }
                    var userId = player!.UserId;
                    if (userId != null && noFlashList.Contains((int)userId))
                    {
                        Server.NextFrame(() => KillFlashEffect(player));
                    }

                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventSmokegrenadeDetonate>(EventSmokegrenadeDetonateHandler);
            RegisterEventHandler<EventFlashbangDetonate>(EventFlashbangDetonateHandler);
            RegisterEventHandler<EventHegrenadeDetonate>(EventHegrenadeDetonateHandler);
            RegisterEventHandler<EventMolotovDetonate>(EventMolotovDetonateHandler);
            RegisterEventHandler<EventDecoyStarted>(EventDecoyDetonateHandler);

            Console.WriteLine(
                $"[{ModuleName} {ModuleVersion} LOADED] IGL-MatchZy by Ibex Gaming League (https://github.com/IbexGaming) & WD- (https://github.com/shobhit-pathak/)"
            );
        }

        public override void Unload(bool hotReload)
        {
            eventQueue.Writer.TryComplete();
        }
    }
}
