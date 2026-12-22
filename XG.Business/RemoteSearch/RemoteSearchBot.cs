//
//  RemoteSearchBot.cs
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

namespace XG.Business.RemoteSearch
{
	/// <summary>
	/// The command a bot expects. XG never tries to find out which one a bot understands.
	/// </summary>
	public enum RemoteSearchMode
	{
		Disabled,
		/// <summary>!search words</summary>
		PrivateSearch,
		/// <summary>XDCC SEARCH words, iroffer's own command</summary>
		XdccSearch
	}

	/// <summary>
	/// A bot the user allows XG to send private searches to. Server and channel are stored by name (both
	/// are unique in XG) and not as part of the bot in the database: XG removes bots that are offline for
	/// some time, and a bot that never announces anything is not in there at all.
	/// </summary>
	public class RemoteSearchBot
	{
		public Guid Guid { get; set; }

		public string Server { get; set; }

		public string Channel { get; set; }

		public string Nick { get; set; }

		public RemoteSearchMode Mode { get; set; }

		public RemoteSearchBot()
		{
			Guid = Guid.NewGuid();
		}

		public RemoteSearchBot Clone()
		{
			return (RemoteSearchBot) MemberwiseClone();
		}

		/// <summary>
		/// The private message that asks for the already validated words.
		/// </summary>
		public string Command(string aTerm)
		{
			switch (Mode)
			{
				case RemoteSearchMode.PrivateSearch:
					return "!search " + aTerm;
				case RemoteSearchMode.XdccSearch:
					return "XDCC SEARCH " + aTerm;
			}
			throw new InvalidOperationException("remote search is disabled for " + Nick);
		}
	}
}
