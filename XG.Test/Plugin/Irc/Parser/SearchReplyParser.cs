//
//  SearchReplyParser.cs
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
using System.Globalization;
using System.Threading;
using NUnit.Framework;
using XG.Business.RemoteSearch;

namespace XG.Test.Plugin.Irc.Parser
{
	[TestFixture]
	public class SearchReplyParser
	{
		static void IsPack(string aLine, int aId, string aName, Int64 aSize)
		{
			var reply = XG.Plugin.Irc.Parser.SearchReplyParser.Parse(aLine);
			Assert.AreEqual(RemoteSearchReply.Kinds.Pack, reply.Kind, aLine);
			Assert.AreEqual(aId, reply.PackId, aLine);
			Assert.AreEqual(aName, reply.PackName, aLine);
			Assert.AreEqual(aSize, reply.PackSize, aLine);
		}

		static void Is(RemoteSearchReply.Kinds aKind, params string[] aLines)
		{
			foreach (string line in aLines)
			{
				Assert.AreEqual(aKind, XG.Plugin.Irc.Parser.SearchReplyParser.Parse(line).Kind, line);
			}
		}

		[Test]
		public void PackListRowTest()
		{
			IsPack("#12   3x [ 85M] Blue.Teapot.S01E01.mkv", 12, "Blue.Teapot.S01E01.mkv", 85L << 20);
			IsPack("\u0002#1234\u0002  107x [1.5G] \u000304,01Blue\u000f \u001dTeapot\u001d.mkv", 1234, "Blue Teapot.mkv", 3L << 29);
			IsPack("  #7     0x   [<1K]   A  B.txt  ", 7, "A B.txt", 1024);
			IsPack("#9 1x [350M] \u0004ff0000Caf\u00e9 No. #5 [x265].mkv", 9, "Caf\u00e9 No. 5 [x265].mkv", 350L << 20);
			IsPack("#9 1x [350] Unit.mkv", 9, "[350] Unit.mkv", 0);
		}

		[Test]
		public void PackListRowInOtherCultureTest()
		{
			var culture = Thread.CurrentThread.CurrentCulture;
			Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
			try
			{
				IsPack("#1 1x [1.5G] Teapot.mkv", 1, "Teapot.mkv", 3L << 29);
			}
			finally
			{
				Thread.CurrentThread.CurrentCulture = culture;
			}
		}

		[Test]
		public void IrofferSearchTest()
		{
			IsPack(" - Pack #123 matches, \"Blue.Teapot.mkv\"", 123, "Blue.Teapot.mkv", 0);
			IsPack("\u0002- Pack #5 matches, \"A \"quoted\" name\"\u0002", 5, "A quoted name", 0);
			Is(RemoteSearchReply.Kinds.Header, "Searching for \"teapot\"...", "\u0002Searching for \"nothing found\"...");
			Is(RemoteSearchReply.Kinds.LimitReached, "Search limit exceeded, please check the packlist for more results.");
			Is(RemoteSearchReply.Kinds.NothingFound, "Sorry, nothing was found, try a XDCC LIST");
			Is(RemoteSearchReply.Kinds.Unsupported, "Sorry, this command is unsupported");
		}

		[Test]
		public void OtherBotsTest()
		{
			IsPack("#42 Blue.Teapot.mkv", 42, "Blue.Teapot.mkv", 0);
			IsPack("#42: [1.5 GB] Blue.Teapot.mkv", 42, "Blue.Teapot.mkv", 3L << 29);
			IsPack("* #42 - (700MiB) Blue Teapot.mkv", 42, "Blue Teapot.mkv", 700L << 20);
			IsPack("Pack #42 | Blue.Teapot.mkv", 42, "Blue.Teapot.mkv", 0);
			Is(RemoteSearchReply.Kinds.Header, "Search results for teapot:", "Results for 'teapot'", "*** Search Results ***");
			Is(RemoteSearchReply.Kinds.NothingFound, "No results found.", "No matches", "no packs found for teapot", "** 0 results", "Keine Treffer", "Nothing found!");
		}

		[Test]
		public void UnrelatedLinesTest()
		{
			Is(RemoteSearchReply.Kinds.Other,
				"", "   ", null,
				"** Sending you pack #5 (\"Blue.Teapot.mkv\"), which is 85MB. (resume supported)",
				"** Invalid Pack Number, Try Again",
				"** You can only have 1 transfer at a time, Added you to the main queue for pack 5 (\"x\") in position 2.",
				"Join #lounge and #garden for more!",
				"#lounge is the place to be",
				"To request a file type: \"/msg Paperbot xdcc send #x\"",
				"Notice: new packs every day",
				"#0 1x [1M] Zero.mkv",
				"#99999999999999999999 1x [1M] Overflow.mkv",
				"#5 1x [1M] ??");
		}

		[Test]
		public void HugeLineTest()
		{
			// no pattern may need more than a moment for a hostile line
			var watch = System.Diagnostics.Stopwatch.StartNew();
			foreach (string text in new[] { new string('*', 5000), "Pack #1 matches, " + new string('"', 5000) + "x", "#1 " + new string(' ', 5000), "#1 [" + new string('9', 5000), new string('\u0004', 5000) })
			{
				XG.Plugin.Irc.Parser.SearchReplyParser.Parse(text);
			}
			Assert.Less(watch.ElapsedMilliseconds, 3000);
		}
	}
}
