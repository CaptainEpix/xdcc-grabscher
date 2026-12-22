//
//  InvalidPacketNumber.cs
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

using System.Linq;
using NUnit.Framework;
using XG.Model.Domain;

namespace XG.Test.Plugin.Irc.Parser.Types.Xdcc
{
	[TestFixture]
	public class InvalidPacketNumber : AParser
	{
		[SetUp]
		public void SetUp()
		{
			foreach (var packet in Bot.Packets)
			{
				Bot.RemovePacket(packet);
			}
			for (int a = 1; a <= 5; a++)
			{
				Bot.AddPacket(new Packet { Id = a, Name = "File." + a });
			}
		}

		void Request(int aId, bool aRemote)
		{
			Bot.Packet(aId).RequestedByRemoteSearch = aRemote;
			Bot.Packet(aId).Enabled = true;
			Parse(new XG.Plugin.Irc.Parser.Types.Xdcc.InvalidPacketNumber(), "** Invalid Pack Number, Try Again");
		}

		[Test]
		public void AnnouncedPacketTest()
		{
			// the bot has less packets than before
			Request(3, false);
			Assert.AreEqual(new[] { 1, 2 }, Bot.Packets.Select(p => p.Id).OrderBy(id => id).ToArray());
		}

		[Test]
		public void SearchResultTest()
		{
			// an outdated search result tells nothing about the packets after it
			Request(3, true);
			Assert.AreEqual(new[] { 1, 2, 4, 5 }, Bot.Packets.Select(p => p.Id).OrderBy(id => id).ToArray());
		}
	}
}
