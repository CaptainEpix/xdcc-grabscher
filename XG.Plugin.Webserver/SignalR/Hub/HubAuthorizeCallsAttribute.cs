//
//  HubAuthorizeCallsAttribute.cs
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

using Microsoft.AspNet.SignalR.Hubs;

namespace XG.Plugin.Webserver.SignalR.Hub
{
	/// <summary>
	/// Also checks the password for every call. HubAuthorize only decides who gets the events of a hub,
	/// its methods can be called without a password.
	/// </summary>
	public class HubAuthorizeCallsAttribute : HubAuthorizeAttribute
	{
		public override bool AuthorizeHubMethodInvocation (IHubIncomingInvokerContext hubIncomingInvokerContext, bool appliesToMethod)
		{
			return AuthorizeHubConnection(hubIncomingInvokerContext.MethodDescriptor.Hub, hubIncomingInvokerContext.Hub.Context.Request);
		}
	}
}
