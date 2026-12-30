
using Steamworks;

namespace ONI_Together
{
	internal class STRINGS
	{
		public class UI
		{
			public class CONFIGURATION
			{
				public class HEADERS
				{
					public static LocString A_HOST_SETTINGS = "Host Settings";
					public static LocString B_CLIENT_SETTINGS = "Client Settings";
					public static LocString C_NETWORK_SETTINGS = "General Network Settings";
                    public static LocString D_CURSOR_SETTINGS = "Cursor Settings";
					public static LocString E_MISC_SETTINGS = "Misc Settings";

					// Additional lobby options header
                    public static LocString SERVER_SETTINGS = "Server Settings";
                }

                public class TITLES
                {
                    public class HOST_SETTINGS
                    {
                        public static LocString MAX_MESSAGES_PER_POLL = "Max Messages Per Poll";
						public static LocString SAVE_FILE_TRANSFER_CHUNK = "Save Chunk Size (KB)";

						public class SERVER_SETTINGS
						{
							public static LocString HARD_SYNC_CYCLE_INTERVAL = "Hard Sync Interval (Cycles)";
							public static LocString TIMEOUT_SECONDS = "Connection Timeout (seconds)";
							public static LocString PAUSE_SIM_ON_PLAYER_DISCONNECT = "Pause Simulation On Player Disconnect";
							public static LocString SERVER_TICK_RATE = "Server Tick Rate";
						}
                    }

                    public class CLIENT_SETTINGS
                    {
                        public static LocString MAX_MESSAGES_PER_POLL = "Max Messages Per Poll";
                        public static LocString TIMEOUT_SECONDS = "Connection Timeout (seconds)";
                    }

					public class NETWORK_SETTINGS
					{
						public static LocString ENABLE_PACKET_QUEUE = "Enable Packet Queue";
						public static LocString MAX_PACKETS_PER_SECOND = "Max Packets Per Second";
                        public static LocString BYPASS_PROTOCOL_CHECKS = "Bypass Protocol Checks";
                    }

                    public class CURSOR_SETTINGS
                    {
						public static LocString RANDOM_COLOR = "Use Random Color";
						public static LocString CURSOR_COLOR = "Cursor Color";
                    }

                    public class MISC_SETTINGS
                    {
                        public static LocString PUFT_LOADINGSCREEN = "Use Puft Loading Icon";
                        public static LocString LOADINGSCREEN_COLOR = "Use Custom Loading Screen Color";
                        public static LocString USE_DISCORD_RICH_PRESENCE = "Use Discord Rich Presence";
                        public static LocString USE_STEAM_RICH_PRESENCE = "Use Steam Rich Presence";
                    }

                    public class LAN_SETTINGS
                    {
                        public static LocString LAN_TRANSPORT = "Lan Transport";
                        public static LocString LAN_DISPLAY_NAME = "Display Name";
                    }
                }

                public class TOOLTIPS
                {
                    public class HOST_SETTINGS
                    {
                        public static LocString MAX_MESSAGES_PER_POLL = "STEAMWORKS ONLY:\nMaximum number of incoming Steam networking messages processed per poll tick on the server.\nHigher values reduce latency spikes under heavy traffic but may increase CPU usage per frame.\nLower values improve frame stability but can increase message backlog and delay processing during bursts.\n\nRecommended range: 32–128 (default: 128)";
						public static LocString SAVE_FILE_TRANSFER_CHUNK = "Size (in kilobytes) of each data chunk used when transferring save files over the network.\nSmaller values reduce bandwidth spikes and improve reliability on unstable connections but increase transfer time due to more packets.\nLarger values speed up transfers but may cause higher bandwidth bursts or fragmentation.\n\nRecommended range: 16–256 KB (default: 256 KB).";

                        public class SERVER_SETTINGS
                        {
                            public static LocString HARD_SYNC_CYCLE_INTERVAL = "How often the host automatically performs a hard sync, measured in cycles.\n0 disables automatic hard syncs, 1 means every cycle, and 3 means every third cycle.\n\nAny hard sync, including a manual one, resets the countdown.\nAutomatic hard syncs do not use up your one manual hard sync per cycle.";
                            public static LocString TIMEOUT_SECONDS = "How long the server waits (in seconds) for a response from a connecting or loading client before timing out.\nIncrease this if your friends take a long time to load into the game.\n\nMinimum: 30. (default: 30)";
                            public static LocString PAUSE_SIM_ON_PLAYER_DISCONNECT = "Automatically pauses the simulation when a player disconnects from the server.";
                            public static LocString SERVER_TICK_RATE = "How many times per second the server processes incoming network messages.\nHigher values reduce latency but increase CPU and bandwidth usage.\n\nRange: 20–128 TPS (default: 60)";
                        }
                    }

                    public class CLIENT_SETTINGS
                    {
						public static LocString MAX_MESSAGES_PER_POLL = "STEAMWORKS ONLY:\nMaximum number of incoming Steam networking messages processed per poll tick on the client.\nHigher values reduce input and state update latency under heavy network load but may increase per-frame CPU usage.\nLower values improve frame stability but can cause message backlog and delayed processing during traffic spikes.\n\nRecommended range: 8–64 (default: 16)";
						public static LocString TIMEOUT_SECONDS = "How long the client waits (in seconds) for a response from the server before timing out.\nIncrease this if you are timing out while trying to connect.\n\nMinimum: 30. (default: 30)";

                    }

                    public class NETWORK_SETTINGS
                    {
                        public static LocString ENABLE_PACKET_QUEUE = "When enabled, outgoing packets are queued and sent at a limited rate per frame to prevent network saturation.\nWhen disabled, all packets are sent immediately without throttling.";
                        public static LocString MAX_PACKETS_PER_SECOND = "Maximum number of packets to send per second per connection when the packet queue is enabled.\nExcess packets are buffered and sent in subsequent frames.\n\nRanges: (500 - 1000)";
                        public static LocString BYPASS_PROTOCOL_CHECKS = "Ignores protocol version, packet registry fingerprint, and mod version mismatches during connection handshake.\n\nUse this only for cross-platform testing between Debug and Release builds.";
                    }

                    public class CURSOR_SETTINGS
                    {
						public static LocString RANDOM_COLOR = "Select a random color for your cursor during online sessions.";
						public static LocString CURSOR_COLOR = "The color of your player cursor for yourself during an online session\n(visible to other players in the session)";
                    }

                    public class MISC_SETTINGS
                    {
						public static LocString PUFT_LOADINGSCREEN = "Override the loading icon with a Puft.";
						public static LocString LOADINGSCREEN_COLOR = "Override the purple background of the loading screen with turquoise.";
						public static LocString USE_DISCORD_RICH_PRESENCE = "Enables Discord Rich Presence integration, showing your current game state (colony name, cycle, asteroid) on your Discord profile.";
						public static LocString USE_STEAM_RICH_PRESENCE = "Shows your colony name, cycle, Duplicant count, role and asteroid as your Steam status, and lets friends join from the Steam friends list.";
                    }

                    public class LAN_SETTINGS
                    {
                        public static LocString LAN_TRANSPORT = "Which network library is used for LAN games.\n\nLiteNetLib is the modern default transport. Other transports can be installed as separate custom transport mods.";
                        public static LocString LAN_DISPLAY_NAME = "The name shown to other players in chat, on your cursor, and in lobby listings.\nUsed by every transport. Leave empty to default to 'Player <id>'.";
                    }
                }
            }
			
            public class PROTOCOL
            {
                public static LocString NO_METADATA = "Peer is running a build without protocol metadata.";
                public static LocString PROTOCOL_MISMATCH = "Protocol mismatch. Host={0}, Peer={1}.";
                public static LocString PACKET_REGISTRY_MISMATCH = "Packet registry mismatch. Host={0}, Peer={1}.";
                public static LocString MOD_VERSION_MISMATCH = "Mod version mismatch. Host={0}, Peer={1}.";
                public static LocString INCOMPATIBLE = "Peer is running an incompatible build.";

				public class VALIDATION
				{
					public static LocString TITLE = "Protocol mismatch";
					public static LocString NO_METADATA = "The host is running a build without protocol metadata. Update both peers to the same build.";
					public static LocString REJECTED = "The host rejected this client due to an incompatible network protocol.";
					public static LocString PROTOCOL_MISMATCH = "Host protocol={0}, client protocol={1}.";
                    public static LocString FINGERPRINT_MISMATCH = "Host packet fingerprint={0}, client fingerprint={1}.";
                }
            }

            public class SERVERBROWSER
			{
				public static LocString MULTIPLAYER_SESSION_TITLE = "Multiplayer Session";
				public static LocString LOBBY_CODE = "Lobby Code:";
				public static LocString COPY = "Copy";
				public static LocString COPIED = "Copied!";
				public static LocString CONNECTED_PLAYERS = "Connected Players: {0}";
				public static LocString TITLE = "Public Lobby Browser";


				public class HEADERS
				{
					public static LocString COLONY = "Colony";
					public static LocString HOST = "Host";
					public static LocString PLAYERS = "Players";
					public static LocString CYCLE = "Cycle";
					public static LocString DUPES = "Dupes";
					public static LocString PING = "Ping";
				}

				public static LocString JOIN_BY_CODE = "Join by Code";
				public static LocString BACK = "Back";
				public static LocString LOADING_LOBBIES = "Loading Lobbies...";
				public static LocString NO_PUBLIC_LOBBIES_FOUND = "No public lobbies found. Try hosting your own!";
				public static LocString FOUND_X_LOBBIES = "Found {0} joinable lobby(s)";
				public static LocString JOIN_BUTTON = "Join";
				public static LocString FRIEND_ONLY = "Friends Only";
				public static LocString PASSWORD_REQUIRED = "Password Required";
				public static LocString PASSWORD_INCORRECT = "Incorrect password";
				public static LocString CANCEL = "Cancel";
				public static LocString REFRESH = "Refresh";
				public static LocString SEARCH = "{0} Search...";
			}

			public class MODCOMPATIBILITY
			{
				public class MANAGER
				{
					public static LocString WARNING_MOD_HASH_MISMATCH = "Mod hash mismatch - possible mod order difference";
					public static LocString MISSING_MODS = "{0} missing mods";
					public static LocString EXTRA_MODS = "{0} extra mods";
					public static LocString VERSION_MISMATCHES = "{0} version mismatches";
					public static LocString MOD_INCOMPATIBILITY = "Mod incompatibility: {0}";
				}

				public class COMPATIBILITYDIALOG
				{
					public static LocString HEADER_TITLE = "Mod Compatibility Error";
					public static LocString HEADER_TITLE_ERROR = "Mod Compatibility Error: {0}";
					public static LocString DISABLE_MODS = "DISABLED MODS (enable these):";
					public static LocString MISSING_MODS = "MISSING MODS (install these):";
					public static LocString EXTRA_MODS = "EXTRA MODS (disable these):";
					public static LocString VERSION_MISMATCHES = "VERSION MISMATCHES (update these):";
					public static LocString YOU_HAVE_EXTRA_MODS_ALLOWED = "You have extra mods (this is allowed):";
					public static LocString EXTRA_MODS_YOU_HAVE = "EXTRA MODS (you have these):";
					public static LocString ENSURE_HOST_CONFIG = "Please ensure your mods match the host's configuration.";

					public static LocString BUTTON_INSTALL = "Install";
					public static LocString BUTTON_INSTALL_ALL = "Install All";
					public static LocString BUTTON_VIEW = "View";
					public static LocString BUTTON_UPDATE = "Update";
					public static LocString BUTTON_OK = "Ok";
					public static LocString BUTTON_ENABLE = "Enable";
					public static LocString BUTTON_ENABLE_ALL = "Enable All";
					public static LocString BUTTON_CLOSE = "Close";

					public static LocString INSTRUCTIONS = "Install/disable the required mods, then try connecting again.";
					public static LocString CONNECTION_ALLOWED = "Connection allowed. Your extra mods shouldn't cause issues.";

					public static LocString CONNECTION_ALLOWED_HEADER = "Connection Allowed";

					public static LocString YOU_HAVE_EXTRA_MODS = "You have {0} extra mod(s) that the host doesn't have.";
					public static LocString ALLOWED_SHOULDNT_CAUSE_ISSUES = "This is allowed and shouldn't cause issues.";
					public static LocString YOUR_EXTRA_MODS = "Your extra mods:";
					public static LocString MOD_ENTRY = "• {0}";

					public static LocString MODS_ENABLED_SUCCESSFULLY = "Mods enabled successfully!\nPlease restart the game for changes to take effect.";
					public static LocString ALL_MODS_ENABLED = "All mods have been enabled!";
					public static LocString RESTART = "Close this window to restart the game and apply changes.";
					public static LocString MODS_CHANGED = "Mods have been enabled. Close this window to restart the game.";

					public static LocString INSTALL_DISABLE_RECONNECT = "Install/disable mods, then reconnect.\nPress ESC to close.";
				}

				public class COMPATIBILITYRESULT
				{
					public static LocString APPROVED = "Approved";
					public static LocString APPROVED_EXTRA = "Compatible (client has {0} extra mod(s))";
					public static LocString APPROVED_COMPATIBLE = "Compatible";
					public static LocString REJECT_NOT_A_HOST = "Internal error: not a host";
					public static LocString REJECT_GAME_VERSION_MISMATCH = "Game version mismatch: Host={0}, Client={1}";
					public static LocString COMPATIBILITY_ISCOMPATIBLE = "Compatible: {0}";
					public static LocString COMPATIBILITY_INCOMPATIBLE = "Incompatible: {0} ({1})";
					public static LocString COMPATIBILITY_MISSING = "{0} missing";
					public static LocString COMPATIBILITY_EXTRA = "{0} extra";
					public static LocString COMPATIBILITY_MISMATCH = "{0} version mismatches";
					public static LocString REJECT_VERIFICATION_ERROR = "Verification error: {0}";
				}

			}
			public class HOSTLOBBYCONFIGSCREEN
			{
				public static LocString HOST_LOBBY_SETTINGS = "Host Lobby Settings";
				public static LocString LOBBY_VISIBILITY = "Lobby Visibility:";
				public static LocString LOBBY_VISIBILITY_PUBLIC = "Public";
				public static LocString LOBBY_VISIBILITY_FRIENDSONLY = "Friends Only";
				public static LocString PASSWORD_TITLE = "Password (optional):";
				public static LocString PASSWORD_NOTE = "Leave empty for no password";
				public static LocString CONTINUE = "Continue";
				public static LocString CANCEL = "Cancel";
				public static LocString LOBBY_SIZE = "Lobby Size:";
			}

			public class JOINBYDIALOGMENU
			{
				public static LocString JOIN_BY_CODE = "Join By Code";
				public static LocString ENTER_LOBBY_CODE = "Enter Lobby Code:";
				public static LocString DEFAULT_CODE = "XXXX-XXXX";
				public static LocString PASSWORD_REQUIRED = "Password Required:";
				public static LocString ENTER_PASSWORD = "Enter password";
				public static LocString JOIN = "Join";
				public static LocString CANCEL = "Cancel";

				public static LocString ERR_ENTER_CODE = "Please enter a lobby code";
				public static LocString ERR_INVALID_CODE = "Invalid lobby code format";
				public static LocString ERR_PARSE_CODE_FAILED = "Could not parse lobby code";

				public static LocString CHECKING_LOBBY = "Checking lobby...";
				public static LocString LOBBY_REQUIRES_PASSWORD = "This lobby requires a password";

				public static LocString VALIDATE_ENTER_PASSWORD = "Please enter the password";
				public static LocString VALIDATE_ERR_INCORRECT_PASSWORD = "Incorrect password";

				public static LocString JOINING = "Joining...";
			}

			// Main Menu multiplayer menu
			public class MULTIPLAYERMENU
			{
				public static LocString TITLE = "Multiplayer";
				public static LocString HOST_WORLD = "Host World";
				public static LocString HOST_WORLD_FLAVOR = "Select a save to host";
				public static LocString BROWSE_LOBBIES = "Browse Lobbies";
				public static LocString BROWSE_LOBBIES_FLAVOR = "Find public games to join";
				public static LocString JOIN_BY_CODE = "Join by code";
				public static LocString JOIN_BY_CODE_FLAVOR = "Enter a lobby code";
				public static LocString JOIN_BY_STEAM = "Join via Steam";
				public static LocString JOIN_BY_STEAM_FLAVOR = "Find friends playing";
				public static LocString BACK = "Back";
			}

			public class MAINMENU
			{
				public static LocString JOINGAME = "JOIN GAME";
				public static LocString DISCORD_INFO = "Join ONI Together\non Discord";

				public class MULTIPLAYER
				{
					public static LocString LABEL = "MULTIPLAYER";
				}
			}
			public class PAUSESCREEN
			{
				public class MULTIPLAYER
				{
					public static LocString LABEL = "Multiplayer";
				}

				//maybe add tooltips to these later in some way?
				public class HOSTGAME
				{
					public static LocString LABEL = "Host Game";
					//e.g:
					//public static LocString TOOLTIP = "Host your current game as a multiplayer session";
				}
				public class INVITE
				{
					public static LocString LABEL = "Invite Friends";
				}
				public class DOHARDSYNC
				{
					public static LocString LABEL = "Perform Hard Sync";
				}
				public class HARDSYNCNOTAVAILABLE
				{
					public static LocString LABEL = "Already hard synced this cycle!";
				}
				public class ENDSESSION
				{
					public static LocString LABEL = "End Session";
				}
				public class LEAVESESSION
				{
					public static LocString LABEL = "Leave Session";
				}
			}
			public class MP_PLAYERLIST
			{
				public static LocString TITLE = "Players";
				public static LocString YOU = " (you)";
				public static LocString JUMP = "Jump to";
				public static LocString NO_POSITION = "Position unknown";

				public class TOPBAR
				{
					public static LocString TOOLTIP = "Show the players in this session and jump to where they are.";
				}
			}
			public class MP_CHATWINDOW
			{
				public static LocString CHAT_INITIALIZED = "Chat initialized.";
				public static LocString CHAT_CLIENT_REJECTED = "<color=red>{0} was rejected due to mod incompatibility: {1}</color>";
				public static LocString CHAT_CLIENT_JOINED = "<b>{0}</b> joined the game.";
				public static LocString CHAT_CLIENT_LEFT = "<b>{0}</b> left the game.";
				public static LocString CHAT_CLIENT_FAILED = "<color=red>{0} failed to connect to the server.</color>";

                public static LocString CHAT_SERVER_STARTED = "Started server over <b>{0}</b>";
				public static LocString CHAT_SERVER_STOPPED = "Stopped <b>{0}</b> server";

                public class RESIZE
				{
					public static LocString EXPAND = "Chat (+)";
					public static LocString RETRACT = "Chat (-)";
				}
			}
			public class MP_OVERLAY
			{
				public class HOST
				{
					public static LocString STARTINGHOSTING = "Hosting game...";
					public static LocString SEND_SAVE_FILE = "Sending save file to a client!\nPlease wait...";
                }

				public class CLIENT
				{
					public static LocString DOWNLOADING_GAME = "Downloading world: {0}%";
					public static LocString DEFAULT_LOST_CONNECTION = "";
					public static LocString MENU_LOST_CONNECTION = "Connection to the host was lost!";
                    public static LocString LOST_CONNECTION = "Connection to the host was lost: {0}\n{1}";

					public class RELAY
					{
						public static LocString RESTART_IN = "The server restarts in {0} min. The colony is saved first.";
						public static LocString LOADING_COLONY = "You are hosting for the dedicated server.\nDownloading its colony...";
						public static LocString HOST_LOST = "The host left.\nAnother player is taking over, please wait...";
						public static LocString WAITING_FOR_PLAYERS = "Waiting for the other players to load the world...";
						public static LocString NO_COLONY = "The dedicated server has no colony yet.\nStart the server once with --save <file.sav>.";
						public static LocString VERSION_MISMATCH = "The dedicated server uses relay protocol {0}, this mod uses {1}.\nUpdate the older one.";

						public class MODS
						{
							public static LocString TITLE = "Mod Differences Detected!";
							public static LocString TEXT = "The colony of this dedicated server uses different mods than you.";
							public static LocString ENABLE = "Will be enabled:\n{0}";
							public static LocString UNAVAILABLE = "Missing, install them yourself:\n{0}";
							public static LocString DISABLE = "Will be disabled:\n{0}";
							public static LocString MORE = "... and {0} more";
							public static LocString SYNC = "Synchronize and restart";
							public static LocString WORKSHOP = "Will be subscribed in the Workshop:\n{0}";
							public static LocString FROM_SERVER = "Downloaded from the server:\n{0}";
							public static LocString DOWNLOAD = "Download, synchronize and restart";
							public static LocString DOWNLOAD_TITLE = "Mods from the server";
							public static LocString DOWNLOAD_WARNING = "The owner of this server uploaded these mods, the game downloads them from the server:\n{0}\n\nMods run code on your PC. Only download them if you trust the owner of this server.";
							public static LocString DOWNLOAD_YES = "I trust them, download";
							public static LocString DOWNLOADING = "Downloading mods from the server...";
							public static LocString DOWNLOAD_FAILED = "The mods could not be downloaded from the server.";
							public static LocString NOT_SENT = "The server did not send the mods. Maybe its owner removed them.";
							public static LocString JOIN_ANYWAY = "Join anyway";
							public static LocString ONLY_REQUIRED = "Only the required mods";
							public static LocString OPTIONAL = " (optional)";
							public static LocString SAVE_FAILED = "The game could not save the list of mods.\nCheck that the folder Documents/Klei/OxygenNotIncluded/mods can be written to.";
							public static LocString CANCEL = "Cancel";
						}

						public class SERVERS
						{
							public static LocString TITLE = "Dedicated Servers";
							public static LocString NONE = "No server added yet.";
							public static LocString CARD = "{0} / {1} players   {2}";
							public static LocString NO_COLONY = "No colony";
							public static LocString ONLINE = "online";
							public static LocString OFFLINE = "not reachable";
							public static LocString ASKING = "connecting...";
							public static LocString JOIN = "Join";
							public static LocString REMOVE = "Remove";
							public static LocString REMOVE_TITLE = "Remove this server?";
							public static LocString CONFIRM_REMOVE = "{0} disappears from your list. Nothing changes on the server itself, you can add it again at any time.";
							public static LocString ADD_TITLE = "Add a server";
							public static LocString ADD_HELP = "Enter the address and the port of the dedicated server. You get both from the person who runs it.";
							public static LocString ADDRESS = "Address";
							public static LocString ADDRESS_HINT = "for example 192.168.0.10 or my-server.net";
							public static LocString PORT = "Port";
							public static LocString NAME = "Name in your list (optional)";
							public static LocString NAME_HINT = "The name of the server is used if empty";
							public static LocString ADD = "Add server";
							public static LocString EDIT = "Edit";
							public static LocString EDIT_TITLE = "Edit this server";
							public static LocString SAVE = "Save";
							public static LocString LOST = "All duplicants are dead. Load a stored colony or a backup under Saves, or upload a new colony.";
							public static LocString INVALID_ADDRESS = "Enter an address and a port from 1 to 65535.";
							public static LocString NOT_REACHABLE = "The server cannot be reached, or the connection was lost.";
							public static LocString OFFLINE_TITLE = "The server does not answer";
							public static LocString OFFLINE_HELP = "Check that the server runs, that address and port are right and that the port is open for UDP. It is asked again every 10 seconds.";
							public static LocString TILE_COLONY = "Colony";
							public static LocString TILE_CYCLE = "Cycle";
							public static LocString TILE_DUPLICANTS = "Duplicants";
							public static LocString TILE_HOST = "Host";
							public static LocString TILE_MODS = "Mods";
							public static LocString NOBODY = "nobody";
							public static LocString LOGIN_TITLE = "Manage this server";
							public static LocString LOGIN_HELP = "Log in with the admin password to change settings, saves, players and mods. You do not need it to join.";
							public static LocString NO_PASSWORD_HELP = "This server has no admin password yet. Set one on the server with the console command adminpassword.";
							public static LocString TAB_OVERVIEW = "Overview";
							public static LocString TAB_SAVES = "Saves";
							public static LocString TAB_MODS = "Mods";
							public static LocString NO_HOST_HELP = "Nobody plays right now. The colony goes on when the next player joins.";
							public static LocString STOP_TITLE = "Stop the server";
							public static LocString STOP_HELP = "Saves the colony and ends the server program.";
							public static LocString STOP = "Save and stop";
							public static LocString LOGOUT_TITLE = "Log out";
							public static LocString LOGOUT_HELP = "The admin password is not stored on this PC.";
							public static LocString LOGOUT = "Log out";
							public static LocString UPLOAD_SAVE = "Upload a save";
							public static LocString CURRENT = "Played now";
							public static LocString CURRENT_INFO = "cycle {0}, {1} duplicants";
							public static LocString NO_COLONY_HELP = "Upload a save and load it.";
							public static LocString LIBRARY = "Stored colonies";
							public static LocString LIBRARY_EMPTY = "Nothing stored yet";
							public static LocString SAVE_INFO = "cycle {0}   {1:0.0} MB   {2}";
							public static LocString BACKUPS = "Backups";
							public static LocString BACKUPS_EMPTY = "No backups yet";
							public static LocString BACKUP_INFO = "cycle {0}   {1}";
							public static LocString BACKUP_AUTO = "automatic backup";
							public static LocString BACKUP_CHANGE = "before a change";
							public static LocString LOAD = "Load";
							public static LocString LOAD_TITLE = "Load {0} on the server?";
							public static LocString LOAD_YES = "Load colony";
							public static LocString CONFIRM_LOAD = "Everyone is disconnected and can join again.\nThe colony played now is not lost: its last save is kept in the stored colonies.";
							public static LocString RESTORE_TITLE = "Restore this backup?";
							public static LocString DELETE = "Delete";
							public static LocString DELETE_TITLE = "Delete {0}?";
							public static LocString CONFIRM_DELETE = "The save is deleted from the server. This cannot be undone.";
							public static LocString DOWNLOAD = "Download";
							public static LocString KEEP = "Keep a copy";
							public static LocString KEPT = "A copy of the last save is in the stored colonies.";
							public static LocString UPLOAD = "Upload";
							public static LocString UPLOAD_TITLE = "Upload a save";
							public static LocString BACK = "Back";
							public static LocString LOCAL_SAVES = "On this PC";
							public static LocString CLOUD_SAVES = "Steam Cloud";
							public static LocString SEARCH = "Search...";
							public static LocString NO_SAVES = "No saves found";
							public static LocString FILE_INFO = "{0}   {1}   {2:0.0} MB";
							public static LocString AUTOSAVE = "autosave";
							public static LocString MORE_SAVES = "{0} more, use the search";
							public static LocString TRANSFER = "Transferring... {0}";
							public static LocString UPLOADED = "Uploaded. Press Load to play it.";
							public static LocString DOWNLOADED = "Saved on this PC as {0}.";
							public static LocString DOWNLOAD_FAILED = "The save could not be written to this PC.";
							public static LocString FULL = "The server stores no more saves. Delete some first.";
							public static LocString BUSY = "Another upload is running.";
							public static LocString NO_PLAYERS = "Nobody is connected";
							public static LocString IS_HOST = "Host: this PC simulates the colony";
							public static LocString PING = "Ping {0} ms";
							public static LocString UPLOAD_RATE = ", upload {0:0.0} MB/s";
							public static LocString UNNAMED = "Player {0}";
							public static LocString HOST_TITLE = "Change the host?";
							public static LocString KICK_TITLE = "Remove this player?";
							public static LocString MODS_UNKNOWN = "Not known yet";
							public static LocString MODS_UNKNOWN_HELP = "The list is set when the next host has loaded the colony.";
							public static LocString MODS_NONE = "The colony uses no mods";
							public static LocString CLEAR_MODS_TITLE = "Reset the list of required mods";
							public static LocString CLEAR_MODS_HELP = "The next save by the host sets it again.";
							public static LocString FASTEST_HOST_HELP = "A clearly better player takes over. PC, ping, packet loss and upload count.";
							public static LocString HARD_SYNC = "Hard sync interval (cycles)";
							public static LocString HARD_SYNC_HELP = "0 is off";
							public static LocString PAUSE_ON_DISCONNECT = "Pause when a player disconnects";
							public static LocString PAUSE_ON_DISCONNECT_HELP = "Not when a player only reloads the world.";
							public static LocString TICK_RATE = "Server tick rate";
							public static LocString DISCOVERY_HELP = "The server answers searches on the local network.";
							public static LocString WHITELIST = "Whitelist";
							public static LocString WHITELIST_HELP = "Only listed players can join, and they need Discord. Whoever plays now stays until they reconnect.";
							public static LocString BANNED = "Banned";
							public static LocString BANNED_HELP = "While someone is banned, everyone needs Discord to join.";
							public static LocString JOIN_PASSWORD = "Join password";
							public static LocString JOIN_PASSWORD_TITLE = "This server needs a password";
							public static LocString JOIN_PASSWORD_HELP = "You get it from the person who runs the server. It is not stored on this PC.";
							public static LocString JOIN_PASSWORD_ON = "On. Who plays now stays until they reconnect.";
							public static LocString JOIN_PASSWORD_OFF = "Off, at least 4 characters";
							public static LocString SET = "Set";
							public static LocString TURN_OFF = "Turn off";
							public static LocString PLAN = "Backups and restarts";
							public static LocString BACKUP_EVERY = "Backup every (minutes)";
							public static LocString BACKUP_EVERY_HELP = "0 is off. Only if the colony changed.";
							public static LocString BACKUP_DAYS = "Keep them for (days)";
							public static LocString BACKUP_PLAN = "scheduled backup";
							public static LocString RESTART_AT = "Restart at";
							public static LocString RESTART_AT_HELP = "Time of the server, for example 04:00, 16:00. Players are warned 10, 5 and 1 minute before. Empty is off.";
							public static LocString OTHER_VERSION = "other version";
							public static LocString OTHER_VERSION_TITLE = "The server runs, but with another version";
							public static LocString SERVER_OLDER = "The server is older than your mod. Whoever runs it has to update it.";
							public static LocString MOD_OLDER = "Your mod is older than the server. Update ONI Together.";
							public static LocString REFRESH = "Refresh";
							public static LocString MS = "{0} ms";
							public static LocString MS_OVER = "{0}+ ms";
							public static LocString PING_OFFLINE = "offline";
							public static LocString MY_SERVERS = "My servers";
							public static LocString COLONY_NAME = "Name";
							public static LocString SESSION = "Session";
							public static LocString SERVER = "Server";
							public static LocString LOBBY = "Lobby, used by whoever hosts";
							public static LocString CONNECTED = "Connected";
							public static LocString UPLOAD_HELP = "A save from this PC or Steam Cloud";
							public static LocString TPS = "{0} TPS";
							public static LocString DISCORD_USER = "{0} ({1})";
							public static LocString DISCORD_ID = "Discord ID";
							public static LocString NO_DISCORD = "no Discord";
							public static LocString ALLOW = "Allow";
							public static LocString BAN = "Ban";
							public static LocString BAN_TITLE = "Ban this player?";
							public static LocString CONFIRM_BAN = "{0} is removed now and cannot join again. From then on everyone needs Discord to join.";
							public static LocString UNBAN = "Unban";
						}

						public class ADMIN
						{
							public static LocString BUTTON = "Dedicated Server";
							public static LocString TITLE = "Dedicated Server";
							public static LocString PASSWORD_TITLE = "Admin password";
							public static LocString PASSWORD_HINT = "Enter the admin password...";
							public static LocString LOGIN = "Log in";
							public static LocString CHECKING = "Checking the password...";
							public static LocString WRONG_PASSWORD = "Wrong password";
							public static LocString LOCKED = "Too many attempts. Try again in five minutes.";
							public static LocString DISABLED = "No admin password is set on the server.";
							public static LocString COLONY = "{0}, cycle {1}, {2} duplicants";
							public static LocString SETTINGS = "Settings";
							public static LocString SERVER_NAME = "Server name";
							public static LocString MAX_PLAYERS = "Maximum players";
							public static LocString TIMEOUT = "Connection timeout (seconds)";
							public static LocString BACKUPS_KEPT = "Backups kept";
							public static LocString FASTEST_HOST = "Best PC and connection hosts";
							public static LocString DISCOVERY = "Visible on the local network";
							public static LocString MOD_CHECK_OFF = "Off";
							public static LocString MOD_CHECK_WARN = "Warn";
							public static LocString MOD_CHECK_STRICT = "Strict";
							public static LocString MOD_CHECK_OFF_DESC = "Mods are not compared";
							public static LocString MOD_CHECK_WARN_DESC = "Players may join anyway, hosts need all mods";
							public static LocString MOD_CHECK_STRICT_DESC = "Everyone needs exactly the same mods";
							public static LocString PLAYERS = "Players";
							public static LocString HOST = "{0}  (host)";
							public static LocString KICK = "Kick";
							public static LocString MAKE_HOST = "Make host";
							public static LocString CONFIRM_MOD_DELETE = "Players can no longer download it from this server.";
							public static LocString CLEAR_MODS = "Reset mod list";
							public static LocString SAVE_NOW = "Save now";
							public static LocString RESTORE = "Restore";
							public static LocString STOP = "Save and stop the server";
							public static LocString CANCEL = "Cancel";
							public static LocString CONFIRM_KICK = "Remove {0} from the server?";
							public static LocString CONFIRM_HOST = "Make {0} the host? The game pauses for a few seconds.";
							public static LocString CONFIRM_RESTORE = "Reset the colony to the save of {0}?\nEveryone is disconnected and can join again.";
							public static LocString CONFIRM_STOP = "Save the colony and stop the server?\nEveryone is disconnected. The server has to be started again by hand.";
							public static LocString CONFIRM_CLEAR = "Reset the list of required mods?\nThe next save by the host sets it again.";
							public static LocString INVALID = "The server did not accept this.";
							public static LocString NO_HOST = "Nobody is hosting right now.";
							public static LocString FAILED = "The server could not do this. See its log.";
						}

						// The mods window of a dedicated server, for its owner and for players
						public class MODS_WINDOW
						{
							public static LocString TITLE = "Mods on {0}";
							public static LocString OPEN = "Mods";
							public static LocString OPEN_TITLE = "Mods of this server";
							public static LocString OPEN_HELP = "See which mods you need before you join.";
							public static LocString ON_SERVER = "On this server";
							public static LocString ON_SERVER_HELP = "Required: every player needs it, also when the host changes. Optional: follows the mod check above. Ignore: never checked. Uploaded mods can be downloaded by players who lack them while \"Players can download it\" is on.";
							public static LocString REQUIRED = "Required";
							public static LocString OPTIONAL = "Optional";
							public static LocString IGNORE = "Ignore";
							public static LocString OFFER = "Players can download it";
							public static LocString WORKSHOP = "Workshop";
							public static LocString LOCAL = "Local file";
							public static LocString ON_SERVER_SIZE = "{0:0.0} MB on the server";
							public static LocString NOT_UPLOADED = "not uploaded";
							public static LocString NOT_OFFERED = "uploaded, players cannot download it";
							public static LocString OUTDATED = "<color=#F0C766>Newer in the Workshop</color>";
							public static LocString SAVE_NEEDS = "<color=#F0A3A3>The save uses it, players cannot download it</color>";
							public static LocString UPDATE = "Update";
							public static LocString YOUR_MODS = "Your mods";
							public static LocString YOUR_MODS_HELP = "All installed mods, also turned off ones. Only upload mods you may share.";
							public static LocString ALL = "All";
							public static LocString ENABLED = "Enabled";
							public static LocString NOT_ON_SERVER = "Not on server";
							public static LocString DISABLED = "turned off";
							public static LocString ON_SERVER_TAG = "On server";
							public static LocString SELECTED = "{0} selected";
							public static LocString UPLOAD_SELECTED = "Upload {0}";
							public static LocString UPLOADING = "Uploading {0}, {1} more after it";
							public static LocString MORE = "{0} more, search to find them";
							public static LocString NO_MATCH = "No mod matches";
							public static LocString UPLOAD_IN_MENU = "Mods are uploaded from the server list in the main menu.";
							public static LocString PLAYER_HELP = "Missing mods come from this server when you join. A mod that is not on the Workshop was uploaded by the server owner: only take it if you trust them.";
							public static LocString LOADING = "Asking the server...";
							public static LocString NO_ANSWER = "The server did not answer.";
							public static LocString PASSWORD_HELP = "This server has a join password. Enter it to see its mods.";
							public static LocString SHOW = "Show";
							public static LocString REQUIRED_FILTER = "Required";
							public static LocString MISSING = "Missing";
							public static LocString HAVE = "<color=#68C480>You have it</color>";
							public static LocString TURN_ON = "<color=#68C480>You have it, it is turned on when you join</color>";
							public static LocString FROM_SERVER = "Downloaded from the server when you join ({0:0.0} MB)";
							public static LocString FROM_WORKSHOP = "Subscribed in the Workshop when you join";
							public static LocString GET_YOURSELF = "<color=#F0A3A3>Not on this server, get it yourself</color>";
							public static LocString VIEW_WORKSHOP = "View on Workshop";
							public static LocString NOT_WORKSHOP = "Not on the Workshop";
							public static LocString ALL_THERE = "You have every mod";
							public static LocString MISSING_COUNT = "{0} missing";
							public static LocString CHECK_OFF = "This server does not check mods.";
						}

						public class REJECT
						{
							public static LocString SERVER_FULL = "The server is full.";
							public static LocString HOST_LOADING = "The host is loading the colony.\nTry again in a minute.";
							public static LocString ENABLE_SPACED_OUT = "This server's colony is a Spaced Out! colony.\nEnable Spaced Out! in the game's DLC settings, then join again.";
							public static LocString NEEDS_SPACED_OUT = "This server's colony needs Spaced Out!, which your game does not own.";
							public static LocString DISABLE_SPACED_OUT = "This server's colony is a base game colony.\nDisable Spaced Out! in the game's DLC settings, then join again.";
							public static LocString MISSING_DLC = "This server's colony needs DLC your game does not own:\n{0}";
							public static LocString MODS = "Your mods differ from this server's colony:\n{0}";
							public static LocString KICKED = "You were removed from the server.";
							public static LocString RESTORED = "The colony was reset to an earlier save.\nJoin again.";
							public static LocString SERVER_STOPPED = "The server was stopped.";
							public static LocString JOIN_PASSWORD = "This server needs a join password, or it was wrong.\nJoin through Multiplayer, Dedicated Servers and enter it there.";
							public static LocString JOIN_LOCKED = "Too many wrong passwords.\nTry again in five minutes.";
							public static LocString RESTARTING = "The server restarts.\nJoin again in a minute.";
							public static LocString BANNED = "You are banned from this server.";
							public static LocString NOT_WHITELISTED = "You are not on the whitelist of this server.\nAsk its admin to add your Discord ID.";
							public static LocString NEEDS_DISCORD = "This server needs your Discord account.\nStart Discord, turn Rich Presence on in the mod settings, wait a few seconds and join again.";
							public static LocString VERSION = "Your ONI Together version does not fit this server.\nUpdate the older one.";
						}
					}

					public class STEAMWORKS
					{
						public static LocString HOST_DISCONNECTED = "Host disconnected";
                        public static LocString HOST_DISCONNECTED_DESC = "The host has ended the game or returned to the menu.";

						public static LocString LOCAL_PROBLEM = "Connection lost";
                        public static LocString LOCAL_PROBLEM_DESC = "A network error occurred or the connection timed out.";

                        public static LocString KICKED = "Kicked from server";
                        public static LocString KICKED_DESC = "You were removed from the session.";

                        public static LocString UNKNOWN = "Disconnected";
                        public static LocString UNKNOWN_DESC = "An unknown network error occurred.";
                    }

                    public class LITENETLIB
                    {
                        public static LocString CONNECTION_FAILED = "Connection failed";
                        public static LocString CONNECTION_FAILED_DESC = "Could not establish a connection to the host.";

                        public static LocString CONNECTION_REJECTED = "Connection rejected";
                        public static LocString CONNECTION_REJECTED_DESC = "The host refused the connection.";

                        public static LocString HOST_DISCONNECTED = "Host disconnected";
                        public static LocString HOST_DISCONNECTED_DESC = "The host has closed the game or ended the session.";

                        public static LocString CONNECTION_TIMED_OUT = "Connection timed out";
                        public static LocString CONNECTION_TIMED_OUT_DESC = "Lost connection to the host. No response received.";

                        public static LocString KICKED = "Kicked from server";
                        public static LocString KICKED_DESC = "You were disconnected by the host.";

                        public static LocString UNKNOWN = "Disconnected";
                        public static LocString UNKNOWN_DESC = "Disconnected from host.";
                    }

					public static LocString MISSING_SAVE_FILE = "Downloaded save file not found.";
					public static LocString LOAD_FAILED_TITLE = "Could not join game";
					public static LocString SAVE_LOAD_FAILED = "The host's save could not be loaded. Make sure you and the host are on the same game build.";
					public static LocString CONNECTING_TO_HOST = "Connecting to {0}!";
					public static LocString WAITING_FOR_PLAYER = "Waiting for {0}...";

					public static LocString DOWNLOADING_SAVE_FILE = "Downloading Save File\n\n{0} {1}%\n({2}/{3} chunks)";
					public static LocString TCP_DOWNLOADING_SAVE_FILE = "Downloading LAN Save File\n\n{0} {1}%\n({2} remaining)";
					public static LocString DOWNLOAD_COMPLETE = "Download Complete!\n\n{0} 100%\n({1}/{2} chunks)\n\nLoading world...";

					public static LocString CONNECTION_FAILED = "Failed to connect to host.";


                    public class NETWORKINDICATORS
					{
						public static LocString DEGRADED_JITTER = "Network jitter is elevated";
                        public static LocString DEGRADED_LATENCY = "Latency is elevated";
                        public static LocString DEGRADED_PACKETLOSS = "Packet loss detected";
                        public static LocString DEGRADED_SERVERPERFORMANCE = "Server performance is reduced";

                        public static LocString BAD_JITTER = "Network jitter is very high";
                        public static LocString BAD_LATENCY = "Latency is very high";
                        public static LocString BAD_PACKETLOSS = "Severe packet loss detected";
                        public static LocString BAD_SERVERPERFORMANCE = "Server performance is critically low";
                    }

				}
				public class SYNC
				{
					public static LocString HARDSYNC_INPROGRESS = "Hard sync in progress!";
					public static LocString FINALIZING_SYNC = "All players are ready!\nPlease wait...";
					public static LocString WAITING_FOR_PLAYERS_SYNC = "Waiting for players ({0}/{1} ready)...\n";

					// New world sync menu
					public static LocString CLIENT_SYNC_PROGRESS = "Client Sync Progress";
					public static LocString CLIENT_PROGRESS = "{0}: {1} {2}%";
					public static LocString CLIENT_CHUNK_SYNC_DATA = "({0}/{1})";
					public static LocString CLIENT_SYNC_COMPLETE = "[COMPLETE]";
					public static LocString ALL_CLIENTS_SYNCED = "ALL CLIENTS SYNCHRONIZED!\nWAITING FOR THEM TO LOAD!";

					public static LocString PROGRESS_BAR_FILLED = "|";
					public static LocString PROGRESS_BAR_EMPTY = " ";
					public static LocString PROGRESS_BAR = "[{0}]";

					public class READYSTATE
					{
						public static LocString READY = "Ready";
						public static LocString UNREADY = "Loading";
						public static LocString UNKNOWN = "Unknown";
					}

					public class DLCSYNC
					{
						public static LocString WRONGDLC_BASEGAME = "Server requires Spaced Out, cannot join without SpacedOut active!";
						public static LocString WRONGDLC_SPACEDOUT = "Server requires Base Game, cannot join with Spaced Out active!";
						public static LocString WRONGDLC_LISTHEADER = "Server requires the following DLCs which are not installed or active:";
					}
					public class MODSYNC
					{
						public static LocString TITLE = "Mod Differences Detected!";
						public static LocString TEXT = "The game you want to join has different mods active than you.\nDo you want to synchronize your mods?";
						public static LocString TODISABLE = "• {0} mods will be disabled";
						public static LocString TOENABLE = "• {0} mods will be enabled";
						public static LocString MISSING = "• {0} mods are missing and will be subscribed to.";

						public static LocString CONFIRM_SYNC = "Yes, synchronize my mods and restart";
						public static LocString DENY_SYNC = "No, connect anyway";
						public static LocString CANCEL = "No, go back to the main menu";
					}
				}
			}

			public static LocString WORK_IN_PROGRESS = "This feature is currently not finished and will be made usable in a future update.";
			///Unity Ui big composite screen, these get automatically applied, and are auto generated from the unity project
			/// <summary>
			public class FRIENDSONLYMODE
			{
				public static LocString LOBBY_VISIBILITY_PUBLIC = "Public";
				public static LocString LOBBY_VISIBILITY_FRIENDSONLY = "Friends Only";
			}

			public class MP_CHATBOX
			{
				public class LINK_IN_CHAT
				{
					public static LocString TEXT = "Link in Chat";
					public static LocString TOOLTIP = "Links this object in the multiplayer chat window.";
				}
				public class TEXTINPUT
				{
					public class INPUT
					{
						public class TEXTAREA
						{
							public static LocString PLACEHOLDER = "Enter Text...";
						}
					}
				}
				public class TOPBAR
				{
					public static LocString LABEL = "Chat";
					public static LocString TOOLTIP = "Toggle the ONI-Together chat window.";
					public class FILTERBUTTON
					{
						public static LocString TEXT = "Settings";
						public class DROPDOWNCONTENT
						{
							public class RESETPOS
							{
								public static LocString LABEL = "Reset Position";
							}
							public class RESETSIZE
							{
								public static LocString LABEL = "Reset Size";
							}
						}
					}
				}
			}




			public class MP_SCREEN
			{
				public class MAINMENU
				{
					public static LocString HOSTINGTITLE = "Hosting";
					public class HOSTGAMEBUTTON
					{
						public static LocString TEXT = "Host Game";
					}
					public static LocString JOININGTITLE = "Joining";
					public class JOINVIABUTTONS
					{
						public class STEAM
						{
							public static LocString TEXT = "Steam";
						}
						public class CODE
						{
							public static LocString TEXT = "Code";
						}
						public class LAN
						{
							public static LocString TEXT = "LAN";
						}
					}
					public class STEAMJOIN
					{
						public class JOINVIASTEAM
						{
							public static LocString TEXT = "Join via Steam";
						}
						public class OPENLOBBYLISTBUTTON
						{
							public static LocString TEXT = "Open Lobby Browser";
						}
					}
					public class LOBBYCODEJOIN
					{
						public class INPUT
						{
							public class TEXTAREA
							{
								public static LocString PLACEHOLDER = "Enter Lobby Code...";
								public static LocString TEXT = "​";
							}
						}
						public class JOINWITHCODEBUTTON
						{
							public static LocString TEXT = "Join with Code";
						}
					}
					public class LANJOIN
					{
						public class DISPLAYNAME
						{
							public static LocString TEXT = "Display Name";
						}
						public class INPUTS
						{
							public class IPINPUT
							{
								public class TEXTAREA
								{
									public static LocString PLACEHOLDER = "Enter IP address...";
									public static LocString TEXT = "​";
								}
							}
							public class PORT
							{
								public class TEXTAREA
								{
									public static LocString PLACEHOLDER = "Enter Port...";
									public static LocString TEXT = "​";
								}
							}
						}
						public class JOINLANBUTTON
						{
							public static LocString TEXT = "Join LAN address";
						}
					}
					public class CANCEL
					{
						public static LocString TEXT = "Cancel";
					}
				}
				public class HOSTMENU
				{
					public static LocString TITLE = "Host Lobby Settings";
					public class HOSTVIABUTTONS
					{
						public class STEAM
						{
							public static LocString TEXT = "Steam";
						}
						public class LAN
						{
							public static LocString TEXT = "LAN";
						}
					}
					public class LOBBYSIZE
					{
						public static LocString LABEL = "Lobby Size:";
						public class LOBBYSIZEINPUT
						{
							public class TEXTAREA
							{
								public static LocString PLACEHOLDER = "Enter Lobby Size...";
								public static LocString TEXT = "4​";
							}
						}
					}
					public class STEAMHOSTING
					{
						public class FRIENDSONLY
						{
							public static LocString LABEL = "Private Lobby:";
							public static LocString STATE = "Friends Only";
						}
						public class PASSWORD
						{
							public static LocString PASSWORDTITLE = "Password (optional):";
						}
						public class PASSWORDINPUT
						{
							public class TEXTAREA
							{
								public static LocString PLACEHOLDER = "Leave empty for no password";
								public static LocString TEXT = "​";
							}
						}
					}
					public class LANHOSTING
					{
						public class IPTARGET
						{
							public static LocString LABEL = "Host IP:";
							public class INPUT
							{
								public class TEXTAREA
								{
									public static LocString PLACEHOLDER = "Enter IP address...";
									public static LocString TEXT = "127.0.0.1​";
								}
							}
						}
						public class PORT
						{
							public static LocString LABEL = "Port";
							public class INPUT
							{
								public class TEXTAREA
								{
									public static LocString PLACEHOLDER = "Enter Port...";
									public static LocString TEXT = "8080​";
								}
							}
						}
					}
					public class ADDITIONALSETTINGS
					{
						public static LocString TEXT = "Additional Lobby Settings";
					}
					public class BUTTONS
					{
						public class CANCEL
						{
							public static LocString TEXT = "Cancel";
						}
						public class STARTHOSTING
						{
							public static LocString TEXT = "Start Hosting";
						}
					}
				}
				public class LOBBYLIST
				{
					public static LocString TITLE = "Public Lobby Browser";
					public class SEARCHBAR
					{
						public class INPUT
						{
							public class TEXTAREA
							{
								public static LocString PLACEHOLDER = "Search Lobbies...";
								public static LocString TEXT = "​";
							}
						}
					}
					public class INFO
					{
						public static LocString WORLD = "World Name";
						public static LocString HOST = "Host";
						public static LocString PLAYERS = "Players";
						public static LocString CYCLE = "Cycle";
						public static LocString DUPES = "Dupes";
						public static LocString PING = "Ping";
					}
					public class SCROLLAREA
					{
						public class CONTENT
						{
							public class NOLOBBIES
							{
								public static LocString LABEL = "No public lobbies found. Try hosting your own!";
							}
							public class ENTRYPREFAB
							{
								public class JOINLOBBYBUTTON
								{
									public static LocString TEXT = "Join";
								}
							}
						}
					}
				}				
				public class TOPBAR
				{
					public static LocString LABEL = "Multiplayer";
				}
				public class ADDITIONALHOSTSETTINGS
				{
					public static LocString TITLE = "Additional Lobby Settings";
				}
			}

			///Unity UI password input screen, these get automatically applied
			public class MP_PASSWORD_DIALOGUE
			{
				public class HOSTMENU
				{
					public static LocString TITLE = "Password Required!";
					public static LocString PASSWORDTITLE = "Enter password of Lobby:";
					public static LocString PASSWORD_INCORRECT = "Incorrect password!";
					public class PASSWORDINPUT
					{
						public class TEXTAREA
						{
							public static LocString PLACEHOLDER = "Enter lobby password...";
							public static LocString TEXT = "";
						}
					}
					public class BUTTONS
					{
						public class CANCEL
						{
							public static LocString TEXT = "Cancel";
						}
						public class CONFIRM
						{
							public static LocString TEXT = "Confirm";
						}
					}
				}
				public class TOPBAR
				{
					public static LocString LABEL = "Joining password protected lobby";
				}
			}

			///Unity UI for multiplayer lobby state screen

			public class MP_LOBBY_STATE_DIALOGUE
			{
				public class TOPBAR
				{
					public static LocString LABEL = "Multiplayer Session";
				}
				public static LocString LOBBYCODETITLE = "Lobby Code:";
				public class INVITEFRIENDS
				{
					public static LocString TEXT = "Invite Friends";
				}
				public class ENDSESSION
				{
					public static LocString TEXT = "End Session";
				}
			}
			
			public class MP_CURSOR
			{
				public static LocString LOOKING_AT = "Looking at {0}";
				public static LocString SELECTING_BLUEPRINT = "Selecting a blueprint";
				public class MENUS
				{
					public static LocString RESEARCH = "Research";
					public static LocString SKILLS = "Skills";
					public static LocString STARMAP = "Starmap";
				}
			}

			public class MP_HUD
			{
				public static LocString PAUSED_BY = "Paused by {0}";
			}

			public class TOOLS
			{
				public class FILTERLAYERS
				{
					public class OBJECTS
					{
						public static LocString NAME = "Objects";
						public static LocString TOOLTIP = "Show/hide all objects with network activity";
					}

					public class GASSYNC
					{
						public static LocString NAME = "Gas Sync";
						public static LocString TOOLTIP = "Show/hide gas sync network activity";
					}

					public class LIQUIDSYNC
					{
						public static LocString NAME = "Liquid Sync";
						public static LocString TOOLTIP = "Show/hide liquid sync network activity";
					}

					public class ANIMSYNC
					{
						public static LocString NAME = "Anim Sync";
						public static LocString TOOLTIP = "Show/hide animation sync indicators";
					}

					public class VIEWPORTS
					{
						public static LocString NAME = "Viewports";
						public static LocString TOOLTIP = "Show/hide other players\u0027 camera viewports";
					}

					public class GROUPS
					{
						public static LocString NAME = "Interest Groups";
						public static LocString TOOLTIP = "Show/hide network interest group regions";
					}
				}
			}

			public class OVERLAYS
			{
				public class NETWORKACTIVITY
				{
					public static LocString NAME = "Network Activity";
					public static LocString DESCRIPTION = "Shows real-time network sync activity per object";
					public static LocString BUTTON = "Network";
					public static LocString TOOLTIP = "Displays network activity per object";
					public static LocString HOVER_TOOLTIP = "Usage: {0}\nNet ID: {1}\nSync Mode: {2}\nLast synced: {3}";
					public static LocString HOVER_HIGH = "High ({0}/s)";
					public static LocString HOVER_MEDIUM = "Medium ({0}/s)";
					public static LocString HOVER_LOW = "Low ({0}/s)";
					public static LocString HOVER_IDLE = "Idle (No activity)";
					public static LocString SYNC_MODE_OXYSYNC = "OxySync";
					public static LocString SYNC_MODE_ADHOC = "Ad-hoc";
					public static LocString LAST_SYNCED_NOW = "just now";
					public static LocString LAST_SYNCED_SECS = "{0}s ago";
					public static LocString LAST_SYNCED_MINS = "{0}m ago";
					public static LocString LAST_SYNCED_NEVER = "never";
				}
			}
		}
	}
}
