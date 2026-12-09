using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Events;

namespace MatchZy
{
    public partial class MatchZy
    {
        public bool isDemoPlayerChatHidden = false;

        /// <summary>
        /// Registers the player_chat hook that keeps chat events out of GOTV and demos.
        /// The hook is always registered; <see cref="isDemoPlayerChatHidden"/> decides whether it acts.
        /// Call once from <c>Load()</c>.
        /// </summary>
        private void RegisterDemoChatPrivacyHooks()
        {
            RegisterEventHandler<EventPlayerChat>(OnPlayerChatDontBroadcast, HookMode.Pre);
        }

        /// <summary>
        /// Marks player_chat as server-only when <see cref="isDemoPlayerChatHidden"/> is set, so its
        /// text (including team-only chat) is not sent to clients or written into demos.
        /// MatchZy's own player_chat handler (chat commands) still runs.
        /// </summary>
        /// <param name="event">The chat game event.</param>
        /// <param name="info">Event info; <c>DontBroadcast</c> suppresses networking.</param>
        /// <returns><see cref="HookResult.Continue"/> so server-side handlers still fire.</returns>
        private HookResult OnPlayerChatDontBroadcast(EventPlayerChat @event, GameEventInfo info)
        {
            if (isDemoPlayerChatHidden)
                info.DontBroadcast = true;

            return HookResult.Continue;
        }

        /// <summary>
        /// Server-only convar that toggles hiding player_chat events from GOTV and demos.
        /// Accepts true/false or 1/0; any other value leaves the setting unchanged.
        /// </summary>
        /// <param name="player">Caller; ignored unless the server console sent it.</param>
        /// <param name="command">Command info holding the new value.</param>
        [ConsoleCommand(
            "matchzy_demo_hide_player_chat",
            "Whether to keep player_chat events (all and team chat) out of GOTV and recorded demos. Default value: false"
        )]
        public void MatchZyDemoHidePlayerChat(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            switch (command.ArgString.Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                    isDemoPlayerChatHidden = true;
                    break;
                case "false":
                case "0":
                    isDemoPlayerChatHidden = false;
                    break;
            }
        }
    }
}
