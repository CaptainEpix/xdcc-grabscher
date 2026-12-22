//
//  RemoteSearchReply.cs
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
	/// One private line of a bot, as the IRC plugin understands it.
	/// </summary>
	public class RemoteSearchReply
	{
		public enum Kinds
		{
			/// <summary>something else, e.g. an answer to a download request</summary>
			Other,
			/// <summary>Searching for "..."</summary>
			Header,
			Pack,
			NothingFound,
			/// <summary>the bot found more than it sends</summary>
			LimitReached,
			/// <summary>the bot does not know the command</summary>
			Unsupported
		}

		public Kinds Kind { get; set; }

		/// <summary>The line without colors and other formatting.</summary>
		public string Text { get; set; }

		public int PackId { get; set; }

		public string PackName { get; set; }

		/// <summary>0 if the bot did not tell it, iroffer never does.</summary>
		public Int64 PackSize { get; set; }
	}

	/// <summary>
	/// What has to happen to a private line after the search had a look at it.
	/// </summary>
	public enum RemoteSearchHandling
	{
		/// <summary>It has nothing to do with a search.</summary>
		NotOurs,
		/// <summary>
		/// The bot wrote it while it answers a search. XG still needs it (it may be about a download),
		/// but it must not make XG ask for the whole pack list, e.g. "nothing was found, try a XDCC LIST".
		/// </summary>
		DuringSearch,
		/// <summary>It is part of the answer, no other parser may see it.</summary>
		Consumed
	}
}
