//
//  IRemoteSearchTransport.cs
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
using XG.Model.Domain;

namespace XG.Business.RemoteSearch
{
	/// <summary>
	/// The part of the IRC plugin the remote search needs.
	/// </summary>
	public interface IRemoteSearchTransport
	{
		/// <summary>
		/// Whether XG and the bot are both in the channel.
		/// </summary>
		RemoteSearchError CheckBot(Server aServer, Channel aChannel, string aNick);

		/// <summary>
		/// Whether the bot is sending its pack list at the moment, its lines would look like search results.
		/// </summary>
		bool IsListRunning(Server aServer, string aNick);

		/// <summary>
		/// Sends the private message, false if that is not possible.
		/// </summary>
		bool SendPrivateMessage(Server aServer, string aNick, string aText);
	}
}
