// 
//  PasswordAuthorizer.cs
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

using Microsoft.AspNet.SignalR.Hubs;
using Microsoft.AspNet.SignalR;

namespace XG.Plugin.Webserver.SignalR.Hub
{
	/// <summary>
	/// Only lets browsers that know the web password receive the events of a hub and call its methods.
	/// It is registered for all hubs at once, so a new hub can not be left open by accident.
	/// </summary>
	public class PasswordAuthorizer : IAuthorizeHubConnection, IAuthorizeHubMethodInvocation
	{
		public bool AuthorizeHubConnection(HubDescriptor hubDescriptor, IRequest request)
		{
			return KnowsPassword(request);
		}

		public bool AuthorizeHubMethodInvocation(IHubIncomingInvokerContext hubIncomingInvokerContext, bool appliesToMethod)
		{
			return KnowsPassword(hubIncomingInvokerContext.Hub.Context.Request);
		}

		static bool KnowsPassword(IRequest aRequest)
		{
			Cookie cookie;
			return !string.IsNullOrEmpty(Helper.PasswortHash) && aRequest.Cookies.TryGetValue("xg.password", out cookie) && cookie.Value == Helper.PasswortHash;
		}
	}
}
