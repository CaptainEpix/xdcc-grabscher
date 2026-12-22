//
//  RemoteSearcher.cs
//  This file is part of XG - XDCC Grabscher
//  http://www.larsformella.de/lang/en/portfolio/programme-software/xg
//
//  This program is free software; you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation; either version 2 of the License, or
//  (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
//  GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License
//  along with this program; if not, write to the Free Software
//  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307 USA
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using log4net;
using XG.Extensions;
using XG.Model.Domain;

namespace XG.Business.RemoteSearch
{
	/// <summary>
	/// Sends searches as private messages to bots the user configured for it, and collects their answers.
	///
	/// The answers are kept apart from the packets XG knows from announcements: they are incomplete, may be
	/// worded differently and never change or remove a packet. Only a result the user downloads becomes one.
	///
	/// Every limit is enforced here, whoever asks: nothing in here is retried, no other command is tried, and
	/// only an explicit Search() sends anything at all.
	/// </summary>
	public class RemoteSearcher
	{
		static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

		#region LIMITS

		public static readonly TimeSpan BotCooldown = TimeSpan.FromSeconds(60);
		public static readonly TimeSpan NetworkCooldown = TimeSpan.FromSeconds(5);

		/// <summary>The same search is answered from memory for this time.</summary>
		public static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

		/// <summary>How long the first result may take.</summary>
		public static readonly TimeSpan FirstResultTimeout = TimeSpan.FromSeconds(30);

		/// <summary>Most bots do not tell when they are done, a pause of this length ends the search.</summary>
		public static readonly TimeSpan PauseTimeout = TimeSpan.FromSeconds(15);

		/// <summary>Bots send about a line per second, so this is enough for all results XG keeps.</summary>
		public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(5);

		/// <summary>Late results are still recognized for this time, no other parser may take them for announcements.</summary>
		public static readonly TimeSpan LateReplyTime = TimeSpan.FromMinutes(2);

		public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(15);

		public const int MaxResults = 250;
		public const int MaxSessions = 20;
		public const int MaxMessages = 10;
		public const int MaxMessageLength = 300;
		public const int MinTermCharacters = 3;
		public const int MaxTermBytes = 200;

		#endregion

		#region VARIABLES

		/// <summary>The instance the plugins use.</summary>
		public static RemoteSearcher Default { get; set; }

		readonly Servers _servers;
		readonly RemoteSearchStore _store;
		readonly List<RemoteSearchBot> _bots;

		// newest last
		readonly List<RemoteSearchSession> _sessions = new List<RemoteSearchSession>();
		readonly Dictionary<string, DateTime> _lastSearchOfBot = new Dictionary<string, DateTime>();
		readonly Dictionary<string, DateTime> _lastSearchOfNetwork = new Dictionary<string, DateTime>();
		readonly Dictionary<string, DateTime> _ignoredUntil = new Dictionary<string, DateTime>();

		// guards everything above; never call the transport or change a packet while holding it
		readonly object _lock = new object();
		readonly object _downloadLock = new object();

		public IRemoteSearchTransport Transport { get; set; }

		public Func<DateTime> Clock { get; set; }

		#endregion

		public RemoteSearcher(Servers aServers, RemoteSearchStore aStore)
		{
			_servers = aServers;
			_store = aStore;
			_bots = aStore != null ? aStore.Load() : new List<RemoteSearchBot>();
			Clock = () => DateTime.UtcNow;
		}

		#region CONFIGURATION

		public RemoteSearchBot[] Bots
		{
			get
			{
				lock (_lock)
				{
					return (from bot in _bots select bot.Clone()).ToArray();
				}
			}
		}

		/// <summary>
		/// Adds a bot, or changes the one with the same guid.
		/// </summary>
		public RemoteSearchError SaveBot(RemoteSearchBot aBot)
		{
			var bot = aBot.Clone();
			bot.Nick = (bot.Nick ?? "").Trim();
			if (!IsValidNick(bot.Nick) || !Enum.IsDefined(typeof(RemoteSearchMode), bot.Mode))
			{
				return RemoteSearchError.NickInvalid;
			}
			var server = _servers.Server(bot.Server ?? "");
			if (server == null)
			{
				return RemoteSearchError.ServerUnknown;
			}
			var channel = string.IsNullOrWhiteSpace(bot.Channel) ? null : server.Channel(bot.Channel);
			if (channel == null)
			{
				return RemoteSearchError.ChannelUnknown;
			}
			bot.Server = server.Name;
			bot.Channel = channel.Name;

			lock (_lock)
			{
				if (_bots.Any(b => b.Guid != bot.Guid && Key(b.Server, b.Nick) == Key(bot.Server, bot.Nick)))
				{
					return RemoteSearchError.BotAlreadyConfigured;
				}
				int index = _bots.FindIndex(b => b.Guid == bot.Guid);
				if (index >= 0)
				{
					_bots[index] = bot;
				}
				else
				{
					if (bot.Guid == Guid.Empty)
					{
						bot.Guid = Guid.NewGuid();
					}
					_bots.Add(bot);
				}
				Store();
			}
			return RemoteSearchError.None;
		}

		public void RemoveBot(Guid aGuid)
		{
			lock (_lock)
			{
				if (_bots.RemoveAll(bot => bot.Guid == aGuid) > 0)
				{
					Store();
				}
			}
		}

		void Store()
		{
			if (_store != null)
			{
				_store.Save(_bots);
			}
		}

		/// <summary>
		/// A single nick: no channel, no list of receivers and nothing that ends the IRC command.
		/// </summary>
		public static bool IsValidNick(string aNick)
		{
			return !string.IsNullOrEmpty(aNick) && aNick.Length <= 64 && Regex.IsMatch(aNick, @"^[^#&+!:@$%~*?,.\s\p{C}][^!@*?,:\s\p{C}]*\z");
		}

		#endregion

		#region SEARCH

		public class SearchAnswer
		{
			public RemoteSearchError Error { get; internal set; }

			/// <summary>How long to wait, for the errors that end by themselves.</summary>
			public int Seconds { get; internal set; }

			/// <summary>The search, also an earlier one for the same words.</summary>
			public Guid Session { get; internal set; }

			/// <summary>Nothing was sent, the results of an earlier search are still good.</summary>
			public bool FromMemory { get; internal set; }
		}

		static SearchAnswer Refuse(RemoteSearchError aError, TimeSpan? aWait = null)
		{
			return new SearchAnswer { Error = aError, Seconds = aWait.HasValue ? (int) Math.Ceiling(aWait.Value.TotalSeconds) : 0 };
		}

		public static RemoteSearchError CheckTerm(string aTerm, out string aCleanTerm)
		{
			aCleanTerm = null;
			// a line break would start another IRC command, \x01 a CTCP request
			if (aTerm == null || aTerm.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029' || c == '\uFFFD'))
			{
				return aTerm == null ? RemoteSearchError.TermTooShort : RemoteSearchError.TermInvalid;
			}
			string term = Regex.Replace(aTerm, @"\s+", " ").Trim();
			// a single character says more in languages that do not use the latin alphabet
			if ((from c in term where char.IsLetterOrDigit(c) select c > 0x2E7F ? 2 : 1).Sum() < MinTermCharacters)
			{
				return RemoteSearchError.TermTooShort;
			}
			if (Encoding.UTF8.GetByteCount(term) > MaxTermBytes)
			{
				return RemoteSearchError.TermTooLong;
			}
			aCleanTerm = term;
			return RemoteSearchError.None;
		}

		/// <summary>
		/// Sends one private message to the bot, or tells why not.
		/// </summary>
		public SearchAnswer Search(Guid aBot, string aTerm)
		{
			string term;
			var error = CheckTerm(aTerm, out term);
			if (error != RemoteSearchError.None)
			{
				return Refuse(error);
			}

			RemoteSearchBot bot;
			lock (_lock)
			{
				bot = _bots.FirstOrDefault(b => b.Guid == aBot);
				if (bot == null)
				{
					return Refuse(RemoteSearchError.BotUnknown);
				}
				bot = bot.Clone();
				if (bot.Mode == RemoteSearchMode.Disabled)
				{
					return Refuse(RemoteSearchError.BotDisabled);
				}
				var known = KnownSession(bot, term);
				if (known != null)
				{
					return new SearchAnswer { Session = known.Guid, FromMemory = true };
				}
			}

			Server server;
			Channel channel;
			error = CheckBot(bot.Server, bot.Channel, bot.Nick, out server, out channel);
			if (error != RemoteSearchError.None)
			{
				return Refuse(error);
			}
			if (Transport.IsListRunning(server, bot.Nick))
			{
				return Refuse(RemoteSearchError.ListRunning);
			}

			string key = Key(bot.Server, bot.Nick);
			string network = NetworkKey(bot.Server);
			RemoteSearchSession session;
			lock (_lock)
			{
				// another browser may have been faster
				var known = KnownSession(bot, term);
				if (known != null)
				{
					return new SearchAnswer { Session = known.Guid, FromMemory = true };
				}

				DateTime now = Clock();
				var last = LastSession(key);
				if (last != null && last.Active)
				{
					return Refuse(RemoteSearchError.SearchRunning);
				}
				TimeSpan wait = Remaining(_ignoredUntil, key, TimeSpan.Zero, now);
				if (wait > TimeSpan.Zero)
				{
					return Refuse(RemoteSearchError.BotIgnoresUs, wait);
				}
				wait = new[]
				{
					Remaining(_lastSearchOfBot, key, BotCooldown, now),
					Remaining(_lastSearchOfNetwork, network, NetworkCooldown, now),
					// the bot may still be sending the rest of a cancelled search
					last != null ? last.LastReply + PauseTimeout - now : TimeSpan.Zero
				}.Max();
				if (wait > TimeSpan.Zero)
				{
					return Refuse(RemoteSearchError.Cooldown, wait);
				}

				// the bot can answer before the message is counted as sent, so be ready first
				session = new RemoteSearchSession
				{
					Guid = Guid.NewGuid(),
					BotGuid = bot.Guid,
					Server = bot.Server,
					Channel = bot.Channel,
					Nick = bot.Nick,
					Term = term,
					Mode = bot.Mode,
					State = RemoteSearchSession.States.Searching,
					Started = now,
					Results = new List<RemoteSearchResult>(),
					Messages = new List<string>()
				};
				_sessions.Add(session);
				_lastSearchOfBot[key] = now;
				_lastSearchOfNetwork[network] = now;
				Update(now);
			}

			// the words are private, so they are not logged
			Log.Info("Search() asking " + bot.Nick + " on " + bot.Server + " (" + bot.Mode + ", " + term.Length + " characters)");
			if (!Transport.SendPrivateMessage(server, bot.Nick, bot.Command(term)))
			{
				lock (_lock)
				{
					_sessions.Remove(session);
				}
				return Refuse(RemoteSearchError.SendFailed);
			}
			return new SearchAnswer { Session = session.Guid };
		}

		/// <summary>
		/// Stops collecting results. The bot is not told, there is no command for that.
		/// </summary>
		public void Cancel(Guid aSession)
		{
			lock (_lock)
			{
				Update(Clock());
				var session = _sessions.FirstOrDefault(s => s.Guid == aSession);
				if (session != null && session.Active)
				{
					End(session, RemoteSearchSession.States.Cancelled, Clock());
				}
			}
		}

		/// <summary>
		/// Copies of all searches of the last minutes, newest first.
		/// </summary>
		public RemoteSearchSession[] Sessions
		{
			get
			{
				lock (_lock)
				{
					Update(Clock());
					return (from session in Enumerable.Reverse(_sessions) select session.Clone()).ToArray();
				}
			}
		}

		RemoteSearchError CheckBot(string aServer, string aChannel, string aNick, out Server aFoundServer, out Channel aFoundChannel)
		{
			aFoundChannel = null;
			aFoundServer = _servers.Server(aServer);
			if (aFoundServer == null)
			{
				return RemoteSearchError.ServerUnknown;
			}
			aFoundChannel = aFoundServer.Channel(aChannel);
			if (aFoundChannel == null)
			{
				return RemoteSearchError.ChannelUnknown;
			}
			if (Transport == null || !aFoundServer.Connected)
			{
				return RemoteSearchError.ServerNotConnected;
			}
			if (!aFoundChannel.Connected)
			{
				return RemoteSearchError.ChannelNotJoined;
			}
			return Transport.CheckBot(aFoundServer, aFoundChannel, aNick);
		}

		RemoteSearchSession LastSession(string aKey)
		{
			return _sessions.LastOrDefault(s => Key(s.Server, s.Nick) == aKey);
		}

		/// <summary>
		/// A search for the same words that is running or was answered a short time ago.
		/// </summary>
		RemoteSearchSession KnownSession(RemoteSearchBot aBot, string aTerm)
		{
			DateTime now = Clock();
			Update(now);
			string key = Key(aBot.Server, aBot.Nick);
			return _sessions.LastOrDefault(s => Key(s.Server, s.Nick) == key && s.Mode == aBot.Mode && string.Equals(s.Term, aTerm, StringComparison.OrdinalIgnoreCase) &&
				(s.Active || ((s.State == RemoteSearchSession.States.Finished || s.State == RemoteSearchSession.States.NothingFound) && s.Ended + CacheTime > now)));
		}

		static TimeSpan Remaining(Dictionary<string, DateTime> aTimes, string aKey, TimeSpan aDuration, DateTime aNow)
		{
			DateTime time;
			return aTimes.TryGetValue(aKey, out time) ? time + aDuration - aNow : TimeSpan.Zero;
		}

		static void End(RemoteSearchSession aSession, RemoteSearchSession.States aState, DateTime aTime, RemoteSearchError aError = RemoteSearchError.None)
		{
			aSession.State = aState;
			aSession.Error = aError;
			aSession.Ended = aTime;
			Log.Info("End() " + aSession.Nick + " on " + aSession.Server + ": " + aState + ", " + aSession.Results.Count + " results");
		}

		/// <summary>
		/// Applies the timeouts. There is no timer for them, every access looks at the clock first, so a
		/// search can have ended some time before anybody notices.
		/// </summary>
		void Update(DateTime aNow)
		{
			foreach (var session in _sessions.Where(s => s.Active))
			{
				var server = _servers.Server(session.Server);
				if (server == null || !server.Connected)
				{
					End(session, RemoteSearchSession.States.Failed, aNow, RemoteSearchError.ServerNotConnected);
				}
				else if (session.State == RemoteSearchSession.States.Receiving && aNow - session.LastReply >= PauseTimeout)
				{
					End(session, RemoteSearchSession.States.Finished, session.LastReply + PauseTimeout);
				}
				else if (session.State == RemoteSearchSession.States.Searching && aNow - session.Started >= FirstResultTimeout)
				{
					End(session, RemoteSearchSession.States.NoAnswer, session.Started + FirstResultTimeout);
				}
				else if (aNow - session.Started >= MaxDuration)
				{
					session.Truncated = true;
					End(session, RemoteSearchSession.States.Finished, session.Started + MaxDuration);
				}
			}

			_sessions.RemoveAll(s => s.Ended + SessionLifetime <= aNow);
			while (_sessions.Count > MaxSessions)
			{
				var oldest = _sessions.FirstOrDefault(s => !s.Active);
				if (oldest == null)
				{
					break;
				}
				_sessions.Remove(oldest);
			}
		}

		#endregion

		#region ANSWERS

		/// <summary>
		/// Whether lines of this bot still belong to a search.
		/// </summary>
		public bool IsListening(Server aServer, string aNick)
		{
			lock (_lock)
			{
				return ListeningSession(aServer, aNick) != null;
			}
		}

		RemoteSearchSession ListeningSession(Server aServer, string aNick)
		{
			if (_sessions.Count == 0 || aServer == null || string.IsNullOrEmpty(aNick))
			{
				return null;
			}
			DateTime now = Clock();
			Update(now);
			var session = LastSession(Key(aServer.Name, aNick));
			return session != null && (session.Active || session.Ended + LateReplyTime > now) ? session : null;
		}

		/// <summary>
		/// Has to be called with every private line, and only with private lines: what a bot writes into a
		/// channel is an announcement, also while a search is running.
		/// </summary>
		public RemoteSearchHandling HandleReply(Server aServer, string aNick, RemoteSearchReply aReply)
		{
			lock (_lock)
			{
				var session = ListeningSession(aServer, aNick);
				if (session == null)
				{
					return RemoteSearchHandling.NotOurs;
				}

				DateTime now = Clock();
				switch (aReply.Kind)
				{
					case RemoteSearchReply.Kinds.Header:
						return RemoteSearchHandling.Consumed;

					case RemoteSearchReply.Kinds.Pack:
						session.LastReply = now;
						AddResult(session, aReply);
						return RemoteSearchHandling.Consumed;

					case RemoteSearchReply.Kinds.NothingFound:
						if (session.State == RemoteSearchSession.States.Searching)
						{
							End(session, RemoteSearchSession.States.NothingFound, now);
						}
						return RemoteSearchHandling.Consumed;

					case RemoteSearchReply.Kinds.LimitReached:
						session.Truncated = true;
						if (session.State == RemoteSearchSession.States.Receiving)
						{
							End(session, RemoteSearchSession.States.Finished, now);
						}
						return RemoteSearchHandling.Consumed;

					case RemoteSearchReply.Kinds.Unsupported:
						if (session.State != RemoteSearchSession.States.Searching)
						{
							return RemoteSearchHandling.DuringSearch;
						}
						End(session, RemoteSearchSession.States.Failed, now, RemoteSearchError.Unsupported);
						return RemoteSearchHandling.Consumed;
				}

				if (session.Active && session.Messages.Count < MaxMessages && !string.IsNullOrWhiteSpace(aReply.Text))
				{
					session.Messages.Add(aReply.Text.Length > MaxMessageLength ? aReply.Text.Substring(0, MaxMessageLength) : aReply.Text);
				}
				return RemoteSearchHandling.DuringSearch;
			}
		}

		static void AddResult(RemoteSearchSession aSession, RemoteSearchReply aReply)
		{
			if (aSession.State == RemoteSearchSession.States.Cancelled || aSession.State == RemoteSearchSession.States.Failed)
			{
				return;
			}
			if (aSession.State == RemoteSearchSession.States.Searching)
			{
				aSession.State = RemoteSearchSession.States.Receiving;
			}
			else if (aSession.State == RemoteSearchSession.States.NoAnswer || aSession.State == RemoteSearchSession.States.NothingFound)
			{
				// late, but welcome
				aSession.State = RemoteSearchSession.States.Finished;
			}

			var known = aSession.Results.Where(r => r.PackId == aReply.PackId).ToArray();
			if (known.Any(r => r.Name == aReply.PackName))
			{
				return;
			}
			if (aSession.Results.Count >= MaxResults)
			{
				aSession.Truncated = true;
				return;
			}
			foreach (var result in known)
			{
				result.Ambiguous = true;
			}
			aSession.Results.Add(new RemoteSearchResult
			{
				Guid = Guid.NewGuid(),
				PackId = aReply.PackId,
				Name = aReply.PackName,
				Size = aReply.PackSize,
				Ambiguous = known.Any()
			});
		}

		/// <summary>
		/// The bot told that it ignores XG for some time, so it does not get searches meanwhile.
		/// </summary>
		public void BotIgnoresUs(Server aServer, string aNick, int aSeconds)
		{
			lock (_lock)
			{
				DateTime now = Clock();
				string key = Key(aServer.Name, aNick);
				if (_bots.All(bot => Key(bot.Server, bot.Nick) != key))
				{
					return;
				}
				_ignoredUntil[key] = now.AddSeconds(aSeconds);
				var session = LastSession(key);
				if (session != null && session.Active)
				{
					End(session, RemoteSearchSession.States.Failed, now, RemoteSearchError.BotIgnoresUs);
				}
			}
		}

		#endregion

		#region DOWNLOAD

		public class DownloadAnswer
		{
			public RemoteSearchError Error { get; internal set; }

			/// <summary>The name XG knows the pack number by, for AlreadyQueued and OtherFileKnown.</summary>
			public string KnownName { get; internal set; }
		}

		/// <summary>
		/// Puts the result into the normal download queue of the bot.
		/// </summary>
		/// <param name="aSession"></param>
		/// <param name="aResult"></param>
		/// <param name="aReplaceKnown">Download also if XG knows another file under the pack number; the answer
		/// of the bot is newer than the announcement, but it could also be just another description.</param>
		public DownloadAnswer Download(Guid aSession, Guid aResult, bool aReplaceKnown)
		{
			lock (_downloadLock)
			{
				RemoteSearchSession session;
				RemoteSearchResult result;
				lock (_lock)
				{
					Update(Clock());
					session = _sessions.FirstOrDefault(s => s.Guid == aSession);
					result = session != null ? session.Results.FirstOrDefault(r => r.Guid == aResult) : null;
				}
				if (result == null)
				{
					return new DownloadAnswer { Error = RemoteSearchError.ResultExpired };
				}

				Server server;
				Channel channel;
				var error = CheckBot(session.Server, session.Channel, session.Nick, out server, out channel);
				if (error != RemoteSearchError.None)
				{
					return new DownloadAnswer { Error = error };
				}

				// a bot in several of our channels has its packets stored in only one of them;
				// a bot of the same name on another server is another bot
				var bots = (from c in new[] { channel }.Concat(server.Channels.Where(c => c != channel))
				            let b = c.Bot(session.Nick) where b != null select b).ToArray();
				var known = (from b in bots let p = b.Packet(result.PackId) where p != null select p).ToArray();
				var packet = known.FirstOrDefault(p => IsSameName(p, result.Name)) ?? known.FirstOrDefault(p => p.Enabled || p.Connected) ?? known.FirstOrDefault();

				if (packet != null && (packet.Enabled || packet.Connected))
				{
					if (IsSameName(packet, result.Name))
					{
						result.Packet = packet;
					}
					return new DownloadAnswer { Error = RemoteSearchError.AlreadyQueued, KnownName = packet.Name };
				}
				if (packet != null && !IsSameName(packet, result.Name))
				{
					if (!aReplaceKnown)
					{
						return new DownloadAnswer { Error = RemoteSearchError.OtherFileKnown, KnownName = packet.Name };
					}
					// the same an announcement with a new name does
					packet.Name = result.Name;
					packet.Size = result.Size;
					packet.RealName = "";
					packet.RealSize = 0;
				}

				if (packet == null)
				{
					var bot = bots.FirstOrDefault();
					if (bot == null)
					{
						bot = new Bot { Name = session.Nick, LastMessage = "found by a remote search", LastContact = DateTime.Now };
						channel.AddBot(bot);
					}
					packet = new Packet { Id = result.PackId, Name = result.Name, Size = result.Size, FromRemoteSearch = true };
					bot.AddPacket(packet);
				}

				packet.Parent.Connected = true;
				packet.Parent.Commit();
				packet.RequestedByRemoteSearch = true;
				packet.LastMentioned = DateTime.Now;
				packet.Commit();
				result.Completed = false;
				result.Packet = packet;
				Log.Info("Download() enabling " + packet + " from " + packet.Parent);
				packet.Enabled = true;
				return new DownloadAnswer();
			}
		}

		/// <summary>
		/// Whether both are the same file, though written in different ways (dots, spaces, brackets).
		/// </summary>
		static bool IsSameName(Packet aPacket, string aName)
		{
			return Packet.IsSameName(aPacket.Name, aName) || Packet.IsSameName(aPacket.RealName, aName);
		}

		/// <summary>
		/// Handler of FileActions.OnFileFinished, to show which results are downloaded.
		/// </summary>
		public void FileFinished(object aSender, EventArgs<File, Packet[], string, bool> aEventArgs)
		{
			if (!aEventArgs.Value4)
			{
				return;
			}
			lock (_lock)
			{
				foreach (var result in from session in _sessions from result in session.Results where result.Packet != null && aEventArgs.Value2.Contains(result.Packet) select result)
				{
					result.Completed = true;
				}
			}
		}

		#endregion

		#region HELPER

		static string NetworkKey(string aServer)
		{
			return aServer.Trim().ToLowerInvariant();
		}

		/// <summary>
		/// A bot is identified by its server and nick, the same nick on another server is somebody else.
		/// For IRC servers {}|^ are the lower case of []\~.
		/// </summary>
		static string Key(string aServer, string aNick)
		{
			return NetworkKey(aServer) + " " + aNick.Trim().ToLowerInvariant().Replace('[', '{').Replace(']', '}').Replace('\\', '|').Replace('~', '^');
		}

		#endregion
	}
}
