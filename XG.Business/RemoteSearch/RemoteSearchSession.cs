//
//  RemoteSearchSession.cs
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
using XG.Model.Domain;

namespace XG.Business.RemoteSearch
{
	/// <summary>
	/// Why something is not possible. The web interface has a text for each of them.
	/// </summary>
	public enum RemoteSearchError
	{
		None,

		// configuration
		ServerUnknown,
		ChannelUnknown,
		NickInvalid,
		BotAlreadyConfigured,

		// search
		BotUnknown,
		BotDisabled,
		TermTooShort,
		TermTooLong,
		TermInvalid,
		ServerNotConnected,
		ChannelNotJoined,
		BotNotInChannel,
		SearchRunning,
		ListRunning,
		/// <summary>the bot or its network was asked a moment ago</summary>
		Cooldown,
		BotIgnoresUs,
		SendFailed,
		Unsupported,

		// download
		ResultExpired,
		AlreadyQueued,
		/// <summary>XG knows another file under this pack number</summary>
		OtherFileKnown
	}

	public class RemoteSearchResult
	{
		public enum DownloadStates
		{
			None,
			Queued,
			Downloading,
			Completed,
			/// <summary>disabled without a complete file: refused by the bot, failed or stopped by the user</summary>
			Stopped
		}

		public Guid Guid { get; internal set; }

		public int PackId { get; internal set; }

		public string Name { get; internal set; }

		public Int64 Size { get; internal set; }

		/// <summary>The bot sent this pack number twice with different names.</summary>
		public bool Ambiguous { get; internal set; }

		internal Packet Packet { get; set; }

		internal bool Completed { get; set; }

		public DownloadStates DownloadState
		{
			get
			{
				if (Completed)
				{
					return DownloadStates.Completed;
				}
				if (Packet == null)
				{
					return DownloadStates.None;
				}
				if (Packet.Connected)
				{
					return DownloadStates.Downloading;
				}
				return Packet.Enabled ? DownloadStates.Queued : DownloadStates.Stopped;
			}
		}

		internal RemoteSearchResult Clone()
		{
			return (RemoteSearchResult) MemberwiseClone();
		}
	}

	/// <summary>
	/// One search sent to one bot. Only lives in memory, nothing of it touches the packets XG knows.
	/// </summary>
	public class RemoteSearchSession
	{
		public enum States
		{
			/// <summary>sent, no result so far</summary>
			Searching,
			Receiving,
			Finished,
			NothingFound,
			/// <summary>the bot sent nothing XG recognized as a result</summary>
			NoAnswer,
			Cancelled,
			Failed
		}

		public Guid Guid { get; internal set; }

		public Guid BotGuid { get; internal set; }

		public string Server { get; internal set; }

		public string Channel { get; internal set; }

		public string Nick { get; internal set; }

		public string Term { get; internal set; }

		public RemoteSearchMode Mode { get; internal set; }

		public States State { get; internal set; }

		public RemoteSearchError Error { get; internal set; }

		/// <summary>The bot has more results than it sent, or more than XG keeps.</summary>
		public bool Truncated { get; internal set; }

		public DateTime Started { get; internal set; }

		public DateTime? Ended { get; internal set; }

		public List<RemoteSearchResult> Results { get; internal set; }

		/// <summary>Lines the bot sent meanwhile which are no results, to see what an unknown bot answers.</summary>
		public List<string> Messages { get; internal set; }

		internal DateTime LastReply { get; set; }

		public bool Active
		{
			get { return State == States.Searching || State == States.Receiving; }
		}

		internal RemoteSearchSession Clone()
		{
			var clone = (RemoteSearchSession) MemberwiseClone();
			clone.Results = (from result in Results select result.Clone()).ToList();
			clone.Messages = new List<string>(Messages);
			return clone;
		}
	}
}
