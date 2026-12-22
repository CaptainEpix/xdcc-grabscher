//
//  RemoteSearchHub.cs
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
using System.Linq;
using XG.Business.RemoteSearch;
using XG.Model.Domain;

namespace XG.Plugin.Webserver.SignalR.Hub
{
	/// <summary>
	/// Private searches on bots. Nothing is pushed to the browser, it asks for the results while it shows them.
	/// </summary>
	[HubAuthorizeCalls]
	public class RemoteSearchHub : Microsoft.AspNet.SignalR.Hub
	{
		public class BotData
		{
			// empty for a new bot
			public Guid? Guid { get; set; }
			public string Server { get; set; }
			public string Channel { get; set; }
			public string Nick { get; set; }
			public string Mode { get; set; }
		}

		static RemoteSearcher Searcher
		{
			get { return RemoteSearcher.Default; }
		}

		/// <summary>
		/// The configured bots, the searches of the last minutes and the servers and channels a bot can be in.
		/// </summary>
		public object Load()
		{
			return new
			{
				Bots = (from bot in Searcher.Bots
					orderby bot.Nick
					select new BotData { Guid = bot.Guid, Server = bot.Server, Channel = bot.Channel, Nick = bot.Nick, Mode = bot.Mode.ToString() }).ToArray(),
				Sessions = (from session in Searcher.Sessions
					select new { session.Guid, session.Nick, session.Server, session.Term, Count = session.Results.Count }).ToArray(),
				Servers = (from server in Helper.Servers.All
					orderby server.Name
					select new { server.Name, Channels = (from channel in server.Channels orderby channel.Name select channel.Name).ToArray() }).ToArray()
			};
		}

		/// <summary>
		/// The names of the bots XG knows in the channel, others can be entered as well.
		/// </summary>
		public string[] KnownBots(string aServer, string aChannel)
		{
			var server = Helper.Servers.Server(aServer ?? "");
			var channel = server != null ? server.Channel(aChannel ?? "") : null;
			return channel != null ? (from bot in channel.Bots orderby bot.Name select bot.Name).ToArray() : new string[0];
		}

		public string SaveBot(BotData aBot)
		{
			RemoteSearchMode mode;
			if (aBot == null || !Enum.TryParse(aBot.Mode, out mode))
			{
				mode = RemoteSearchMode.Disabled;
			}
			return Searcher.SaveBot(new RemoteSearchBot
			{
				Guid = aBot != null && aBot.Guid.HasValue ? aBot.Guid.Value : Guid.Empty,
				Server = aBot != null ? aBot.Server : null,
				Channel = aBot != null ? aBot.Channel : null,
				Nick = aBot != null ? aBot.Nick : null,
				Mode = mode
			}).ToString();
		}

		public void RemoveBot(Guid aGuid)
		{
			Searcher.RemoveBot(aGuid);
		}

		public object Search(Guid aBot, string aTerm)
		{
			var answer = Searcher.Search(aBot, aTerm);
			return new { Error = answer.Error.ToString(), answer.Seconds, answer.Session, answer.FromMemory };
		}

		public void Cancel(Guid aSession)
		{
			Searcher.Cancel(aSession);
		}

		/// <summary>
		/// A search with all results so far, null if it is too old.
		/// </summary>
		public object Session(Guid aSession)
		{
			var session = Searcher.Sessions.FirstOrDefault(s => s.Guid == aSession);
			return session == null ? null : new
			{
				session.Guid,
				session.Nick,
				session.Server,
				session.Term,
				State = session.State.ToString(),
				Error = session.Error.ToString(),
				session.Active,
				session.Truncated,
				session.Messages,
				Results = (from result in session.Results
					select new { result.Guid, Id = result.PackId, result.Name, result.Size, result.Ambiguous, State = result.DownloadState.ToString() }).ToArray()
			};
		}

		public object Download(Guid aSession, Guid aResult, bool aReplaceKnown)
		{
			var answer = Searcher.Download(aSession, aResult, aReplaceKnown);
			return new { Error = answer.Error.ToString(), answer.KnownName };
		}
	}
}
