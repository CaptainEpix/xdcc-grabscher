//
//  RemoteSearcherTest.cs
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
using System.IO;
using System.Linq;
using NUnit.Framework;
using XG.Business.RemoteSearch;
using XG.Extensions;
using XG.Model.Domain;

namespace XG.Test.Business.RemoteSearch
{
	[TestFixture]
	public class RemoteSearcherTest
	{
		class FakeTransport : IRemoteSearchTransport
		{
			public readonly List<string> Sent = new List<string>();
			public RemoteSearchError BotError = RemoteSearchError.None;
			public bool ListRunning;
			public bool CanSend = true;

			public RemoteSearchError CheckBot(Server aServer, Channel aChannel, string aNick)
			{
				return BotError;
			}

			public bool IsListRunning(Server aServer, string aNick)
			{
				return ListRunning;
			}

			public bool SendPrivateMessage(Server aServer, string aNick, string aText)
			{
				if (CanSend)
				{
					Sent.Add(aServer.Name + " " + aNick + ": " + aText);
				}
				return CanSend;
			}
		}

		string _path;
		Servers _servers;
		Server _server;
		Channel _channel;
		FakeTransport _transport;
		RemoteSearcher _searcher;
		DateTime _now;

		[SetUp]
		public void SetUp()
		{
			_path = Path.Combine(Path.GetTempPath(), "xg-remote-search-" + Guid.NewGuid() + ".json");
			_servers = new Servers();
			_server = AddServer("irc.alpha.example");
			_channel = _server.Channel("#lounge");
			_now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
			_transport = new FakeTransport();
			_searcher = NewSearcher();
		}

		[TearDown]
		public void TearDown()
		{
			foreach (string suffix in new[] { "", ".bak", ".tmp" })
			{
				System.IO.File.Delete(_path + suffix);
			}
		}

		Server AddServer(string aName)
		{
			_servers.Add(aName);
			var server = _servers.Server(aName);
			server.Connected = true;
			server.AddChannel("#lounge");
			server.Channel("#lounge").Connected = true;
			return server;
		}

		RemoteSearcher NewSearcher()
		{
			return new RemoteSearcher(_servers, new RemoteSearchStore(_path)) { Transport = _transport, Clock = () => _now };
		}

		Guid AddBot(string aNick, RemoteSearchMode aMode, string aServer = "irc.alpha.example")
		{
			Assert.AreEqual(RemoteSearchError.None, _searcher.SaveBot(new RemoteSearchBot { Server = aServer, Channel = "#lounge", Nick = aNick, Mode = aMode }));
			return _searcher.Bots.Single(b => b.Nick == aNick && b.Server == aServer).Guid;
		}

		void Wait(double aSeconds)
		{
			_now = _now.AddSeconds(aSeconds);
		}

		RemoteSearchHandling Pack(string aNick, int aId, string aName, Int64 aSize = 0)
		{
			return Reply(aNick, new RemoteSearchReply { Kind = RemoteSearchReply.Kinds.Pack, Text = "#" + aId + " " + aName, PackId = aId, PackName = aName, PackSize = aSize });
		}

		RemoteSearchHandling Reply(string aNick, RemoteSearchReply.Kinds aKind, string aText = "text")
		{
			return Reply(aNick, new RemoteSearchReply { Kind = aKind, Text = aText });
		}

		RemoteSearchHandling Reply(string aNick, RemoteSearchReply aReply)
		{
			return _searcher.HandleReply(_server, aNick, aReply);
		}

		RemoteSearchSession Session
		{
			get { return _searcher.Sessions.First(); }
		}

		#region CONFIGURATION

		[Test]
		public void NothingIsSentWithoutConfigurationTest()
		{
			_channel.AddBot(new Bot { Name = "Paperbot", Connected = true });
			Assert.IsEmpty(_searcher.Bots);
			Assert.AreEqual(RemoteSearchError.BotUnknown, _searcher.Search(Guid.NewGuid(), "blue teapot").Error);

			Assert.AreEqual(RemoteSearchMode.Disabled, new RemoteSearchBot().Mode);
			var bot = AddBot("Paperbot", RemoteSearchMode.Disabled);
			Assert.AreEqual(RemoteSearchError.BotDisabled, _searcher.Search(bot, "blue teapot").Error);
			Assert.IsEmpty(_transport.Sent);
		}

		[Test]
		public void CommandOfModeTest()
		{
			var bot1 = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			var bot2 = AddBot("Inkbot", RemoteSearchMode.XdccSearch);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot1, "  blue   teapot ").Error);
			Wait(6);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot2, "blue teapot").Error);
			Assert.AreEqual(new[] { "irc.alpha.example Paperbot: !search blue teapot", "irc.alpha.example Inkbot: XDCC SEARCH blue teapot" }, _transport.Sent.ToArray());
		}

		[Test]
		public void ConfigurationSurvivesRestartAndMissingBotTest()
		{
			// a bot which never announced anything is not known to XG at all
			var guid = AddBot("Silent[1]", RemoteSearchMode.PrivateSearch);
			_searcher = NewSearcher();
			var bot = _searcher.Bots.Single();
			Assert.AreEqual(guid, bot.Guid);
			Assert.AreEqual("Silent[1]", bot.Nick);
			Assert.AreEqual(RemoteSearchMode.PrivateSearch, bot.Mode);

			// and removing an offline bot does not forget it
			_channel.AddBot(new Bot { Name = "Silent[1]" });
			_channel.RemoveBot(_channel.Bot("Silent[1]"));
			Assert.AreEqual(1, _searcher.Bots.Length);

			_searcher.RemoveBot(guid);
			Assert.IsEmpty(NewSearcher().Bots);
		}

		[Test]
		public void DamagedConfigurationTest()
		{
			AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			AddBot("Inkbot", RemoteSearchMode.XdccSearch);
			System.IO.File.WriteAllText(_path, "{ \"Version\": 1, \"Bots\": [ {");
			Assert.AreEqual(1, NewSearcher().Bots.Length, "the copy before the last change");

			// entries that could send something somewhere else are dropped
			System.IO.File.WriteAllText(_path, "{ \"Version\": 1, \"Bots\": [ null," +
				"{ \"Guid\": \"" + Guid.NewGuid() + "\", \"Server\": \"irc.alpha.example\", \"Channel\": \"#lounge\", \"Nick\": \"#lounge\", \"Mode\": \"PrivateSearch\" }," +
				"{ \"Guid\": \"" + Guid.NewGuid() + "\", \"Server\": \"irc.alpha.example\", \"Channel\": \"#lounge\", \"Nick\": \"Inkbot\", \"Mode\": 7 }," +
				"{ \"Guid\": \"" + Guid.NewGuid() + "\", \"Server\": \"irc.alpha.example\", \"Channel\": \"#lounge\", \"Nick\": \"Goodbot\", \"Mode\": \"XdccSearch\" } ] }");
			Assert.AreEqual("Goodbot", NewSearcher().Bots.Single().Nick);
		}

		[Test]
		public void SaveBotChecksTest()
		{
			Func<string, string, string, RemoteSearchError> save = (server, channel, nick) =>
				_searcher.SaveBot(new RemoteSearchBot { Server = server, Channel = channel, Nick = nick, Mode = RemoteSearchMode.PrivateSearch });
			foreach (string nick in new[] { null, "", " ", "#lounge", "&local", "a b", "one,two", "bot\r\nQUIT", "a!b@c", "*", "$server", "@bot", ":bot", new string('x', 65) })
			{
				Assert.AreEqual(RemoteSearchError.NickInvalid, save("irc.alpha.example", "#lounge", nick), nick);
			}
			Assert.IsFalse(RemoteSearcher.IsValidNick("bot\n"));
			Assert.AreEqual(RemoteSearchError.ServerUnknown, save("irc.unknown.example", "#lounge", "Paperbot"));
			Assert.AreEqual(RemoteSearchError.ChannelUnknown, save("irc.alpha.example", "#other", "Paperbot"));
			Assert.AreEqual(RemoteSearchError.ChannelUnknown, save("irc.alpha.example", null, "Paperbot"));
			Assert.AreEqual(RemoteSearchError.None, save("IRC.Alpha.Example", "#LOUNGE", "Paper[bot]"));
			Assert.AreEqual("irc.alpha.example", _searcher.Bots.Single().Server);
			// the same nick for an IRC server
			Assert.AreEqual(RemoteSearchError.BotAlreadyConfigured, save("irc.alpha.example", "#lounge", "PAPER{BOT}"));

			// changing it is not adding it
			var bot = _searcher.Bots.Single();
			bot.Mode = RemoteSearchMode.XdccSearch;
			Assert.AreEqual(RemoteSearchError.None, _searcher.SaveBot(bot));
			Assert.AreEqual(RemoteSearchMode.XdccSearch, _searcher.Bots.Single().Mode);
		}

		#endregion

		#region SEARCH

		[Test]
		public void TermTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			var wrong = new Dictionary<string, RemoteSearchError>
			{
				{ "", RemoteSearchError.TermTooShort },
				{ "a b", RemoteSearchError.TermTooShort },
				{ "** --", RemoteSearchError.TermTooShort },
				{ "teapot\r\nQUIT :bye", RemoteSearchError.TermInvalid },
				{ "teapot\nPRIVMSG #lounge :hi", RemoteSearchError.TermInvalid },
				{ "teapot\0", RemoteSearchError.TermInvalid },
				{ "\u0001VERSION\u0001", RemoteSearchError.TermInvalid },
				{ "tea\u2028pot", RemoteSearchError.TermInvalid },
				{ "tea\tpot", RemoteSearchError.TermInvalid },
				{ new string('x', 201), RemoteSearchError.TermTooLong },
				{ new string('\u8336', 67), RemoteSearchError.TermTooLong }
			};
			foreach (var term in wrong)
			{
				Assert.AreEqual(term.Value, _searcher.Search(bot, term.Key).Error, term.Key);
			}
			Assert.AreEqual(RemoteSearchError.TermTooShort, _searcher.Search(bot, null).Error);
			Assert.IsEmpty(_transport.Sent);

			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot, "\u8336\u58fa").Error, "two characters can be a whole word");
			Assert.AreEqual("irc.alpha.example Paperbot: !search \u8336\u58fa", _transport.Sent.Single());
		}

		[Test]
		public void NotConnectedTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			_transport.BotError = RemoteSearchError.BotNotInChannel;
			Assert.AreEqual(RemoteSearchError.BotNotInChannel, _searcher.Search(bot, "teapot").Error);
			_transport.BotError = RemoteSearchError.None;
			_transport.ListRunning = true;
			Assert.AreEqual(RemoteSearchError.ListRunning, _searcher.Search(bot, "teapot").Error);
			_transport.ListRunning = false;
			_channel.Connected = false;
			Assert.AreEqual(RemoteSearchError.ChannelNotJoined, _searcher.Search(bot, "teapot").Error);
			_channel.Connected = true;
			_server.Connected = false;
			Assert.AreEqual(RemoteSearchError.ServerNotConnected, _searcher.Search(bot, "teapot").Error);
			_server.Connected = true;
			_channel.Connected = true;
			_searcher.Transport = null;
			Assert.AreEqual(RemoteSearchError.ServerNotConnected, _searcher.Search(bot, "teapot").Error);
			_searcher.Transport = _transport;
			_transport.CanSend = false;
			Assert.AreEqual(RemoteSearchError.SendFailed, _searcher.Search(bot, "teapot").Error);
			Assert.IsEmpty(_searcher.Sessions);
			Assert.IsEmpty(_transport.Sent);

			// nothing but a search was needed
			_transport.CanSend = true;
			Wait(60);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot, "teapot").Error);
			_server.Connected = false;
			Assert.AreEqual(RemoteSearchSession.States.Failed, Session.State);
			Assert.AreEqual(RemoteSearchError.ServerNotConnected, Session.Error);
			Assert.AreEqual(1, _transport.Sent.Count);
		}

		[Test]
		public void LimitsTest()
		{
			var bot1 = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			var bot2 = AddBot("Inkbot", RemoteSearchMode.PrivateSearch);
			AddServer("irc.beta.example");
			var bot3 = AddBot("Paperbot", RemoteSearchMode.PrivateSearch, "irc.beta.example");

			var first = _searcher.Search(bot1, "blue teapot");
			// a double click or a second browser
			var again = _searcher.Search(bot1, "Blue Teapot");
			Assert.AreEqual(first.Session, again.Session);
			Assert.IsTrue(again.FromMemory);
			Assert.AreEqual(RemoteSearchError.SearchRunning, _searcher.Search(bot1, "red teapot").Error);

			// the network limit does not count for another network
			var answer = _searcher.Search(bot2, "blue teapot");
			Assert.AreEqual(RemoteSearchError.Cooldown, answer.Error);
			Assert.AreEqual(5, answer.Seconds);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot3, "blue teapot").Error);
			Assert.AreEqual(2, _transport.Sent.Count);

			Pack("Paperbot", 3, "Blue.Teapot.txt");
			Wait(20);
			Assert.AreEqual(RemoteSearchSession.States.Finished, _searcher.Sessions.Single(s => s.Guid == first.Session).State);
			answer = _searcher.Search(bot1, "red teapot");
			Assert.AreEqual(RemoteSearchError.Cooldown, answer.Error);
			Assert.AreEqual(40, answer.Seconds);
			Assert.IsTrue(_searcher.Search(bot1, "blue teapot").FromMemory);
			Wait(40);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot1, "red teapot").Error);

			// after some minutes the results may have changed
			Wait(300);
			Assert.IsFalse(_searcher.Search(bot1, "blue teapot").FromMemory);
			Assert.AreEqual(4, _transport.Sent.Count);
		}

		[Test]
		public void IgnoredTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			_searcher.Search(bot, "blue teapot");
			_searcher.BotIgnoresUs(_server, "paperbot", 300);
			Assert.AreEqual(RemoteSearchError.BotIgnoresUs, Session.Error);
			Wait(100);
			var answer = _searcher.Search(bot, "blue teapot");
			Assert.AreEqual(RemoteSearchError.BotIgnoresUs, answer.Error);
			Assert.AreEqual(200, answer.Seconds);
			Wait(200);
			Assert.AreEqual(RemoteSearchError.None, _searcher.Search(bot, "blue teapot").Error);
		}

		#endregion

		#region ANSWERS

		[Test]
		public void ResultsTest()
		{
			_searcher.Search(AddBot("Paper[bot]", RemoteSearchMode.PrivateSearch), "teapot");
			Assert.AreEqual(RemoteSearchSession.States.Searching, Session.State);
			Assert.AreEqual(RemoteSearchHandling.Consumed, Reply("Paper[bot]", RemoteSearchReply.Kinds.Header));
			// IRC servers do not care about the case, and {} are lower case []
			Assert.AreEqual(RemoteSearchHandling.Consumed, Pack("PAPER{BOT}", 12, "Blue.Teapot.txt", 1024));
			Assert.AreEqual(RemoteSearchSession.States.Receiving, Session.State);
			Pack("Paper[bot]", 12, "Blue.Teapot.txt", 1024);
			Pack("Paper[bot]", 800, "Red.Teapot.txt");
			Pack("Paper[bot]", 800, "Green.Teapot.txt");
			Assert.AreEqual(new[] { "12 Blue.Teapot.txt False", "800 Red.Teapot.txt True", "800 Green.Teapot.txt True" },
				Session.Results.Select(r => r.PackId + " " + r.Name + " " + r.Ambiguous).ToArray());

			// an unrelated line does not keep the search open
			Wait(10);
			Assert.AreEqual(RemoteSearchHandling.DuringSearch, Reply("Paper[bot]", RemoteSearchReply.Kinds.Other, "Visit our website!"));
			Wait(5);
			Assert.AreEqual(RemoteSearchSession.States.Finished, Session.State);
			Assert.AreEqual("Visit our website!", Session.Messages.Single());

			// late, but not an announcement either
			Assert.AreEqual(RemoteSearchHandling.Consumed, Pack("Paper[bot]", 13, "Old.Teapot.txt"));
			Assert.AreEqual(4, Session.Results.Count);
			Wait(120);
			Assert.AreEqual(RemoteSearchHandling.NotOurs, Pack("Paper[bot]", 14, "Late.Teapot.txt"));
			Assert.AreEqual(4, Session.Results.Count);
			Assert.IsEmpty(_channel.Bots, "nothing of it is an announcement");
		}

		[Test]
		public void OthersAreIgnoredTest()
		{
			var beta = AddServer("irc.beta.example");
			_searcher.Search(AddBot("Paperbot", RemoteSearchMode.PrivateSearch), "teapot");
			Assert.AreEqual(RemoteSearchHandling.NotOurs, Pack("Paperbot2", 1, "Teapot.txt"));
			Assert.AreEqual(RemoteSearchHandling.NotOurs, _searcher.HandleReply(beta, "Paperbot",
				new RemoteSearchReply { Kind = RemoteSearchReply.Kinds.Pack, PackId = 1, PackName = "Teapot.txt" }));
			Assert.IsFalse(_searcher.IsListening(beta, "Paperbot"));
			Assert.IsTrue(_searcher.IsListening(_server, "PAPERBOT"));
			Assert.IsEmpty(Session.Results);
		}

		[Test]
		public void NoAnswerTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			_searcher.Search(bot, "teapot");
			Reply("Paperbot", RemoteSearchReply.Kinds.Header);
			Wait(30);
			Assert.AreEqual(RemoteSearchSession.States.NoAnswer, Session.State);
			Assert.AreEqual(1, _transport.Sent.Count, "no other command is tried");

			// no answer is not remembered as "nothing", but the bot still is not asked too often
			Assert.AreEqual(RemoteSearchError.Cooldown, _searcher.Search(bot, "teapot").Error);
			Wait(30);
			Assert.IsFalse(_searcher.Search(bot, "teapot").FromMemory);
		}

		[Test]
		public void EndsOfSearchTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.XdccSearch);
			_searcher.Search(bot, "teapot");
			Assert.AreEqual(RemoteSearchHandling.Consumed, Reply("Paperbot", RemoteSearchReply.Kinds.NothingFound));
			Assert.AreEqual(RemoteSearchSession.States.NothingFound, Session.State);
			Assert.IsTrue(_searcher.Search(bot, "teapot").FromMemory);

			Wait(60);
			_searcher.Search(bot, "cup");
			Pack("Paperbot", 1, "Cup.txt");
			Assert.AreEqual(RemoteSearchHandling.Consumed, Reply("Paperbot", RemoteSearchReply.Kinds.LimitReached));
			Assert.AreEqual(RemoteSearchSession.States.Finished, Session.State);
			Assert.IsTrue(Session.Truncated);

			Wait(60);
			_searcher.Search(bot, "spoon");
			Reply("Paperbot", RemoteSearchReply.Kinds.Unsupported);
			Assert.AreEqual(RemoteSearchSession.States.Failed, Session.State);
			Assert.AreEqual(RemoteSearchError.Unsupported, Session.Error);

			Wait(60);
			var search = _searcher.Search(bot, "saucer");
			Pack("Paperbot", 2, "Saucer.txt");
			_searcher.Cancel(search.Session);
			Assert.AreEqual(RemoteSearchHandling.Consumed, Pack("Paperbot", 3, "Saucer2.txt"), "the bot does not know about it");
			Assert.AreEqual(RemoteSearchSession.States.Cancelled, Session.State);
			Assert.AreEqual(1, Session.Results.Count);
			Assert.AreEqual(4, _transport.Sent.Count);
		}

		[Test]
		public void EndlessAnswerTest()
		{
			var bot = AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			_searcher.Search(bot, "teapot");
			for (int a = 1; a <= 300; a++)
			{
				Pack("Paperbot", a, "Teapot." + a + ".txt");
			}
			Assert.AreEqual(RemoteSearcher.MaxResults, Session.Results.Count);
			Assert.IsTrue(Session.Truncated);
			for (int a = 0; a < 30; a++)
			{
				Reply("Paperbot", RemoteSearchReply.Kinds.Other, new string('x', 1000));
				Pack("Paperbot", 1, "Teapot.1.txt");
				Wait(10);
			}
			Assert.AreEqual(RemoteSearchSession.States.Finished, Session.State);
			Assert.AreEqual(RemoteSearcher.MaxMessages, Session.Messages.Count);
			Assert.AreEqual(RemoteSearcher.MaxMessageLength, Session.Messages[0].Length);

			Wait(15 * 60);
			Assert.IsEmpty(_searcher.Sessions);
		}

		#endregion

		#region DOWNLOAD

		RemoteSearchSession SearchTeapot(params int[] aIds)
		{
			var bot = _searcher.Bots.Any() ? _searcher.Bots[0].Guid : AddBot("Paperbot", RemoteSearchMode.PrivateSearch);
			_searcher.Search(bot, "teapot");
			foreach (int id in aIds)
			{
				Pack("Paperbot", id, "Teapot Number " + id + ".mkv");
			}
			return Session;
		}

		RemoteSearcher.DownloadAnswer Download(int aId, bool aReplaceKnown = false)
		{
			return _searcher.Download(Session.Guid, Session.Results.Single(r => r.PackId == aId).Guid, aReplaceKnown);
		}

		[Test]
		public void SearchDoesNotTouchKnownPacketsTest()
		{
			var bot = new Bot { Name = "Paperbot", Connected = true };
			_channel.AddBot(bot);
			for (int a = 1; a <= 1000; a++)
			{
				bot.AddPacket(new Packet { Id = a, Name = "Known." + a + ".mkv", Size = a, Enabled = a == 7 });
			}
			SearchTeapot(5, 7, 2000);
			Wait(100);
			Assert.AreEqual(RemoteSearchSession.States.Finished, Session.State);
			Assert.AreEqual(1000, bot.Packets.Count());
			Assert.IsTrue(bot.Packets.All(p => p.Name == "Known." + p.Id + ".mkv" && p.Size == p.Id && p.Enabled == (p.Id == 7) && !p.FromRemoteSearch));
			Assert.AreEqual(1, _transport.Sent.Count);
		}

		[Test]
		public void DownloadFromUnknownBotTest()
		{
			SearchTeapot(5, 6);
			Assert.AreEqual(RemoteSearchError.None, Download(5).Error);
			var packet = _channel.Bot("Paperbot").Packets.Single();
			Assert.IsTrue(packet.Enabled && packet.FromRemoteSearch && packet.RequestedByRemoteSearch);
			Assert.AreEqual("Teapot Number 5.mkv", packet.Name);
			Assert.AreEqual(0, packet.Size);
			Assert.AreEqual(RemoteSearchResult.DownloadStates.Queued, Session.Results[0].DownloadState);
			Assert.AreEqual(RemoteSearchResult.DownloadStates.None, Session.Results[1].DownloadState);
			Assert.AreEqual(RemoteSearchError.AlreadyQueued, Download(5).Error);
			Assert.AreEqual(1, _transport.Sent.Count, "the queue sends the request, not the search");

			packet.Connected = true;
			Assert.AreEqual(RemoteSearchResult.DownloadStates.Downloading, Session.Results[0].DownloadState);
			packet.Connected = false;
			packet.Enabled = false;
			Assert.AreEqual(RemoteSearchResult.DownloadStates.Stopped, Session.Results[0].DownloadState);
			_searcher.FileFinished(null, new EventArgs<XG.Model.Domain.File, Packet[], string, bool>(null, new[] { packet }, "", true));
			Assert.AreEqual(RemoteSearchResult.DownloadStates.Completed, Session.Results[0].DownloadState);
		}

		[Test]
		public void DownloadOfKnownNumberTest()
		{
			var bot = new Bot { Name = "Paperbot", Connected = true };
			_channel.AddBot(bot);
			bot.AddPacket(new Packet { Id = 5, Name = "Teapot.Number.5.mkv", Size = 500 });
			bot.AddPacket(new Packet { Id = 6, Name = "Something.Else.mkv", Size = 600, RealName = "Something.Else.mkv", RealSize = 601 });
			bot.AddPacket(new Packet { Id = 7, Name = "Third.File.mkv", Size = 700, Enabled = true });
			SearchTeapot(5, 6, 7);

			Assert.AreEqual(RemoteSearchError.None, Download(5).Error, "only written in another way");
			Assert.AreEqual("Teapot.Number.5.mkv", bot.Packet(5).Name);
			Assert.IsFalse(bot.Packet(5).FromRemoteSearch);
			Assert.IsTrue(bot.Packet(5).Enabled);

			var answer = Download(6);
			Assert.AreEqual(RemoteSearchError.OtherFileKnown, answer.Error);
			Assert.AreEqual("Something.Else.mkv", answer.KnownName);
			Assert.IsFalse(bot.Packet(6).Enabled);
			Assert.AreEqual("Something.Else.mkv", bot.Packet(6).Name);
			Assert.AreEqual(RemoteSearchError.None, Download(6, true).Error);
			Assert.AreEqual("Teapot Number 6.mkv", bot.Packet(6).Name);
			Assert.AreEqual("", bot.Packet(6).RealName);
			Assert.AreEqual(3, bot.Packets.Count());

			// a download that is already queued is not replaced by another file
			answer = Download(7, true);
			Assert.AreEqual(RemoteSearchError.AlreadyQueued, answer.Error);
			Assert.AreEqual("Third.File.mkv", answer.KnownName);
			Assert.AreEqual("Third.File.mkv", bot.Packet(7).Name);
			Assert.AreEqual(RemoteSearchResult.DownloadStates.None, Session.Results[2].DownloadState);
		}

		[Test]
		public void DownloadUsesTheSameBotTest()
		{
			// its packets are stored in another channel it shares with XG, and somebody else has its name on another server
			_server.AddChannel("#garden");
			var bot = new Bot { Name = "Paperbot", Connected = true };
			_server.Channel("#garden").AddBot(bot);
			var stranger = new Bot { Name = "Paperbot", Connected = true };
			AddServer("irc.beta.example").Channel("#lounge").AddBot(stranger);

			SearchTeapot(5);
			Assert.AreEqual(RemoteSearchError.None, Download(5).Error);
			Assert.IsNotNull(bot.Packet(5));
			Assert.IsNull(_channel.Bot("Paperbot"));
			Assert.IsEmpty(stranger.Packets);
		}

		[Test]
		public void DownloadRefusedTest()
		{
			SearchTeapot(5);
			var session = Session;
			_transport.BotError = RemoteSearchError.BotNotInChannel;
			Assert.AreEqual(RemoteSearchError.BotNotInChannel, Download(5).Error);
			_transport.BotError = RemoteSearchError.None;
			Wait(3600);
			Assert.AreEqual(RemoteSearchError.ResultExpired, _searcher.Download(session.Guid, session.Results[0].Guid, false).Error);
			Assert.IsEmpty(_channel.Bots);
		}

		#endregion
	}
}
