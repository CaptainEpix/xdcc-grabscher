// 
//  Plugin.cs
//  This file is part of XG - XDCC Grabscher
//  http://www.larsformella.de/lang/en/portfolio/programme-software/xg
//  
//  Author:
//       Lars Formella <ich@larsformella.de>
// 
//  Copyright (c) 2012 Lars Formella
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
using System.Net;
using XG.Business.Helper;
using XG.Business.RemoteSearch;
using XG.Config.Properties;
using XG.Extensions;
using XG.Model.Domain;
using XG.Plugin;
using log4net;

namespace XG.Plugin.Irc
{
	public class Plugin : APlugin, IRemoteSearchTransport
	{
		#region VARIABLES

		static readonly ILog _log = LogManager.GetLogger(typeof(Plugin));

		readonly HashSet<IrcConnection> _connections = new HashSet<IrcConnection>();
		readonly HashSet<BotDownload> _botDownloads = new HashSet<BotDownload>();

		// failed DCC connections per packet; some bots only accept connections on part of their ports
		readonly Dictionary<Guid, int> _connectFailures = new Dictionary<Guid, int>();
		public const int MaxConnectAttempts = 3;
		readonly HashSet<Download> _xdccListDownloads = new HashSet<Download>();

		readonly Parser.Parser _parser = new Parser.Parser();

		// bots whose offer came while every download slot or passive port was taken, oldest first
		readonly List<Bot> _waitingForSlot = new List<Bot>();

		#endregion

		#region AWorker

		protected override void StartRun()
		{
			_parser.OnAddDownload += BotConnect;
			_parser.OnNoFreeSlot += (aSender, aEventArgs) => WaitForSlot(aEventArgs.Value1);
			_parser.OnDownloadXdccList += DownloadXdccList;
			_parser.OnNotificationAdded += AddNotification;
			_parser.OnRemoveDownload += (aSender, aEventArgs) => BotDisconnect(aEventArgs.Value1);
			_parser.Initialize();
			if (RemoteSearcher.Default != null)
			{
				RemoteSearcher.Default.Transport = this;
			}
			// know the public address before the first passive offer arrives
			PassiveDcc.Prepare();

			foreach (Server server in Servers.All)
			{
				if (server.Enabled)
				{
					ServerConnect(server);
				}
			}

			AddRepeatingJob(typeof(Job.TimerTrigger), "Trigger", "IrcPlugin", Settings.Default.RunLoopTime,
				new JobItem("Plugin", this));
		}

		protected override void StopRun()
		{
			if (RemoteSearcher.Default != null)
			{
				RemoteSearcher.Default.Transport = null;
			}
			_parser.DeInitialize();

			foreach (var connection in _connections.ToArray())
			{
				connection.Stop();
			}

			foreach (var download in _botDownloads.ToArray())
			{
				download.Stop();
			}
		}

		#endregion

		#region EVENTHANDLER

		protected override void ObjectAdded(object aSender, EventArgs<AObject, AObject> aEventArgs)
		{
			if (aEventArgs.Value2 is Server && aEventArgs.Value2.Enabled)
			{
				var aServer = aEventArgs.Value2 as Server;
				ServerConnect(aServer);
			}
		}

		protected override void ObjectRemoved(object aSender, EventArgs<AObject, AObject> aEventArgs)
		{
			if (aEventArgs.Value2 is Server)
			{
				var aServer = aEventArgs.Value2 as Server;
				aServer.Enabled = false;
				ServerDisconnect(aServer);
			}
		}

		protected override void ObjectEnabledChanged(object aSender, EventArgs<AObject> aEventArgs)
		{
			// a newly enabled packet gets all connection attempts again
			var packet = aEventArgs.Value1 as Packet;
			if (packet != null && packet.Enabled)
			{
				lock (_connectFailures)
				{
					_connectFailures.Remove(packet.Guid);
				}
			}

			if (aEventArgs.Value1 is Server)
			{
				var aServer = aEventArgs.Value1 as Server;

				if (aEventArgs.Value1.Enabled)
				{
					ServerConnect(aServer);
				}
				else
				{
					ServerDisconnect(aServer);
				}
			}
		}

		#endregion

		#region IRC CONNECTION

		void ServerConnect(Server aServer)
		{
			if (!aServer.Enabled)
			{
				_log.Error("ServerConnect(" + aServer + ") is not enabled");
				return;
			}

			IrcConnection connection = _connections.SingleOrDefault(c => c.Server == aServer);
			if (connection == null)
			{
				_log.Info("ServerConnect(" + aServer + ")");

				connection = new IrcConnection
				{
					Server = aServer,
					Parser = _parser,
					Scheduler = Scheduler
				};
				_connections.Add(connection);

				connection.OnDisconnected += ServerDisconnected;
				connection.OnNotificationAdded += AddNotification;
				connection.Start(aServer.ToString());
			}
			else
			{
				_log.Error("ServerConnect(" + aServer + ") is already in the list");
			}
		}

		public void TryServerConnect(Server aServer)
		{
			ServerConnect(aServer);
		}

		void ServerDisconnect(Server aServer)
		{
			IrcConnection connection = _connections.SingleOrDefault(c => c.Server == aServer);
			if (connection != null)
			{
				_log.Info("ServerDisconnect(" + aServer + ")");
				connection.Disconnect();
			}
			else
			{
				_log.Error("ServerDisconnect(" + aServer + ") is not in the list");
			}
		}

		void ServerDisconnected(object aSender, EventArgs<Server> aEventArgs)
		{
			IrcConnection connection = _connections.SingleOrDefault(c => c.Server == aEventArgs.Value1);
			if (connection != null)
			{
				_log.Info("ServerDisconnected(" + aEventArgs.Value1 + ")");

				connection.OnDisconnected -= ServerDisconnected;
				connection.OnNotificationAdded -= AddNotification;

				connection.Server = null;
				connection.Parser = null;

				_connections.Remove(connection);

				if (AllowRunning && aEventArgs.Value1.Enabled)
				{
					// if the lifetime of a connection was to low, we should sleep some time before try connecting again
					if (connection.TimeConnected < 10)
					{
						_log.Info("ServerReconnect(" + aEventArgs.Value1 + ") in " + Settings.Default.CommandWaitTime + " seconds");
						AddFutureJob(typeof(Job.ServerConnect), "ServerConnect." + aEventArgs.Value1, "IrcPlugin", Settings.Default.CommandWaitTime, 
							new JobItem("Server", aEventArgs.Value1),
							new JobItem("Plugin", this));
					}
					else
					{
						_log.Info("ServerReconnect(" + aEventArgs.Value1 + ")");
						ServerConnect(aEventArgs.Value1);
					}
				}
			}
			else
			{
				_log.Error("ServerDisconnected(" + aEventArgs.Value1 + ") is not in the list");
			}
		}

		#endregion

		#region BOT CONNECTION

		void BotConnect(object aSender, EventArgs<Packet, Int64, IPAddress, int> aEventArgs)
		{
			// the listening port of a passive offer, reserved by the parser
			var passive = PassiveDcc.Claim(aEventArgs.Value1.Guid);

			int currentDownloadCount = (from file in Files.All where file.Connected select file).Count();
			if (Settings.Default.MaxDownloads > 0 && currentDownloadCount >= Settings.Default.MaxDownloads)
			{
				_log.Error("BotConnect(" + aEventArgs.Value1 + ") skipping, because already " + Settings.Default.MaxDownloads + " packets are downloading");
				PassiveDcc.Release(passive);
				WaitForSlot(aEventArgs.Value1.Parent);

				IrcConnection connection = _connections.SingleOrDefault(c => c.Server == aEventArgs.Value1.Parent.Parent.Parent);
				if (connection != null)
				{
					connection.AddBotToQueue(aEventArgs.Value1.Parent, Settings.Default.BotWaitTime);
				}
				return;
			}

			var download = _botDownloads.SingleOrDefault(c => c.Packet == aEventArgs.Value1);
			if (download == null)
			{
				download = new BotDownload
				{
					Files = Files,
					Packet = aEventArgs.Value1,
					StartSize = aEventArgs.Value2,
					IP = aEventArgs.Value3,
					Port = aEventArgs.Value4,
					Passive = passive,
					MaxData = aEventArgs.Value1.RealSize - aEventArgs.Value2,
					Scheduler = Scheduler
				};

				download.OnDisconnected += BotDisconnected;
				download.OnNotificationAdded += AddNotification;

				_botDownloads.Add(download);
				download.Start(aEventArgs.Value3 + ":" + aEventArgs.Value4);
			}
			else
			{
				// uhh - that should not happen
				_log.Error("BotConnect(" + aEventArgs.Value1 + ") is already downloading");
				PassiveDcc.Release(passive);
			}
		}

		void WaitForSlot(Bot aBot)
		{
			lock (_waitingForSlot)
			{
				if (!_waitingForSlot.Contains(aBot))
				{
					_log.Info("WaitForSlot(" + aBot + ") asking again when a download is finished");
					_waitingForSlot.Add(aBot);
				}
			}
		}

		/// <summary>
		/// A download ended, so its slot (and its passive port) is free: ask the bots which had to wait,
		/// instead of letting them wait for the long "no answer" timer of their request.
		/// </summary>
		void WakeWaitingBots()
		{
			int free = Settings.Default.MaxDownloads > 0
				? Settings.Default.MaxDownloads - (from file in Files.All where file.Connected select file).Count()
				: int.MaxValue;
			var wake = new List<Bot>();
			lock (_waitingForSlot)
			{
				while (free-- > 0 && _waitingForSlot.Count > 0)
				{
					wake.Add(_waitingForSlot[0]);
					_waitingForSlot.RemoveAt(0);
				}
			}
			foreach (var bot in wake)
			{
				var connection = _connections.SingleOrDefault(c => c.Server == bot.Parent.Parent);
				if (connection != null)
				{
					_log.Info("WakeWaitingBots() asking " + bot + " again");
					connection.RescheduleBot(bot, 2);
				}
			}
		}

		void BotDisconnect(Bot aBot)
		{
			var download = _botDownloads.SingleOrDefault(c => c.Packet.Parent == aBot);
			if (download != null)
			{
				download.Stop();
			}
		}

		void BotDisconnected(object aSender, EventArgs<Packet> aEventArgs)
		{
			var download = _botDownloads.SingleOrDefault(c => c.Packet == aEventArgs.Value1);
			if (download != null)
			{
				download.Packet = null;

				download.OnDisconnected -= BotDisconnected;
				download.OnNotificationAdded -= AddNotification;
				_botDownloads.Remove(download);

				if (!AllowRunning)
				{
					return;
				}

				try
				{
					// if the connection never connected, there will be no file
					// and if we manually stopped the packet there will be file also
					// the missing size is negative?!
					if (download.File != null && download.File.MissingSize <= 0)
					{
						// do this here because the bothandler sets the file state
						FileActions.FinishFile(download.File);
					}
				}
				catch (Exception ex)
				{
					_log.Fatal("BotDisconnected()", ex);
				}

				try
				{
					IrcConnection connection = _connections.SingleOrDefault(c => c.Server == aEventArgs.Value1.Parent.Parent.Parent);
					if (download.ConnectFailed)
					{
						ConnectFailed(aEventArgs.Value1, connection);
					}
					else
					{
						lock (_connectFailures)
						{
							_connectFailures.Remove(aEventArgs.Value1.Guid);
						}
					}
					if (connection != null)
					{
						// the bot answered, so the "no answer" timer of the request is obsolete and would delay the next packet up to BotWaitTime
						connection.RescheduleBot(aEventArgs.Value1.Parent, Settings.Default.CommandWaitTime);
					}
					WakeWaitingBots();
				}
				catch (Exception ex)
				{
					_log.Fatal("BotDisconnected() request", ex);
				}
			}
		}

		#endregion

		#region XDCC List Download

		void DownloadXdccList(object aSender, EventArgs<Server, string, Int64, IPAddress, int> aEventArgs)
		{
			var connection = _connections.SingleOrDefault(c => c.Server == aEventArgs.Value1);
			if (connection == null || !connection.AskedForXdccList(aEventArgs.Value2))
			{
				_log.Warn("DownloadXdccList(" + aEventArgs.Value2 + ") ignoring a pack list XG did not ask for, from " + aEventArgs.Value4 + ":" + aEventArgs.Value5);
				return;
			}

			var download = _xdccListDownloads.SingleOrDefault(c => c.Bot == aEventArgs.Value2);
			if (download == null)
			{
				download = new Download
				{
					Server = aEventArgs.Value1,
					Bot = aEventArgs.Value2,
					Size = aEventArgs.Value3,
					IP = aEventArgs.Value4,
					Port = aEventArgs.Value5,
					FileName = CalculateXdccListFileName(aEventArgs.Value1, aEventArgs.Value2)
				};

				download.OnDisconnected += DownloadXdccDisconnected;
				download.OnReady += DownloadXdccReady;

				_xdccListDownloads.Add(download);
				download.Start(aEventArgs.Value4 + ":" + aEventArgs.Value5);
			}
			else
			{
				// uhh - that should not happen
				_log.Error("DownloadXdccList(" + aEventArgs.Value2 + ") is already downloading");
			}
		}

		void DownloadXdccDisconnected(object aSender, EventArgs<Server, string> aEventArgs)
		{
			var download = _xdccListDownloads.SingleOrDefault(c => c.Bot == aEventArgs.Value2);
			if (download != null)
			{
				download.OnDisconnected -= DownloadXdccDisconnected;
				download.OnReady -= DownloadXdccReady;

				_xdccListDownloads.Remove(download);
			}
		}

		void DownloadXdccReady(object aSender, EventArgs<Server, string> aEventArgs)
		{
			string file = CalculateXdccListFileName(aEventArgs.Value1, aEventArgs.Value2);
			var lines = System.IO.File.ReadAllLines(file);
			FileSystem.DeleteFile(file);

			var connection = _connections.FirstOrDefault(c => c.Server == aEventArgs.Value1);
			if (connection != null)
			{
				connection.ParseXdccFile(aEventArgs.Value2, lines);
			}
			else
			{
				_log.Error(".DownloadXdccReady(" + aEventArgs.Value2 + ") cant find connection");
			}
		}

		string CalculateXdccListFileName(Server aServer, string aBot)
		{
			return Settings.Default.TempPath + Helper.RemoveBadCharsFromFileName(aServer.Name + "." + aBot);
		}

		#endregion

		#region REMOTE SEARCH

		IrcConnection Connection(Server aServer)
		{
			return _connections.ToArray().FirstOrDefault(c => c.Server == aServer);
		}

		public RemoteSearchError CheckBot(Server aServer, Channel aChannel, string aNick)
		{
			var connection = Connection(aServer);
			return connection != null ? connection.CheckSearchBot(aChannel, aNick) : RemoteSearchError.ServerNotConnected;
		}

		public bool IsListRunning(Server aServer, string aNick)
		{
			var connection = Connection(aServer);
			return connection != null && connection.IsXdccListRunning(aNick);
		}

		public bool SendPrivateMessage(Server aServer, string aNick, string aText)
		{
			var connection = Connection(aServer);
			return connection != null && connection.SendSearch(aNick, aText);
		}

		#endregion

		#region Functions

		internal void TriggerTimer()
		{
			foreach (var connection in _connections.ToArray())
			{
				connection.TriggerTimerRun();
			}
		}

		/// <summary>
		/// The bot offered a port that could not be connected. Bots keep such an offer pending
		/// and re-send it when asked again, so cancel it; the next request gets a new port.
		/// Only after several failed attempts the packet is given up.
		/// </summary>
		void ConnectFailed(Packet aPacket, IrcConnection aConnection)
		{
			int failures;
			lock (_connectFailures)
			{
				_connectFailures.TryGetValue(aPacket.Guid, out failures);
				failures++;
				if (failures < MaxConnectAttempts)
				{
					_connectFailures[aPacket.Guid] = failures;
				}
				else
				{
					_connectFailures.Remove(aPacket.Guid);
				}
			}

			if (aConnection != null)
			{
				aConnection.CancelOffer(aPacket.Parent);
				// ask again (or for the bot's next packet) soon, instead of waiting for the
				// long "did the bot hear us" timer of the original request
				aConnection.RescheduleBot(aPacket.Parent, Settings.Default.CommandWaitTime);
			}

			if (failures < MaxConnectAttempts)
			{
				_log.Warn("ConnectFailed(" + aPacket + ") attempt " + failures + " of " + MaxConnectAttempts + " failed, requesting again");
			}
			else
			{
				_log.Error("ConnectFailed(" + aPacket + ") attempt " + failures + " of " + MaxConnectAttempts + " failed, disabling packet");
				aPacket.Enabled = false;
				aPacket.Commit();
				AddNotification(this, new EventArgs<Notification>(new Notification(Notification.Types.BotConnectFailed, aPacket)));
			}
		}

		void AddNotification(object aSender, EventArgs<Notification> aEventArgs)
		{
			Notifications.Add(aEventArgs.Value1);
		}

		#endregion
	}
}
