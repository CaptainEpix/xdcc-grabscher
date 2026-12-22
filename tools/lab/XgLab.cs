//
//  XgLab.cs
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

// Starts the complete XG application like XG.Application does (database, IRC and
// webserver plugins), but seeds a lab IRC server, channel and API key first and
// logs at INFO level to the console. Used by tools/lab/run.sh.
//
// Usage: mono XgLab.exe <irc host> <irc port> <channel> <api key guid> <web port>

using System;
using System.IO;
using System.Linq;
using System.Threading;
using log4net.Appender;
using log4net.Core;
using log4net.Layout;
using log4net.Repository.Hierarchy;
using Microsoft.AspNet.SignalR;
using Microsoft.AspNet.SignalR.Hubs;
using XG.Business;
#if REMOTE_SEARCH
using XG.Business.RemoteSearch;
#endif
using XG.Config.Properties;
using XG.Model.Domain;

// Prints how the calls of the web page end, the browser is not told why a call failed.
class HubCallLog : HubPipelineModule
{
	protected override object OnAfterIncoming(object result, IHubIncomingInvokerContext context)
	{
		Print("answered", context);
		return base.OnAfterIncoming(result, context);
	}

	protected override void OnIncomingError(ExceptionContext exceptionContext, IHubIncomingInvokerContext context)
	{
		Print(exceptionContext.Error is NotAuthorizedException ? "refused" : "failed", context);
		base.OnIncomingError(exceptionContext, context);
	}

	static void Print(string aResult, IHubIncomingInvokerContext aContext)
	{
		Console.WriteLine("LAB hub call " + aResult + " " + aContext.MethodDescriptor.Hub.Name + "." + aContext.MethodDescriptor.Name);
	}
}

class XgLab
{
	static App _app;

	static void Main(string[] args)
	{
		string ircHost = args[0];
		int ircPort = int.Parse(args[1]);
		string channelName = args[2];
		var apiKeyGuid = new Guid(args[3]);
		int webPort = int.Parse(args[4]);

		var root = ((Hierarchy)log4net.LogManager.GetRepository()).Root;
		var appender = new ConsoleAppender
		{
			Layout = new PatternLayout("%date{HH:mm:ss,fff} %-5level [%thread] %logger{1} %message%newline"),
			Threshold = Level.Info
		};
		appender.ActivateOptions();
		root.AddAppender(appender);
		root.Repository.Configured = true;

		string appData = Settings.Default.GetAppDataPath();
		Settings.Default.TempPath = appData + "tmp" + Path.DirectorySeparatorChar;
		Settings.Default.ReadyPath = appData + "dl" + Path.DirectorySeparatorChar;
		Settings.Default.WebserverPort = webPort;
		Directory.CreateDirectory(Settings.Default.TempPath);
		Directory.CreateDirectory(Settings.Default.ReadyPath);
		Settings.Default.Save();

		_app = new App();

		var server = _app.Servers.Server(ircHost);
		if (server == null)
		{
			_app.Servers.Add(ircHost, ircPort);
			server = _app.Servers.Server(ircHost);
			server.AddChannel(channelName);
			server.Channel(channelName).Enabled = true;
			Console.WriteLine("LAB seeded server " + ircHost + ":" + ircPort + " " + channelName);
		}

		if (_app.ApiKeys.WithGuid(apiKeyGuid) == null)
		{
			var key = new ApiKey { Name = "lab", Enabled = true };
			key.Guid = apiKeyGuid;
			_app.ApiKeys.Add(key);
		}

		GlobalHost.HubPipeline.AddModule(new HubCallLog());
		_app.AddPlugin(new XG.Plugin.Irc.Plugin());
		var webServer = new XG.Plugin.Webserver.Plugin { RrdDB = _app.RrdDb };
		webServer.OnShutdown += delegate { _app.Shutdown(webServer); };
		_app.AddPlugin(webServer);
		_app.OnShutdownComplete += delegate { Environment.Exit(0); };
		_app.Start(typeof(App).ToString());
		Console.WriteLine("LAB started");

		// commands on stdin, like clicking in the web UI:
		//   enable <bot> <pack>   disable <bot> <pack>   packets   quit
		//   join <irc host> <irc port> <channel>
		//   search-bot <irc host> <channel> <bot> <Disabled|PrivateSearch|XdccSearch>
		//   search <irc host> <bot> <words>   searches
		//   search-get <irc host> <bot> <pack>   download from the latest search on the bot
		string line;
		while ((line = Console.ReadLine()) != null && line != "quit")
		{
			try
			{
				Command(line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
			}
			catch (Exception ex)
			{
				Console.WriteLine("LAB command failed: " + ex.Message);
			}
		}
		_app.Shutdown("lab");
		Thread.Sleep(Timeout.Infinite);
	}

	static void Command(string[] aArgs)
	{
		if (aArgs.Length == 0)
		{
			return;
		}
		var packets = from server in _app.Servers.All from channel in server.Channels from bot in channel.Bots from packet in bot.Packets select packet;
		switch (aArgs[0])
		{
			case "enable":
			case "disable":
				var packet = packets.First(p => p.Parent.Name == aArgs[1] && p.Id == int.Parse(aArgs[2]));
				packet.Enabled = aArgs[0] == "enable";
				Console.WriteLine("LAB " + aArgs[0] + "d " + packet);
				break;
			case "join":
				_app.Servers.Add(aArgs[1], int.Parse(aArgs[2]));
				_app.Servers.Server(aArgs[1]).AddChannel(aArgs[3]);
				_app.Servers.Server(aArgs[1]).Channel(aArgs[3]).Enabled = true;
				break;
#if REMOTE_SEARCH
			case "search-bot":
				Console.WriteLine("LAB search-bot " + aArgs[3] + " " + RemoteSearcher.Default.SaveBot(new RemoteSearchBot
				{
					Server = aArgs[1], Channel = aArgs[2], Nick = aArgs[3], Mode = (RemoteSearchMode) Enum.Parse(typeof(RemoteSearchMode), aArgs[4])
				}));
				break;
			case "search":
				var searchBot = RemoteSearcher.Default.Bots.First(b => b.Server == aArgs[1] && b.Nick == aArgs[2]);
				var answer = RemoteSearcher.Default.Search(searchBot.Guid, string.Join(" ", aArgs.Skip(3)));
				Console.WriteLine("LAB search " + aArgs[1] + " " + aArgs[2] + " " + answer.Error + (answer.FromMemory ? " from memory" : ""));
				break;
			case "searches":
				foreach (var s in RemoteSearcher.Default.Sessions)
				{
					Console.WriteLine("LAB session " + s.Server + " " + s.Nick + " \"" + s.Term + "\" " + s.State + " " + s.Error + " results=" + s.Results.Count + " truncated=" + s.Truncated);
					foreach (var r in s.Results)
					{
						Console.WriteLine("LAB result " + s.Server + " " + s.Nick + " #" + r.PackId + " " + r.DownloadState + " " + r.Name);
					}
				}
				Console.WriteLine("LAB searches end");
				break;
			case "search-get":
				var session = RemoteSearcher.Default.Sessions.First(s => s.Server == aArgs[1] && s.Nick == aArgs[2]);
				var download = RemoteSearcher.Default.Download(session.Guid, session.Results.First(r => r.PackId == int.Parse(aArgs[3])).Guid, false);
				Console.WriteLine("LAB search-get " + aArgs[2] + " " + aArgs[3] + " " + download.Error + " " + download.KnownName);
				break;
#endif
			case "packets":
				foreach (var p in packets)
				{
					Console.WriteLine("LAB packet " + p.Parent.Name + " #" + p.Id + " enabled=" + p.Enabled + " connected=" + p.Connected + " " + p.Name);
				}
				break;
		}
	}
}
