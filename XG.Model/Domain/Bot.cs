// 
//  Bot.cs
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
using Db4objects.Db4o;

namespace XG.Model.Domain
{
	public class Bot : AObjects
	{
		#region ENUMS

		public enum States : byte
		{
			Idle,
			Active,
			Waiting
		}

		#endregion

		#region VARIABLES

		public new Channel Parent
		{
			get { return base.Parent as Channel; }
			set { base.Parent = value; }
		}

		[Transient]
		Packet _currentQueuedPacket;

		public Packet CurrentQueuedPacket
		{
			get { return _currentQueuedPacket; }
		}

		[Transient]
		States _state;

		public States State
		{
			get { return GetProperty(ref _state); }
			set
			{
				SetProperty(ref _state, value, "State");

				if (value == States.Waiting)
				{
					_currentQueuedPacket = OldestActivePacket();
				}
			}
		}

		[Transient]
		IPAddress _ip = IPAddress.None;

		public IPAddress IP
		{
			get { return _ip; }
			set { _ip =  value; }
		}

		string _lastMessage = "";

		public string LastMessage
		{
			get { return GetProperty(ref _lastMessage); }
			set
			{
				SetProperty(ref _lastMessage, value, "LastMessage");
				LastContact = DateTime.Now;
				LastMessageTime = DateTime.Now;
			}
		}

		DateTime _lastMessageTime = DateTime.MinValue.ToUniversalTime();

		public DateTime LastMessageTime
		{
			get { return GetProperty(ref _lastMessageTime); }
			set { SetProperty(ref _lastMessageTime, value, "LastMessageTime"); }
		}

		DateTime _lastContact = DateTime.MinValue.ToUniversalTime();

		public DateTime LastContact
		{
			get { return GetProperty(ref _lastContact); }
			set { SetProperty(ref _lastContact, value, "LastContact"); }
		}

		[Transient]
		int _queuePosition;

		public int QueuePosition
		{
			get { return GetProperty(ref _queuePosition); }
			set { SetProperty(ref _queuePosition, value, "QueuePosition"); }
		}

		[Transient]
		int _queueTime;

		public int QueueTime
		{
			get { return GetProperty(ref _queueTime); }
			set { SetProperty(ref _queueTime, value, "QueueTime"); }
		}

		Int64 _infoSpeedMax;

		public Int64 InfoSpeedMax
		{
			get { return GetProperty(ref _infoSpeedMax); }
			set { SetProperty(ref _infoSpeedMax, value, "InfoSpeedMax"); }
		}

		Int64 _infoSpeedCurrent;

		public Int64 InfoSpeedCurrent
		{
			get { return GetProperty(ref _infoSpeedCurrent); }
			set { SetProperty(ref _infoSpeedCurrent, value, "InfoSpeedCurrent"); }
		}

		int _infoSlotTotal;

		public int InfoSlotTotal
		{
			get { return GetProperty(ref _infoSlotTotal); }
			set { SetProperty(ref _infoSlotTotal, value, "InfoSlotTotal"); }
		}

		int _infoSlotCurrent;

		public int InfoSlotCurrent
		{
			get { return GetProperty(ref _infoSlotCurrent); }
			set { SetProperty(ref _infoSlotCurrent, value, "InfoSlotCurrent"); }
		}

		int _infoQueueTotal;

		public int InfoQueueTotal
		{
			get { return GetProperty(ref _infoQueueTotal); }
			set { SetProperty(ref _infoQueueTotal, value, "InfoQueueTotal"); }
		}

		int _infoQueueCurrent;

		public int InfoQueueCurrent
		{
			get { return GetProperty(ref _infoQueueCurrent); }
			set { SetProperty(ref _infoQueueCurrent, value, "InfoQueueCurrent"); }
		}

		public Int64 Speed
		{
			get { return (from pack in Packets where pack.File != null select pack.File.Speed).Sum(); }
		}

		DateTime _passiveDccTime = DateTime.MinValue.ToUniversalTime();

		/// <summary>
		/// When the bot last offered a passive (reverse) DCC transfer, which XG can not receive.
		/// </summary>
		public DateTime PassiveDccTime
		{
			get { return GetProperty(ref _passiveDccTime); }
			set { SetProperty(ref _passiveDccTime, value, "PassiveDccTime"); }
		}

		/// <summary>
		/// Whether the bot recently offered a passive DCC transfer; such bots are not offered to the *Arr applications.
		/// </summary>
		public bool OffersPassiveDccOnly
		{
			get { return PassiveDccTime > DateTime.Now.AddDays(-PassiveDccMemoryDays); }
		}

		public const int PassiveDccMemoryDays = 7;

		[Transient]
		bool _hasNetworkProblems;

		public bool HasNetworkProblems
		{
			get { return GetProperty(ref _hasNetworkProblems); }
			set { SetProperty(ref _hasNetworkProblems, value, "HasNetworkProblems"); }
		}

		[Transient]
		int _sendingPackId;

		/// <summary>
		/// The pack number the bot named when it announced its current offer, 0 if it did not name one.
		/// </summary>
		public int SendingPackId
		{
			get { return _sendingPackId; }
			set { _sendingPackId = value; }
		}

		#endregion

		#region CHILDREN

		public IEnumerable<Packet> Packets
		{
			get { return Children.Cast<Packet>(); }
		}

		public Packet Packet(int aId)
		{
			try
			{
				// every announcement looks its packet up, so do not copy all packets for that
				return FindChild(child => ((Packet) child).Id == aId) as Packet;
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>
		/// Whether XG wants something from this bot, without copying or sorting its packets.
		/// </summary>
		public bool HasEnabledPacket
		{
			get { return FindChild(child => child.Enabled) != null; }
		}

		/// <summary>
		/// Whether XG wants something from this bot that was found by a private search.
		/// </summary>
		public bool HasPacketRequestedByRemoteSearch
		{
			get { return FindChild(child => child.Enabled && ((Packet) child).RequestedByRemoteSearch) != null; }
		}

		public bool AddPacket(Packet aPacket)
		{
			return Add(aPacket);
		}

		public bool RemovePacket(Packet aPacket)
		{
			return Remove(aPacket);
		}

		public Packet OldestActivePacket()
		{
			try
			{
				return Packets.OrderBy(packet => packet.EnabledTime).FirstOrDefault(pack => pack.Enabled);
			}
			catch (InvalidOperationException)
			{
				return null;
			}
		}

		protected override bool DuplicateChildExists(AObject aObject)
		{
			return Packet((aObject as Packet).Id) != null;
		}

		#endregion

		#region HELPER

		public override string ToString()
		{
			return base.ToString() + (IP != null ? "|" + IP : "");
		}

		#endregion
	}
}
